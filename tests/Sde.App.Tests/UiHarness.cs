global using static Sde.App.Tests.UiSteps;
using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.Views;
using Sde.Core.Assessments;

[assembly: AvaloniaTestApplication(typeof(Sde.App.Tests.TestAppBuilder))]
[assembly: Avalonia.Headless.XUnit.AvaloniaTestFramework]
// One headless application for every test. With a new one per test, Avalonia forgets its UI thread between tests and the
// first thread to ask for it next becomes the UI thread. The map engine asks from a background thread each time a map
// redraws (Mapsui's MapControl.InvalidateCanvas), so a redraw left over from one test could take it before the next
// test's setup, which then failed with "a different thread owns it". UiSession sets up what each test needs.
[assembly: AvaloniaTestIsolation(AvaloniaTestIsolationLevel.PerAssembly)]

namespace Sde.App.Tests;

public static class TestAppBuilder
{
	public static AppBuilder BuildAvaloniaApp()
	{
		// Nothing animates off-screen, so a screenshot never catches a sheet half-way in.
		Motion.Enabled = false;
		// SDE_TEST_COMPACT=1 runs the UI tests at the Compact sizes (the sizes are read once, as the app's styles load).
		Appearance.StartCompact = Environment.GetEnvironmentVariable("SDE_TEST_COMPACT") == "1";
		return Build();
	}

	private static AppBuilder Build() => AppBuilder.Configure<App>()
		.UseSkia()
		.WithAppFonts()
		.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
		.AfterSetup(_ => Logger.Sink = BindingErrors.Instance);
}

/// <summary>Collects Avalonia binding / XAML errors so tests can assert there are none.</summary>
public sealed class BindingErrors : ILogSink
{
	public static readonly BindingErrors Instance = new();

	public ConcurrentQueue<string> Messages { get; } = new();

	public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area is LogArea.Binding or LogArea.Property or "XamlIl";

	public void Log(LogEventLevel level, string area, object source, string messageTemplate) => Messages.Enqueue($"[{area}] {messageTemplate} ({source})");

	public void Log(LogEventLevel level, string area, object source, string messageTemplate, params object[] propertyValues) =>
		Messages.Enqueue($"[{area}] {messageTemplate} | {string.Join(", ", propertyValues)} ({source})");
}

/// <summary>IDialogs for tests: records what the app asked for and returns scripted answers.</summary>
public sealed class TestDialogs : IDialogs
{
	public List<string> Notifications { get; } = new();
	public List<string> Opened { get; } = new();
	public Queue<object> Answers { get; } = new();

	public Task<IReadOnlyList<string>> PickFilesAsync(string title, bool multiple, string filterName, params string[] patterns) =>
		Answers.TryDequeue(out object a) && a is Task<IReadOnlyList<string>> pending ? pending
			: Task.FromResult(a as IReadOnlyList<string> ?? Array.Empty<string>());

	public Task<string> PickFolderAsync(string title) =>
		Answers.TryDequeue(out object a) && a is Task<string> pending ? pending : Task.FromResult(a as string);

	public Task<string> SaveFileAsync(string title, string suggestedName, string filterName, string extension) =>
		Answers.TryDequeue(out object a) && a is Task<string> pending ? pending : Task.FromResult(a as string);

	/// <summary>Every confirmation asked, as "title: message".</summary>
	public List<string> Confirmations { get; } = new();

	public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false)
	{
		Confirmations.Add(title + ": " + message);
		if (!Answers.TryDequeue(out object a))
		{
			return Task.FromResult(true);
		}
		return a is Task<bool> pending ? pending : Task.FromResult(a is true);
	}

	public void Notify(string title, string message, bool isError = false) => Notifications.Add((isError ? "ERROR " : "") + title + ": " + message);

	/// <summary>Set to make the report flow show its preview sheet, as where the native web view exists.</summary>
	public bool CanPreviewPdf { get; set; }

	public void Open(string path) => Opened.Add(path);

	public void Reveal(string path) => Opened.Add("reveal:" + path);

	public List<string> Copied { get; } = new();

	public Task CopyTextAsync(string text)
	{
		Copied.Add(text);
		return Task.CompletedTask;
	}
}

/// <summary>The real main window and view models over a temporary database, rendered off-screen.</summary>
public sealed class UiSession : IDisposable
{
	private readonly TempDatabase _db;

	public UiSession(ThemeVariant theme = null, int width = 1440, int height = 900)
	{
		_db = new TempDatabase();
		Environment.SetEnvironmentVariable("SDE_DATABASE", _db.Database.FilePath);
		// The variable above is shared by every test in the process; this is the test's own, and goes with its work.
		AppLog.FolderOverride.Value = Path.Combine(_db.Folder, "Logs");
		Application.Current!.RequestedThemeVariant = theme ?? ThemeVariant.Light;
		Dialogs = new TestDialogs();
		Services = new AppServices(Dialogs);
		// A made-up name: without one, edit history, "deleted by" and locks carry the Mac account's full name, which must
		// never reach a screenshot in the docs.
		Services.SetYourName("Reviewer A");
		Services.ProgramPath = "/Applications/SDE.app/Contents/MacOS/SDE";
		Services.WorkPackagesFolder = Path.Combine(_db.Folder, "Work packages");
		Main = new MainViewModel(Services);
		Window = new MainWindow { DataContext = Main, Width = width, Height = height };
		Window.Show();
		Pump();
	}

	public TestDialogs Dialogs { get; }
	public AppServices Services { get; }
	public MainViewModel Main { get; }
	public MainWindow Window { get; }
	public Sde.Data.SdeStore Store => Services.Store;
	public string Folder => _db.Folder;

	/// <summary>Run layout and bindings even when a test deliberately holds a background read open.</summary>
	public static void PumpLayout()
	{
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
	}

	/// <summary>Lets layout, bindings and timers run and waits for background reads.</summary>
	public void Pump()
	{
		PumpLayout();
		// Showing Review reads its queue in the background; wait for it, so a test sees the rows whatever the machine's speed.
		System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
		while ((Main.Review.IsLoading || Sde.App.ViewModels.Sheets.EcImportSheetViewModel.IsReading) && waited.Elapsed < TimeSpan.FromSeconds(30))
		{
			Thread.Sleep(5);
			Dispatcher.UIThread.RunJobs();
		}
		AvaloniaHeadlessPlatform.ForceRenderTimerTick();
	}

	/// <summary>
	/// Renders the window to a PNG (for looking at the UI and for docs). The docs copies are macOS renders, so on other
	/// systems the PNG goes to a temporary folder unless SDE_WRITE_SCREENSHOTS=1.
	/// </summary>
	public string Snapshot(string name)
	{
		Pump();
		bool forDocs = OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("SDE_WRITE_SCREENSHOTS") == "1";
		string dir = forDocs ? Path.Combine(TestPaths.Root, "docs", "screenshots") : Path.Combine(Path.GetTempPath(), "sde-screenshots");
		Directory.CreateDirectory(dir);
		string path = Path.Combine(dir, name + ".png");
		using WriteableBitmap frame = Window.CaptureRenderedFrame();
		frame!.Save(path, PngBitmapEncoderOptions.Default);
		return path;
	}

	public void Dispose()
	{
		Main.Editor?.Save();
		Window.Close();
		Services.Close();
		Environment.SetEnvironmentVariable("SDE_DATABASE", null);
		AppLog.FolderOverride.Value = null;
		_db.Dispose();
	}
}

/// <summary>Steps many UI tests start with (a global using, so every test class can call them).</summary>
internal static class UiSteps
{
	/// <summary>A window with the three sample structures in its database.</summary>
	public static UiSession WithSamples(ThemeVariant theme = null, int width = 1440, int height = 900)
	{
		UiSession ui = new UiSession(theme, width, height);
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		return ui;
	}

	/// <summary>Adds the sample ranch (75.0%, Substantially Damaged) and opens it in the editor.</summary>
	public static AssessmentEditorViewModel OpenRanch(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	/// <summary>The editor's field for a record's member.</summary>
	public static T Field<T>(AssessmentEditorViewModel e, string member) where T : FieldViewModel =>
		e.Sections.SelectMany(s => s.AllFields).OfType<T>().First(f => f.Member == member);

	/// <summary>The assessment of the first structure listed whose address starts with this.</summary>
	public static Guid Row(UiSession ui, string addressStart) =>
		ui.Main.Structures.Rows.First(r => r.Address.StartsWith(addressStart, StringComparison.Ordinal)).AssessmentID!.Value;

	/// <summary>The control with this name, on screen or not.</summary>
	public static T Named<T>(UiSession ui, string name) where T : Control =>
		ui.Window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

	/// <summary>Runs the window until <paramref name="done"/>, however slow the machine is.</summary>
	public static async Task Until(UiSession ui, Func<bool> done, int timeoutMs = 15000)
	{
		System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		while (!done())
		{
			Assert.True(clock.ElapsedMilliseconds < timeoutMs, "Timed out waiting for the UI.");
			ui.Pump();
			await Task.Delay(10);
		}
		ui.Pump();
	}
}
