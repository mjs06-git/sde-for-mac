using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One assessment Recalculate Event would change: "12.3% Not substantial → 75.0% Substantial" and the fields that change.</summary>
public sealed record RecalculateRow(Guid AssessmentID, string Address, string Change, string Fields);

/// <summary>
/// Summary, then Recalculate Event…: every assessment the Summary page counts is recalculated in memory, after reference
/// data, cost data or the threshold may have changed, and the ones whose stored values would change are listed. Nothing
/// is saved until Apply, which saves them as one batch. Final, Letter sent and checked-out assessments are left alone.
/// </summary>
public sealed partial class RecalculateSheetViewModel : SheetViewModel
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private readonly AppServices _app;
	private readonly IReadOnlyList<Guid> _assessmentIds;
	private List<Guid> _changing = new();

	public RecalculateSheetViewModel(AppServices app, IReadOnlyList<Guid> assessmentIds) : base("Recalculate event")
	{
		_app = app;
		_assessmentIds = assessmentIds;
	}

	public override SheetSize Size => SheetSize.Large;

	public ObservableCollection<RecalculateRow> Rows { get; } = new();

	[ObservableProperty]
	public partial string ResultText { get; private set; } = "";

	/// <summary>How many assessments would change but are Final, Letter sent or checked out, so they are skipped.</summary>
	[ObservableProperty]
	public partial int SkippedCount { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
	public partial bool HasChanges { get; private set; }

	/// <summary>Recalculates in memory and lists what would change. Saves nothing.</summary>
	public async Task PreviewAsync()
	{
		AssessmentCalculator calculator = _app.Store.Calculator;
		ReferenceData reference = _app.Store.Reference;
		MethodsSettings methods = _app.Store.GetMethods();
		JobOutcome<IReadOnlyList<RecalculationRow>> outcome = await _app.Jobs.RunAsync("Recalculating",
			(progress, ct) => EventRecalculation.Preview(_app.Store.LoadAssessments(_assessmentIds), calculator, reference, methods.SubstantialPercent, methods.ClosePercent),
			"Couldn't recalculate");
		if (!outcome.Completed)
		{
			return;
		}
		Dictionary<Guid, AssessmentStatusRecord> statuses = _app.Store.GetStatuses();
		HashSet<Guid> checkedOut = _app.Store.GetCheckOuts().Select(c => c.AssessmentID).ToHashSet();
		Rows.Clear();
		_changing = new List<Guid>();
		int skipped = 0;
		foreach (RecalculationRow row in outcome.Value)
		{
			Guid id = row.Stored.Assessment.AssessmentID;
			if (checkedOut.Contains(id) || (statuses.TryGetValue(id, out AssessmentStatusRecord s) && s.IsLocked))
			{
				skipped++;
				continue;
			}
			_changing.Add(id);
			Rows.Add(new RecalculateRow(id, AssessmentEditorViewModel.Address(row.Stored.Property, reference, "(no address)"), Describe(row), Fields(row)));
		}
		SkippedCount = skipped;
		HasChanges = Rows.Count > 0;
		string left = skipped == 0 ? "" : $" {Count(skipped)} that would change {(skipped == 1 ? "is" : "are")} Final, have had a letter sent or {(skipped == 1 ? "is" : "are")} checked out, and will be skipped.";
		ResultText = Rows.Count == 0
			? $"Nothing would change among {Count(_assessmentIds.Count)}.{left} Nothing was saved."
			: $"{Count(Rows.Count)} of {_assessmentIds.Count:N0} would change.{left} Determinations use this database's "
				+ $"{methods.SubstantialPercent.ToString("0.##", CultureInfo.InvariantCulture)}% threshold. Nothing is saved until you choose Apply.";
	}

	[RelayCommand(CanExecute = nameof(HasChanges))]
	private void Apply()
	{
		SaveContext ctx = SaveContext.Batch(SaveVia.BulkEdit, "Recalculated the event");
		try
		{
			BulkResult r = _app.Writes.Write(_changing, () => _app.Store.ApplyRecalculation(_changing, ctx));
			Rows.Clear();
			HasChanges = false;
			int skipped = SkippedCount + r.Locked.Count;
			ResultText = $"Recalculated {Count(r.Changed)}." + (skipped == 0 ? "" : $" Skipped {skipped:N0} that {(skipped == 1 ? "is" : "are")} Final, had a letter sent or {(skipped == 1 ? "is" : "are")} checked out.");
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't recalculate the event", ex);
		}
	}

	private static string Count(int n) => n == 1 ? "1 assessment" : $"{n:N0} assessments";

	private static string Describe(RecalculationRow row) =>
		Part(row.OldPercent, row.OldDetermination) + " → " + Part(row.NewPercent, row.NewDetermination);

	private static string Part(decimal percent, DeterminationClass d) => percent.ToString("0.0", Us) + "% " + Determinations.Label(d);

	/// <summary>The first few labels of what changes, then how many more.</summary>
	private static string Fields(RecalculationRow row)
	{
		const int shown = 3;
		string head = string.Join(", ", row.Changes.Take(shown).Select(c => c.Label));
		return row.Changes.Count > shown ? $"{head} and {row.Changes.Count - shown} more" : head;
	}
}
