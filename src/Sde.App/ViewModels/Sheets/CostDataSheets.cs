using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>Text for cost data in the app, shared by the Settings list and the sheets.</summary>
public static class CostDataText
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	/// <summary>"2026 · County schedule · 12 rows · factor 1.1 · imported Dec 10, 2026".</summary>
	public static string Detail(CostDataSetRecord s) => string.Join(" · ", new[]
	{
		s.Year?.ToString(Us),
		s.Source,
		$"{s.RowCount:N0} row{(s.RowCount == 1 ? "" : "s")}",
		s.GeographicFactor is decimal f ? "factor " + f.ToString("0.####", Us) : null,
		"imported " + s.ImportedOn.ToString("MMM d, yyyy", Us),
	}.Where(x => !string.IsNullOrWhiteSpace(x)));

	public static string Money(decimal? v) => v is decimal d ? "$" + d.ToString("N2", Us) : "none";

	public static string Percent(decimal? v) => v is decimal d ? d.ToString("0.0", Us) + "%" : "none";
}

/// <summary>
/// Import a cost data set from a CSV file: name, year, source and region factor, with the file's problems listed by row
/// before anything is saved. A file with any problem can't be saved; fix it and choose it again. Closes with the saved
/// <see cref="CostDataSetRecord"/>.
/// </summary>
public sealed partial class ImportCostDataSheetViewModel : SheetViewModel
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
	private readonly AppServices _app;

	public ImportCostDataSheetViewModel(AppServices app, string path) : base("Import cost data")
	{
		_app = app;
		FileName = Path.GetFileName(path);
		Name = Path.GetFileNameWithoutExtension(path);
		try
		{
			File = CostDataCsv.Read(path, app.Store.Reference);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			File = new CostDataFile();
			File.Add("The file couldn't be read: " + ex.Message);
		}
	}

	public override SheetSize Size => SheetSize.Medium;

	public string FileName { get; }

	public CostDataFile File { get; }

	public IReadOnlyList<string> Problems => File.Problems;

	public bool HasProblems => File.ProblemCount > 0;

	/// <summary>"3 problems. Fix them in the file and choose it again." or "12 rows are ready to import."</summary>
	public string Summary => HasProblems
		? $"{File.ProblemCount:N0} problem{(File.ProblemCount == 1 ? "" : "s")}" + (File.ProblemCount > File.Problems.Count ? $" (the first {File.Problems.Count:N0} are listed)" : "")
			+ ". Nothing is imported until the file is fixed and chosen again."
		: $"{File.Rows.Count:N0} row{(File.Rows.Count == 1 ? " is" : "s are")} ready to import.";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(SaveCommand))]
	public partial string Name { get; set; }

	[ObservableProperty]
	public partial string Year { get; set; }

	[ObservableProperty]
	public partial string Source { get; set; }

	/// <summary>The region factor as typed; blank for none.</summary>
	[ObservableProperty]
	public partial string Factor { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string Error { get; set; }

	public bool HasError => !string.IsNullOrEmpty(Error);

	[RelayCommand(CanExecute = nameof(CanSave))]
	private void Save()
	{
		int? year = null;
		if (!string.IsNullOrWhiteSpace(Year))
		{
			if (!int.TryParse(Year.Trim(), NumberStyles.None, Us, out int y) || y < 1900 || y > 2200)
			{
				Error = "The year is four digits, for example 2026.";
				return;
			}
			year = y;
		}
		decimal? factor = null;
		if (!string.IsNullOrWhiteSpace(Factor))
		{
			if (!decimal.TryParse(Factor.Trim(), NumberStyles.Number, Us, out decimal f) || f <= 0m || f > 10m)
			{
				Error = "The geographic factor is a number above zero, for example 0.93.";
				return;
			}
			factor = f;
		}
		try
		{
			Close(_app.Store.SaveCostDataSet(Name, year, Source, factor, File.Rows));
		}
		catch (ArgumentException ex)
		{
			Error = ex.Message;
		}
	}

	private bool CanSave() => File.IsValid && !string.IsNullOrWhiteSpace(Name);
}

/// <summary>One assessment in the apply sheet's list.</summary>
public sealed class CostDataRowViewModel(CostDataPreviewRow row, string address, string threshold)
{
	public string Address { get; } = address;

	public bool Skipped => row.Outcome is CostApplyOutcome.Locked or CostApplyOutcome.NoMatch;

	public bool Crosses => row.Crosses;

	public string BaseCostText => Skipped ? CostDataText.Money(row.OldBaseCost) : $"{CostDataText.Money(row.OldBaseCost)} to {CostDataText.Money(row.NewBaseCost)}";

	public string PercentText => Skipped ? CostDataText.Percent(row.OldPercent) : $"{CostDataText.Percent(row.OldPercent)} to {CostDataText.Percent(row.NewPercent)}";

	public string Note => row.Outcome switch
	{
		CostApplyOutcome.Locked => "Final, Letter sent or checked out: left alone",
		CostApplyOutcome.NoMatch => "No row fits this structure: left alone",
		CostApplyOutcome.NoChange => "Already has these values",
		_ => row.Crosses ? $"Crosses {threshold}: {(row.NewClass == DeterminationClass.Substantial ? "now" : "no longer")} substantially damaged" : "",
	};

	public bool HasNote => Note.Length > 0;

	public string Name => $"{Address}: base cost {BaseCostText}, percent damaged {PercentText}";
}

/// <summary>
/// Change, then Apply Cost Data: picks a set, previews each assessment's old and new base cost and percent damaged
/// (worked out on copies; nothing is saved), and applies it as one batch of edit history. Final and checked-out
/// assessments are left alone and counted.
/// </summary>
public sealed partial class ApplyCostDataSheetViewModel : SheetViewModel
{
	/// <summary>The list shows this many assessments, the ones that change most first; the counts cover all of them.</summary>
	public const int MaxRowsShown = 300;

	private readonly AppServices _app;
	private readonly IReadOnlyList<Guid> _ids;
	private CostDataPreview _preview;

	public ApplyCostDataSheetViewModel(AppServices app, IReadOnlyList<Guid> ids) : base("Apply cost data")
	{
		_app = app;
		_ids = ids;
		Sets = app.Store.GetCostDataSets();
		SelectedSet = Sets.FirstOrDefault();
		Summary ??= "Import a cost data set in Settings first.";
	}

	public override SheetSize Size => SheetSize.Large;

	public IReadOnlyList<CostDataSetRecord> Sets { get; }

	public bool HasSets => Sets.Count > 0;

	public string Intro => $"Sets the base cost per sq ft, the cost data name and date, and the set's geographic factor if it has one, on {_ids.Count:N0} assessment{(_ids.Count == 1 ? "" : "s")}, then recalculates each. Nothing is saved until you apply.";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SetDetail))]
	[NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
	public partial CostDataSetRecord SelectedSet { get; set; }

	public string SetDetail => SelectedSet == null ? "" : CostDataText.Detail(SelectedSet);

	public ObservableCollection<CostDataRowViewModel> Rows { get; } = new();

	[ObservableProperty]
	public partial string Summary { get; private set; }

	[ObservableProperty]
	public partial string CrossingText { get; private set; }

	[ObservableProperty]
	public partial string ResultText { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
	public partial bool Applied { get; private set; }

	partial void OnSelectedSetChanged(CostDataSetRecord value)
	{
		Rows.Clear();
		_preview = null;
		if (value == null)
		{
			Summary = "Import a cost data set in Settings first.";
			CrossingText = null;
			return;
		}
		_preview = _app.Store.PreviewCostData(_ids, value.SetID);
		string threshold = _preview.SubstantialPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
		foreach (CostDataPreviewRow r in _preview.Rows.OrderByDescending(r => r.Crosses).ThenBy(r => r.Outcome).Take(MaxRowsShown))
		{
			Rows.Add(new CostDataRowViewModel(r, AssessmentEditorViewModel.Address(r.Property, _app.Store.Reference), threshold));
		}
		Summary = $"{_preview.Changing:N0} will change. {_preview.Unchanged:N0} already have these values. {_preview.NoMatch:N0} have no matching row."
			+ (_preview.Locked == 0 ? "" : $" {_preview.Locked:N0} Final, Letter sent or checked out will be skipped.")
			+ (_preview.Rows.Count > MaxRowsShown ? $" The list shows the first {MaxRowsShown:N0}." : "");
		CrossingText = _preview.Crossing == 0 ? $"No results cross this database's {threshold} threshold."
			: $"{_preview.Crossing:N0} result{(_preview.Crossing == 1 ? "" : "s")} cross{(_preview.Crossing == 1 ? "es" : "")} this database's {threshold} threshold.";
	}

	[RelayCommand(CanExecute = nameof(CanApply))]
	private void Apply()
	{
		CostDataSetRecord set = SelectedSet;
		List<Guid> changing = _preview.Rows.Where(r => r.Outcome == CostApplyOutcome.Change).Select(r => r.AssessmentID).ToList();
		BulkResult result;
		try
		{
			result = _app.Writes.Write(changing, () => _app.Store.ApplyCostData(_ids.ToList(), set.SetID));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't apply the cost data", ex);
			return;
		}
		Applied = true;
		ResultText = $"Updated {result.Changed:N0} assessment{(result.Changed == 1 ? "" : "s")} with \"{set.Name}\"."
			+ (result.Locked.Count == 0 ? "" : $" {result.Locked.Count:N0} Final, Letter sent or checked out {(result.Locked.Count == 1 ? "was" : "were")} left alone.");
	}

	private bool CanApply() => !Applied && _preview != null && _preview.Changing > 0;
}
