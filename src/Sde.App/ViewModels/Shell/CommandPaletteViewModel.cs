using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Help;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Shell;

/// <summary>One line in the ⌘K palette: a structure, a page or a command.</summary>
public sealed class PaletteItem
{
	public PaletteItem(string group, string title, string detail, string icon, string shortcut, Action run, string keywords = null)
	{
		Group = group;
		Title = title;
		Detail = detail;
		Icon = icon;
		Shortcut = shortcut;
		Run = run;
		Keywords = keywords;
	}

	/// <summary>"Recent", "Actions on" an address, "Structures", "Pages" or "Commands": shown as a heading above the first item of each group.</summary>
	public string Group { get; }

	public string Title { get; }

	/// <summary>A second line (the owner and city for a structure); may be null.</summary>
	public string Detail { get; }

	public string Icon { get; }

	/// <summary>"⌘N" and the like, shown on the right; may be null.</summary>
	public string Shortcut { get; }

	/// <summary>Other words it is found by (for a structure: its parcel and record numbers).</summary>
	public string Keywords { get; }

	public Action Run { get; }

	/// <summary>Set for the first item of a group, so the list shows the group's heading above it.</summary>
	public bool IsFirstInGroup { get; set; }

	/// <summary>The same line under another heading (a recent command, shown in Recent as well as in Commands).</summary>
	public PaletteItem InGroup(string group) => new PaletteItem(group, Title, Detail, Icon, Shortcut, Run, Keywords);

	public bool HasDetail => !string.IsNullOrEmpty(Detail);

	public bool HasShortcut => !string.IsNullOrEmpty(Shortcut);

	/// <summary>What VoiceOver reads for the line.</summary>
	public string AccessibleName => HasDetail ? $"{Title}, {Detail}" : Title;

	/// <summary>
	/// How well the search fits (see <see cref="FuzzyMatch"/>): the title counts fully; the detail and keywords count by
	/// half and only where a word starts (a loose match in a long keyword list would find nearly everything). 0 is no match.
	/// </summary>
	public int Rank(string query)
	{
		int other = FuzzyMatch.Score(query, Detail + " " + Keywords);
		return Math.Max(FuzzyMatch.Score(query, Title), other >= FuzzyMatch.WordStart ? other / 2 : 0);
	}

	private string _text;

	/// <summary>True when every word of <paramref name="words"/> appears in the title, detail or keywords.</summary>
	public bool Matches(IReadOnlyList<string> words)
	{
		if (words.Count == 0)
		{
			return true;
		}
		_text ??= (Title + " " + Detail + " " + Keywords).ToLowerInvariant();
		for (int i = 0; i < words.Count; i++)
		{
			if (!_text.Contains(words[i], StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}
}

/// <summary>
/// The ⌘K command palette: type to find a structure (by address, owner, parcel, city or record number), a page or a
/// command, then Return to go there. ↑ and ↓ move through the results; Esc closes it.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
	/// <summary>How many structures are listed at most (the rest are reached by typing more).</summary>
	public const int MaxStructures = 8;

	/// <summary>How many user guide sections are listed at most.</summary>
	public const int MaxHelp = 5;

	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private List<PaletteItem> _structures = new();
	private List<PaletteItem> _recent = new();
	private List<PaletteItem> _actions = new();

	public CommandPaletteViewModel(AppServices app, MainViewModel main)
	{
		_app = app;
		_main = main;
	}

	[ObservableProperty]
	public partial bool IsOpen { get; private set; }

	[ObservableProperty]
	public partial string Query { get; set; } = "";

	public RangeObservableCollection<PaletteItem> Results { get; } = new();

	[ObservableProperty]
	public partial PaletteItem Selected { get; set; }

	[ObservableProperty]
	public partial bool IsEmpty { get; private set; }

	/// <summary>Raised when the palette opens, so the window can put the cursor in its search box.</summary>
	public event Action Opened;

	partial void OnQueryChanged(string value) => Refresh();

	/// <summary>⌘K: opens the palette with an empty search.</summary>
	[RelayCommand]
	public void Open()
	{
		LoadStructures();
		Query = "";
		Refresh();
		IsOpen = true;
		Opened?.Invoke();
	}

	[RelayCommand]
	public void Close() => IsOpen = false;

	/// <summary>Return (or a click): closes the palette and does what the line is for.</summary>
	[RelayCommand]
	public void Run(PaletteItem item)
	{
		item ??= Selected;
		if (item == null)
		{
			return;
		}
		Close();
		item.Run();
	}

	/// <summary>↑ or ↓: the previous or next line, wrapping around.</summary>
	public void Move(int by)
	{
		if (Results.Count == 0)
		{
			return;
		}
		int at = Selected == null ? -1 : Results.IndexOf(Selected);
		int next = ((at + by) % Results.Count + Results.Count) % Results.Count;
		Selected = Results[next];
	}

	/// <summary>
	/// Lists what matches the search: up to <see cref="MaxStructures"/> structures, then pages, then commands. With nothing
	/// typed, the structures opened recently come first (Recent).
	/// </summary>
	private void Refresh()
	{
		List<string> words = (Query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
		List<PaletteItem> list = new();
		if (words.Count > 0)
		{
			List<PaletteItem> matches = _structures.Where(s => s.Matches(words)).Take(MaxStructures + 1).ToList();
			list.AddRange(matches.Take(MaxStructures));
			if (matches.Count > MaxStructures)
			{
				// More than fit here: the list searches for the same words (it matches a little differently, so no count is promised).
				string query = Query.Trim();
				list.Add(new PaletteItem("Structures", "See All in Structures", $"Search the list for “{query}”", "Search", null, () =>
				{
					_main.ShowCommand.Execute(ViewModels.Page.Structures);
					_main.Structures.Search = query;
				}));
			}
		}
		else
		{
			list.AddRange(_recent);
			List<PaletteItem> commands = Commands().ToList();
			list.AddRange(_app.Settings.RecentCommands.Select(t => commands.FirstOrDefault(c => c.Title == t)).Where(c => c != null).Select(c => c.InGroup("Recent")));
		}
		list.AddRange(_actions.Where(a => a.Matches(words)));
		string typed = (Query ?? "").Trim();
		if (words.Count > 0)
		{
			// Pages, events and tags in one list, then Settings, Commands and Help, each best match first.
			list.AddRange(Ranked(Pages().Concat(EventPages()).Concat(TagPages()), typed));
			list.AddRange(Ranked(SettingsPages(), typed));
			list.AddRange(Ranked(Commands(), typed));
			list.AddRange(Ranked(HelpPages(), typed).Take(MaxHelp));
		}
		else
		{
			list.AddRange(Pages());
			list.AddRange(Commands());
		}
		string group = null;
		foreach (PaletteItem item in list)
		{
			item.IsFirstInGroup = item.Group != group;
			group = item.Group;
		}
		Results.ReplaceAll(list);
		Selected = Results.FirstOrDefault();
		IsEmpty = Results.Count == 0;
	}

	/// <summary>The items that fit the search, best first (items that tie keep their order).</summary>
	private static IEnumerable<PaletteItem> Ranked(IEnumerable<PaletteItem> items, string query) =>
		items.Select(i => (Item: i, Rank: i.Rank(query))).Where(x => x.Rank > 0).OrderByDescending(x => x.Rank).Select(x => x.Item);

	/// <summary>Reads the structures to search, and the recent ones (each structure's latest assessment) for the Recent group.</summary>
	private void LoadStructures()
	{
		try
		{
			List<StructureSummary> all = _app.Store.ListStructures().OrderByDescending(s => s.LastUpdate).ToList();
			_structures = all.Select(s => Item("Structures", s)).ToList();
			Dictionary<Guid, StructureSummary> latest = new();
			foreach (StructureSummary s in all)
			{
				latest.TryAdd(s.PropertyID, s);
			}
			_recent = _main.RecentStructureIds.Where(latest.ContainsKey).Select(id => Item("Recent", latest[id])).ToList();
			_actions = _main.CurrentStructureId is Guid current && latest.TryGetValue(current, out StructureSummary chosen) ? Actions(chosen) : new List<PaletteItem>();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't list structures for the command palette", ex);
			_structures = new List<PaletteItem>();
			_recent = new List<PaletteItem>();
			_actions = new List<PaletteItem>();
		}
	}

	/// <summary>What the row menus offer for a structure (Open, Case File, Pin or Unpin), under its address.</summary>
	private List<PaletteItem> Actions(StructureSummary s)
	{
		string group = "Actions on " + (string.IsNullOrWhiteSpace(s.Address) ? "(No address)" : s.Address.Trim());
		bool pinned = _main.IsPinned(s.PropertyID);
		return new List<PaletteItem>
		{
			new PaletteItem(group, "Open", null, "Structures", null, () => _main.OpenStructure(s), "edit assessment"),
			new PaletteItem(group, "Show Case File", null, "Clipboard", null, () => _main.ShowCaseFile(s.PropertyID), "history timeline record letters appeals documents"),
			new PaletteItem(group, pinned ? "Unpin" : "Pin", null, "Pin", null, () => _main.SetPinned(s.PropertyID, !pinned), "sidebar"),
		};
	}

	private PaletteItem Item(string group, StructureSummary s) =>
		new PaletteItem(group, string.IsNullOrWhiteSpace(s.Address) ? "(No address)" : s.Address.Trim(),
			string.Join(" · ", new[] { s.Owner, s.City }.Where(x => !string.IsNullOrWhiteSpace(x))),
			s.StructureTypeID == 2 ? "NonResidential" : "Structures", null, () => _main.OpenStructure(s),
			string.Join(" ", s.ParcelNumber, s.ExternalId, s.ZipCode, s.NFIPCommunityName));

	private IEnumerable<PaletteItem> Pages() =>
		_main.SidebarItems.Select(n => new PaletteItem("Pages", n.Title, null, n.Icon, n.Shortcut, () => _main.ShowCommand.Execute(n.Page), "go page"));

	/// <summary>Each Settings category, found by its name ("phone form") or by "settings"; only once something is typed.</summary>
	private IEnumerable<PaletteItem> SettingsPages() =>
		_main.Settings.Categories.Select(c => new PaletteItem("Settings", c.Title, "Settings", c.Icon, null, () =>
		{
			_main.ShowCommand.Execute(ViewModels.Page.Settings);
			_main.Settings.Show(c.Category);
		}, "settings preferences " + c.Keywords));

	/// <summary>Each section of the user guide, found by its heading; opens the guide at that section.</summary>
	private IEnumerable<PaletteItem> HelpPages() =>
		UserGuide.Sections.Select(g => new PaletteItem("Help", g.Title, "User guide", "Help", null, () => _main.ShowUserGuideSection(g)));

	/// <summary>Each event, to choose it in the sidebar ("september flood"); only once something is typed.</summary>
	private IEnumerable<PaletteItem> EventPages() =>
		_main.Events.Events.Select(e => new PaletteItem("Pages", e.Name, "Event", "Event", null, () => _main.Events.ChooseCommand.Execute(e), "event show only"));

	/// <summary>Each tag, as "Tag: Revisit", to show the structures with it ("revisit", "tag"); only once something is typed.</summary>
	private IEnumerable<PaletteItem> TagPages() =>
		_main.Structures.AllTags.Select(t => new PaletteItem("Pages", "Tag: " + t.Name, "Tag", "Filter", null, () => _main.ShowTag(t.Id), "tag tags label"));

	private IEnumerable<PaletteItem> Commands()
	{
		PaletteItem Command(string title, string icon, ICommand command, object parameter = null, string keywords = null) =>
			new PaletteItem("Commands", title, null, icon, ShortcutTable.KeysFor(title), () =>
			{
				if (command.CanExecute(parameter))
				{
					_app.Settings.AddRecentCommand(title);
					_app.Settings.Save();
					command.Execute(parameter);
				}
			}, keywords);

		SettingsViewModel settings = _main.Settings;
		yield return Command("New residential structure", "Plus", _main.Structures.NewStructureCommand, "1", "add assessment house");
		yield return Command("New non-residential structure", "Plus", _main.Structures.NewStructureCommand, "2", "add assessment business commercial");
		yield return Command("Print or make a report of the page showing", "Report", _main.PrintPageCommand, keywords: "pdf");
		yield return Command("Back", "ArrowLeft", _main.GoBackCommand, keywords: "previous page history");
		yield return Command("Forward", "ArrowRight", _main.GoForwardCommand, keywords: "next page history");
		yield return Command("Import inspections or parcels…", "Import", _main.OpenSourceImportCommand, keywords: "csv excel accela");
		yield return Command("Import SDE data…", "Import", _main.ImportExport.ChooseSdeFolderCommand, keywords: "fema");
		yield return Command("Export all to SDE…", "Export", _main.ImportExport.ExportAllCommand, keywords: "fema");
		yield return Command("Search and replace…", "Search", _main.Structures.SearchReplaceCommand, keywords: "find");
		yield return Command("Set a field on checked structures…", "Edit", _main.Structures.BulkEditCommand, keywords: "bulk");
		yield return Command("Activity…", "History", _main.ShowActivityCommand, keywords: "history batch revert undo bulk import");
		yield return Command("Set event for checked structures…", "Event", _main.Structures.SetEventCommand, keywords: "disaster");
		yield return Command("Assign checked structures to a team…", "Assignments", _main.Structures.AssignToTeamCommand, keywords: "field route crew");
		yield return Command("Manage tags…", "Filter", _main.Structures.ManageTagsCommand, keywords: "label rename colour color");
		yield return Command("Export this list to CSV…", "Export", _main.Structures.ExportListToCsvCommand, keywords: "spreadsheet table");
		yield return Command("Export this list to Excel…", "Export", _main.Structures.ExportListToExcelCommand, keywords: "spreadsheet table xlsx");
		yield return Command("New team…", "Assignments", _main.Assignments.NewTeamCommand, keywords: "field crew");
		yield return Command("Add agenda dates to Calendar…", "Agenda", _main.Agenda.AddToCalendarCommand, keywords: "ics deadlines calendar export");
		yield return Command("Make a web map…", "Globe", _main.Structures.WebMapCommand, keywords: "share public leaflet html");
		yield return Command("Check in a work package…", "Download", _main.ImportExport.CheckInCommand, keywords: "sdework field back");
		yield return Command("Open a work package…", "Download", _main.OpenWorkPackageCommand, keywords: "sdework field offline");
		yield return Command("Work package for the field…", "Upload", _main.Structures.WorkPackageCommand, keywords: "check out offline sdework");
		yield return Command("New event…", "Event", _main.NewEventCommand, keywords: "disaster flood dr");
		yield return Command("Manage events…", "Event", _main.ManageEventsCommand, keywords: "disaster rename delete");
		yield return Command("Archive event…", "Event", _main.ArchiveEventCommand, keywords: "disaster save copy database close out");
		yield return Command("Open database…", "FolderOpen", settings.OpenDatabaseCommand);
		yield return Command("New database…", "Database", settings.NewDatabaseCommand);
		yield return Command("Move or copy database…", "Copy", _main.DatabaseSwitcher.MoveOrCopyCommand, keywords: "backup");
		yield return Command("Show database in Finder", "Folder", settings.RevealDatabaseCommand);
		yield return Command("Check database", "History", _main.CheckDatabaseCommand, keywords: "integrity damaged corrupt repair");
		yield return Command("Restore from backup…", "History", _main.RestoreBackupCommand, keywords: "backups");
		yield return Command("Keyboard shortcuts", "Keyboard", _main.ShowShortcutsCommand);
		yield return Command("SDE help", "Help", _main.ShowHelpCommand);
		yield return Command("FEMA SDE user manual", "Report", _main.OpenManualCommand);
		yield return Command("Setup checklist", "Info", _main.ShowSetupChecklistCommand, keywords: "walkthrough welcome first run");
		yield return Command("Open sample database", "Database", _main.OpenSampleDatabaseCommand, keywords: "practice");
		yield return Command("Show log folder", "Folder", _main.ShowLogsCommand, keywords: "logs problem");
		yield return Command("Report a problem", "Folder", _main.ReportProblemCommand, keywords: "bug issue github support");
		yield return Command("Export diagnostics", "Folder", _main.ExportDiagnosticsCommand, keywords: "logs problem report support zip");
	}
}
