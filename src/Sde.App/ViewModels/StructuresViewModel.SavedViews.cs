using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>Structures page: remembered state and saved views, the page's commands, and changing many assessments at once.</summary>
public sealed partial class StructuresViewModel
{
	// ───────────── Remembered state and saved views ─────────────

	public ListViewState CurrentState() => new ListViewState
	{
		Search = Search,
		Filter = Filter,
		TypeFilter = TypeFilter,
		SourceFilter = SourceFilter,
		InspectedFrom = InspectedFrom,
		InspectedTo = InspectedTo,
		MinPercent = MinPercent,
		MaxPercent = MaxPercent,
		Street = StreetFilter,
		Zip = ZipFilter,
		Parcel = ParcelFilter,
		Status = StatusFilter == 0 ? null : Enum.GetValues<AssessmentStatus>()[StatusFilter - 1].ToString(),
		Inspector = Blank(InspectorFilter),
		Tags = TagFilter.Count == 0 ? null : TagFilter.ToList(),
		TagsMatchAll = TagsMatchAll,
		SortKey = SortKey,
		SortDescending = SortDescending,
		Columns = Columns.Where(c => c.IsVisible).Select(c => c.Key).ToList(),
		GroupBy = GroupByIndex == 0 ? null : GroupChoices[GroupByIndex],
	};

	private void RestoreState(ListViewState state)
	{
		_restoring = true;
		try
		{
			state ??= new ListViewState();
			Search = state.Search;
			Filter = state.Filter;
			TypeFilter = state.TypeFilter;
			SourceFilter = state.SourceFilter;
			InspectedFrom = state.InspectedFrom;
			InspectedTo = state.InspectedTo;
			MinPercent = state.MinPercent;
			MaxPercent = state.MaxPercent;
			StreetFilter = state.Street;
			ZipFilter = state.Zip;
			ParcelFilter = state.Parcel;
			StatusFilter = state.Status == null ? 0 : (int)AssessmentStatuses.Parse(state.Status) + 1;
			InspectorFilter = state.Inspector;
			TagFilter = state.Tags?.Distinct().ToList() ?? (IReadOnlyList<long>)Array.Empty<long>();
			TagsMatchAll = state.TagsMatchAll;
			_pendingFilters.Clear();
			SortKey = state.SortKey;
			SortDescending = state.SortDescending;
			GroupByIndex = Math.Max(0, GroupChoices.ToList().IndexOf(state.GroupBy));
			foreach (ColumnChoice c in Columns)
			{
				c.IsVisible = state.Columns == null ? DefaultVisible(c.Key) : state.Columns.Contains(c.Key);
			}
		}
		finally
		{
			_restoring = false;
		}
		ColumnsChanged?.Invoke();
	}

	private void Remember()
	{
		try
		{
			_app.Store.SetSetting(ViewSettingKey, CurrentState());
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't remember the list's filters", ex);
		}
	}

	public ObservableCollection<string> SavedViews { get; } = new();

	/// <summary>The saved view the list shows, until a filter, the sort or the columns change (null when none).</summary>
	[ObservableProperty]
	public partial string AppliedView { get; private set; }

	public bool HasSavedViews => SavedViews.Count > 0;

	private void ReloadSavedViews()
	{
		SavedViews.Clear();
		foreach (SavedViewRecord v in _app.Store.GetSavedViews())
		{
			SavedViews.Add(v.Name);
		}
		OnPropertyChanged(nameof(HasSavedViews));
	}

	/// <summary>Views ▾, then a saved view: its filters, sort and columns.</summary>
	[RelayCommand]
	private void ApplyView(string name)
	{
		SavedViewRecord v = _app.Store.GetSavedViews().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
		if (v == null)
		{
			return;
		}
		RestoreState(JsonConvert.DeserializeObject<ListViewState>(v.State));
		Apply();
		Remember();
		AppliedView = v.Name;
	}

	/// <summary>Views ▾, then Save this view: asks for a name.</summary>
	[RelayCommand]
	private async Task SaveView()
	{
		string name = await _app.Sheets.ShowAsync<string>(new NameSheetViewModel("Save this view", "Name", "For example: Zone AE, not yet reviewed"));
		if (string.IsNullOrWhiteSpace(name))
		{
			return;
		}
		_app.Store.SaveView(name.Trim(), JsonConvert.SerializeObject(CurrentState()));
		ReloadSavedViews();
	}

	[RelayCommand]
	private void DeleteView(string name)
	{
		_app.Store.DeleteView(name);
		RenameInOrder(name, null);
		if (string.Equals(AppliedView, name, StringComparison.OrdinalIgnoreCase))
		{
			AppliedView = null;
		}
		ReloadSavedViews();
	}

	/// <summary>A saved view's menu in the sidebar, then Rename: asks for the new name and keeps the view's filters, sort and columns.</summary>
	[RelayCommand]
	private async Task RenameView(string name)
	{
		SavedViewRecord v = _app.Store.GetSavedViews().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
		if (v == null)
		{
			return;
		}
		string renamed = await _app.Sheets.ShowAsync<string>(new NameSheetViewModel("Rename view", "Name", "For example: Zone AE, not yet reviewed", v.Name));
		if (string.IsNullOrWhiteSpace(renamed) || renamed.Trim() == v.Name)
		{
			return;
		}
		RenameSavedView(v.Name, renamed.Trim());
	}

	/// <summary>Gives a saved view a new name (a view already called that is replaced).</summary>
	public void RenameSavedView(string name, string renamed)
	{
		SavedViewRecord v = _app.Store.GetSavedViews().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
		if (v == null || string.IsNullOrWhiteSpace(renamed))
		{
			return;
		}
		if (!string.Equals(v.Name, renamed, StringComparison.OrdinalIgnoreCase))
		{
			_app.Store.DeleteView(v.Name);
		}
		_app.Store.SaveView(renamed.Trim(), v.State);
		RenameInOrder(v.Name, renamed.Trim());
		if (string.Equals(AppliedView, v.Name, StringComparison.OrdinalIgnoreCase))
		{
			AppliedView = renamed.Trim();
		}
		ReloadSavedViews();
	}

	/// <summary>Keeps the sidebar's order of saved views: a renamed view keeps its place, a deleted one (renamed null) leaves it.</summary>
	private void RenameInOrder(string name, string renamed)
	{
		try
		{
			List<string> order = _app.Store.GetSetting<List<string>>(MainViewModel.SavedViewOrderKey);
			if (order == null)
			{
				return;
			}
			int at = order.FindIndex(o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase));
			order.RemoveAll(o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase) || string.Equals(o, renamed, StringComparison.OrdinalIgnoreCase));
			if (renamed != null && at >= 0)
			{
				order.Insert(Math.Min(at, order.Count), renamed);
			}
			_app.Store.SetSetting(MainViewModel.SavedViewOrderKey, order);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't keep the order of the saved views", ex);
		}
	}

	// ───────────── Commands ─────────────

	[RelayCommand]
	private void SetFilter(StructureFilter filter) => Filter = Filter == filter ? StructureFilter.All : filter;

	[RelayCommand]
	private void Open(StructureRowViewModel row)
	{
		if (row == null)
		{
			return;
		}
		if (row.AssessmentID is Guid id)
		{
			_main.OpenAssessment(id);
		}
		else if (_app.Store.GetProperty(row.Summary.PropertyID) is Sde.Core.Records.PropertyRecord p)
		{
			// A structure without an assessment (e.g. from Enterprise Import): start its first assessment, saved on the first edit.
			_main.OpenDraft(_app.Store.NewDraft(p, _app.Store.GetPreferences().UseDefaults));
		}
	}

	/// <summary>A new structure and its first assessment; nothing is written until the first edit.</summary>
	[RelayCommand]
	private void NewStructure(string type)
	{
		Sde.Core.Records.PropertyRecord p = new Sde.Core.Records.PropertyRecord { StructureTypeID = int.Parse(type) };
		_main.OpenDraft(_app.Store.NewDraft(p, _app.Store.GetPreferences().UseDefaults));
	}

	/// <summary>New, Structure from Building Preset: a new structure of the preset's type with the preset's building choices filled in.</summary>
	[RelayCommand]
	private async Task NewFromPreset()
	{
		if (await _app.Sheets.ShowAsync<BuildingPreset>(new BuildingPresetSheetViewModel(_app.Store, "New structure from a building preset")) is not BuildingPreset preset)
		{
			return;
		}
		int type = preset.Values.TryGetValue(nameof(Sde.Core.Records.PropertyRecord.StructureTypeID), out string t) && int.TryParse(t, out int id) ? id : 1;
		NewStructure(type.ToString(System.Globalization.CultureInfo.InvariantCulture));
		_main.Editor.ApplyBuildingPreset(preset);
	}

	/// <summary>The checked assessments: those shown first, in the list's order, then any checked but filtered out.</summary>
	public IReadOnlyList<Guid> CheckedAssessmentIds()
	{
		HashSet<StructureRowViewModel> shown = new(Rows);
		return Rows.Where(r => r.IsChecked && r.AssessmentID != null).Select(r => r.AssessmentID!.Value)
			.Concat(_all.Where(r => r.IsChecked && r.AssessmentID != null && !shown.Contains(r)).Select(r => r.AssessmentID!.Value)).ToList();
	}

	public IReadOnlyList<Guid> VisibleAssessmentIds() =>
		Rows.Where(r => r.AssessmentID != null).Select(r => r.AssessmentID!.Value).ToList();

	/// <summary>The checked assessments, or every one shown when none is checked, in the list's order.</summary>
	public IReadOnlyList<Guid> TargetIds() => CheckedCount > 0 ? CheckedAssessmentIds() : VisibleAssessmentIds();

	[RelayCommand]
	private void CheckAllVisible() => AllChecked = Rows.Any(r => !r.IsChecked);

	/// <summary>Reports for the checked structures (or, when none are checked, everything in the current list).</summary>
	[RelayCommand]
	private async Task Print(string kind) => await _main.PrintAsync(kind, TargetIds());

	/// <summary>The inspector's Report menu: a report of the selected structure's assessment.</summary>
	[RelayCommand]
	private async Task PrintSelected(string kind)
	{
		if (Selected?.AssessmentID is Guid id)
		{
			await _main.PrintAsync(kind, new[] { id });
		}
	}

	[RelayCommand]
	private async Task ExportChecked() => await _main.ImportExport.ExportAsync(TargetIds());

	/// <summary>
	/// Export ▾, then Submission folder: a sheet with the choices, then reports, the FEMA package and results.csv for
	/// the checked structures (or the list).
	/// </summary>
	[RelayCommand]
	private void OpenSubmission()
	{
		Submission.Open(TargetIds(), _all);
		if (_submissionSheet == null || _submissionSheet.IsClosed)
		{
			_submissionSheet = new SubmissionSheetViewModel(Submission);
			_ = _app.Sheets.ShowAsync(_submissionSheet);
		}
	}

	/// <summary>The Submission folder sheet while it is showing.</summary>
	private SubmissionSheetViewModel _submissionSheet;

	[RelayCommand]
	private async Task ExportCheckedToExcel() => await _main.ImportExport.ExportExcelAsync(TargetIds());

	/// <summary>Change ▾, then Assign to team: the checked structures (or every one shown) go to a team for the field.</summary>
	[RelayCommand]
	private async Task AssignToTeam()
	{
		IEnumerable<StructureRowViewModel> rows = CheckedCount > 0 ? _all.Where(r => r.IsChecked) : Rows;
		List<Guid> structures = rows.Select(r => r.Summary.PropertyID).Distinct().ToList();
		if (structures.Count == 0)
		{
			return;
		}
		if (await _app.Sheets.ShowAsync(new AssignTeamSheetViewModel(_app, structures)) is string done)
		{
			_app.Dialogs.Notify("Assigned", done);
		}
	}

	/// <summary>Export ▾, then Work package for the field: checks the checked assessments (or the list) out to a field Mac.</summary>
	[RelayCommand]
	private async Task WorkPackage()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			return;
		}
		_main.Editor?.Save();
		if (await _app.Sheets.ShowAsync(new CheckOutSheetViewModel(_app, ids)) is string done)
		{
			_app.Dialogs.Notify("Work package saved", done);
		}
	}

	/// <summary>Export ▾, then Web map: a web map folder of the checked structures (or the list), for the office or the public.</summary>
	[RelayCommand]
	private async Task WebMap()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			return;
		}
		if (await _app.Sheets.ShowAsync(new WebMapSheetViewModel(_app, ids)) is string done)
		{
			_app.Dialogs.Notify("Web map made", done);
		}
	}

	// ───────────── Changing many at once ─────────────

	/// <summary>Set a field on all the checked assessments (or all shown).</summary>
	[RelayCommand]
	private async Task BulkEdit()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to change", "Check some structures first, or clear the search.");
			return;
		}
		await _app.Sheets.ShowAsync(new BulkEditSheetViewModel(_app, ids));
	}

	/// <summary>Change, then Set event: puts the checked assessments (or all shown) in an event, or takes them out.</summary>
	[RelayCommand]
	private async Task SetEvent()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to change", "Check some structures first, or clear the search.");
			return;
		}
		if (await _app.Sheets.ShowAsync(new SetEventSheetViewModel(_app, ids)) is int changed)
		{
			_app.RaiseDataChanged();
			_app.Dialogs.Notify("Event set", changed == 0 ? "They were already there." : $"{changed:N0} assessment{(changed == 1 ? "" : "s")} changed.");
		}
	}

	/// <summary>
	/// Change, then Set tax factors: fills in blank tax factor adjustments by damage year, for the checked assessments
	/// (or all shown). With none, it still opens so the table can be saved before any structures are in.
	/// </summary>
	[RelayCommand]
	private async Task SetTaxFactors()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (await _app.Sheets.ShowAsync(new TaxFactorsSheetViewModel(_app, ids)) is BulkResult result)
		{
			_app.RaiseDataChanged();
			_app.Dialogs.Notify("Tax factors set", result.Changed == 0 && result.Locked.Count == 0 ? "The table is saved." : $"{result.Changed:N0} assessment{(result.Changed == 1 ? "" : "s")} changed."
				+ (result.Locked.Count > 0 ? $" {result.Locked.Count:N0} Final, Letter sent or checked out {(result.Locked.Count == 1 ? "was" : "were")} left alone." : ""));
		}
	}

	/// <summary>Change, then Flood depth from high-water marks: for the checked assessments (or all shown).</summary>
	[RelayCommand]
	private async Task FloodDepth()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to change", "Check some structures first, or clear the search.");
			return;
		}
		if (await _app.Sheets.ShowAsync(new DepthSheetViewModel(_app, ids)) is DepthApplyResult result)
		{
			_app.Dialogs.Notify("Flood depths saved", $"{result.Changed:N0} assessment{(result.Changed == 1 ? "" : "s")} changed."
				+ (result.Refused.Count > 0 ? $" {result.Refused.Count:N0} Final, Letter sent or checked out {(result.Refused.Count == 1 ? "was" : "were")} left alone." : ""));
		}
	}

	/// <summary>Change, then Apply Cost Data: a stored cost data set, previewed, for the checked assessments (or all shown, e.g. one event).</summary>
	[RelayCommand]
	private async Task ApplyCostData()
	{
		IReadOnlyList<Guid> ids = TargetIds();
		if (ids.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to change", "Check some structures first, or clear the search.");
			return;
		}
		await _app.Sheets.ShowAsync(new ApplyCostDataSheetViewModel(_app, ids));
	}

	/// <summary>Edit, then Search and Replace.</summary>
	[RelayCommand]
	private async Task SearchReplace() => await _app.Sheets.ShowAsync(new SearchReplaceSheetViewModel(_app));

	/// <summary>Row menu, then Copy from another structure: fills this row's assessment from another one.</summary>
	[RelayCommand]
	private async Task CopyFrom(StructureRowViewModel row)
	{
		if (row?.AssessmentID is Guid id)
		{
			await _app.Sheets.ShowAsync(new CopyFromSheetViewModel(_app, id));
		}
	}

	/// <summary>Row menu, then Move to Recently deleted.</summary>
	[RelayCommand]
	private void Trash(StructureRowViewModel row)
	{
		if (row == null)
		{
			return;
		}
		try
		{
			if (row.AssessmentID is Guid id && _app.Store.GetAssessmentsForProperty(row.Summary.PropertyID).Count > 1)
			{
				_app.Writes.Write(new[] { id }, () => _app.Store.TrashAssessment(id));
			}
			else
			{
				_app.Writes.Write(row.AssessmentID is Guid only ? new[] { only } : null, () => _app.Store.TrashProperty(row.Summary.PropertyID));
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't delete " + row.Address, ex);
			return;
		}
		DeletedItemRecord deleted = _app.Store.GetDeletedItems().FirstOrDefault(d => row.AssessmentID is Guid aid && d.AssessmentID == aid && d.Value == DeletedKind.Assessment
			|| d.PropertyID == row.Summary.PropertyID && d.Value == DeletedKind.Structure);
		ListUndoEntry entry = TrashEntry(row, deleted);
		_app.ListUndo.Push(entry);
		_app.Dialogs.Notify("Moved to Recently Deleted", $"{row.Address} can be restored from Recently Deleted for {_app.Store.GetTrashKeepDays()} days.",
			"Undo", () => _app.ListUndo.Undo(entry));
	}

	/// <summary>Command-Z after a delete restores it from Recently Deleted; redo moves it there again.</summary>
	private ListUndoEntry TrashEntry(StructureRowViewModel row, DeletedItemRecord deleted)
	{
		bool assessmentOnly = deleted?.Value == DeletedKind.Assessment;
		return new ListUndoEntry("Delete",
			() =>
			{
				if (deleted == null)
				{
					throw new InvalidOperationException($"{row.Address} isn't in Recently Deleted any more.");
				}
				_app.Writes.Write(deleted.AssessmentID is Guid id ? new[] { id } : null, () => _app.Store.Restore(deleted.ItemKey));
				return $"{row.Address} is back from Recently Deleted.";
			},
			() =>
			{
				if (assessmentOnly && row.AssessmentID is Guid id)
				{
					_app.Writes.Write(new[] { id }, () => _app.Store.TrashAssessment(id));
				}
				else
				{
					_app.Writes.Write(row.AssessmentID is Guid only ? new[] { only } : null, () => _app.Store.TrashProperty(row.Summary.PropertyID));
				}
				deleted = _app.Store.GetDeletedItems().FirstOrDefault(d => row.AssessmentID is Guid aid && d.AssessmentID == aid && d.Value == DeletedKind.Assessment
					|| d.PropertyID == row.Summary.PropertyID && d.Value == DeletedKind.Structure);
				return $"{row.Address} is in Recently Deleted again.";
			});
	}
}
