using System.Text.Json;
using System.Text.Json.Serialization;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>File pickers, confirmations and Finder actions, implemented by the main window.</summary>
public interface IDialogs
{
	Task<IReadOnlyList<string>> PickFilesAsync(string title, bool multiple, string filterName, params string[] patterns);

	Task<string> PickFolderAsync(string title);

	Task<string> SaveFileAsync(string title, string suggestedName, string filterName, string extension);

	Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false);

	void Notify(string title, string message, bool isError = false);

	/// <summary>
	/// A message with one action, such as "Undo", which runs <paramref name="action"/>. The window shows it as a toast
	/// with a button; where there are no toasts (the tests' dialogs) it is an ordinary <see cref="Notify(string, string, bool)"/>.
	/// </summary>
	void Notify(string title, string message, string actionText, Action action, bool isError = false) => Notify(title, message, isError);

	/// <summary>Opens a file with its default app (e.g. a PDF in Preview).</summary>
	void Open(string path);

	/// <summary>True where a PDF can be shown inside the app (a native web view); false in the tests unless they say so.</summary>
	bool CanPreviewPdf => false;

	/// <summary>Shows a file or folder in Finder.</summary>
	void Reveal(string path);

	/// <summary>Puts text on the clipboard (for setup commands to paste elsewhere). The tests' dialogs keep it instead.</summary>
	Task CopyTextAsync(string text) => Task.CompletedTask;
}

/// <summary>When a database's backups were last copied to the second folder, and since when the folder hasn't been there.</summary>
public sealed class SecondBackupState
{
	public DateTime? LastCopied { get; set; }

	public DateTime? UnavailableSince { get; set; }
}

/// <summary>Remembered between launches (~/Library/Application Support/SDE/app-settings.json).</summary>
public sealed class AppSettings
{
	public string DatabasePath { get; set; }

	public string LastExportFolder { get; set; }

	/// <summary>The import profile used last (its name), picked again for the next file with the same record ID column.</summary>
	public string LastImportProfile { get; set; }

	/// <summary>v1.5's name for <see cref="LastImportProfile"/>: read from an old settings file, never written.</summary>
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string LastAccelaProfile
	{
		get => null;
		set => LastImportProfile ??= value;
	}

	/// <summary>The name written in edit history for changes made in this app. Defaults to the Mac account's full name.</summary>
	public string YourName { get; set; }

	/// <summary>The sidebar sections folded shut (by title, such as "Tags"); the rest are open.</summary>
	public List<string> CollapsedSidebarSections { get; set; } = new();

	/// <summary>The sidebar pages hidden on this Mac (Page names, such as "Agenda"). They stay in the View menu and the command palette.</summary>
	public List<string> HiddenPages { get; set; } = new();

	/// <summary>Databases opened recently, newest first (File, then Open Recent).</summary>
	public List<string> RecentDatabases { get; set; } = new();

	/// <summary>The main window's position and size when it was last closed (null = centred, default size).</summary>
	public WindowPlacement Window { get; set; }

	/// <summary>SDE has launched before: What's New reads it to tell a new install from an update (the setup checklist does not).</summary>
	public bool SeenWalkthrough { get; set; }

	/// <summary>
	/// The version whose What's New was last shown or recorded (such as "3.5.0"). When the running version differs, What's
	/// New opens once at launch; a brand-new install records its version without showing it (the setup checklist shows instead).
	/// </summary>
	public string LastSeenVersion { get; set; }

	/// <summary>USGS's high-water mark service (STN), when it moves; null uses <see cref="Sde.Interop.Online.StnClient.DefaultBaseUrl"/>.</summary>
	public string UsgsStnUrl { get; set; }

	/// <summary>Settings, Online services: allow looking up the NGVD 29 to NAVD 88 offset with NOAA's VDatum (sends only coordinates). Off until turned on.</summary>
	public bool UseVdatum { get; set; }

	/// <summary>Settings, Phone form: serve it over HTTPS, with a certificate authority made on this Mac that each phone installs once. Off until turned on.</summary>
	public bool PhoneHttps { get; set; }

	/// <summary>The port the phone form used last, tried again at the next start so the address phones bookmark stays the same (0 = none yet).</summary>
	public int PhonePort { get; set; }

	/// <summary>Settings, Appearance: "Light", "Dark", or null to match the Mac.</summary>
	public string Theme { get; set; }

	/// <summary>Settings, Appearance: buttons, selection and links take the Mac's accent colour instead of SDE's water blue.</summary>
	public bool UseMacAccent { get; set; }

	/// <summary>Settings, Appearance: the tighter sizes (22 px controls, 24 px rows) instead of the roomier default. Read at launch.</summary>
	public bool CompactDensity { get; set; }

	/// <summary>
	/// Settings, Appearance: the text size, "Larger" or "Largest" (null = not chosen yet, so <see cref="LargerText"/> decides).
	/// Read it through <see cref="TextSize"/>.
	/// </summary>
	public string TextSizeName { get; set; }

	/// <summary>
	/// Still written (true for Larger and Largest) so the previous release, which only knows this switch, keeps larger
	/// text; and still read, so a file from that release with it on opens as Larger.
	/// </summary>
	public bool LargerText { get; set; }

	/// <summary>The text size in use: the saved choice, else Larger when the old switch was on.</summary>
	[JsonIgnore]
	public TextSize TextSize
	{
		get => Enum.TryParse(TextSizeName, out TextSize size) && Enum.IsDefined(size) ? size : LargerText ? TextSize.Larger : TextSize.Default;
		set
		{
			TextSizeName = value.ToString();
			LargerText = value != TextSize.Default;
		}
	}

	/// <summary>Settings, Appearance: stronger borders and text even while the Mac's own Increase Contrast is off.</summary>
	public bool IncreaseContrast { get; set; }

	/// <summary>True once the user turns off More ▸ Interactive Map: the Map page draws with the Classic engine from then on.</summary>
	public bool UseClassicMap { get; set; }

	/// <summary>The folder chosen for automatic backups (Settings, Backups), such as another disk; null keeps them beside each database.</summary>
	public string BackupFolder { get; set; }

	/// <summary>
	/// A second folder every backup is also copied to (an external disk or a cloud folder), on this Mac only, so it is
	/// here and not in the database. Null for none.
	/// </summary>
	public string SecondBackupFolder { get; set; }

	/// <summary>How the copies to the second folder are going, for each database (keyed by its ID).</summary>
	public Dictionary<string, SecondBackupState> SecondBackups { get; set; } = new();

	/// <summary>When the old backups were last re-checked, and what was found (Settings, Backups). Checks run at most once a day.</summary>
	public DateTime? LastBackupCheck { get; set; }

	public string LastBackupCheckResult { get; set; }

	/// <summary>Settings, This Mac: how many automatic backups of each database are kept (the oldest go after each new one).</summary>
	public int BackupsToKeep { get; set; } = BackupService.DefaultKeep;

	/// <summary>The window's layout: the sidebar's and inspector's widths and whether they show, and tables' column widths (null = the defaults).</summary>
	public LayoutState Layout { get; set; }

	/// <summary>
	/// The structures opened most recently, newest first, for each database (keyed by the database's path): the ⌘K
	/// palette's Recent group. At most <see cref="MaxRecentStructures"/> for each and <see cref="MaxRecentStructureDatabases"/> databases.
	/// </summary>
	public Dictionary<string, List<Guid>> RecentStructures { get; set; } = new();

	/// <summary>The commands run most recently from the ⌘K palette (by title), newest first: its Recent group when nothing is typed.</summary>
	public List<string> RecentCommands { get; set; } = new();

	public const int MaxRecentCommands = 5;

	/// <summary>Puts a palette command first in <see cref="RecentCommands"/>, keeping at most <see cref="MaxRecentCommands"/>.</summary>
	public void AddRecentCommand(string title)
	{
		RecentCommands ??= new List<string>();
		RecentCommands.Remove(title);
		RecentCommands.Insert(0, title);
		if (RecentCommands.Count > MaxRecentCommands)
		{
			RecentCommands.RemoveRange(MaxRecentCommands, RecentCommands.Count - MaxRecentCommands);
		}
	}

	public const int MaxRecent = 8;

	public const int MaxRecentStructures = 10;

	public const int MaxRecentStructureDatabases = 20;

	/// <summary>The structures opened most recently in the database at <paramref name="databasePath"/>, newest first.</summary>
	public IReadOnlyList<Guid> RecentStructuresIn(string databasePath) =>
		databasePath != null && RecentStructures != null && RecentStructures.TryGetValue(databasePath, out List<Guid> ids) && ids != null ? ids : Array.Empty<Guid>();

	/// <summary>
	/// Puts a structure first in its database's recent list, keeping at most <see cref="MaxRecentStructures"/>. When more
	/// than <see cref="MaxRecentStructureDatabases"/> databases have lists, those not in File, then Open Recent go first.
	/// </summary>
	public void AddRecentStructure(string databasePath, Guid propertyId)
	{
		if (string.IsNullOrEmpty(databasePath) || propertyId == Guid.Empty)
		{
			return;
		}
		RecentStructures ??= new Dictionary<string, List<Guid>>();
		List<Guid> ids = RecentStructures.TryGetValue(databasePath, out List<Guid> found) && found != null ? found : new List<Guid>();
		ids.Remove(propertyId);
		ids.Insert(0, propertyId);
		if (ids.Count > MaxRecentStructures)
		{
			ids.RemoveRange(MaxRecentStructures, ids.Count - MaxRecentStructures);
		}
		RecentStructures[databasePath] = ids;
		while (RecentStructures.Count > MaxRecentStructureDatabases)
		{
			string drop = RecentStructures.Keys.Where(k => k != databasePath)
				.OrderBy(k => RecentDatabases?.Contains(k) == true ? 1 : 0).First();
			RecentStructures.Remove(drop);
		}
	}

	/// <summary>
	/// Where each database was left (keyed by its path): the page and the structure chosen in the list, shown again when
	/// it next opens. At most <see cref="MaxRecentStructureDatabases"/>, as for recent structures.
	/// </summary>
	public Dictionary<string, PlaceState> Places { get; set; } = new();

	/// <summary>Remembers where a database was left, dropping the places of databases no longer in Open Recent when there are too many.</summary>
	public void SetPlace(string databasePath, PlaceState place)
	{
		if (string.IsNullOrEmpty(databasePath) || place == null)
		{
			return;
		}
		Places ??= new Dictionary<string, PlaceState>();
		Places[databasePath] = place;
		while (Places.Count > MaxRecentStructureDatabases)
		{
			Places.Remove(Places.Keys.Where(k => k != databasePath).OrderBy(k => RecentDatabases?.Contains(k) == true ? 1 : 0).First());
		}
	}

	/// <summary>The file these settings were read from (and are saved back to), so a save never lands in another session's folder.</summary>
	private string _path;

	/// <summary>
	/// ~/Library/Application Support/SDE/app-settings.json, or, when SDE_DATABASE chose the database (tests, training),
	/// a file beside that database, so a test or training session never changes the person's own settings.
	/// </summary>
	private static string FilePath => Environment.GetEnvironmentVariable("SDE_DATABASE") is string forced && forced.Length > 0
		? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(forced))!, "app-settings.json")
		: Path.Combine(Path.GetDirectoryName(SdeDatabase.DefaultPath)!, "app-settings.json");

	/// <summary>The folder the settings file is in (the phone form's certificate authority is kept beside it).</summary>
	[JsonIgnore]
	public string Folder => Path.GetDirectoryName(_path ?? FilePath)!;

	/// <summary>Keeps two saves in this app from writing the temporary file at the same time.</summary>
	private static readonly object SaveGate = new object();

	/// <summary>The remembered settings (see <see cref="Load(string)"/>).</summary>
	public static AppSettings Load() => Load(FilePath);

	/// <summary>
	/// Reads the settings at <paramref name="path"/>. When that file is missing, cut short or can't be read, the copy
	/// kept by the last save (the same name with ".bak" added) is read instead, and failing that the defaults are used.
	/// </summary>
	public static AppSettings Load(string path)
	{
		AppSettings settings = Read(path);
		SettingsSource source = SettingsSource.File;
		if (settings == null)
		{
			// A missing file with no ".bak" is a first run, not a fallback.
			bool existed = File.Exists(path);
			settings = Read(path + ".bak");
			source = settings != null ? SettingsSource.BackupCopy : existed ? SettingsSource.Defaults : SettingsSource.File;
			settings ??= new AppSettings();
		}
		settings._path = path;
		settings.Source = source;
		return settings;
	}

	/// <summary>Where these settings were read from. Not saved.</summary>
	[JsonIgnore]
	public SettingsSource Source { get; private set; }

	/// <summary>A notice for the person when the settings file couldn't be read (see <see cref="Source"/>), or null when it could.</summary>
	[JsonIgnore]
	public string FallbackNotice => Source switch
	{
		SettingsSource.BackupCopy => "SDE couldn't read its settings file, so it used the copy from the last save. Check that your recent databases and options are as you left them.",
		SettingsSource.Defaults => "SDE couldn't read its settings file, so it started with the defaults. Check your database, your name for edit history and your options in Settings.",
		_ => null,
	};

	/// <summary>The marker file that says a session is running; see <see cref="BeginSession"/>.</summary>
	private string SessionMarker => (_path ?? FilePath) + ".running";

	/// <summary>
	/// Marks this session as running. Returns true when the marker was already there, which means the last session never
	/// reached a clean quit (it crashed, was force quit or lost power). <see cref="EndSession"/> removes it on quitting.
	/// </summary>
	public bool BeginSession()
	{
		bool crashed = File.Exists(SessionMarker);
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(SessionMarker)!);
			File.WriteAllText(SessionMarker, DateTimeOffset.Now.ToString("o"));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't mark the session as running", ex);
		}
		return crashed;
	}

	/// <summary>A clean quit: removes the running marker.</summary>
	public void EndSession()
	{
		try
		{
			File.Delete(SessionMarker);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't clear the running marker", ex);
		}
	}

	/// <summary>The settings in one file, or null when it is missing, cut short or can't be read.</summary>
	private static AppSettings Read(string path)
	{
		try
		{
			return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) : null;
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>Remembers the settings in the file they were read from (see <see cref="Save(string)"/>).</summary>
	public void Save() => Save(_path ?? FilePath);

	/// <summary>
	/// Writes the settings to a temporary file in the same folder, then moves it over <paramref name="path"/> in one
	/// step, so a crash or a full disk never leaves a half-written settings file. The previous file is kept with ".bak"
	/// added to its name, for <see cref="Load(string)"/> to fall back to.
	/// </summary>
	public void Save(string path)
	{
		byte[] json = JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
		lock (SaveGate)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			string temp = path + ".tmp";
			try
			{
				using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
				{
					stream.Write(json);
					stream.Flush(flushToDisk: true);
				}
				if (File.Exists(path))
				{
					File.Replace(temp, path, path + ".bak");
				}
				else
				{
					File.Move(temp, path);
				}
			}
			finally
			{
				// Gone already when the save worked; a save that failed part-way leaves nothing behind.
				File.Delete(temp);
			}
		}
	}
}

/// <summary>Which file the app settings came from at launch.</summary>
public enum SettingsSource
{
	/// <summary>The settings file itself (or none yet: a first run).</summary>
	File,
	/// <summary>The settings file was unreadable, so the copy kept by the last save was used.</summary>
	BackupCopy,
	/// <summary>The settings file was unreadable and there was no copy, so the defaults were used.</summary>
	Defaults,
}

/// <summary>
/// How the window was laid out: the sidebar and the inspector (shown or hidden, and their widths; 0 means the default
/// width) and the column widths of each table that keeps them, by the table's name and then the column's key ("Owner")
/// in DataGridLength form ("140" pixels, "1.5*" a share of the rest).
/// </summary>
public sealed class LayoutState
{
	public bool SidebarVisible { get; set; } = true;

	public double SidebarWidth { get; set; }

	public bool InspectorVisible { get; set; } = true;

	public double InspectorWidth { get; set; }

	public Dictionary<string, Dictionary<string, string>> ColumnWidths { get; set; } = new();

	/// <summary>Each table's sort: "+Key" ascending or "-Key" descending.</summary>
	public Dictionary<string, string> Sorts { get; set; } = new();
}

/// <summary>Where a database was left: a sidebar page ("Review") and the structure chosen in the list.</summary>
public sealed class PlaceState
{
	public string Page { get; set; }

	public Guid? PropertyId { get; set; }
}

/// <summary>Where the main window was.</summary>
public sealed class WindowPlacement
{
	public int X { get; set; }

	public int Y { get; set; }

	public double Width { get; set; }

	public double Height { get; set; }

	public bool Maximized { get; set; }
}

/// <summary>The open database and app-wide services.</summary>
public sealed class AppServices
{
	/// <summary>The last value entered for each editor field (by <see cref="Fields.FieldViewModel.HelpKey"/>) since the database opened, for Repeat.</summary>
	public Dictionary<string, object> LastEntered { get; } = new();

	public AppServices(IDialogs dialogs)
	{
		Dialogs = dialogs;
		Sheets = new SheetHost();
		Errors = new ErrorPresenter(Sheets)
		{
			CopyText = async text =>
			{
				await dialogs.CopyTextAsync(text);
				dialogs.Notify("Copied", "The error details are on the clipboard.");
			},
		};
		Jobs = new JobRunner(Errors, dialogs.Reveal);
		Writes = new AssessmentWriteCoordinator(this);
		ListUndo = new ListUndo(this);
		Changes = new ExternalChangeMonitor(this);
		Quality = new QualityMonitor(this);
		PhoneForm = new PhoneFormService(this);
		Manual = new ManualService(dialogs);
		Settings = AppSettings.Load();
		// Marks kept with the chosen event (in the Depth tool) are offered on the map once it is chosen.
		Scope.Changed += () =>
		{
			if (Store != null)
			{
				HighWaterMarks.LoadStored(Store, Scope.EventId);
			}
		};
		// SDE_DATABASE=/path/x.sqlite opens a specific database without changing the remembered one (testing, training).
		string forced = Environment.GetEnvironmentVariable("SDE_DATABASE");
		if (!string.IsNullOrEmpty(forced))
		{
			Store = new SdeStore(SdeDatabase.OpenOrCreate(forced));
			StartWatching(Store);
			IsSample = Store.GetSetting<bool>(SampleDatabase.SettingKey);
			Tidy(Store);
			Store.UserName = UserName; Store.AppVersion = AppVersion.Running;
			Scope.Restore(Store);
			HighWaterMarks.LoadStored(Store, Scope.EventId);
			// Keep everything a test or training session writes next to its database.
			ImportProfiles = new ImportProfiles(Path.Combine(Path.GetDirectoryName(Store.Database.FilePath)!, ImportProfiles.FolderName));
			DepthTables = new DepthTables(Path.Combine(Path.GetDirectoryName(Store.Database.FilePath)!, DepthTables.FolderName));
			return;
		}
		ImportProfiles = new ImportProfiles(Path.Combine(Path.GetDirectoryName(SdeDatabase.DefaultPath)!, ImportProfiles.FolderName));
		DepthTables = new DepthTables(Path.Combine(Path.GetDirectoryName(SdeDatabase.DefaultPath)!, DepthTables.FolderName));
		Open(Settings.DatabasePath is string p && File.Exists(p) ? p : SdeDatabase.DefaultPath);
	}

	public IDialogs Dialogs { get; }

	/// <summary>
	/// SDE's program inside the app, which AI assistants run to reach the database (Settings › AI assistants). Tests set
	/// the installed path, so screenshots never show where the test runner lives.
	/// </summary>
	public string ProgramPath { get; set; } = Environment.ProcessPath;

	/// <summary>Panels shown over the window (see <see cref="SheetHost"/>).</summary>
	public SheetHost Sheets { get; }

	/// <summary>Shows and logs unexpected errors in plain English.</summary>
	public ErrorPresenter Errors { get; }

	/// <summary>Long tasks with progress and Stop.</summary>
	public JobRunner Jobs { get; }

	/// <summary>Changes to assessments made outside the editor.</summary>
	public AssessmentWriteCoordinator Writes { get; }

	/// <summary>The list actions Command-Z takes back (bulk edit, delete, merge, tag), for this session only.</summary>
	public ListUndo ListUndo { get; }

	/// <summary>Undo and redo for assessments.</summary>
	public UndoService Undo { get; } = new UndoService();

	/// <summary>The event chosen in the sidebar, which scopes the pages to its assessments.</summary>
	public EventScope Scope { get; } = new EventScope();

	/// <summary>Whether the Excel export, the lists and the reports leave out owner details.</summary>
	public ExportPrivacy ExportPrivacy => _exportPrivacy ??= new ExportPrivacy(() => Store);

	private ExportPrivacy _exportPrivacy;

	/// <summary>The quality checks, run in the background after changes (the sidebar's count of open findings).</summary>
	public QualityMonitor Quality { get; }

	/// <summary>The high-water marks loaded in the Depth tool this session, which the Map page can draw as a water surface.</summary>
	public SessionHighWaterMarks HighWaterMarks { get; } = new SessionHighWaterMarks();

	/// <summary>
	/// This app's lease on the open database: shared while it is open, to itself during a restore or a move, which are
	/// refused while another copy of SDE holds one (see <see cref="DatabaseLease"/>). Null where leases aren't available.
	/// </summary>
	public DatabaseLease Lease { get; private set; }

	/// <summary>Notices saves made to the open database by other programs (polled by <see cref="Changes"/>).</summary>
	public ChangeWatcher Watcher { get; private set; }

	/// <summary>This Mac's heartbeat for the open database, which another Mac sharing the folder can see (see <see cref="MacHeartbeat"/>).</summary>
	private MacHeartbeat _heartbeat;

	private Avalonia.Threading.DispatcherTimer _heartbeatTimer;

	/// <summary>Other Macs already warned about, as "database|machine", so each warning comes once.</summary>
	private readonly HashSet<string> _warnedMacs = new HashSet<string>();

	/// <summary>
	/// Before opening <paramref name="path"/> by choice: refuses while a task is running or waiting (see
	/// <see cref="CanSwitchDatabase"/>), and when another Mac has it open, asks whether to open it anyway. False means
	/// don't open it.
	/// </summary>
	public async Task<bool> ConfirmOpenAsync(string path)
	{
		if (!CanSwitchDatabase())
		{
			return false;
		}
		MacPresence other = MacHeartbeat.OtherMac(path);
		if (other == null)
		{
			return true;
		}
		bool open = await Dialogs.ConfirmAsync("Another Mac Has This Database Open", MacHeartbeat.Warning(other, DateTime.UtcNow), "Open Anyway");
		if (open)
		{
			_warnedMacs.Add(Path.GetFullPath(path) + "|" + other.MachineId);
		}
		return open;
	}

	/// <summary>
	/// False, after saying why, while a task is running or waiting: a task reads the open database when it starts, so
	/// switching under it would send its work to the wrong database.
	/// </summary>
	public bool CanSwitchDatabase(string then = "open the database again")
	{
		JobViewModel job = Jobs.Current ?? Jobs.Waiting.FirstOrDefault();
		if (job == null)
		{
			return true;
		}
		Dialogs.Notify("A Task Is Still Running", $"Wait for \"{job.Title}\" to finish, or stop it, then {then}.");
		return false;
	}

	private void BeatHeartbeat(bool background)
	{
		MacHeartbeat heartbeat = _heartbeat;
		if (heartbeat == null)
		{
			return;
		}
		if (!background)
		{
			WarnAbout(heartbeat, heartbeat.Beat());
			return;
		}
		// The write may wait on a slow share, so it stays off the window's thread.
		Task.Run(heartbeat.Beat).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() => WarnAbout(heartbeat, t.Result)), TaskContinuationOptions.OnlyOnRanToCompletion);
	}

	/// <summary>A notice, once for each other Mac, that it has the open database open too.</summary>
	private void WarnAbout(MacHeartbeat heartbeat, MacPresence other)
	{
		if (other == null || heartbeat != _heartbeat || !_warnedMacs.Add(Path.GetFullPath(Store.Database.FilePath) + "|" + other.MachineId))
		{
			return;
		}
		Dialogs.Notify("Another Mac Has This Database Open", MacHeartbeat.Warning(other, DateTime.UtcNow), isError: true);
	}

	private void OnHeartbeatTick(object sender, EventArgs e) => BeatHeartbeat(background: true);

	/// <summary>Tells the window about saves made by other programs while it is active.</summary>
	public ExternalChangeMonitor Changes { get; }

	/// <summary>
	/// Automatic backups of the open database. Off (null) when SDE_DATABASE chose the database, so tests and training
	/// sessions don't fill a folder with backups.
	/// </summary>
	public BackupService Backups { get; private set; }

	/// <summary>Completes when the automatic "opened today" backup has been written (or wasn't needed).</summary>
	public Task OpeningBackup { get; private set; } = Task.CompletedTask;

	public AppSettings Settings { get; }

	/// <summary>FEMA's SDE User Manual and where to read it.</summary>
	public ManualService Manual { get; }

	/// <summary>The open database is the practice one made by Help, then Open Sample Database.</summary>
	public bool IsSample { get; private set; }

	/// <summary>The database that was open when the sample was opened, which "Back to my database" returns to.</summary>
	public string SampleReturnPath { get; private set; }

	/// <summary>Where the sample database is made (a fresh copy each time it is opened).</summary>
	public string SampleFolder { get; set; } = Path.Combine(Path.GetDirectoryName(SdeDatabase.DefaultPath)!, SampleDatabase.FolderName);

	/// <summary>Where work packages are unpacked when opened on a field Mac (one folder per package). Tests use their own.</summary>
	public string WorkPackagesFolder { get; set; } = Path.Combine(Path.GetDirectoryName(SdeDatabase.DefaultPath)!, "Work packages");

	/// <summary>
	/// The setup checklist may open at launch, but never when SDE_DATABASE is set (tests and training sessions), so
	/// nothing unexpected covers the window.
	/// </summary>
	public bool IsLaunchChecklistAllowed => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SDE_DATABASE"));

	/// <summary>The phone form's web server (off until started in Settings).</summary>
	public PhoneFormService PhoneForm { get; }

	public SdeStore Store { get; private set; }

	/// <summary>Saved import profiles. Kept outside the database, so they carry over to a new database.</summary>
	public ImportProfiles ImportProfiles { get; }

	/// <summary>The community's depth-damage tables (files, like import profiles; SDE ships none).</summary>
	public DepthTables DepthTables { get; }

	/// <summary>Community profile export and import over the open database, the depth tables and the letter templates folder (made fresh each time: the database can change).</summary>
	public CommunityProfileService CommunityProfiles => new CommunityProfileService(Store, DepthTables, ViewModels.LetterTemplateLocation.Folder(this), () => Backups);

	/// <summary>
	/// The HTTP client the online look-ups (Census geocoder, FEMA flood map) use. Tests replace it with one whose
	/// handler answers from recorded files, so they never touch the network.
	/// </summary>
	public Func<HttpClient> HttpClientFactory { get; set; } = () => OnlineLookup.SharedClient.Value;

	/// <summary>
	/// The online look-up every part of the app uses (the editor's auto-fill, the bulk look-up, Check Online): it keeps
	/// each flood map answer as the structure's stored flood lookup, whether or not the values are applied.
	/// </summary>
	public OnlineLookup CreateOnlineLookup() => new OnlineLookup(HttpClientFactory(), Store);

	private readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), Sde.Interop.Online.VdatumOffset> _vdatumCache = new();

	/// <summary>A NOAA VDatum client that keeps its answers (by location, about 1 km) for the rest of this session.</summary>
	public Sde.Interop.Online.VdatumClient CreateVdatumClient() => new Sde.Interop.Online.VdatumClient(HttpClientFactory(), _vdatumCache);

	/// <summary>Raised after a different database was opened.</summary>
	public event Action DatabaseChanged;

	/// <summary>Raised just before another database replaces the open one (which is still <see cref="Store"/>).</summary>
	public event Action DatabaseClosing;

	/// <summary>Raised when structures were added, changed or removed (e.g. by an import), so lists can reload.</summary>
	public event Action DataChanged;

	/// <summary>Raised with the structure's ID when the editor saved one of its assessments (extra structure windows catch up).</summary>
	public event Action<Guid> EditorSaved;

	/// <summary>Opens (or creates) a database and makes it the one SDE opens next time. Throws if the file isn't an SDE database.</summary>
	public void Open(string path)
	{
		SdeStore store = new SdeStore(SdeDatabase.OpenOrCreate(path, BackUpBeforeUpgrade));
		Tidy(store);
		store.UserName = UserName; store.AppVersion = AppVersion.Running;
		string previous = Store?.Database.FilePath;
		bool previousWasSample = IsSample;
		if (Store != null)
		{
			DatabaseClosing?.Invoke();
			Optimize(Store.Database);
		}
		Store = store;
		ListUndo.Clear();
		LastEntered.Clear();
		Sde.Reports.ReportLogo.Image = store.GetReportLogo();
		Scope.Restore(store);
		StartWatching(store);
		IsSample = store.GetSetting<bool>(SampleDatabase.SettingKey);
		if (IsSample && !previousWasSample)
		{
			SampleReturnPath = previous;
		}
		// The sample is practice: no backups of it, and it isn't what SDE opens next time.
		Backups = IsSample ? null : NewBackupService(store.Database);
		BackupService backups = Backups;
		ScheduleRecheck(backups);
		OpeningBackup = backups == null ? Task.CompletedTask : Task.Run(() =>
		{
			try
			{
				if (backups.BackUpIfNoneToday()?.Problem is string problem)
				{
					WarnDamaged(problem);
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				AppLog.Write("Couldn't make the automatic backup", ex);
			}
		});
		if (!IsSample)
		{
			if (DatabaseFiles.SharedPlace(store.Database.FilePath) is string place)
			{
				Dialogs.Notify(
					place == "a network volume" ? "This Database Is on a Network Volume" : $"This Database Is in {place}",
					"Syncing or a network can damage a database while SDE has it open. Keep it in a folder on this Mac (File ▸ Move or Copy the Database…), and share with Import & Export or work packages.",
					isError: true);
			}
			Settings.DatabasePath = store.Database.FilePath;
			Settings.RecentDatabases.RemoveAll(p => string.Equals(p, store.Database.FilePath, StringComparison.Ordinal));
			Settings.RecentDatabases.Insert(0, store.Database.FilePath);
			if (Settings.RecentDatabases.Count > AppSettings.MaxRecent)
			{
				Settings.RecentDatabases.RemoveRange(AppSettings.MaxRecent, Settings.RecentDatabases.Count - AppSettings.MaxRecent);
			}
			Settings.Save();
		}
		Undo.Clear();
		HighWaterMarks.Clear();
		HighWaterMarks.LoadStored(store, Scope.EventId);
		ExportPrivacy.Refresh();
		DatabaseChanged?.Invoke();
	}

	/// <summary>The name for edit history: <see cref="AppSettings.YourName"/>, or the account's full name.</summary>
	public string UserName => string.IsNullOrWhiteSpace(Settings.YourName) ? AccountName.Value : Settings.YourName.Trim();

	/// <summary>Changes the name used in edit history from now on.</summary>
	public void SetYourName(string name)
	{
		Settings.YourName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
		Settings.Save();
		Store.UserName = UserName; Store.AppVersion = AppVersion.Running;
	}

	/// <summary>The Mac account's full name ("id -F"), or the short user name elsewhere.</summary>
	public static readonly Lazy<string> AccountName = new Lazy<string>(() =>
	{
		if (OperatingSystem.IsMacOS())
		{
			try
			{
				System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/id") { RedirectStandardOutput = true, UseShellExecute = false };
				psi.ArgumentList.Add("-F");
				using System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi);
				string full = p?.StandardOutput.ReadToEnd().Trim();
				p?.WaitForExit(2000);
				if (!string.IsNullOrWhiteSpace(full))
				{
					return full;
				}
			}
			catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
			{
			}
		}
		return Environment.UserName;
	});

	/// <summary>
	/// Backs up a database that opening is about to upgrade for this version, so an upgrade that goes wrong can be undone
	/// from Restore. When the backup fails, that is said and logged and the upgrade goes ahead: it runs in one
	/// transaction, so it can't stop half done, and refusing would leave the database unopenable here.
	/// </summary>
	private void BackUpBeforeUpgrade(SdeDatabase db)
	{
		try
		{
			NewBackupService(db).BackUp(BackupService.BeforeUpgradeReason);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
		{
			AppLog.Write("Couldn't back up before upgrading " + db.FilePath + ": " + ex);
			Dialogs.Notify("No Backup Before Updating", $"SDE couldn't back up {Path.GetFileName(db.FilePath)} before updating it for this version ({ex.Message}). The update went ahead.", isError: true);
		}
	}

	/// <summary>
	/// The chosen backups folder, or null (beside the database) when none is chosen or it isn't there now, such as a
	/// disk that isn't plugged in, which is said once so backups don't quietly stop.
	/// </summary>
	private string AvailableBackupFolder()
	{
		string chosen = Settings.BackupFolder;
		if (string.IsNullOrEmpty(chosen) || Directory.Exists(chosen))
		{
			return chosen;
		}
		AppLog.Write("The backups folder isn't available, backing up beside the database: " + chosen);
		Dialogs.Notify("Backups Folder Not Found", $"{chosen} isn't available (is its disk connected?), so backups go beside the database for now.", isError: true);
		return null;
	}

	/// <summary>A backup service with this Mac's folders and Keep count, noting in Settings how copies to the second folder go.</summary>
	private BackupService NewBackupService(SdeDatabase db)
	{
		BackupService service = new BackupService(db, folder: AvailableBackupFolder(), keep: Settings.BackupsToKeep, secondFolder: Settings.SecondBackupFolder);
		string id = db.DatabaseId.ToString();
		service.SecondCopied = copied =>
		{
			if (!Settings.SecondBackups.TryGetValue(id, out SecondBackupState state))
			{
				state = Settings.SecondBackups[id] = new SecondBackupState();
			}
			if (copied)
			{
				state.LastCopied = DateTime.Now;
				state.UnavailableSince = null;
			}
			else
			{
				state.UnavailableSince ??= DateTime.Now;
			}
			try
			{
				Settings.Save();
			}
			catch (IOException)
			{
			}
		};
		return service;
	}

	/// <summary>Copies every later backup to <paramref name="folder"/> as well; null stops that.</summary>
	public void SetSecondBackupFolder(string folder)
	{
		Settings.SecondBackupFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
		Settings.Save();
		if (Backups != null)
		{
			Backups = NewBackupService(Store.Database);
		}
	}

	/// <summary>How long after launch the old backups are re-checked, so it never slows opening.</summary>
	public static TimeSpan BackupRecheckDelay { get; set; } = TimeSpan.FromMinutes(2);

	/// <summary>
	/// Re-checks old backups (<see cref="BackupService.Recheck"/>) on a low-priority thread, at most once a day and a
	/// little after launch. Says once, naming each, which backups failed.
	/// </summary>
	private void ScheduleRecheck(BackupService backups)
	{
		if (backups == null || Settings.LastBackupCheck?.Date == DateTime.Now.Date)
		{
			return;
		}
		Thread worker = new Thread(() =>
		{
			try
			{
				Thread.Sleep(BackupRecheckDelay);
				RunRecheck(backups);
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				AppLog.Write("Couldn't re-check the backups", ex);
			}
		})
		{ IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Backup re-check" };
		worker.Start();
	}

	/// <summary>Runs the re-check now, remembers what it found for Settings and reports new failures.</summary>
	public void RunRecheck(BackupService backups)
	{
		BackupService.RecheckResult found = backups.Recheck(() => !ReferenceEquals(Backups, backups));
		Settings.LastBackupCheck = DateTime.Now;
		Settings.LastBackupCheckResult = found.AllProblems.Count == 0
			? "All backups checked out."
			: $"{found.AllProblems.Count} backup{(found.AllProblems.Count == 1 ? "" : "s")} failed: " + string.Join(", ", found.AllProblems.Select(p => Path.GetFileName(p.Backup.Folder)));
		Settings.Save();
		if (found.NewProblems.Count > 0)
		{
			string names = string.Join(", ", found.NewProblems.Select(p => Path.GetFileName(p.Backup.Folder)));
			AppLog.Write("Old backups failed their check: " + names);
			Avalonia.Threading.Dispatcher.UIThread.Post(() => Dialogs.Notify(
				"A Backup Is Damaged",
				$"SDE re-checked its old backups and found a problem in {names}. Don't restore it. Settings ▸ Backups ▸ Restore from Backup… lists the others.",
				isError: true));
		}
	}

	/// <summary>Sends this and every later database's automatic backups to <paramref name="folder"/>; null puts them beside each database again.</summary>
	public void SetBackupFolder(string folder)
	{
		Settings.BackupFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
		Settings.Save();
		if (Backups != null)
		{
			Backups = NewBackupService(Store.Database);
		}
	}

	/// <summary>Keeps <paramref name="count"/> automatic backups of each database from the next backup on.</summary>
	public void SetBackupsToKeep(int count)
	{
		Settings.BackupsToKeep = Math.Max(1, count);
		Settings.Save();
		if (Backups != null)
		{
			Backups = NewBackupService(Store.Database);
		}
	}

	/// <summary>
	/// The database failed its integrity check while being backed up: says so, once, from any thread. Backups go on
	/// being made, and none are removed, until it checks out again.
	/// </summary>
	private void WarnDamaged(string problem)
	{
		AppLog.Write("The database failed its integrity check: " + problem);
		Avalonia.Threading.Dispatcher.UIThread.Post(() => Dialogs.Notify(
			"This Database May Be Damaged",
			"SQLite found a problem in it. SDE keeps all its backups until this is fixed: Settings ▸ Backups ▸ Restore from Backup… puts back the last good one.",
			isError: true));
	}

	/// <summary>On quitting: a backup if anything changed since the last one. Never stops the app from closing.</summary>
	public void BackUpOnQuit()
	{
		try
		{
			OpeningBackup.Wait(TimeSpan.FromSeconds(30));
			if (Backups?.BackUpIfChanged()?.Problem is string problem)
			{
				AppLog.Write("The database failed its integrity check on quitting: " + problem);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't make the backup on quitting", ex);
		}
	}

	/// <summary>
	/// Replaces the open database with a backup (after backing up the current state) and reopens it. Refused while
	/// another copy of SDE has the database open. False, after saying why, while a task is running or waiting.
	/// </summary>
	public bool RestoreBackup(BackupInfo backup)
	{
		if (!CanSwitchDatabase("restore the backup"))
		{
			return false;
		}
		string path = Store.Database.FilePath;
		// The AI edits switch is a choice about the database now, not part of its data: a restore keeps it as it is.
		bool allowEdits = Sde.Mcp.AiAssistantSettings.AllowEdits(Store);
		OpeningBackup.Wait(TimeSpan.FromSeconds(30));
		Watcher?.Dispose();
		Watcher = null;
		try
		{
			NewBackupService(Store.Database).Restore(backup, Lease);
		}
		catch
		{
			Watcher = new ChangeWatcher(Store.Database);
			throw;
		}
		Open(path);
		if (Sde.Mcp.AiAssistantSettings.AllowEdits(Store) != allowEdits)
		{
			Sde.Mcp.AiAssistantSettings.SetAllowEdits(Store, allowEdits);
		}
		return true;
	}

	/// <summary>
	/// Moves the open database (with its photos, documents and map layers) to <paramref name="newPath"/>, or copies it
	/// there, as a job with progress, then opens the new one. A move is refused while another copy of SDE has the
	/// database open. Returns false when it didn't happen (the job runner has shown why).
	/// </summary>
	public async Task<bool> MoveOrCopyDatabaseAsync(string newPath, bool move)
	{
		OpeningBackup.Wait(TimeSpan.FromSeconds(30));
		SdeDatabase database = Store.Database;
		DatabaseLease lease = Lease;
		if (move)
		{
			Watcher?.Dispose();
			Watcher = null;
		}
		JobOutcome<bool> outcome = await Jobs.RunAsync(move ? "Moving the database" : "Copying the database", (progress, ct) =>
		{
			IProgress<(int Done, int Total)> files = new Progress<(int Done, int Total)>(x => progress.Report(new JobProgress(x.Done, x.Total, "Copying photos and documents")));
			if (move)
			{
				DatabaseFiles.Move(database, newPath, lease, files);
			}
			else
			{
				DatabaseFiles.Copy(database, newPath, files);
			}
			return true;
		}, move ? "Couldn't move the database" : "Couldn't copy the database", canStop: false);
		if (!outcome.Completed)
		{
			if (Watcher == null && File.Exists(database.FilePath))
			{
				Watcher = new ChangeWatcher(database);
			}
			return false;
		}
		if (move)
		{
			Settings.RecentDatabases.RemoveAll(p => string.Equals(p, database.FilePath, StringComparison.Ordinal));
		}
		Open(newPath);
		return true;
	}

	/// <summary>Takes this app's lease on a newly opened database and starts noticing others' saves to it.</summary>
	private void StartWatching(SdeStore store)
	{
		Watcher?.Dispose();
		Lease?.Dispose();
		Lease = DatabaseLease.TryShared(store.Database.LockPath);
		Watcher = new ChangeWatcher(store.Database);
		_heartbeat?.Dispose();
		_heartbeat = new MacHeartbeat(store.Database.FilePath, UserName, AppVersion.Running);
		BeatHeartbeat(background: false);
		_heartbeatTimer ??= new Avalonia.Threading.DispatcherTimer { Interval = MacHeartbeat.Interval };
		_heartbeatTimer.Tick -= OnHeartbeatTick;
		_heartbeatTimer.Tick += OnHeartbeatTick;
		_heartbeatTimer.Start();
	}

	/// <summary>Lets go of the open database's lease and connection (on quitting; tests call it for each window).</summary>
	/// <summary>
	/// The window has closed and SDE is quitting: stops the phone form, then closes the database, which removes this
	/// Mac's marker beside it so another Mac isn't told it is still open here.
	/// </summary>
	public void QuitCleanly()
	{
		PhoneForm.StopForQuit();
		Close();
	}

	public void Close()
	{
		Changes.IsActive = false;
		Quality.Stop();
		Watcher?.Dispose();
		Watcher = null;
		Lease?.Dispose();
		Lease = null;
		_heartbeatTimer?.Stop();
		_heartbeat?.Dispose();
		_heartbeat = null;
		if (Store != null)
		{
			Optimize(Store.Database);
		}
	}

	private static void Optimize(SdeDatabase database)
	{
		if (!database.TryOptimize(out string error))
		{
			AppLog.Write("PRAGMA optimize skipped for " + database.FilePath + ": " + error);
		}
	}

	/// <summary>On opening a database: removes what has been in Recently deleted past its time.</summary>
	private static void Tidy(SdeStore store)
	{
		try
		{
			store.PurgeExpired();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't empty old items from Recently deleted", ex);
		}
	}

	/// <summary>Recent databases that still exist, newest first.</summary>
	public IReadOnlyList<string> RecentDatabases() => Settings.RecentDatabases.Where(File.Exists).ToList();

	public void RaiseDataChanged() => DataChanged?.Invoke();

	public void RaiseEditorSaved(Guid propertyId) => EditorSaved?.Invoke(propertyId);
}
