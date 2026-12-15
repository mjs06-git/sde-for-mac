using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Controls;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.App.ViewModels;

public sealed partial class ReviewViewModel
{
	// ───────────── Opening, setting aside, marking reviewed ─────────────

	/// <summary>Opens an assessment from the queue; closing it comes back here.</summary>
	[RelayCommand]
	private void Open(ReviewRowViewModel row)
	{
		if (row != null)
		{
			_main.OpenAssessmentFrom(row.AssessmentID, Page.Review);
		}
	}

	[RelayCommand(CanExecute = nameof(CanOpenSelected))]
	private void OpenSelected() => Open(Selected);

	private bool CanOpenSelected() => Selected != null;

	/// <summary>
	/// Opens the next assessment still waiting for review (Draft or Appeal) after the open one, or after the selected row
	/// when none is open, and starts over at the top of the queue after the last.
	/// </summary>
	[RelayCommand]
	private void NextUnreviewed()
	{
		if (_stale || (Rows.Count == 0 && !IsActive))
		{
			Reload();
		}
		Guid? current = _main.Editor?.Assessment?.AssessmentID ?? Selected?.AssessmentID;
		int at = current is Guid id ? Rows.ToList().FindIndex(r => r.AssessmentID == id) : -1;
		// The statuses as stored now: the rows' may be older than a review just marked. Reload would also rerun the checks.
		Dictionary<Guid, AssessmentStatus> statuses = _app.Store.ActiveAssessmentStatuses();
		ReviewRowViewModel next = Rows.Skip(at + 1).Concat(Rows.Take(Math.Max(at, 0)))
			.FirstOrDefault(r => statuses.TryGetValue(r.AssessmentID, out AssessmentStatus status) && status is AssessmentStatus.Draft or AssessmentStatus.Appeal && r.AssessmentID != current);
		if (next == null)
		{
			_app.Dialogs.Notify("Nothing else to review", "No other assessment in the queue is waiting for review.");
			return;
		}
		Selected = next;
		Open(next);
	}

	/// <summary>Opens the assessment a finding is about, at its field when it names one.</summary>
	[RelayCommand]
	private void OpenFinding(QaFindingViewModel finding)
	{
		if (finding?.Finding.AssessmentId is not Guid id)
		{
			return;
		}
		_main.OpenAssessmentFrom(id, Page.Review);
		if (finding.Finding.FieldKey != null && _main.Editor?.Assessment.AssessmentID == id)
		{
			_main.Editor.GoToField(finding.Finding.FieldKey);
		}
	}

	/// <summary>Sets a finding aside with a reason (asked in a small sheet), recorded in edit history.</summary>
	[RelayCommand]
	private async Task DismissFinding(QaFindingViewModel finding)
	{
		if (finding == null || !finding.CanDismiss)
		{
			return;
		}
		string reason = await _app.Sheets.ShowAsync<string>(new DismissFindingSheetViewModel(finding.Finding, finding.Address));
		if (reason == null)
		{
			return;
		}
		QaDismissalRecord dismissal;
		try
		{
			dismissal = _app.Store.DismissQaFinding(finding.Finding, reason);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't set the check aside", ex);
			return;
		}
		Reload();
		_app.Dialogs.Notify("Check set aside", $"{finding.Rule?.Title ?? finding.Finding.RuleId}: {finding.Address}.", "Undo",
			() => BringBackDismissal(dismissal.RuleId, dismissal.ObjectID, dismissal.Detail));
	}

	/// <summary>Brings a finding that was set aside back into the open list (recorded in edit history).</summary>
	[RelayCommand]
	private void BringBack(QaFindingViewModel finding)
	{
		if (finding?.Finding.Dismissal is QaDismissalRecord d)
		{
			BringBackDismissal(d.RuleId, d.ObjectID, d.Detail);
		}
	}

	private void BringBackDismissal(string ruleId, Guid objectId, string detail)
	{
		try
		{
			_app.Store.RemoveQaDismissal(ruleId, objectId, detail);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't bring the check back", ex);
			return;
		}
		Reload();
	}

	/// <summary>
	/// Sets the checked assessments (or the selected one, when none are checked) to Reviewed. Final and Letter sent
	/// assessments are left alone, and Reviewed ones stay as they are.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanMarkReviewed))]
	private void MarkReviewed()
	{
		List<ReviewRowViewModel> targets = _all.Where(r => r.IsChecked).ToList();
		if (targets.Count == 0 && Selected != null)
		{
			targets.Add(Selected);
		}
		if (targets.Count == 0)
		{
			return;
		}
		List<ReviewRowViewModel> change = targets.Where(r => r.StatusValue is AssessmentStatus.Draft or AssessmentStatus.Appeal).ToList();
		int locked = targets.Count(r => r.IsLocked);
		int already = targets.Count(r => r.StatusValue == AssessmentStatus.Reviewed);
		List<string> problems = new();
		int marked = 0;
		ClearChecked();
		if (change.Count > 0)
		{
			_app.Writes.Write(change.Select(r => r.AssessmentID).ToList(), () =>
			{
				foreach (ReviewRowViewModel r in change)
				{
					try
					{
						_app.Store.SetStatus(r.AssessmentID, AssessmentStatus.Reviewed);
						marked++;
					}
					catch (Exception ex) when (ex is not OutOfMemoryException)
					{
						problems.Add($"{r.Address}: {ErrorPresenter.Describe(null, ex).Message}");
					}
				}
				return marked;
			});
		}
		// A sampled assessment that already is Reviewed gets no new status, so its second review is recorded here.
		if (_app.Store.MarkSamplesReviewed(targets.Where(r => r.StatusValue == AssessmentStatus.Reviewed).Select(r => r.AssessmentID).ToList()) > 0)
		{
			Reload();
		}
		List<string> parts = new() { marked == 1 ? "Marked 1 assessment reviewed." : $"Marked {marked:N0} assessments reviewed." };
		if (already > 0)
		{
			parts.Add(already == 1 ? "1 already was." : $"{already:N0} already were.");
		}
		if (locked > 0)
		{
			parts.Add(locked == 1 ? "1 Final or Letter sent assessment was left alone." : $"{locked:N0} Final or Letter sent assessments were left alone.");
		}
		if (problems.Count > 0)
		{
			parts.Add("Not marked: " + string.Join(" ", problems));
		}
		_app.Dialogs.Notify("Marked reviewed", string.Join(" ", parts), isError: problems.Count > 0);
	}

	private bool CanMarkReviewed() => HasChecked || Selected != null;

	// ───────────── Second review sample ─────────────

	/// <summary>
	/// Pick a Sample…: asks for a share, then picks that share of each inspector's assessments in this scope (the event
	/// chosen in the sidebar, or the whole database) for second review. Each is reviewed when it is next marked Reviewed or Final.
	/// </summary>
	[RelayCommand]
	private async Task PickSample()
	{
		List<Guid> ids = _all.Select(r => r.AssessmentID).ToList();
		string scope = _app.Scope.IsAll ? "this database" : _app.Scope.Event.Label;
		decimal? share = await _app.Sheets.ShowAsync<decimal?>(new PickSampleSheetViewModel(_app.Store.SampleCandidates(ids), scope));
		if (share == null)
		{
			return;
		}
		List<ReviewSampleRecord> picked;
		try
		{
			picked = _app.Store.PickReviewSample(ids, _app.Scope.EventId, share.Value);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't pick the sample", ex);
			return;
		}
		Reload();
		if (picked.Count > 0)
		{
			SampleOnly = true;
		}
		_app.Dialogs.Notify("Sample picked", picked.Count == 0 ? "There was nothing to pick." : $"{picked.Count:N0} assessment{(picked.Count == 1 ? "" : "s")} picked for second review. The Sample filter lists them.");
	}

	// ───────────── Merging duplicates ─────────────

	/// <summary>
	/// Merge… on a duplicate finding: the merge sheet for its structure and the duplicate it names. After a merge the
	/// lists and the sidebar catch up, and the toast's Undo puts both structures back.
	/// </summary>
	[RelayCommand]
	private async Task MergeFinding(QaFindingViewModel finding)
	{
		if (finding?.Finding.PropertyId is not Guid first || finding.OtherPropertyId is not Guid second)
		{
			return;
		}
		MergeStructuresSheetViewModel sheet;
		try
		{
			sheet = new MergeStructuresSheetViewModel(_app, first, second);
		}
		catch (ArgumentException ex)
		{
			_app.Dialogs.Notify("Not found", ex.Message, isError: true);
			Reload();
			return;
		}
		if (await _app.Sheets.ShowAsync<MergePropertiesResult>(sheet) is not MergePropertiesResult result)
		{
			return;
		}
		LastMergeBatchId = result.BatchId;
		string kept = sheet.Keep.Address;
		string merged = sheet.Other.Address;
		AfterChange();
		ListUndoEntry entry = new("Merge", () =>
		{
			_app.Store.UndoMerge(result.BatchId);
			if (LastMergeBatchId == result.BatchId)
			{
				LastMergeBatchId = null;
			}
			AfterChange();
			return "Both structures are back as they were.";
		}, null);
		_app.ListUndo.Push(entry);
		_app.Dialogs.Notify("Structures merged", $"{merged} was merged into {kept}.", "Undo", () => _app.ListUndo.Undo(entry));
	}

	/// <summary>Undoes a merge made here (the toast's Undo); refused, it says why and changes nothing.</summary>
	[RelayCommand]
	private void UndoMerge(string batchId)
	{
		if (string.IsNullOrEmpty(batchId))
		{
			return;
		}
		try
		{
			_app.Store.UndoMerge(batchId);
		}
		catch (MergeRefusedException ex)
		{
			_app.Dialogs.Notify("Couldn't undo the merge", string.Join(" ", ex.Reasons), isError: true);
			return;
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
		{
			_app.Dialogs.Notify("Couldn't undo the merge", ex.Message, isError: true);
			return;
		}
		if (LastMergeBatchId == batchId)
		{
			LastMergeBatchId = null;
		}
		AfterChange();
		_app.Dialogs.Notify("Merge undone", "Both structures are back as they were.");
	}

	/// <summary>Something changed the structures: every list and the sidebar's counts read again (this page too, if it isn't showing).</summary>
	private void AfterChange()
	{
		_app.RaiseDataChanged();
		if (!IsActive)
		{
			Reload();
		}
	}

	// ───────────── Checks that could not run ─────────────

	/// <summary>
	/// Check Online on a check that could not run: the flood map check opens the online flood data lookup for the
	/// structures in scope; the high-water mark check opens the flood depth sheet (USGS marks or a marks file) for them.
	/// Nothing changes on the structures until the person applies what was found, but what the flood map said and the
	/// marks loaded are kept, so the checks run afterwards.
	/// </summary>
	[RelayCommand]
	private async Task CheckOnline(QaNotCheckedViewModel item)
	{
		List<Guid> ids = _all.Where(r => _only == null || _only.Contains(r.AssessmentID)).Select(r => r.AssessmentID).ToList();
		if (item == null || !item.Item.CanCheckOnline || ids.Count == 0)
		{
			return;
		}
		if (item.Item.Reason == QaNotCheckedReason.NoHighWaterMarks)
		{
			if (await _app.Sheets.ShowAsync(new DepthSheetViewModel(_app, ids)) is DepthApplyResult result)
			{
				_app.Dialogs.Notify("Flood depths saved", result.Changed == 1 ? "1 assessment changed." : $"{result.Changed:N0} assessments changed.");
				AfterChange();
			}
			// Marks kept with the event in the sheet turn the check on, whether or not depths were saved.
			Reload();
			return;
		}
		await _main.Structures.LookUpFloodDataFor(ids);
		Reload();
	}
}
