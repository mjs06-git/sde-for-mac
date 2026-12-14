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

/// <summary>One row in the structure list.</summary>
public sealed partial class StructureRowViewModel(StructureSummary s, ReferenceData reference = null) : ObservableObject
{
	public StructureSummary Summary { get; } = s;

	/// <summary>This database's substantial damage line, which classifies the row (Settings, then Methods).</summary>
	public decimal SubstantialPercent { get; init; } = Determinations.DefaultSubstantialPercent;

	/// <summary>This database's Close line.</summary>
	public decimal ClosePercent { get; init; } = Determinations.DefaultClosePercent;

	/// <summary>The substantial damage line the gauges draw.</summary>
	public double Threshold => (double)SubstantialPercent;

	public Guid? AssessmentID => Summary.AssessmentID;

	public string Address => string.IsNullOrWhiteSpace(Summary.Address) ? "(no address)" : Summary.Address;

	public string Owner => Summary.Owner;

	/// <summary>"Permits BLD-2026-00123" (source and record ID) for an imported inspection or structure, otherwise null.</summary>
	public string Source => Summary.ExternalId == null ? null : $"{Summary.ExternalSource} {Summary.ExternalId}";

	/// <summary>The line under the address: the owner and, for imported inspections, the source record.</summary>
	public string Detail => string.Join(" · ", new[] { Summary.Owner, Source }.Where(x => !string.IsNullOrWhiteSpace(x)));

	/// <summary>The NFIP community when known (what reports group by), otherwise the city.</summary>
	public string Place => !string.IsNullOrWhiteSpace(Summary.NFIPCommunityName) ? Summary.NFIPCommunityName : Summary.City;

	public string CommunityId => Summary.NFIPCID;

	public string Type => Summary.StructureTypeID == 1 ? "Residential" : Summary.StructureTypeID == 2 ? "Non-residential" : "";

	public string Inspected => Summary.DateofInspection?.ToString("MMM d, yyyy") ?? "";

	public string Inspector => Summary.InspectorName;

	public string Zip => Summary.ZipCode;

	public string Parcel => Summary.ParcelNumber;

	public string FirmZone => reference?.LookupName(Summary.FIRMZone) ?? "";

	/// <summary>"Draft", or "Draft, checked out" while the assessment is in a work package.</summary>
	public string Status => Summary.AssessmentID == null ? ""
		: AssessmentStatuses.Label(AssessmentStatuses.Parse(Summary.Status)) + (Summary.CheckedOut ? ", checked out" : "");

	public string Updated => Summary.LastUpdate?.ToString("MMM d, yyyy") ?? "";

	/// <summary>The tile this row counts toward; the rule lives in <see cref="Determinations"/>.</summary>
	public ResultState State => _state ??= Summary.AssessmentID == null ? ResultState.Incomplete
		: Determinations.Classify(Summary.DamageMessage, Summary.PercentDamage, SubstantialPercent, ClosePercent) switch
		{
			DeterminationClass.Substantial => ResultState.Substantial,
			DeterminationClass.Close => ResultState.Close,
			DeterminationClass.NotSubstantial => ResultState.NotSubstantial,
			DeterminationClass.Undetermined => ResultState.Undetermined,
			_ => ResultState.Incomplete,
		};

	// A row's summary and tags never change (a reload makes new rows), so these are worked out once: the tiles, every
	// cell, the sort and each search keystroke read them.
	private ResultState? _state;
	private string _tagsText;
	private string _searchText;

	public bool HasPercent => State is not (ResultState.Incomplete or ResultState.Undetermined);

	public string PercentText => HasPercent ? $"{Summary.PercentDamage:0.0}%" : "–";

	/// <summary>The percent damaged for the staff gauge in the Damaged column (0 when there is no result).</summary>
	public double PercentValue => HasPercent ? (double)(Summary.PercentDamage ?? 0m) : 0;

	public string Result => Summary.AssessmentID == null ? "No assessment" : ResultLine.Verdict(Summary.DamageMessage, State) ?? "Data Entry Incomplete";

	[ObservableProperty]
	public partial bool IsChecked { get; set; }

	/// <summary>The field team the structure is assigned to (for the chosen event), or null.</summary>
	[ObservableProperty]
	public partial string Team { get; set; }

	/// <summary>True while the Status cell shows its choices (double-click or Return on the cell).</summary>
	[ObservableProperty]
	public partial bool IsEditingStatus { get; set; }

	[ObservableProperty]
	public partial bool IsEditingTeam { get; set; }

	/// <summary>The group the row sits in while the list is grouped, and the text that puts the groups in order.</summary>
	public string Group { get; set; }

	public string GroupSort { get; set; }

	/// <summary>The structure's tags, in list order (the Tags column and the tag filter).</summary>
	public IReadOnlyList<TagViewModel> Tags { get; init; } = Array.Empty<TagViewModel>();

	public bool HasTags => Tags.Count > 0;

	/// <summary>"Revisit; Owner called": the tags as text, for the Tags column's tooltip, sorting and exports.</summary>
	public string TagsText => _tagsText ??= string.Join("; ", Tags.Select(t => t.Name));

	public string SearchText => _searchText ??= string.Join(" | ", Summary.Address, Summary.Owner, Summary.City, Summary.NFIPCID, Summary.NFIPCommunityName, Summary.InspectorName, Summary.DamageMessage, Summary.ExternalId, Summary.ParcelNumber, Summary.ZipCode, TagsText).ToLowerInvariant();
}

/// <summary>The figures the inspector shows for one structure, from its latest assessment.</summary>
public sealed class StructureDetail
{
	private StructureDetail(StructureRowViewModel row, string kind, AssessmentRecord assessment)
	{
		Row = row;
		Kind = kind;
		ReplacementCost = assessment?.TotalReplacementCost;
		ActualCashValue = assessment?.ComputedActualCashValue;
		Damages = assessment?.ComputedDamages;
	}

	public StructureRowViewModel Row { get; }

	/// <summary>"Single Family Residence", or the non-residential use.</summary>
	public string Kind { get; }

	public decimal? ReplacementCost { get; }

	public decimal? ActualCashValue { get; }

	public decimal? Damages { get; }

	public bool HasAssessment => Row.AssessmentID != null;

	/// <summary>The percent damaged for the threshold bar, 0 to 100.</summary>
	public double PercentValue => Row.HasPercent ? (double)Math.Clamp(Row.Summary.PercentDamage ?? 0m, 0m, 100m) : 0;

	/// <summary>Where the result stands against the line, in words ("25 points above the 50% line"); empty with no result.</summary>
	public string LineText => Row.HasPercent ? ResultLine.Describe((double)(Row.Summary.PercentDamage ?? 0m), Threshold) : "";

	public double Threshold => Row.Threshold;

	public static StructureDetail Read(SdeStore store, StructureRowViewModel row)
	{
		AssessmentFile file = row.AssessmentID is Guid id ? store.LoadAssessmentHeader(id) : null;
		PropertyRecord property = file?.Property ?? store.GetProperty(row.Summary.PropertyID);
		ReferenceData reference = store.Reference;
		string kind = property == null ? row.Type
			: property.StructureTypeID == 1 ? reference.LookupName(property.ResidenceTypeID) ?? "Residential"
			: reference.LookupName(property.StructureUseID) ?? "Non-residential";
		return new StructureDetail(row, kind, file?.Assessment);
	}
}

public enum StructureFilter
{
	All,
	Substantial,
	Close,
	Below,
	Incomplete,
}

/// <summary>An optional column of the structure list, shown or hidden with Columns ▾.</summary>
public sealed partial class ColumnChoice(string key, string header, bool visible) : ObservableObject
{
	public string Key { get; } = key;

	public string Header { get; } = header;

	[ObservableProperty]
	public partial bool IsVisible { get; set; } = visible;
}

/// <summary>
/// Everything about how the list is shown: search, filters, sort and columns. Remembered for each database, and what a
/// saved view stores.
/// </summary>
public sealed class ListViewState
{
	public string Search { get; set; }
	public StructureFilter Filter { get; set; }
	public int TypeFilter { get; set; }
	public int SourceFilter { get; set; }
	public DateTime? InspectedFrom { get; set; }
	public DateTime? InspectedTo { get; set; }
	public decimal? MinPercent { get; set; }
	public decimal? MaxPercent { get; set; }
	public string Street { get; set; }
	public string Zip { get; set; }
	public string Parcel { get; set; }
	/// <summary>A status name, or null for any.</summary>
	public string Status { get; set; }
	/// <summary>An inspector's name, or null for any (3.5; 3.0 ignores it).</summary>
	public string Inspector { get; set; }
	/// <summary>The tags to filter by, by TagID, or null for none (3.5; 3.0 ignores it).</summary>
	public List<long> Tags { get; set; }
	/// <summary>True: a structure needs every one of <see cref="Tags"/>; false: any one of them (3.5).</summary>
	public bool TagsMatchAll { get; set; }
	public string SortKey { get; set; }
	public bool SortDescending { get; set; }
	public List<string> Columns { get; set; }
	/// <summary>Group the list by Status, Team, Tag or Determination, or null for no groups.</summary>
	public string GroupBy { get; set; }
}

/// <summary>The home screen: every structure with its latest result, search, filters, sorting, columns and quick totals.</summary>
public sealed partial class StructuresViewModel : ViewModelBase
{
	/// <summary>Columns that can be shown or hidden, in order; true = shown by default.</summary>
	private static readonly (string Key, string Header, bool Visible)[] OptionalColumns =
	{
		("Owner", "Owner", true),
		("Community", "Community", false),
		("Type", "Type", true),
		("Inspected", "Inspected", true),
		("Inspector", "Inspector", false),
		("Status", "Status", true),
		("Team", "Team", false),
		("Tags", "Tags", false),
		("Zip", "ZIP", false),
		("Parcel", "Parcel", false),
		("FirmZone", "FIRM zone", false),
		("Source", "Source record", false),
		("Updated", "Last changed", false),
	};

	public const string ViewSettingKey = "Structures.View";

	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private List<StructureRowViewModel> _all = new();
	private bool _restoring;

	public StructuresViewModel(AppServices app, MainViewModel main)
	{
		_app = app;
		_main = main;
		Submission = new SubmissionViewModel(app, main);
		foreach ((string key, string header, bool visible) in OptionalColumns)
		{
			ColumnChoice c = new ColumnChoice(key, header, visible);
			c.PropertyChanged += (_, _) => ColumnsEdited();
			Columns.Add(c);
		}
		RestoreState(_app.Store.GetSetting<ListViewState>(ViewSettingKey));
		ReloadSavedViews();
		Reload();
	}

	/// <summary>The Submission folder panel (Export ▾).</summary>
	public SubmissionViewModel Submission { get; }

	/// <summary>The window, for what pages share: the inspector's width (bound by the view) and the pinned structures.</summary>
	public MainViewModel Shell => _main;

	/// <summary>Every structure in the database, whatever event is chosen (the sidebar's pinned rows read their results from it).</summary>
	public IReadOnlyList<StructureSummary> Everything { get; private set; } = Array.Empty<StructureSummary>();

	private static readonly AssessmentStatus[] AllStatuses = Enum.GetValues<AssessmentStatus>();

	/// <summary>Raised after the list is read again from the database.</summary>
	public event Action Reloaded;

	public RangeObservableCollection<StructureRowViewModel> Rows { get; } = new();

	public ObservableCollection<ColumnChoice> Columns { get; } = new();

	/// <summary>Raised when a column is shown or hidden (the view applies it to the grid).</summary>
	public event Action ColumnsChanged;

	public bool IsColumnVisible(string key) => Columns.FirstOrDefault(c => c.Key == key)?.IsVisible ?? true;

	[ObservableProperty]
	public partial string Search { get; set; }

	[ObservableProperty]
	public partial StructureFilter Filter { get; set; }

	[ObservableProperty]
	public partial int TypeFilter { get; set; }

	/// <summary>0 = all, 1 = imported from another system, 2 = entered in SDE.</summary>
	[ObservableProperty]
	public partial int SourceFilter { get; set; }

	[ObservableProperty]
	public partial DateTime? InspectedFrom { get; set; }

	[ObservableProperty]
	public partial DateTime? InspectedTo { get; set; }

	[ObservableProperty]
	public partial decimal? MinPercent { get; set; }

	[ObservableProperty]
	public partial decimal? MaxPercent { get; set; }

	[ObservableProperty]
	public partial string StreetFilter { get; set; }

	[ObservableProperty]
	public partial string ZipFilter { get; set; }

	[ObservableProperty]
	public partial string ParcelFilter { get; set; }

	/// <summary>0 = any status, then Draft, Reviewed, Final, Letter sent, Appeal.</summary>
	[ObservableProperty]
	public partial int StatusFilter { get; set; }

	public static IReadOnlyList<string> StatusChoices { get; } = new[] { "Any status" }.Concat(Enum.GetValues<AssessmentStatus>().Select(AssessmentStatuses.Label)).ToList();

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SortText))]
	public partial string SortKey { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SortText))]
	public partial bool SortDescending { get; private set; }

	public string SortText => SortKey == null ? "Most recently changed first" : $"Sorted by {SortHeader(SortKey)}, {(SortDescending ? "highest or latest first" : "lowest or earliest first")}";

	/// <summary>Whether any structure came from another system (the source filter is shown only then).</summary>
	[ObservableProperty]
	public partial bool HasImported { get; set; }

	/// <summary>When set, only these assessments (or structures) are listed (e.g. what the last import brought in).</summary>
	private HashSet<Guid> _only;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasOnly))]
	public partial string OnlyLabel { get; set; }

	public bool HasOnly => OnlyLabel != null;

	[ObservableProperty]
	public partial StructureRowViewModel Selected { get; set; }

	/// <summary>The selected structure in the inspector: its kind of building and figures, read when the selection changes.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelectedDetail), nameof(CanReportSelected))]
	public partial StructureDetail SelectedDetail { get; private set; }

	public bool HasSelectedDetail => SelectedDetail != null;

	/// <summary>Whether the selected structure has an assessment to print (the inspector's Report menu).</summary>
	public bool CanReportSelected => SelectedDetail?.HasAssessment == true;

	partial void OnSelectedChanged(StructureRowViewModel value)
	{
		SelectedDetail = value == null ? null : StructureDetail.Read(_app.Store, value);
		OnPropertyChanged(nameof(SelectedIsPinned));
	}

	/// <summary>Whether the selected structure is pinned to the sidebar (the row menu and the inspector offer Pin or Unpin).</summary>
	public bool SelectedIsPinned => Selected != null && _main.IsPinned(Selected.Summary.PropertyID);

	/// <summary>The pins changed (from here, the sidebar or the editor): Pin and Unpin follow.</summary>
	public void PinsChanged() => OnPropertyChanged(nameof(SelectedIsPinned));

	/// <summary>Row menu or inspector, then Pin: the structure gets a row in the sidebar's Pinned section.</summary>
	[RelayCommand]
	private void Pin(StructureRowViewModel row)
	{
		row ??= Selected;
		if (row != null)
		{
			_main.SetPinned(row.Summary.PropertyID, true);
		}
	}

	/// <summary>Row menu or inspector, then Unpin.</summary>
	[RelayCommand]
	private void Unpin(StructureRowViewModel row)
	{
		row ??= Selected;
		if (row != null)
		{
			_main.SetPinned(row.Summary.PropertyID, false);
		}
	}

	/// <summary>Whether the inspector is shown at the right of the list (View › Show Inspector, ⌥⌘I).</summary>
	[ObservableProperty]
	public partial bool IsInspectorVisible { get; set; } = true;

	[RelayCommand]
	private void ToggleInspector() => IsInspectorVisible = !IsInspectorVisible;

	[ObservableProperty]
	public partial int TotalCount { get; set; }

	[ObservableProperty]
	public partial int SubstantialCount { get; set; }

	[ObservableProperty]
	public partial int CloseCount { get; set; }

	[ObservableProperty]
	public partial int BelowCount { get; set; }

	[ObservableProperty]
	public partial int IncompleteCount { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasChecked))]
	public partial int CheckedCount { get; set; }

	/// <summary>True while any structure is checked (the selection bar shows).</summary>
	public bool HasChecked => CheckedCount > 0;

	/// <summary>"3 selected", for the selection bar.</summary>
	public string CheckedText => CheckedTotalsText.Length == 0 ? $"{CheckedCount:N0} selected" : $"{CheckedCount:N0} selected · {CheckedTotalsText}";

	/// <summary>"3 structures", or "2 of 3 structures" while a search or filter hides some.</summary>
	public string CountText => Rows.Count == _all.Count
		? $"{_all.Count:N0} structure{(_all.Count == 1 ? "" : "s")}"
		: $"{Rows.Count:N0} of {_all.Count:N0} structure{(_all.Count == 1 ? "" : "s")}";

	/// <summary>The selection bar's Clear: unchecks every structure, shown or not.</summary>
	[RelayCommand]
	private void ClearChecked()
	{
		SetChecked(_all, _ => false);
	}

	public bool IsEmpty => _all.Count == 0;

	/// <summary>The empty state's Open Sample Database: offered when the database (not just an event) has no structures.</summary>
	public bool CanOpenSample => _app.Scope.IsAll && !_main.IsSampleDatabase;

	/// <summary>How many structures the list holds (a structure with two assessments is one).</summary>
	public int StructureCount => _all.Select(r => r.Summary.PropertyID).Distinct().Count();

	/// <summary>The empty state's title: there are no structures at all, or none in the chosen event.</summary>
	public string EmptyTitle => _app.Scope.IsAll ? "No Structures" : $"No Structures in {_app.Scope.Event.Name}";

	public string EmptyText => _app.Scope.IsAll
		? "Start one, or import from File › Import."
		: "New assessments join this event. To add others, use Change › Set Event.";

	public bool HasRows => Rows.Count > 0;

	public bool NoMatches => !IsEmpty && Rows.Count == 0;

	private static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

	partial void OnSearchChanged(string value) => Changed();

	partial void OnFilterChanged(StructureFilter value) => Changed();

	partial void OnTypeFilterChanged(int value) => Changed();

	partial void OnSourceFilterChanged(int value) => Changed();

	partial void OnInspectedFromChanged(DateTime? value) => Changed();

	partial void OnInspectedToChanged(DateTime? value) => Changed();

	partial void OnMinPercentChanged(decimal? value) => Changed();

	partial void OnMaxPercentChanged(decimal? value) => Changed();

	partial void OnStreetFilterChanged(string value) => Changed();

	partial void OnZipFilterChanged(string value) => Changed();

	partial void OnParcelFilterChanged(string value) => Changed();

	partial void OnStatusFilterChanged(int value) => Changed();

	partial void OnInspectorFilterChanged(string value) => Changed();

	partial void OnTagsMatchAllChanged(bool value) => Changed();

	private void Changed()
	{
		if (_restoring)
		{
			return;
		}
		AppliedView = null;
		Apply();
		Remember();
	}

	private void ColumnsEdited()
	{
		ColumnsChanged?.Invoke();
		if (!_restoring)
		{
			AppliedView = null;
			Remember();
		}
	}

	/// <summary>Lists only the given assessments, with a chip showing <paramref name="label"/>; null shows everything again.</summary>
	public void ShowOnly(IEnumerable<Guid> assessmentIds, string label)
	{
		_only = assessmentIds?.ToHashSet();
		OnlyLabel = _only == null ? null : label;
		Apply();
	}

	[RelayCommand]
	private void ClearOnly() => ShowOnly(null, null);

	/// <summary>Reads the whole list again.</summary>
	public void Reload()
	{
		StructureRowViewModel previous = Selected;
		foreach (StructureRowViewModel r in _all)
		{
			r.PropertyChanged -= RowChanged;
		}
		HashSet<Guid> checkedIds = _all.Where(r => r.IsChecked && r.AssessmentID != null).Select(r => r.AssessmentID!.Value).ToHashSet();
		ReferenceData reference = _app.Store.Reference;
		MethodsSettings methods = _app.Store.GetMethods();
		// The mark comes first: a save that lands while the list is read shows up in the next delta.
		_listMark = _app.Store.GetListMark();
		_listStore = _app.Store;
		_listMethods = (methods.SubstantialPercent, methods.ClosePercent);
		Everything = _app.Store.ListStructures();
		ILookup<Guid, TagViewModel> tags = ReadTags();
		// The event chosen in the sidebar limits the list to its assessments.
		_all = Everything.Where(s => _app.Scope.Includes(s.AssessmentID))
			.Select(s => new StructureRowViewModel(s, reference)
			{
				SubstantialPercent = methods.SubstantialPercent,
				ClosePercent = methods.ClosePercent,
				IsChecked = s.AssessmentID is Guid id && checkedIds.Contains(id),
				Tags = tags[s.PropertyID].ToList(),
			}).ToList();
		foreach (StructureRowViewModel r in _all)
		{
			r.PropertyChanged += RowChanged;
		}
		ReadTeams();
		FinishReload(previous);
	}

	private ListMark _listMark;
	private SdeStore _listStore;
	private (decimal Substantial, decimal Close) _listMethods;

	/// <summary>The most structures a delta refresh patches in; a bigger change reads the whole list, which then costs about the same.</summary>
	private const int DeltaLimit = 500;

	/// <summary>
	/// Brings the list up to date after something was saved, reading only the structures saved since the list was last
	/// read (by their <c>RowVersion.Seq</c>). The result is the list <see cref="Reload"/> would give. It reads the whole
	/// list instead when it can't be sure: another database or the chosen event moved under it, the damage thresholds
	/// changed, something the list shows but saves don't version changed (a check-out, an import link, a tag), or too
	/// much changed to patch.
	/// </summary>
	public void Refresh()
	{
		StructureDelta delta = null;
		if (ReferenceEquals(_listStore, _app.Store) && _listMark != null)
		{
			MethodsSettings methods = _app.Store.GetMethods();
			if (_listMethods == (methods.SubstantialPercent, methods.ClosePercent))
			{
				delta = _app.Store.ListStructuresChangedSince(_listMark.Seq, DeltaLimit);
			}
		}
		if (delta == null || delta.Mark.Inputs != _listMark.Inputs)
		{
			Reload();
			return;
		}
		_listMark = delta.Mark;
		if (delta.Properties.Count > 0)
		{
			Patch(delta);
		}
		else
		{
			if (ReadTeams())
			{
				Apply();
			}
			Reloaded?.Invoke();
		}
	}

	/// <summary>Swaps the rows of the saved structures for the ones just read, keeping everything else (rows, ticks, selection) as it was.</summary>
	private void Patch(StructureDelta delta)
	{
		StructureRowViewModel previous = Selected;
		ReferenceData reference = _app.Store.Reference;
		HashSet<Guid> checkedIds = new HashSet<Guid>();
		List<StructureRowViewModel> rows = new List<StructureRowViewModel>(_all.Count);
		List<StructureRowViewModel> added = new List<StructureRowViewModel>(delta.Rows.Count);
		foreach (StructureRowViewModel r in _all)
		{
			if (!delta.Properties.Contains(r.Summary.PropertyID))
			{
				rows.Add(r);
				continue;
			}
			r.PropertyChanged -= RowChanged;
			if (r.IsChecked && r.AssessmentID is Guid id)
			{
				checkedIds.Add(id);
			}
		}
		// Tags didn't change since the last read (that would have changed the list's inputs), so AllTags is current.
		ILookup<Guid, TagRecord> stored = _app.Store.GetTagsForMany(delta.Properties);
		Dictionary<long, TagViewModel> byId = AllTags.ToDictionary(t => t.Id);
		foreach (StructureSummary s in delta.Rows.Where(s => _app.Scope.Includes(s.AssessmentID)))
		{
			StructureRowViewModel row = new StructureRowViewModel(s, reference)
			{
				SubstantialPercent = _listMethods.Substantial,
				ClosePercent = _listMethods.Close,
				IsChecked = s.AssessmentID is Guid id && checkedIds.Contains(id),
				Tags = stored[s.PropertyID].Select(t => byId.GetValueOrDefault(t.TagID)).Where(t => t != null).ToList(),
			};
			row.PropertyChanged += RowChanged;
			added.Add(row);
		}
		_all = MergeNewestFirst(rows, added, r => r.Summary.LastUpdate);
		Everything = MergeNewestFirst(Everything.Where(s => !delta.Properties.Contains(s.PropertyID)).ToList(), delta.Rows, s => s.LastUpdate);
		ReadTeams();
		FinishReload(previous);
	}

	/// <summary>
	/// <paramref name="kept"/> (already newest change first, as the store gives it) with <paramref name="added"/> put in
	/// their places: the store's order without sorting the whole list. Rows that tie stay behind the ones kept.
	/// </summary>
	private static List<T> MergeNewestFirst<T>(List<T> kept, List<T> added, Func<T, DateTime?> changed)
	{
		List<T> newest = added.OrderByDescending(r => changed(r) ?? DateTime.MinValue).ToList();
		List<T> merged = new List<T>(kept.Count + newest.Count);
		int next = 0;
		foreach (T row in kept)
		{
			DateTime when = changed(row) ?? DateTime.MinValue;
			while (next < newest.Count && (changed(newest[next]) ?? DateTime.MinValue) > when)
			{
				merged.Add(newest[next++]);
			}
			merged.Add(row);
		}
		while (next < newest.Count)
		{
			merged.Add(newest[next++]);
		}
		return merged;
	}

	/// <summary>Counts what the list holds, filters it, keeps the selection and tells the pages that follow the list.</summary>
	private void FinishReload(StructureRowViewModel previous)
	{
		int substantial = 0;
		int close = 0;
		int below = 0;
		int incomplete = 0;
		int checkedCount = 0;
		bool hasImported = false;
		for (int i = 0; i < _all.Count; i++)
		{
			StructureRowViewModel r = _all[i];
			switch (r.State)
			{
				case ResultState.Substantial:
					substantial++;
					break;
				case ResultState.Close:
					close++;
					break;
				case ResultState.NotSubstantial:
					below++;
					break;
				default:
					incomplete++;
					break;
			}
			if (r.IsChecked)
			{
				checkedCount++;
			}
			if (!hasImported && r.Summary.ExternalId != null)
			{
				hasImported = true;
			}
		}
		TotalCount = _all.Count;
		SubstantialCount = substantial;
		CloseCount = close;
		BelowCount = below;
		IncompleteCount = incomplete;
		CheckedCount = checkedCount;
		HasImported = hasImported;
		Apply();
		ReselectAfterReload(previous);
		OnPropertyChanged(nameof(SelectedIsPinned));
		Reloaded?.Invoke();
	}

	/// <summary>Another database was opened: its own remembered view and saved views.</summary>
	public void DatabaseChanged()
	{
		// Ticks belong to the database they were made in (a work package holds the same assessments as the office).
		ClearChecked();
		AppliedView = null;
		RestoreState(_app.Store.GetSetting<ListViewState>(ViewSettingKey));
		ReloadSavedViews();
		Reload();
	}

	private void RowChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(StructureRowViewModel.IsChecked) && !_checkingMany)
		{
			CheckedCount = _all.Count(r => r.IsChecked);
			OnPropertyChanged(nameof(AllChecked));
		}
	}

	private bool _checkingMany;

	/// <summary>Checks or unchecks many rows, then counts once (counting after each row made "check all" slow on long lists).</summary>
	private void SetChecked(IEnumerable<StructureRowViewModel> rows, Func<StructureRowViewModel, bool> check)
	{
		_checkingMany = true;
		try
		{
			foreach (StructureRowViewModel r in rows)
			{
				r.IsChecked = check(r);
			}
		}
		finally
		{
			_checkingMany = false;
		}
		CheckedCount = _all.Count(r => r.IsChecked);
		OnPropertyChanged(nameof(AllChecked));
	}

	/// <summary>
	/// The header check box: ticked when every row shown is checked, empty when none is, and a dash when some are.
	/// Ticking it checks every row shown; unticking unchecks them.
	/// </summary>
	public bool? AllChecked
	{
		get
		{
			int shown = Rows.Count(r => r.IsChecked);
			return shown == 0 ? false : shown == Rows.Count ? true : null;
		}
		set
		{
			bool check = value == true;
			SetChecked(Rows, _ => check);
		}
	}

	/// <summary>Checks exactly these assessments (e.g. what was selected on the map).</summary>
	public void CheckOnly(IEnumerable<Guid> assessmentIds)
	{
		HashSet<Guid> ids = assessmentIds.ToHashSet();
		SetChecked(_all, r => r.AssessmentID is Guid id && ids.Contains(id));
	}

	/// <summary>Raised by Edit, then Find (Cmd+F): the view puts the cursor in the search box.</summary>
	public event Action FocusSearchRequested;

	public void FocusSearch() => FocusSearchRequested?.Invoke();

	/// <summary>
	/// Filters and sorts the rows. What's shown, in this order, is also the order reports and exports use, so a
	/// sorted list prints sorted.
	/// </summary>
	private void Apply()
	{
		string q = (Search ?? "").Trim().ToLowerInvariant();
		IEnumerable<StructureRowViewModel> rows = _all;
		if (_only != null)
		{
			rows = rows.Where(r => (r.AssessmentID is Guid id && _only.Contains(id)) || _only.Contains(r.Summary.PropertyID));
		}
		if (SourceFilter is 1 or 2)
		{
			rows = rows.Where(r => (r.Summary.ExternalId != null) == (SourceFilter == 1));
		}
		if (q.Length > 0)
		{
			rows = rows.Where(r => r.SearchText.Contains(q));
		}
		rows = Filter switch
		{
			StructureFilter.Substantial => rows.Where(r => r.State == ResultState.Substantial),
			StructureFilter.Close => rows.Where(r => r.State == ResultState.Close),
			StructureFilter.Below => rows.Where(r => r.State == ResultState.NotSubstantial),
			StructureFilter.Incomplete => rows.Where(r => r.State is ResultState.Incomplete or ResultState.Undetermined),
			_ => rows,
		};
		if (TypeFilter is 1 or 2)
		{
			rows = rows.Where(r => r.Summary.StructureTypeID == TypeFilter);
		}
		if (InspectedFrom is DateTime from)
		{
			rows = rows.Where(r => r.Summary.DateofInspection >= from.Date);
		}
		if (InspectedTo is DateTime to)
		{
			rows = rows.Where(r => r.Summary.DateofInspection < to.Date.AddDays(1));
		}
		if (MinPercent is decimal min)
		{
			rows = rows.Where(r => r.HasPercent && r.Summary.PercentDamage >= min);
		}
		if (MaxPercent is decimal max)
		{
			rows = rows.Where(r => r.HasPercent && r.Summary.PercentDamage <= max);
		}
		if (Blank(StreetFilter) is string street)
		{
			rows = rows.Where(r => (r.Summary.StreetName ?? "").Contains(street.Trim(), StringComparison.OrdinalIgnoreCase));
		}
		if (Blank(ZipFilter) is string zip)
		{
			rows = rows.Where(r => (r.Summary.ZipCode ?? "").StartsWith(zip.Trim(), StringComparison.OrdinalIgnoreCase));
		}
		if (Blank(ParcelFilter) is string parcel)
		{
			string wanted = Normalize(parcel);
			rows = rows.Where(r => Normalize(r.Summary.ParcelNumber).Contains(wanted));
		}
		if (StatusFilter > 0)
		{
			AssessmentStatus status = AllStatuses[StatusFilter - 1];
			rows = rows.Where(r => r.AssessmentID != null && AssessmentStatuses.Parse(r.Summary.Status) == status);
		}
		if (Blank(InspectorFilter) is string inspector)
		{
			rows = rows.Where(r => string.Equals((r.Inspector ?? "").Trim(), inspector.Trim(), StringComparison.OrdinalIgnoreCase));
		}
		rows = FilterByTags(rows);
		rows = Sort(rows);
		rows = GroupRows(rows);
		Rows.ReplaceAll(rows);
		OnPropertyChanged(nameof(IsEmpty));
		OnPropertyChanged(nameof(CanOpenSample));
		OnPropertyChanged(nameof(EmptyTitle));
		OnPropertyChanged(nameof(EmptyText));
		OnPropertyChanged(nameof(HasRows));
		OnPropertyChanged(nameof(NoMatches));
		OnPropertyChanged(nameof(CountText));
		OnPropertyChanged(nameof(AllChecked));
		RefreshFilterChips();
	}

	private static string Normalize(string parcel) => new string((parcel ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

	private IEnumerable<StructureRowViewModel> Sort(IEnumerable<StructureRowViewModel> rows)
	{
		if (SortKey == null)
		{
			return rows;    // the store's order: most recently changed first
		}
		IComparer<StructureRowViewModel> comparer = SortKey switch
		{
			"Address" => Comparer<StructureRowViewModel>.Create((a, b) =>
			{
				int byStreet = string.Compare(a.Summary.StreetName ?? "", b.Summary.StreetName ?? "", StringComparison.CurrentCultureIgnoreCase);
				return byStreet != 0 ? byStreet : ParseNumber(a.Summary.Address).CompareTo(ParseNumber(b.Summary.Address));
			}),
			"Inspected" => By(r => r.Summary.DateofInspection ?? DateTime.MinValue),
			"Damaged" => By(r => r.HasPercent ? r.Summary.PercentDamage ?? -1m : -1m),
			"Status" => By(r => r.AssessmentID == null ? -1 : (int)AssessmentStatuses.Parse(r.Summary.Status)),
			"Tags" => Comparer<StructureRowViewModel>.Create((a, b) => a.HasTags != b.HasTags ? (a.HasTags ? -1 : 1)
				: string.Compare(a.TagsText, b.TagsText, StringComparison.CurrentCultureIgnoreCase)),
			"Updated" => By(r => r.Summary.LastUpdate ?? DateTime.MinValue),
			_ => Comparer<StructureRowViewModel>.Create((a, b) => string.Compare(Text(a), Text(b), StringComparison.CurrentCultureIgnoreCase)),
		};
		return SortDescending ? rows.OrderByDescending(r => r, comparer) : rows.OrderBy(r => r, comparer);
	}

	private static IComparer<StructureRowViewModel> By<T>(Func<StructureRowViewModel, T> key)
		where T : IComparable<T> =>
		Comparer<StructureRowViewModel>.Create((a, b) => key(a).CompareTo(key(b)));

	private string Text(StructureRowViewModel r) => SortKey switch
	{
		"Owner" => r.Owner ?? "",
		"Inspector" => r.Inspector ?? "",
		"Community" => r.Place ?? "",
		"Type" => r.Type,
		"Team" => r.Team ?? "",
		"Result" => r.Result,
		"Zip" => r.Zip ?? "",
		"Parcel" => r.Parcel ?? "",
		"FirmZone" => r.FirmZone ?? "",
		"Source" => r.Source ?? "",
		_ => r.Address,
	};

	/// <summary>The house number at the start of an address, so 9 Elm sorts before 10 Elm.</summary>
	private static int ParseNumber(string address)
	{
		if (string.IsNullOrEmpty(address))
		{
			return int.MaxValue;
		}
		int len = 0;
		while (len < address.Length && char.IsDigit(address[len]))
		{
			len++;
		}
		return len > 0 && int.TryParse(address.AsSpan(0, len), out int n) ? n : int.MaxValue;
	}

	private static string SortHeader(string key) => key switch
	{
		"Address" => "structure",
		"Damaged" => "percent damaged",
		"Result" => "result",
		_ => OptionalColumns.FirstOrDefault(c => c.Key == key).Header?.ToLowerInvariant() ?? key.ToLowerInvariant(),
	};

	private static bool NewestFirst(string key) => key is "Damaged" or "Inspected" or "Updated";

	/// <summary>A column header was clicked: sort by it, or reverse the sort; a third click goes back to the default order.</summary>
	[RelayCommand]
	public void SortBy(string key)
	{
		if (SortKey != key)
		{
			SortKey = key;
			SortDescending = NewestFirst(key);
		}
		else if (SortDescending == NewestFirst(key))
		{
			SortDescending = !SortDescending;
		}
		else
		{
			SortKey = null;
			SortDescending = false;
		}
		Changed();
	}

	/// <summary>The filter bar's Clear: takes off every filter the bar shows (the search and the sidebar's choice stay).</summary>
	[RelayCommand]
	private void ClearFilters()
	{
		_restoring = true;
		_pendingFilters.Clear();
		TypeFilter = 0;
		SourceFilter = 0;
		InspectorFilter = null;
		TagFilter = Array.Empty<long>();
		TagsMatchAll = false;
		InspectedFrom = null;
		InspectedTo = null;
		MinPercent = null;
		MaxPercent = null;
		StreetFilter = null;
		ZipFilter = null;
		ParcelFilter = null;
		StatusFilter = 0;
		_restoring = false;
		Changed();
	}

	/// <summary>"Nothing matches", then Show everything: clears the search, the tiles' filter, every filter and the import list.</summary>
	[RelayCommand]
	private void ShowEverything()
	{
		_restoring = true;
		Search = null;
		Filter = StructureFilter.All;
		TypeFilter = 0;
		SourceFilter = 0;
		_restoring = false;
		ShowOnly(null, null);
		ClearFilters();
	}

	/// <summary>
	/// A bar on the Summary: the structures it counts. The search and every filter are cleared, then
	/// <paramref name="filter"/> sets the ones to apply and <paramref name="only"/> (with its label) limits the list to
	/// those assessments, or shows all when null. The sort and the columns stay.
	/// </summary>
	public void ShowMatching(Action<ListViewState> filter, IEnumerable<Guid> only = null, string onlyLabel = null)
	{
		ListViewState state = new ListViewState
		{
			SortKey = SortKey,
			SortDescending = SortDescending,
			Columns = Columns.Where(c => c.IsVisible).Select(c => c.Key).ToList(),
			GroupBy = GroupByIndex == 0 ? null : GroupChoices[GroupByIndex],
		};
		filter?.Invoke(state);
		RestoreState(state);
		AppliedView = null;
		ShowOnly(only, onlyLabel);
		Remember();
	}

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
		if (string.Equals(AppliedView, v.Name, StringComparison.OrdinalIgnoreCase))
		{
			AppliedView = renamed.Trim();
		}
		ReloadSavedViews();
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
