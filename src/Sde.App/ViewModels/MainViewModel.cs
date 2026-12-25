using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Controls;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Shell;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.ViewModels;

public abstract class ViewModelBase : ObservableObject;

public enum Page
{
	Structures,
	Editor,
	ImportExport,
	Settings,
	/// <summary>Import inspections or parcels: a sub-page of Import &amp; export.</summary>
	SourceImport,
	/// <summary>Recently deleted.</summary>
	Trash,
	/// <summary>Where the structures are, coloured by result.</summary>
	Map,
	/// <summary>Event dashboard: numbers, bars, summary PDF and GIS files.</summary>
	Dashboard,
	/// <summary>Assessments waiting for review, and the checks that flag problems.</summary>
	Review,
	/// <summary>Follow-up on substantially damaged structures: permits, deadlines, ICC claims.</summary>
	Compliance,
	/// <summary>Teams and the structures assigned to them.</summary>
	Assignments,
	/// <summary>One structure across every event (its case file): a sub-page of the page it was opened from.</summary>
	CaseFile,
	/// <summary>What is coming up and what is overdue: deadlines, inspections, appeals, letters and event dates.</summary>
	Agenda,
}

/// <summary>
/// The window: the sidebar (Library, Pinned, Saved Views, Events, Workflow and Data, with Settings at its foot), the
/// title band (back, page title, the page's toolbar, the view switch, New and search), and the current page.
/// </summary>
public sealed partial class MainViewModel : ViewModelBase, IEditorHost
{
	private readonly AppServices _app;

	/// <summary>The sidebar page the open assessment was opened from (Structures unless Review or Compliance opened it).</summary>
	private Page _editorParent = Page.Structures;

	/// <summary>How long each page view model took to build, for the startup line in the log ("Structures 40 ms, Map 12 ms").</summary>
	public string BuildTimes => _buildTimes.ToString().TrimEnd(' ', ',');

	private readonly System.Text.StringBuilder _buildTimes = new();

	private T Timed<T>(string name, Func<T> build)
	{
		long start = System.Diagnostics.Stopwatch.GetTimestamp();
		T made = build();
		_buildTimes.Append($"{name} {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, ");
		return made;
	}

	public MainViewModel(AppServices app)
	{
		_app = app;
		app.Writes.Attach(this);
		app.ListUndo.Changed += RaiseUndoMenu;
		app.Errors.ExportDiagnostics = () => ExportDiagnosticsCommand.ExecuteAsync(null);
		app.Errors.OpenGuide = heading => ShowUserGuideSection(Sde.App.Help.UserGuide.Sections.FirstOrDefault(s => s.Title.Contains(heading, StringComparison.OrdinalIgnoreCase)));
		Structures = Timed(nameof(Structures), () => new StructuresViewModel(app, this));
		ImportExport = Timed(nameof(ImportExport), () => new ImportExportViewModel(app, this));
		SourceImport = Timed(nameof(SourceImport), () => new SourceImportViewModel(app, this));
		Settings = Timed(nameof(Settings), () => new SettingsViewModel(app));
		Trash = Timed(nameof(Trash), () => new TrashViewModel(app));
		Map = Timed(nameof(Map), () => new MapViewModel(app, this));
		Dashboard = Timed(nameof(Dashboard), () => new DashboardViewModel(app, this));
		Review = Timed(nameof(Review), () => new ReviewViewModel(app, this));
		Compliance = Timed(nameof(Compliance), () => new ComplianceViewModel(app, this));
		Assignments = Timed(nameof(Assignments), () => new AssignmentsViewModel(app, this));
		Agenda = Timed(nameof(Agenda), () => new AgendaViewModel(app, this));
		SidebarItems = BuildPages();
		Events = new EventSwitcherViewModel { NewEventCommand = NewEventCommand, ManageEventsCommand = ManageEventsCommand };
		Events.SelectionChanged += choice => _app.Scope.Set(_app.Store, choice.Id);
		LoadPins();
		SourceSections = BuildSourceList();
		Structures.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(StructuresViewModel.Filter) or nameof(StructuresViewModel.SubstantialCount) or nameof(StructuresViewModel.CloseCount)
				or nameof(StructuresViewModel.BelowCount) or nameof(StructuresViewModel.IncompleteCount) or nameof(StructuresViewModel.AppliedView)
				or nameof(StructuresViewModel.TagFilter))
			{
				UpdateSidebar();
			}
			if (e.PropertyName == nameof(StructuresViewModel.IsInspectorVisible))
			{
				LayoutChanged();
			}
			else if (e.PropertyName == nameof(StructuresViewModel.Selected))
			{
				TrackChosenStructure();
			}
		};
		Structures.Reloaded += RebuildPinnedRows;
		Structures.Reloaded += RebuildTagRows;
		Structures.SavedViews.CollectionChanged += (_, _) => RebuildSavedViewRows();
		app.Scope.Changed += OnScopeChanged;
		DatabaseSwitcher = new DatabaseSwitcherViewModel(app, this);
		Palette = new CommandPaletteViewModel(app, this);
		app.DataChanged += () =>
		{
			// An assessment may have joined or left the chosen event, or the event itself changed.
			bool scopeMoved = app.Scope.Refresh(app.Store);
			RefreshEvents();
			if (scopeMoved)
			{
				Structures.Reload();
			}
			else
			{
				Structures.Refresh();
			}
			ReloadOfficePages();
			Editor?.RefreshMethods();
			RefreshStatus();
		};
		app.Changes.Changed += OnExternalChanges;
		app.Quality.Updated += () =>
		{
			foreach (NavItemViewModel item in SidebarItems.Where(i => i.Page == Page.Review))
			{
				item.IssueCount = app.Quality.OpenCount;
			}
		};
		app.DatabaseChanged += () =>
		{
			_leavingMap = false;
			Editor = null;
			CaseFilePage = null;
			_history.Clear();
			_historyAt = -1;
			LoadPins();
			Structures.DatabaseChanged();
			Settings = new SettingsViewModel(app);
			Structures.ShowOnly(null, null);
			SourceImport.DatabaseChanged();
			RefreshStatus();
			DatabaseSwitcher.Refresh();
			RefreshEvents();
			OnPropertyChanged(nameof(RecentDatabases));
			OnPropertyChanged(nameof(IsSampleDatabase));
			OnPropertyChanged(nameof(IsWorkPackage));
			OnPropertyChanged(nameof(WorkPackageText));
			Show(Page.Structures);
			_chosenStructure = Structures.Selected?.Summary.PropertyID;
			RestorePlace();
		};
		app.DatabaseClosing += PrepareToCloseDatabase;
		CurrentPage = Structures;
		RefreshEvents();
		RefreshStatus();
		RebuildPinnedRows();
		RebuildSavedViewRows();
		RebuildTagRows();
		RestoreLayout(_app.Settings.Layout);
		UpdateSidebar();
	}

	private void PrepareToCloseDatabase(DatabaseClosingEventArgs args)
	{
		if (args.Cancel)
		{
			return;
		}
		if (Editor?.TrySave(preserveConflicts: true) == false)
		{
			args.Cancel = true;
			return;
		}
		RememberPlace();
	}

	/// <summary>Fills the event switcher from the database and shows the chosen event (the scope's).</summary>
	public void RefreshEvents()
	{
		Dictionary<Guid, int> counts = _app.Store.EventCounts();
		List<EventChoice> choices = _app.Store.GetEvents().Select(e =>
		{
			int n = counts.GetValueOrDefault(e.EventID);
			string detail = string.Join(" · ", new[] { e.ToDetails().DateRange, $"{n:N0} assessment{(n == 1 ? "" : "s")}" }.Where(x => !string.IsNullOrWhiteSpace(x)));
			return new EventChoice(e.EventID, e.Label, detail);
		}).ToList();
		Events.SetEvents(choices);
		Events.ShowChosen(_app.Scope.EventId);
	}

	/// <summary>Another event was chosen: the pages it scopes show only its assessments.</summary>
	private void OnScopeChanged()
	{
		Events.ShowChosen(_app.Scope.EventId);
		Structures.Reload();
		if (Dashboard.IsActive)
		{
			Dashboard.Reload();
		}
		ReloadOfficePages();
		RefreshStatus();
		UpdateSidebar();
	}

	/// <summary>Review, Compliance and Assignments catch up with the database while one of them is showing.</summary>
	private void ReloadOfficePages()
	{
		if (Review.IsActive)
		{
			_ = Review.ReloadAsync();
		}
		else
		{
			Review.MarkStale();
		}
		if (Compliance.IsActive)
		{
			Compliance.Reload();
		}
		if (Assignments.IsActive)
		{
			Assignments.Reload();
		}
		if (Agenda.IsActive)
		{
			Agenda.Reload();
		}
	}

	/// <summary>Adds an event and chooses it in the sidebar.</summary>
	[RelayCommand]
	private async Task NewEvent()
	{
		if (await Sheets.ShowAsync(new EventSheetViewModel(_app)) is EventRecord added)
		{
			RefreshEvents();
			_app.Scope.Set(_app.Store, added.EventID);
		}
	}

	/// <summary>The list of events, to add, rename or delete them.</summary>
	[RelayCommand]
	private async Task ManageEvents()
	{
		if (await Sheets.ShowAsync(new ManageEventsSheetViewModel(_app)) is true)
		{
			_app.RaiseDataChanged();
		}
	}

	/// <summary>
	/// Every page, in the View menu's order (⌘1 to ⌘9; Settings is ⌘,). The sidebar's source list shows the office pages
	/// (Workflow), Import &amp; Export and Recently Deleted (Data), and Settings at its foot; Structures is Library's All
	/// Structures, and the map and summary are reached from the toolbar's view switch.
	/// </summary>
	public IReadOnlyList<NavItemViewModel> SidebarItems { get; }

	/// <summary>
	/// The sidebar's source list, in order: Library (with its smart groups), Pinned, Saved Views, Tags, Events, Workflow
	/// and Data. A section with no rows (no pins, no saved views, no tags, no events) is hidden.
	/// </summary>
	public IReadOnlyList<SourceSectionViewModel> SourceSections { get; }

	/// <summary>Settings, at the foot of the sidebar.</summary>
	public NavItemViewModel SettingsItem => SidebarItems.Single(i => i.Page == Page.Settings);

	private SourceRowViewModel _allStructures;
	private readonly List<SourceRowViewModel> _smartGroups = new();
	private readonly System.Collections.ObjectModel.ObservableCollection<object> _eventRows = new();

	/// <summary>True while the sidebar shows (View › Hide Sidebar, ⌃⌘S).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SidebarInset))]
	public partial bool IsSidebarVisible { get; set; } = true;

	partial void OnIsSidebarVisibleChanged(bool value) => LayoutChanged();

	[RelayCommand]
	private void ToggleSidebar() => IsSidebarVisible = !IsSidebarVisible;

	/// <summary>Under the window's title: the database, and the event when one is chosen.</summary>
	public string WindowSubtitle => ActivePage == Page.Editor && Editor != null ? Editor.Subtitle
		: Events?.Selected?.Id == null ? DatabaseName : $"{DatabaseName} · {Events.Label}";

	/// <summary>The event switcher at the top of the sidebar.</summary>
	public EventSwitcherViewModel Events { get; }

	/// <summary>The database switcher at the bottom of the sidebar.</summary>
	public DatabaseSwitcherViewModel DatabaseSwitcher { get; }

	/// <summary>The ⌘K command palette.</summary>
	public CommandPaletteViewModel Palette { get; }

	/// <summary>The review queue, the quality checks and reviewers' comments.</summary>
	public ReviewViewModel Review { get; }

	/// <summary>The compliance and ICC tracker.</summary>
	public ComplianceViewModel Compliance { get; }

	/// <summary>Teams, their structures in route order, and the field kit.</summary>
	public AssignmentsViewModel Assignments { get; }

	/// <summary>What is coming up and overdue, by week and month.</summary>
	public AgendaViewModel Agenda { get; }

	private IReadOnlyList<NavItemViewModel> BuildPages()
	{
		int n = 0;
		// The pages in the sidebar's Workflow and Data sections can be hidden; Structures and Settings cannot.
		NavItemViewModel Item(Page page, string title, string icon, bool numbered = true) => new NavItemViewModel(page, title, icon, numbered ? ++n : 0, p => Show(p),
			page is Page.Structures or Page.Map or Page.Dashboard or Page.Settings ? null : HidePage);
		return new[]
		{
			Item(Page.Structures, "Structures", "Structures"),
			Item(Page.Map, "Map", "Map"),
			Item(Page.Dashboard, "Summary", "Dashboard"),
			Item(Page.Review, "Review", "Review"),
			Item(Page.Compliance, "Compliance", "Compliance"),
			Item(Page.Assignments, "Assignments", "Assignments"),
			Item(Page.Trash, "Recently Deleted", "Trash"),
			Item(Page.ImportExport, "Import & Export", "ImportExport"),
			// Last, so it takes ⌘9 without renumbering the pages people already know by number.
			Item(Page.Agenda, "Agenda", "Agenda"),
			Item(Page.Settings, "Settings", "Settings", numbered: false),
		};
	}

	private IReadOnlyList<SourceSectionViewModel> BuildSourceList()
	{
		_allStructures = new SourceRowViewModel("All Structures", "Structures", () => ShowLibrary(StructureFilter.All, EventChoice.All));
		foreach ((string title, StructureFilter filter) in new[]
		{
			("Substantially Damaged", StructureFilter.Substantial), ("Near Threshold", StructureFilter.Close),
			("Not Substantial", StructureFilter.Below), ("Incomplete", StructureFilter.Incomplete),
		})
		{
			_smartGroups.Add(new SourceRowViewModel(title, "Filter", () => ShowLibrary(filter, null)) { Filter = filter });
		}
		RebuildEventRows();
		Events.Events.CollectionChanged += (_, _) => RebuildEventRows();
		NavItemViewModel Page_(Page page) => SidebarItems.Single(i => i.Page == page);
		SourceSectionViewModel Section(string title, System.Collections.ObjectModel.ObservableCollection<object> rows) =>
			new SourceSectionViewModel(title, rows, _app.Settings.CollapsedSidebarSections.Contains(title), RememberCollapsed);
		_workflowPages = new[] { Page_(Page.Review), Page_(Page.Compliance), Page_(Page.Agenda), Page_(Page.Assignments) };
		_dataPages = new[] { Page_(Page.ImportExport), Page_(Page.Trash) };
		SourceSectionViewModel workflow = Section("Workflow", new());
		SourceSectionViewModel data = Section("Data", new());
		_pageSections = new[] { (workflow, _workflowPages), (data, _dataPages) };
		ShowVisiblePages();
		return new[]
		{
			Section("Library", new(new object[] { _allStructures }.Concat(_smartGroups))),
			Section("Pinned", _pinnedRows),
			Section("Saved Views", _savedViewRows),
			Section("Tags", _tagRows),
			Section("Events", _eventRows),
			workflow,
			data,
		};
	}

	private void RebuildEventRows()
	{
		_eventRows.Clear();
		foreach (EventChoice choice in Events.Events.Where(e => e.Id != null))
		{
			_eventRows.Add(new SourceRowViewModel(choice.Name, "Event", () => ShowLibrary(StructureFilter.All, choice)) { Event = choice });
		}
		UpdateSidebar();
	}

	/// <summary>A Library row or an event was chosen: the structure list, filtered to it (and scoped to the event).</summary>
	private void ShowLibrary(StructureFilter filter, EventChoice scope)
	{
		if (_tagRows.OfType<TagRowViewModel>().Any(r => r.IsActive))
		{
			// Leaving a tag's row for a Library row or an event: the list stops being limited to the tag.
			Structures.RemoveFilter(StructuresViewModel.TagsFilterKey);
		}
		if (scope != null)
		{
			Events.ChooseCommand.Execute(scope);
		}
		Structures.Filter = filter;
		if (ActivePage != Page.Structures)
		{
			Show(Page.Structures);
		}
		UpdateSidebar();
	}

	/// <summary>The sidebar page a page belongs to (the editor belongs to Structures; import to Import &amp; export).</summary>
	public static Page SidebarPage(Page page) => page switch
	{
		Page.Editor => Page.Structures,
		Page.SourceImport => Page.ImportExport,
		Page.CaseFile => Page.Structures,
		_ => page,
	};

	private void UpdateSidebar()
	{
		Page active = ActivePage == Page.Editor ? EditorSidebarPage : ActivePage == Page.CaseFile ? _caseFileRoot : SidebarPage(ActivePage);
		foreach (NavItemViewModel item in SidebarItems ?? Array.Empty<NavItemViewModel>())
		{
			item.IsActive = item.Page == active;
		}
		if (_allStructures != null)
		{
			// The source list: the row for the structure list's filter and event, while the list (or one of its
			// assessments, or its map or summary) is showing.
			bool library = active is Page.Structures or Page.Map or Page.Dashboard;
			Guid? scope = Events?.Selected?.Id;
			// A saved view is a row of its own: while one is showing, Library's rows aren't chosen.
			string view = Structures.AppliedView;
			foreach (SavedViewRowViewModel row in _savedViewRows.OfType<SavedViewRowViewModel>())
			{
				row.IsActive = library && string.Equals(view, row.Title, StringComparison.OrdinalIgnoreCase);
			}
			library &= view == null;
			// So is a tag: while the list shows one tag's structures, its row is the one chosen.
			foreach (TagRowViewModel row in _tagRows.OfType<TagRowViewModel>())
			{
				row.IsActive = library && Structures.IsShowingOnlyTag(row.Id);
			}
			library &= !_tagRows.OfType<TagRowViewModel>().Any(r => r.IsActive);
			_allStructures.IsActive = library && Structures.Filter == StructureFilter.All && scope == null;
			_allStructures.Count = Structures.TotalCount;
			foreach (SourceRowViewModel group in _smartGroups)
			{
				group.IsActive = library && Structures.Filter == group.Filter;
				group.Count = group.Filter switch
				{
					StructureFilter.Substantial => Structures.SubstantialCount,
					StructureFilter.Close => Structures.CloseCount,
					StructureFilter.Below => Structures.BelowCount,
					_ => Structures.IncompleteCount,
				};
			}
			foreach (SourceRowViewModel row in _eventRows.OfType<SourceRowViewModel>())
			{
				row.IsActive = library && Structures.Filter == StructureFilter.All && scope == row.Event.Id;
			}
		}
		OnPropertyChanged(nameof(WindowSubtitle));
		OnPropertyChanged(nameof(IsLibraryPage));
		OnPropertyChanged(nameof(IsListPage));
		OnPropertyChanged(nameof(IsEditorPage));
		OnPropertyChanged(nameof(LibraryView));
		OnPropertyChanged(nameof(PageTitle));
		OnPropertyChanged(nameof(PageParent));
		OnPropertyChanged(nameof(HasPageParent));
	}

	partial void OnActivePageChanged(Page value)
	{
		UpdateSidebar();
		PrintPageCommand.NotifyCanExecuteChanged();
	}

	partial void OnEditorChanged(AssessmentEditorViewModel oldValue, AssessmentEditorViewModel newValue)
	{
		if (oldValue != null)
		{
			oldValue.PropertyChanged -= OnEditorPropertyChanged;
			// Quick Look still needs the thumbnails for its filmstrip until the sheet closes.
			if (!oldValue.QuickLookCommand.IsRunning)
			{
				oldValue.Photos.Clear();
			}
		}
		if (newValue != null)
		{
			newValue.PropertyChanged += OnEditorPropertyChanged;
		}
		OnPropertyChanged(nameof(PageTitle));
		OnPropertyChanged(nameof(PageParent));
		OnPropertyChanged(nameof(HasPageParent));
	}

	/// <summary>The title band follows the open assessment's address as it is typed.</summary>
	private void OnEditorPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(AssessmentEditorViewModel.Title))
		{
			OnPropertyChanged(nameof(PageTitle));
		}
		else if (e.PropertyName == nameof(AssessmentEditorViewModel.Subtitle))
		{
			OnPropertyChanged(nameof(WindowSubtitle));
		}
	}

	/// <summary>An assessment is open: the toolbar shows its actions.</summary>
	public bool IsEditorPage => ActivePage == Page.Editor && Editor != null;

	/// <summary>The structure list itself: the toolbar's search field filters it.</summary>
	public bool IsListPage => ActivePage == Page.Structures;

	/// <summary>The structure list, its map or its summary: the toolbar shows the List, Map and Summary switch.</summary>
	public bool IsLibraryPage => ActivePage is Page.Structures or Page.Map or Page.Dashboard;

	/// <summary>The toolbar's view switch: 0 the list, 1 the map, 2 the summary.</summary>
	public int LibraryView
	{
		get => ActivePage switch { Page.Map => 1, Page.Dashboard => 2, _ => 0 };
		set
		{
			Page page = value switch { 1 => Page.Map, 2 => Page.Dashboard, _ => Page.Structures };
			if (page != ActivePage && value >= 0)
			{
				Show(page);
			}
		}
	}

	/// <summary>The toolbar's title: the page's name, the smart group's, or the open assessment's address.</summary>
	public string PageTitle => ActivePage switch
	{
		Page.Editor when Editor != null => Editor.Title,
		Page.SourceImport => "Import Inspections or Parcels",
		Page.CaseFile when CaseFilePage != null => CaseFilePage.Address,
		Page.Structures when Structures.AppliedView != null => Structures.AppliedView,
		Page.Structures when _smartGroups.FirstOrDefault(g => g.Filter == Structures.Filter && Structures.Filter != StructureFilter.All) is SourceRowViewModel g => g.Title,
		Page.Structures when Events?.Selected?.Id != null => Events.Label,
		_ => SidebarItems.FirstOrDefault(i => i.Page == SidebarPage(ActivePage))?.Title ?? "Structures",
	};

	/// <summary>
	/// The page the title band's breadcrumb leads back to ("Structures" above an open assessment, "Import &amp; export"
	/// above the import page), or null on a page of its own.
	/// </summary>
	public string PageParent => ActivePage switch
	{
		Page.Editor when Editor != null && _editorParent == Page.CaseFile => "Case File",
		Page.Editor when Editor != null => SidebarItems.FirstOrDefault(i => i.Page == _editorParent)?.Title ?? "Structures",
		Page.SourceImport => "Import & Export",
		Page.CaseFile => CaseFileParentTitle,
		_ => null,
	};

	public bool HasPageParent => PageParent != null;

	/// <summary>The breadcrumb: back to the page this one belongs to (saving the open assessment first).</summary>
	[RelayCommand]
	private void GoToParent()
	{
		if (ActivePage == Page.Editor && Editor != null)
		{
			Editor.CloseCommand.Execute(null);
		}
		else if (ActivePage == Page.SourceImport)
		{
			Show(Page.ImportExport);
		}
		else if (ActivePage == Page.CaseFile)
		{
			CloseCaseFile();
		}
	}

	/// <summary>Esc: closes the command palette if it is open, otherwise cancels the sheet on top.</summary>
	[RelayCommand]
	private void Escape()
	{
		if (Palette.IsOpen)
		{
			Palette.Close();
		}
		else
		{
			Sheets.CancelCurrentCommand.Execute(null);
		}
	}

	/// <summary>Opens a structure from a search result: its newest assessment, or a first one when it has none.</summary>
	public void OpenStructure(StructureSummary structure)
	{
		if (structure.AssessmentID is Guid id)
		{
			OpenAssessment(id);
		}
		else
		{
			OpenDraftForStructure(structure.PropertyID);
		}
	}

	public StructuresViewModel Structures { get; }

	/// <summary>The sheet shown over the window, if any.</summary>
	public SheetHost Sheets => _app.Sheets;

	/// <summary>The long task running, if any (shown with a progress bar and Stop).</summary>
	public JobRunner Jobs => _app.Jobs;

	public ImportExportViewModel ImportExport { get; }

	public SourceImportViewModel SourceImport { get; }

	public TrashViewModel Trash { get; }

	public MapViewModel Map { get; }

	public DashboardViewModel Dashboard { get; }

	[ObservableProperty]
	public partial SettingsViewModel Settings { get; set; }

	/// <summary>Reloads Settings after an import into the open database.</summary>
	internal void RefreshSettings()
	{
		SettingsViewModel previous = Settings;
		Settings = new SettingsViewModel(_app);
		if (ReferenceEquals(CurrentPage, previous))
		{
			Settings.Show(previous.ShownCategory.Category);
			CurrentPage = Settings;
		}
	}

	[ObservableProperty]
	public partial AssessmentEditorViewModel Editor { get; set; }

	[ObservableProperty]
	public partial ViewModelBase CurrentPage { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsStructuresPage), nameof(IsImportExportPage), nameof(IsSettingsPage), nameof(IsTrashPage), nameof(IsMapPage), nameof(IsDashboardPage),
		nameof(IsReviewPage), nameof(IsCompliancePage), nameof(IsAssignmentsPage))]
	public partial Page ActivePage { get; set; }

	public bool IsStructuresPage => ActivePage is Page.Structures or Page.Editor;

	public bool IsImportExportPage => ActivePage is Page.ImportExport or Page.SourceImport;

	public bool IsSettingsPage => ActivePage == Page.Settings;

	public bool IsTrashPage => ActivePage == Page.Trash;

	public bool IsMapPage => ActivePage == Page.Map;

	public bool IsDashboardPage => ActivePage == Page.Dashboard;

	public bool IsReviewPage => ActivePage == Page.Review;

	public bool IsCompliancePage => ActivePage == Page.Compliance;

	public bool IsAssignmentsPage => ActivePage == Page.Assignments;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(WindowSubtitle))]
	public partial string DatabaseName { get; set; }

	/// <summary>"3 structures · 4 assessments", for the database switcher's tooltip.</summary>
	[ObservableProperty]
	public partial string CountsText { get; set; }

	/// <summary>"3 structures", under the database's name in the switcher.</summary>
	[ObservableProperty]
	public partial string StructureCountText { get; set; }

	/// <summary>The sidebar's database name, counts and badges, read again from the database.</summary>
	public void RefreshStatus()
	{
		DatabaseName = Path.GetFileName(_app.Store.Database.FilePath);
		(int p, int a) = _app.Store.Counts();
		CountsText = $"{p} structure{(p == 1 ? "" : "s")} · {a} assessment{(a == 1 ? "" : "s")}";
		StructureCountText = p.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + (p == 1 ? " structure" : " structures");
		int deleted = 0;
		try
		{
			deleted = _app.Store.CountDeletedItems();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't count Recently deleted", ex);
		}
		// In an event, the count is the event's structures.
		int structures = _app.Scope.IsAll ? p : Structures.StructureCount;
		// Review counts the assessments waiting (Draft and Reviewed); Compliance, the open cases past their deadline.
		int waiting = Count("Couldn't count the assessments waiting for review", () => ReviewViewModel.CountWaiting(_app));
		int overdue = Count("Couldn't count the overdue compliance cases", () => ComplianceViewModel.CountOverdue(_app));
		// Agenda counts the overdue cases and those due in the next 14 days (red while any are overdue).
		(int Overdue, int DueSoon) agenda = (0, 0);
		try
		{
			agenda = AgendaViewModel.CountBadge(_app);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't count the agenda", ex);
		}
		foreach (NavItemViewModel item in SidebarItems)
		{
			item.Count = item.Page switch
			{
				Page.Structures => structures,
				Page.Trash => deleted,
				Page.Review => waiting,
				Page.Compliance => overdue,
				Page.Agenda => agenda.Overdue + agenda.DueSoon,
				_ => 0,
			};
			item.CountTone = item.Page switch
			{
				Page.Review => Tone.Accent,
				Page.Compliance => Tone.Danger,
				Page.Agenda => agenda.Overdue > 0 ? Tone.Danger : Tone.Accent,
				_ => Tone.Neutral,
			};
		}
	}

	private static int Count(string failure, Func<int> count)
	{
		try
		{
			return count();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write(failure, ex);
			return 0;
		}
	}

	[RelayCommand]
	private void Show(Page page)
	{
		if (page != Page.Map && DeferMapExit(() => Show(page)))
		{
			return;
		}
		if (page != Page.Editor && Editor != null)
		{
			Editor.Save();
		}
		ActivePage = page;
		CurrentPage = page switch
		{
			Page.Editor => (ViewModelBase)Editor ?? Structures,
			Page.ImportExport => ImportExport,
			Page.SourceImport => SourceImport,
			Page.Settings => Settings,
			Page.Trash => Trash,
			Page.Map => Map,
			Page.Dashboard => Dashboard,
			Page.Review => Review,
			Page.Compliance => Compliance,
			Page.Assignments => Assignments,
			Page.CaseFile => (ViewModelBase)CaseFilePage ?? Structures,
			Page.Agenda => Agenda,
			_ => Structures,
		};
		SetActivePageFlags(page);
		RefreshStatus();
		if (page == Page.Map)
		{
			Map.Reload();
			Map.RequestFit();
		}
		if (page == Page.Dashboard)
		{
			Dashboard.Reload();
		}
		if (page == Page.Trash)
		{
			Trash.Reload();
		}
		if (page == Page.Review)
		{
			_ = Review.ReloadAsync();
		}
		if (page == Page.Compliance)
		{
			Compliance.Reload();
		}
		if (page == Page.Assignments)
		{
			Assignments.Reload();
		}
		if (page == Page.Agenda)
		{
			Agenda.Reload();
		}
		if (page == Page.Structures)
		{
			// A whole read, not a refresh: the table takes up its selection again only when its rows are new objects.
			Structures.Reload();
		}
		if (page == Page.CaseFile)
		{
			CaseFilePage?.Reload();
		}
		RecordPlace();
	}

	/// <summary>The window became active (check for others' saves now, then every 1.5 seconds) or inactive (stop checking).</summary>
	public void WindowActivated(bool active) => _app.Changes.IsActive = active;

	/// <summary>Another program saved something: lists catch up, and so does the open assessment if it was one of them.</summary>
	private void OnExternalChanges(ExternalChanges changes)
	{
		RefreshEvents();
		// Saves from before v2.5 leave no versions to go by.
		if (changes.Unversioned)
		{
			Structures.Reload();
		}
		else
		{
			Structures.Refresh();
		}
		RefreshStatus();
		if (Map.IsActive)
		{
			Map.Reload();
		}
		if (Dashboard.IsActive)
		{
			Dashboard.Reload();
		}
		if (ActivePage == Page.Trash)
		{
			Trash.Reload();
		}
		ReloadOfficePages();
		if (Editor != null && (changes.Unversioned || changes.Assessments.Contains(Editor.Assessment.AssessmentID) || changes.Properties.Contains(Editor.Property.PropertyID)))
		{
			RefreshEditor();
		}
	}

	/// <summary>File → Import Inspections or Parcels…: the import page, asking for the file when none is open.</summary>
	[RelayCommand]
	private async Task OpenSourceImport()
	{
		if (await ShowPageAsync(Page.SourceImport) && !SourceImport.HasFile)
		{
			await SourceImport.ChooseFileCommand.ExecuteAsync(null);
		}
	}

	// ───────────── Menu and keyboard commands ─────────────

	/// <summary>File, then Save (Cmd+S): saves the open assessment now.</summary>
	[RelayCommand]
	private void Save() => Editor?.Save();

	private bool _leavingMap;

	private void SetActivePageFlags(Page page)
	{
		Map.IsActive = page == Page.Map;
		Dashboard.IsActive = page == Page.Dashboard;
		Review.IsActive = page == Page.Review;
		Compliance.IsActive = page == Page.Compliance;
		Assignments.IsActive = page == Page.Assignments;
		Agenda.IsActive = page == Page.Agenda;
	}

	/// <summary>Waits for navigation before opening a picker, file or sheet on the destination page.</summary>
	internal Task<bool> ShowPageAsync(Page page) => NavigateAsync(() => Show(page));

	// Every route out of the map shares one pending question, including history and direct links.
	private bool DeferMapExit(Action navigate)
	{
		if (!_leavingMap && (ActivePage != Page.Map || !Map.HasUnsavedEdits))
		{
			return false;
		}
		_ = NavigateAsync(navigate);
		return true;
	}

	private async Task<bool> NavigateAsync(Action navigate)
	{
		if (_leavingMap)
		{
			return false;
		}
		if (ActivePage != Page.Map || !Map.HasUnsavedEdits)
		{
			navigate();
			return true;
		}
		_leavingMap = true;
		SdeStore store = _app.Store;
		try
		{
			if (!await Map.ConfirmLeaveEditsAsync() || ActivePage != Page.Map || !ReferenceEquals(store, _app.Store))
			{
				return false;
			}
			_leavingMap = false;
			navigate();
			return true;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't leave the map", ex);
			return false;
		}
		finally
		{
			if (ReferenceEquals(store, _app.Store))
			{
				_leavingMap = false;
			}
		}
	}

	/// <summary>Edit, then Undo when the cursor isn't in a text box (which undoes its own typing): the editor's, or the map's edits.</summary>
	[RelayCommand]
	private void Undo()
	{
		if (CurrentPage == Editor && Editor != null)
		{
			Editor.Undo();
		}
		else if (CurrentPage == Map && Map.IsEdit)
		{
			Map.UndoEditCommand.Execute(null);
		}
		else
		{
			_app.ListUndo.Undo();
		}
	}

	[RelayCommand]
	private void Redo()
	{
		if (CurrentPage == Editor && Editor != null)
		{
			Editor.Redo();
		}
		else if (CurrentPage == Map && Map.IsEdit)
		{
			Map.RedoEditCommand.Execute(null);
		}
		else
		{
			_app.ListUndo.Redo();
		}
	}

	private bool _textFocused;

	/// <summary>Off the editor and the map's edit mode, Undo and Redo act on the list actions.</summary>
	private bool UndoIsForLists => !(CurrentPage == Editor && Editor != null) && !(CurrentPage == Map && Map.IsEdit);

	/// <summary>The Edit menu's Undo: "Undo Bulk Edit" for the newest list action, otherwise plain "Undo" (the editor's own text is unchanged).</summary>
	public string UndoMenuText => UndoIsForLists && _app.ListUndo.UndoLabel is string label ? "Undo " + label : "Undo";

	public string RedoMenuText => UndoIsForLists && _app.ListUndo.RedoLabel is string label ? "Redo " + label : "Redo";

	/// <summary>Disabled when a list page has nothing to undo, unless a text box has the cursor (it undoes its own typing).</summary>
	public bool UndoMenuEnabled => _textFocused || !UndoIsForLists || _app.ListUndo.UndoLabel != null;

	public bool RedoMenuEnabled => _textFocused || !UndoIsForLists || _app.ListUndo.RedoLabel != null;

	/// <summary>The window tells whether a text box has the cursor, so the menu leaves Undo on for typing.</summary>
	public void SetTextFocused(bool focused)
	{
		if (_textFocused != focused)
		{
			_textFocused = focused;
			RaiseUndoMenu();
		}
	}

	private void RaiseUndoMenu()
	{
		OnPropertyChanged(nameof(UndoMenuText));
		OnPropertyChanged(nameof(RedoMenuText));
		OnPropertyChanged(nameof(UndoMenuEnabled));
		OnPropertyChanged(nameof(RedoMenuEnabled));
	}

	partial void OnCurrentPageChanged(ViewModelBase value) => RaiseUndoMenu();

	/// <summary>Edit, then Find (Cmd+F): the Structures search box.</summary>
	[RelayCommand]
	private void Find()
	{
		Show(Page.Structures);
		Avalonia.Threading.Dispatcher.UIThread.Post(Structures.FocusSearch, Avalonia.Threading.DispatcherPriority.Background);
	}

	/// <summary>View, then Next Step (⌥⌘]).</summary>
	[RelayCommand]
	private void NextStep()
	{
		if (CurrentPage == Editor && Editor != null)
		{
			Editor.NextCommand.Execute(null);
		}
	}

	/// <summary>View, then Previous Step (⌥⌘[).</summary>
	[RelayCommand]
	private void PreviousStep()
	{
		if (CurrentPage == Editor && Editor != null)
		{
			Editor.BackCommand.Execute(null);
		}
	}

	/// <summary>File, then Restore from Backup.</summary>
	[RelayCommand]
	private void RestoreBackup()
	{
		Editor?.Save();
		_ = Sheets.ShowAsync(new RestoreBackupSheetViewModel(_app));
	}

	/// <summary>Edit, then Activity: every batch of changes, with Revert.</summary>
	[RelayCommand]
	private Task ShowActivity()
	{
		Editor?.Save();
		return Sheets.ShowAsync(new ActivitySheetViewModel(_app));
	}

	[RelayCommand]
	private void ShowShortcuts() => _ = Sheets.ShowAsync(new ShortcutsSheetViewModel());

	/// <summary>Help, then Show Log Folder: what to send when reporting a problem.</summary>
	[RelayCommand]
	private void ShowLogs()
	{
		Directory.CreateDirectory(AppLog.Folder);
		_app.Dialogs.Reveal(AppLog.Folder);
	}

	/// <summary>
	/// Help, then Report a Problem: opens the new-issue form on SDE's GitHub repository (the one the update check reads
	/// releases from) and writes the diagnostics zip into the log folder, shown in Finder, ready to attach.
	/// </summary>
	[RelayCommand]
	private async Task ReportProblem()
	{
		_app.Dialogs.Open(ReportProblemUrl);
		Directory.CreateDirectory(AppLog.Folder);
		string path = Path.Combine(AppLog.Folder, "SDE diagnostics " + DateTime.Now.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".zip");
		System.Text.Json.Nodes.JsonNode settings = Diagnostics.Snapshot(_app.Settings);
		SdeStore store = _app.Store;
		await _app.Jobs.RunAsync("Writing the diagnostics", (progress, ct) =>
		{
			Diagnostics.Write(path, settings, store);
			return true;
		}, "Couldn't write the diagnostics", resultPath: _ => path);
		if (File.Exists(path))
		{
			_app.Dialogs.Reveal(path);
		}
	}

	/// <summary>The repository's new-issue form.</summary>
	public static string ReportProblemUrl => "https://github.com/" + Sde.Interop.Online.UpdateChecker.Repository + "/issues/new";

	/// <summary>Help, then Export Diagnostics: the logs, settings and versions in one zip, shown in Finder.</summary>
	[RelayCommand]
	private async Task ExportDiagnostics()
	{
		string path = await _app.Dialogs.SaveFileAsync("Save the diagnostics", "SDE diagnostics " + DateTime.Today.ToString("yyyy-MM-dd") + ".zip", "Zip archive", "zip");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		System.Text.Json.Nodes.JsonNode settings = Diagnostics.Snapshot(_app.Settings);
		SdeStore store = _app.Store;
		JobOutcome<bool> result = await _app.Jobs.RunAsync("Writing the diagnostics", (progress, ct) =>
		{
			Diagnostics.Write(path, settings, store);
			return true;
		}, "Couldn't write the diagnostics", resultPath: _ => path);
		if (result.Completed)
		{
			_app.Dialogs.Reveal(path);
		}
	}

	/// <summary>Recent databases for File, then Open Recent.</summary>
	public IReadOnlyList<string> RecentDatabases => _app.RecentDatabases();

	/// <summary>
	/// Opens an assessment in the editor. From another assessment (the editor's own switcher, ⌘K while editing) the
	/// editor keeps the page it was opened from; otherwise closing it leads back to Structures.
	/// </summary>
	public void OpenAssessment(Guid assessmentId) => OpenAssessmentFrom(assessmentId, ActivePage == Page.Editor ? _editorParent : Page.Structures);

	/// <summary>Opens an assessment from a page (Review, Compliance), which the breadcrumb and closing the editor lead back to.</summary>
	public void OpenAssessmentFrom(Guid assessmentId, Page parent)
	{
		if (DeferMapExit(() => OpenAssessmentFrom(assessmentId, parent)))
		{
			return;
		}
		Editor?.Save();
		(AssessmentFile file, VersionStamp stamp) = _app.Store.LoadAssessmentWithStamp(assessmentId);
		if (file == null)
		{
			_app.Dialogs.Notify("Not found", "That assessment no longer exists.", isError: true);
			ShowStructures(saveEditor: false);
			return;
		}
		_editorParent = parent;
		RememberRecent(file.Property.PropertyID);
		Editor = new AssessmentEditorViewModel(_app, this, file, stamp: stamp);
		ActivePage = Page.Editor;
		CurrentPage = Editor;
		SetActivePageFlags(Page.Editor);
		RefreshStatus();
		RecordPlace();
	}

	/// <summary>Waits for the map question before loading the structure for a new assessment.</summary>
	internal void OpenDraftForStructure(Guid propertyId)
	{
		if (DeferMapExit(() => OpenDraftForStructure(propertyId)))
		{
			return;
		}
		Editor?.Save();
		(Sde.Core.Records.PropertyRecord property, VersionStamp stamp) = _app.Store.LoadPropertyForDraft(propertyId);
		if (property == null)
		{
			_app.Dialogs.Notify("Not found", "That structure no longer exists.", isError: true);
			return;
		}
		ShowDraft(_app.Store.NewDraft(property, _app.Store.GetPreferences().UseDefaults), stamp);
	}

	/// <summary>Opens a draft supplied by the caller, keeping its edits and original version across the map question.</summary>
	public void OpenDraft(AssessmentFile draft, VersionStamp stamp = null)
	{
		Guid propertyId = draft.Property.PropertyID;
		if (propertyId != Guid.Empty)
		{
			stamp ??= new VersionStamp(0, _app.Store.GetVersion(propertyId), null, draft.Property.LastUpdate);
		}
		if (DeferMapExit(() => OpenDraft(draft, stamp)))
		{
			return;
		}
		if (propertyId != Guid.Empty && _app.Store.GetProperty(propertyId)?.Active != true)
		{
			_app.Dialogs.Notify("Not found", "That structure no longer exists.", isError: true);
			return;
		}
		Editor?.Save();
		ShowDraft(draft, stamp);
	}

	private void ShowDraft(AssessmentFile draft, VersionStamp stamp)
	{
		if (ActivePage != Page.Editor)
		{
			_editorParent = Page.Structures;
		}
		if (draft.Property.PropertyID != Guid.Empty)
		{
			RememberRecent(draft.Property.PropertyID);
		}
		Editor = new AssessmentEditorViewModel(_app, this, draft, isDraft: true, stamp: stamp);
		ActivePage = Page.Editor;
		CurrentPage = Editor;
		SetActivePageFlags(Page.Editor);
	}

	/// <summary>
	/// Leaves the editor for the page it was opened from (Structures, unless Review or Compliance opened it), saving
	/// the assessment first unless <paramref name="saveEditor"/> is false. From any other page, shows Structures.
	/// </summary>
	public void ShowStructures(bool saveEditor = true)
	{
		Page back = ActivePage == Page.Editor ? _editorParent : Page.Structures;
		if (!saveEditor)
		{
			Editor = null;
		}
		Show(back);
		Editor = null;
		_editorParent = Page.Structures;
	}

	Guid? IEditorHost.OpenAssessmentId => Editor?.Assessment.AssessmentID;

	Guid? IEditorHost.OpenPropertyId => Editor?.Property.PropertyID;

	void IEditorHost.FlushEditor() => Editor?.Save();

	void IEditorHost.ReloadEditor() => RefreshEditor();

	/// <summary>
	/// Catches the open editor up with the database. Nothing happens when its assessment and structure haven't changed
	/// since it loaded them (so its undo steps survive writes to other assessments). An editor with unsaved changes
	/// saves them, which finds the newer copy and merges onto it; a clean one reloads, and its undo steps are dropped,
	/// since undoing would put someone else's change back. One deleted elsewhere is closed.
	/// </summary>
	public void RefreshEditor()
	{
		if (Editor == null)
		{
			return;
		}
		if (Editor.IsDraft)
		{
			// Not in the database yet; its first save checks its structure's version.
			return;
		}
		Guid id = Editor.Assessment.AssessmentID;
		VersionStamp now = _app.Store.GetStamp(id);
		if (now != null && now == Editor.Stamp)
		{
			return;
		}
		if (now != null && Editor.IsDirty)
		{
			Editor.Save();
			return;
		}
		_app.Undo.Forget(id);
		(AssessmentFile file, VersionStamp stamp) = _app.Store.LoadAssessmentWithStamp(id);
		ReplaceEditor(file, stamp);
	}

	/// <summary>
	/// Shows a new copy of the open assessment (after it was reloaded, merged or undone), keeping the step that was
	/// showing. <paramref name="conflict"/> is what the user is asked about after a merge. A copy that is gone or
	/// deleted closes the editor.
	/// </summary>
	public void ReplaceEditor(AssessmentFile file, VersionStamp stamp, EditConflict conflict = null)
	{
		if (Editor == null)
		{
			return;
		}
		int step = Editor.Sections.IndexOf(Editor.SelectedSection);
		bool showing = CurrentPage == Editor;
		if (file == null || !file.Assessment.Active || !file.Property.Active)
		{
			Editor = null;
			if (showing)
			{
				Show(Page.Structures);
			}
			return;
		}
		Editor = new AssessmentEditorViewModel(_app, this, file, stamp: stamp) { Conflict = conflict };
		if (step > 0 && step < Editor.Sections.Count)
		{
			Editor.SelectedSection = Editor.Sections[step];
		}
		if (showing)
		{
			CurrentPage = Editor;
		}
	}

	/// <summary>Opens a PDF report for the given assessments. Implemented in MainViewModel.Reports.cs.</summary>
	public Task PrintAsync(string kind, IReadOnlyList<Guid> assessmentIds) => PrintReportAsync(kind, assessmentIds);
}
