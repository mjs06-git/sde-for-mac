using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One line of the tax factor table: a damage year and its factor adjustment (blank until typed, and then ignored).</summary>
public sealed partial class TaxFactorRowViewModel : ObservableObject
{
	[ObservableProperty]
	public partial decimal? Year { get; set; }

	[ObservableProperty]
	public partial decimal? Factor { get; set; }

	public string YearName => "Damage year";

	public string FactorName => "Tax factor for the year";
}

/// <summary>
/// Set Tax Factors: the factor adjustment for each damage year, a preview of the assessments it would fill in
/// (adjusted tax value as the value basis, factor blank), then Apply as one batch in edit history. The table is
/// saved with the database, so the next event starts from it. Final and Letter sent assessments are skipped. With
/// nothing to fill in (no structures yet), the button saves the table alone.
/// </summary>
public sealed partial class TaxFactorsSheetViewModel : SheetViewModel
{
	private const int PreviewRows = 200;

	private readonly AppServices _app;
	private readonly IReadOnlyList<Guid> _ids;
	private readonly Dictionary<int, decimal> _saved;
	private TaxFactorPlan _plan = new TaxFactorPlan();

	public TaxFactorsSheetViewModel(AppServices app, IReadOnlyList<Guid> assessmentIds) : base("Set tax factors")
	{
		_app = app;
		_ids = assessmentIds;
		_saved = app.Store.GetTaxFactors();
		foreach (KeyValuePair<int, decimal> f in _saved.OrderBy(f => f.Key))
		{
			AddRow(f.Key, f.Value);
		}
		Refresh();
	}

	public override SheetSize Size => SheetSize.Medium;

	public ObservableCollection<TaxFactorRowViewModel> Rows { get; } = new();

	/// <summary>The assessments the table would fill in (the first few, with their year and factor).</summary>
	public ObservableCollection<TaxFactorChange> Matches { get; } = new();

	[ObservableProperty]
	public partial string Summary { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
	public partial bool CanApply { get; private set; }

	/// <summary>"Set Factors" while there are assessments to fill in, otherwise "Save Table".</summary>
	[ObservableProperty]
	public partial string ApplyText { get; private set; }

	private void AddRow(decimal? year, decimal? factor)
	{
		TaxFactorRowViewModel row = new TaxFactorRowViewModel { Year = year, Factor = factor };
		row.PropertyChanged += (_, _) => Refresh();
		Rows.Add(row);
	}

	[RelayCommand]
	private void AddYear()
	{
		AddRow(Rows.Count == 0 ? DateTime.Today.Year : Rows.Max(r => r.Year ?? 0m) + 1, null);
		Refresh();
	}

	[RelayCommand]
	private void RemoveYear(TaxFactorRowViewModel row)
	{
		Rows.Remove(row);
		Refresh();
	}

	/// <summary>The table as typed: complete rows only (a year with no factor yet counts for nothing).</summary>
	private Dictionary<int, decimal> Table()
	{
		Dictionary<int, decimal> table = new Dictionary<int, decimal>();
		foreach (TaxFactorRowViewModel r in Rows.Where(r => r.Year != null && r.Factor != null))
		{
			table[(int)r.Year!.Value] = r.Factor!.Value;
		}
		return table;
	}

	// shortcut: the plan loads every chosen assessment on each keystroke; debounce it if lists of thousands feel slow.
	private void Refresh()
	{
		Dictionary<int, decimal> table = Table();
		_plan = _app.Store.PlanTaxFactors(_ids, table);
		bool tableChanged = !table.OrderBy(f => f.Key).SequenceEqual(_saved.OrderBy(f => f.Key));
		Matches.Clear();
		foreach (TaxFactorChange c in _plan.Changes.Take(PreviewRows))
		{
			Matches.Add(c);
		}
		List<string> parts = new List<string>();
		parts.Add(_plan.WillChange == 0 ? (tableChanged ? "Nothing to fill in yet. Save Table keeps the factors for when assessments are in." : "Nothing to fill in yet.") : $"Fills in the factor on {_plan.WillChange:N0} assessment{(_plan.WillChange == 1 ? "" : "s")}.");
		if (_plan.Locked > 0)
		{
			parts.Add($"{_plan.Locked:N0} Final or Letter sent {(_plan.Locked == 1 ? "stays" : "stay")} as {(_plan.Locked == 1 ? "it is" : "they are")}.");
		}
		if (_plan.NoFactorForYear > 0)
		{
			parts.Add($"{_plan.NoFactorForYear:N0} {(_plan.NoFactorForYear == 1 ? "has" : "have")} no factor for the damage year.");
		}
		if (_plan.NoDamageDate > 0)
		{
			parts.Add($"{_plan.NoDamageDate:N0} {(_plan.NoDamageDate == 1 ? "has" : "have")} no damage date.");
		}
		if (_plan.Changes.Count > PreviewRows)
		{
			parts.Add($"The first {PreviewRows} are listed.");
		}
		Summary = string.Join(" ", parts);
		CanApply = _plan.WillChange > 0 || tableChanged;
		ApplyText = _plan.WillChange > 0 ? "Set Factors" : "Save Table";
	}

	[RelayCommand(CanExecute = nameof(CanApply))]
	private void Apply()
	{
		Dictionary<int, decimal> table = Table();
		if (_plan.WillChange == 0)
		{
			try
			{
				_app.Store.SetTaxFactors(table);
				Close(new BulkResult());
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				_app.Errors.Show("Couldn't save the tax factors", ex);
			}
			return;
		}
		SaveContext ctx = SaveContext.Batch(SaveVia.BulkEdit, $"Set tax factors on {_plan.WillChange:N0} assessment{(_plan.WillChange == 1 ? "" : "s")}");
		try
		{
			Close(_app.Writes.Write(_ids, () => _app.Store.ApplyTaxFactors(_ids, table, ctx)));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't set the tax factors", ex);
		}
	}
}
