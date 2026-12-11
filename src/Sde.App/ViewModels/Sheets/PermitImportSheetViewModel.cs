using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Interop;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One permit in the preview: what the list says, and what the import will do with it.</summary>
public sealed record PermitRowViewModel(string Permit, string Where, string Result, bool IsProblem);

/// <summary>
/// Import &amp; Export, then Import Permit List: the person says which column of a permit list holds the permit number,
/// parcel number, address, date, description and cost. The preview shows each permit as matched to a structure,
/// unmatched or already there; Add Permits saves the matched ones as improvement projects. The last choices are kept
/// for the next list. Closes with the number added.
/// </summary>
public sealed partial class PermitImportSheetViewModel : SheetViewModel
{
	/// <summary>The preview lists this many permits; the counts above it cover them all.</summary>
	public const int RowLimit = 300;

	private readonly AppServices _app;
	private readonly SourceTable _table;
	private PermitPreview _preview;
	private bool _loading = true;

	public PermitImportSheetViewModel(AppServices app, string path) : base("Import permit list")
	{
		_app = app;
		_table = EnterpriseImport.ReadTable(path);
		FileName = Path.GetFileName(path);
		Columns = new[] { EnterpriseFieldRowViewModel.NotImported }.Concat(_table.Columns).ToList();
		PermitMapping saved = PermitImport.FitToTable(PermitImport.SavedMapping(app.Store), _table);
		PermitColumn = saved?.PermitNumber ?? Columns[0];
		ParcelColumn = saved?.ParcelNumber ?? Columns[0];
		AddressColumn = saved?.Address ?? Columns[0];
		DateColumn = saved?.Date ?? Columns[0];
		DescriptionColumn = saved?.Description ?? Columns[0];
		CostColumn = saved?.Cost ?? Columns[0];
		_loading = false;
		Refresh();
	}

	public override SheetSize Size => SheetSize.Large;

	public string FileName { get; }

	/// <summary>"(not imported)" followed by the list's column names.</summary>
	public IReadOnlyList<string> Columns { get; }

	[ObservableProperty]
	public partial string PermitColumn { get; set; }

	[ObservableProperty]
	public partial string ParcelColumn { get; set; }

	[ObservableProperty]
	public partial string AddressColumn { get; set; }

	[ObservableProperty]
	public partial string DateColumn { get; set; }

	[ObservableProperty]
	public partial string DescriptionColumn { get; set; }

	[ObservableProperty]
	public partial string CostColumn { get; set; }

	[ObservableProperty]
	public partial string Summary { get; set; }

	[ObservableProperty]
	public partial string Problems { get; set; }

	[ObservableProperty]
	public partial IReadOnlyList<PermitRowViewModel> Rows { get; set; } = Array.Empty<PermitRowViewModel>();

	public int Matched => _preview?.Matched ?? 0;

	public int Unmatched => _preview?.Unmatched ?? 0;

	public int AlreadyPresent => _preview?.AlreadyPresent ?? 0;

	public bool HasProblems => !string.IsNullOrEmpty(Problems);

	public bool HasMoreRows => _preview != null && _preview.Rows.Count > RowLimit;

	public string MoreRowsText => $"Showing the first {RowLimit} of {_preview?.Rows.Count} permits. The counts above cover all of them.";

	partial void OnPermitColumnChanged(string value) => Refresh();

	partial void OnParcelColumnChanged(string value) => Refresh();

	partial void OnAddressColumnChanged(string value) => Refresh();

	partial void OnDateColumnChanged(string value) => Refresh();

	partial void OnDescriptionColumnChanged(string value) => Refresh();

	partial void OnCostColumnChanged(string value) => Refresh();

	private PermitMapping Mapping()
	{
		string Pick(string c) => c == null || c == EnterpriseFieldRowViewModel.NotImported ? null : c;
		return new PermitMapping
		{
			PermitNumber = Pick(PermitColumn), ParcelNumber = Pick(ParcelColumn), Address = Pick(AddressColumn),
			Date = Pick(DateColumn), Description = Pick(DescriptionColumn), Cost = Pick(CostColumn),
		};
	}

	private void Refresh()
	{
		if (_loading)
		{
			return;
		}
		_preview = PermitImport.Preview(_app.Store, _table, Mapping());
		Problems = string.Join(" ", _preview.MappingProblems);
		Summary = _preview.MappingProblems.Count > 0
			? null
			: $"{_preview.Rows.Count} permit{(_preview.Rows.Count == 1 ? "" : "s")} in {FileName}: {_preview.Matched} matched to a structure, {_preview.Unmatched} unmatched, {_preview.AlreadyPresent} already there.";
		Rows = _preview.Rows.Take(RowLimit).Select(r => new PermitRowViewModel(
			r.PermitNumber ?? $"Row {r.RowNumber}",
			string.Join(" · ", new[] { r.Address, r.Parcel }.Where(s => !string.IsNullOrEmpty(s))),
			r.Status switch
			{
				PermitStatus.Matched => string.IsNullOrEmpty(r.Note) ? "Matched" : "Matched. " + r.Note,
				PermitStatus.AlreadyPresent => r.Note,
				_ => "Unmatched: " + r.Note,
			},
			r.Status == PermitStatus.Unmatched)).ToList();
		OnPropertyChanged(nameof(HasProblems));
		OnPropertyChanged(nameof(HasMoreRows));
		OnPropertyChanged(nameof(MoreRowsText));
		OnPropertyChanged(nameof(Matched));
		OnPropertyChanged(nameof(Unmatched));
		OnPropertyChanged(nameof(AlreadyPresent));
		AddCommand.NotifyCanExecuteChanged();
	}

	private bool CanAdd() => Matched > 0;

	/// <summary>Adds the matched permits as improvement projects, in one save.</summary>
	[RelayCommand(CanExecute = nameof(CanAdd))]
	private async Task Add()
	{
		PermitPreview preview = _preview;
		PermitMapping mapping = Mapping();
		JobOutcome<int> outcome = await _app.Jobs.RunAsync("Adding permits",
			(progress, ct) => PermitImport.Import(_app.Store, preview, mapping, FileName), "Couldn't add the permits", canStop: false);
		if (!outcome.Completed)
		{
			return;
		}
		_app.RaiseDataChanged();
		Close(outcome.Value);
		_app.Dialogs.Notify("Permits added", $"Added {outcome.Value} improvement project{(outcome.Value == 1 ? "" : "s")}. {preview.AlreadyPresent} already there, {preview.Unmatched} unmatched.");
	}
}
