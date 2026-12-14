using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Calculation.Models;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Photos;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels.Editor;

/// <summary>The editor's result panel, status, locks and history, and Undo.</summary>
public sealed partial class AssessmentEditorViewModel
{
	// ───────────── Status, locks and history ─────────────

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(StatusLabel), nameof(IsLocked), nameof(IsEditable), nameof(LockText))]
	public partial AssessmentStatusRecord Status { get; private set; }

	public string StatusLabel => AssessmentStatuses.Label(Status?.Value ?? AssessmentStatus.Draft);

	/// <summary>Final and Letter sent: the editor is read-only until reopened.</summary>
	public bool IsLocked => Status?.IsLocked == true;

	/// <summary>False while locked (Final, Letter sent) or checked out to a field Mac in a work package.</summary>
	public bool IsEditable => !IsLocked && !IsCheckedOut;

	public string LockText => !IsLocked ? null
		: $"{StatusLabel}" + (Status.ChangedOn is DateTime d ? $" since {d:MMM d, yyyy}" : "") + (string.IsNullOrEmpty(Status.ChangedBy) ? "" : $" ({Status.ChangedBy})")
			+ ". Reopen it to make changes.";

	/// <summary>An older version of SDE (which doesn't know about locks) changed this assessment after it was locked.</summary>
	[ObservableProperty]
	public partial bool ChangedInOlderVersion { get; private set; }

	private void LoadStatus()
	{
		if (IsDraft)
		{
			Status = new AssessmentStatusRecord { AssessmentID = Assessment.AssessmentID };
			return;
		}
		Status = _app.Store.GetStatus(Assessment.AssessmentID);
		ChangedInOlderVersion = _app.Store.ChangedSinceLocked(Assessment.AssessmentID);
		LoadCheckOut();
	}

	/// <summary>The status menu: Draft, Reviewed, Final, Letter sent, Appeal. Leaving Final or Letter sent asks why.</summary>
	[RelayCommand]
	private async Task SetStatus(string name)
	{
		AssessmentStatus next = AssessmentStatuses.Parse(name);
		Save();
		if (IsDraft)
		{
			_app.Dialogs.Notify("Not started yet", "Enter something in this assessment first, then set its status.");
			return;
		}
		string reason = null;
		if (IsLocked && !AssessmentStatuses.IsLocked(next))
		{
			reason = await _app.Sheets.ShowAsync<string>(new ReopenSheetViewModel(Title, Status.Value));
			if (reason == null)
			{
				return;
			}
		}
		try
		{
			_app.Store.SetStatus(Assessment.AssessmentID, next, reason);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't change the status", ex);
			return;
		}
		// A status change is a new version of the assessment, made here: this copy is still the current one.
		Stamp = _app.Store.GetStamp(Assessment.AssessmentID);
		LoadStatus();
		_app.RaiseDataChanged();
	}

	/// <summary>⋯, then Copy from another structure.</summary>
	[RelayCommand]
	private async Task CopyFrom()
	{
		Save();
		if (IsDraft)
		{
			_app.Dialogs.Notify("Not started yet", "Enter something in this assessment first, then copy into it.");
			return;
		}
		await _app.Sheets.ShowAsync(new CopyFromSheetViewModel(_app, Assessment.AssessmentID));
	}

	[RelayCommand]
	private void ShowHistory()
	{
		Save();
		IEnumerable<EditHistoryRecord> rows = IsDraft ? Enumerable.Empty<EditHistoryRecord>() : _app.Store.GetHistory(Assessment.AssessmentID);
		bool hasSnapshot = !IsDraft && _app.Store.GetFinalSnapshots(Assessment.AssessmentID).Count > 0;
		_ = _app.Sheets.ShowAsync(new HistorySheetViewModel(Title, rows, hasSnapshot ? SaveFinalSnapshot : null));
	}

	/// <summary>Save Snapshot As…: the latest Final snapshot (input, result with its trace, versions) as one JSON file.</summary>
	private async Task SaveFinalSnapshot()
	{
		FinalSnapshotRecord snapshot = _app.Store.GetFinalSnapshots(Assessment.AssessmentID).LastOrDefault();
		if (snapshot == null)
		{
			return;
		}
		string path = await _app.Dialogs.SaveFileAsync("Save the Final snapshot", "Final snapshot " + snapshot.CreatedOn.ToString("yyyy-MM-dd") + ".json", "JSON file", "json");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		try
		{
			await System.IO.File.WriteAllTextAsync(path, snapshot.ToAuditJson());
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_app.Errors.Show("Couldn't save the snapshot", ex);
		}
	}

	// ───────────── Undo ─────────────

	public bool CanUndo => _app.Undo.CanUndo(Assessment.AssessmentID);

	public bool CanRedo => _app.Undo.CanRedo(Assessment.AssessmentID);

	private void RefreshUndo()
	{
		OnPropertyChanged(nameof(CanUndo));
		OnPropertyChanged(nameof(CanRedo));
	}

	/// <summary>Edit, then Undo: puts the assessment back to how it was before the last burst of edits.</summary>
	[RelayCommand]
	public void Undo() => Step(back: true);

	/// <summary>Edit, then Redo.</summary>
	[RelayCommand]
	public void Redo() => Step(back: false);

	private void Step(bool back)
	{
		Save();
		if (!IsCurrent)
		{
			return;     // the save merged someone else's change and replaced this editor (and its undo steps)
		}
		Guid id = Assessment.AssessmentID;
		if (back ? !CanUndo : !CanRedo)
		{
			return;
		}
		string current = Snapshot();
		string target = back ? _app.Undo.Undo(id, current) : _app.Undo.Redo(id, current);
		try
		{
			// Saved like any other change (history shows "Undo"), then the editor reloads from the database. The save
			// expects this editor's versions: undo never puts back over someone else's later change. The shapes are
			// saved only when the step changes them.
			UndoStep step = UndoService.ReadStep(target);
			List<ShapeRecord> shapes = step.Shapes != null && !UndoService.SameShapes(step.Shapes, Shapes.Select(s => s.Shape)) ? step.Shapes : null;
			_app.Store.SaveAssessment(step.Assessment, new SaveContext { Via = SaveVia.Undo }.Expecting(Stamp), shapes);
			(AssessmentFile file, VersionStamp stamp) = _app.Store.LoadAssessmentWithStamp(id);
			_main.ReplaceEditor(file, stamp);
			_app.RaiseDataChanged();
		}
		catch (ConcurrencyException)
		{
			_app.Undo.Forget(id);
			_app.Dialogs.Notify(back ? "Couldn't undo" : "Couldn't redo", "Someone else changed this assessment since, so its earlier versions can't be put back. It now shows their change.");
			_main.RefreshEditor();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// Put the stacks back the way they were.
			if (back)
			{
				_app.Undo.Redo(id, target);
			}
			else
			{
				_app.Undo.Undo(id, target);
			}
			_app.Errors.Show(back ? "Couldn't undo" : "Couldn't redo", ex);
		}
	}

	/// <summary>Report printing is wired up by the main view model (keeps this class independent of the reports module).</summary>
	[RelayCommand]
	private async Task Print(string kind)
	{
		Save();
		await _main.PrintAsync(kind, new[] { Assessment.AssessmentID });
	}

	/// <summary>"Single Family Residence · Exampleville · inspected Oct 21, 2026 · September flood · from Accela".</summary>
	private string ComposeSubtitle() => string.Join(" · ", new[]
	{
		Property.StructureTypeID == 1 ? Reference.LookupName(Property.ResidenceTypeID) ?? "Residential" : Reference.LookupName(Property.StructureUseID) ?? "Non-residential",
		Property.City,
		Assessment.DateofInspection is DateTime d ? "inspected " + d.ToString("MMM d, yyyy") : null,
		EventLabel,
		_source,
	}.Where(s => !string.IsNullOrEmpty(s)));

	// ───────────── Result panel ─────────────

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasPercent), nameof(ShowStateHint), nameof(LineText))]
	public partial ResultState State { get; set; }

	/// <summary>Whether the hint under the result is shown: only when it says what to do (incomplete or undetermined); otherwise it is the result's tooltip.</summary>
	public bool ShowStateHint => State is ResultState.Incomplete or ResultState.Undetermined;

	[ObservableProperty]
	public partial string PercentText { get; set; }

	/// <summary>The percent damaged for the result card's bar, from 0 to 100 (0 when there is no result).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasPercent), nameof(LineText))]
	public partial double PercentValue { get; set; }

	/// <summary>Whether there is a percent to show on the result card's bar.</summary>
	public bool HasPercent => State is ResultState.Substantial or ResultState.Close or ResultState.NotSubstantial;

	/// <summary>Where the result stands against the line, in words, under the staff gauge ("25 points above the 50% line").</summary>
	public string LineText => HasPercent ? ResultLine.Describe(PercentValue, Threshold) : "";

	// This database's limits (Settings, then Methods), read when the editor opens and again when anything is saved.
	private MethodsSettings _methods;

	/// <summary>The substantial damage line the result gauge draws.</summary>
	public double Threshold => (double)(_methods ??= _app.Store.GetMethods()).SubstantialPercent;

	/// <summary>Reads the limits again and redraws the result (they were changed in Settings).</summary>
	public void RefreshMethods()
	{
		_methods = _app.Store.GetMethods();
		OnPropertyChanged(nameof(Threshold));
		UpdateResultPanel();
	}

	[ObservableProperty]
	public partial string Determination { get; set; }

	[ObservableProperty]
	public partial string StateHint { get; set; }

	/// <summary>"Why this number": the calculation's steps in plain English, under the result.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<string> WhyLines { get; private set; } = Array.Empty<string>();

	/// <summary>For a Close result, what would make it substantial, one input at a time (empty otherwise).</summary>
	[ObservableProperty]
	public partial IReadOnlyList<string> MarginLines { get; private set; } = Array.Empty<string>();

	[ObservableProperty]
	public partial string ValueBasisName { get; set; }

	[ObservableProperty]
	public partial decimal? ValueBasisAmount { get; set; }

	[ObservableProperty]
	public partial string RepairBasisName { get; set; }

	[ObservableProperty]
	public partial decimal? RepairBasisAmount { get; set; }

	[ObservableProperty]
	public partial decimal? AdjustedTaxValue { get; set; }

	[ObservableProperty]
	public partial int RequiredIssueCount { get; set; }

	[ObservableProperty]
	public partial int OtherIssueCount { get; set; }

	[ObservableProperty]
	public partial int SuggestionCount { get; set; }

	public decimal? Cost => Raw?.Cost is decimal c ? AssessmentCalculator.Money(c) : null;

	/// <summary>Square footage from the calculator shapes (or typed directly).</summary>
	public decimal? SquareFootage => Property.SquareFootage;

	public bool IsResidential => Property.StructureTypeID == 1;

	public bool IsUndetermined => Assessment.PhysicalDamage;

	public DataInputOutputModel Raw { get; private set; }

	/// <summary>The same calculation as <see cref="Raw"/>, typed: what is missing for a result, and later the trace and margins.</summary>
	public CalculationResult Result { get; private set; }

	public bool IsValueAcv => Assessment.ValueOfBuildingID == LookupIds.ValueComputedAcv;
	public bool IsValueAppraisal => Assessment.ValueOfBuildingID == LookupIds.ValueMarketAppraisal;
	public bool IsValueTax => Assessment.ValueOfBuildingID == LookupIds.ValueAdjustedTax;
	public bool IsRepairComputed => Assessment.CostOfRepairsID == LookupIds.RepairComputedDamages;
	public bool IsRepairContractor => Assessment.CostOfRepairsID == LookupIds.RepairContractorEstimate;
	public bool IsRepairCommunity => Assessment.CostOfRepairsID == LookupIds.RepairCommunityEstimate;

	[RelayCommand]
	private void SetValueBasis(string id) => SetBasis(() => Assessment.ValueOfBuildingID = int.Parse(id));

	[RelayCommand]
	private void SetRepairBasis(string id) => SetBasis(() => Assessment.CostOfRepairsID = int.Parse(id));

	private void SetBasis(Action apply)
	{
		apply();
		Edited();
	}
}
