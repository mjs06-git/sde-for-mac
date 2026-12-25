using System.IO.Compression;
using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;

namespace Sde.App.Tests;

/// <summary>Help, then Export Diagnostics: a zip with the logs, settings and versions, and nothing personal.</summary>
public class DiagnosticsUiTests
{
	[AvaloniaFact]
	public async Task BackgroundBackupCallbackAndDiagnostics_UseUiOwnedSettingsSnapshots()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "backup.sqlite"));
		await ui.Services.OpeningBackup;
		ui.Pump();
		AppSettings settings = ui.Services.Settings;
		settings.RecentDatabases.Add("snapshot-value");
		System.Text.Json.Nodes.JsonNode snapshot = Diagnostics.Snapshot(settings);
		string id = ui.Services.Store.Database.DatabaseId.ToString();
		settings.SecondBackups.Remove(id);
		// Awaiting the worker would let the dispatcher run the posted update before the first assertion.
		Action<bool> copied = ui.Services.Backups.SecondCopied;
		Exception error = null;
		Thread worker = new Thread(() => error = Record.Exception(() => copied(true))) { IsBackground = true };
		worker.Start();
		Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "The backup callback should post without waiting for the UI.");
		Assert.Null(error);
		Assert.False(settings.SecondBackups.ContainsKey(id));
		ui.Pump();
		Assert.True(settings.SecondBackups.ContainsKey(id));
		string path = Path.Combine(ui.Folder, "snapshot.zip");
		Task writing = Task.Run(() => Diagnostics.Write(path, snapshot, null));
		for (int i = 0; i < 10; i++)
		{
			settings.RecentDatabases.Add("new-" + i);
			settings.Save(Path.Combine(ui.Folder, "concurrent-settings.json"));
		}
		await writing;
		using ZipArchive zip = ZipFile.OpenRead(path);
		using StreamReader reader = new StreamReader(zip.GetEntry("app-settings.json").Open());
		string json = reader.ReadToEnd();
		Assert.Contains("snapshot-value", json);
		Assert.DoesNotContain("new-9", json);
	}

	[AvaloniaFact]
	public async Task ExportDiagnostics_ZipsTheLogsAndSettings_WithoutYourName()
	{
		using UiSession ui = new UiSession();
		AppLog.Write("A line for the diagnostics test");
		string path = Path.Combine(ui.Folder, "diagnostics.zip");
		ui.Dialogs.Answers.Enqueue(path);

		await ui.Main.ExportDiagnosticsCommand.ExecuteAsync(null);

		Assert.Contains("reveal:" + path, ui.Dialogs.Opened);
		Assert.False(File.Exists(path + ".partial"));
		using ZipArchive zip = ZipFile.OpenRead(path);
		string Text(string name)
		{
			using StreamReader r = new StreamReader(zip.GetEntry(name)!.Open());
			return r.ReadToEnd();
		}
		Assert.Contains("SDE for Mac " + AppVersion.Running, Text("about.txt"));
		string settings = Text("app-settings.json");
		Assert.Contains("DatabasePath", settings);
		Assert.DoesNotContain("Reviewer A", settings);
		ZipArchiveEntry log = Assert.Single(zip.Entries, e => e.FullName.StartsWith("Logs/sde-", StringComparison.Ordinal));
		using StreamReader logText = new StreamReader(log.Open());
		Assert.Contains("A line for the diagnostics test", logText.ReadToEnd());
		Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(".sqlite", StringComparison.Ordinal));
	}

	[Fact]
	public void ExportDiagnostics_WritesTheHomeFolderAsTilde_InTheSettingsAndLogs()
	{
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		string folder = Directory.CreateDirectory(Path.Combine(home, "diagnostics-" + Guid.NewGuid().ToString("N"))).FullName;
		string database = Path.Combine(home, "Documents", "Town.sqlite");
		string previous = AppLog.FolderOverride.Value;
		try
		{
			AppLog.FolderOverride.Value = Path.Combine(folder, "Logs");
			Directory.CreateDirectory(AppLog.FolderOverride.Value);
			File.WriteAllText(Path.Combine(AppLog.FolderOverride.Value, "sde-2026-12-14.log"), "Opened " + database + "\n");
			string path = Path.Combine(folder, "diagnostics.zip");

			Diagnostics.Write(path, Diagnostics.Snapshot(new AppSettings { DatabasePath = database, RecentDatabases = { database } }), null);

			using ZipArchive zip = ZipFile.OpenRead(path);
			string all = string.Concat(zip.Entries.Select(e =>
			{
				using StreamReader r = new StreamReader(e.Open());
				return r.ReadToEnd();
			}));
			Assert.DoesNotContain(home, all);
			Assert.Contains("Opened ~/Documents/Town.sqlite", all);
			Assert.Contains("\"~/Documents/Town.sqlite\"", all);
		}
		finally
		{
			AppLog.FolderOverride.Value = previous;
			Directory.Delete(folder, recursive: true);
		}
	}

	[AvaloniaFact]
	public async Task ExportDiagnostics_Cancelled_WritesNothing()
	{
		using UiSession ui = new UiSession();
		await ui.Main.ExportDiagnosticsCommand.ExecuteAsync(null);
		Assert.Empty(ui.Dialogs.Opened);
		Assert.Empty(Directory.GetFiles(ui.Folder, "*.zip"));
	}

	[AvaloniaFact]
	public async Task ErrorSheet_CopiesDetails_ExportsDiagnostics_AndLinksTheGuideWhenKnown()
	{
		using UiSession ui = new UiSession();
		ui.Services.Errors.Show("Couldn't back up", new IOException("disk gone"), "Automatic backups");
		ErrorSheetViewModel sheet = Assert.IsType<ErrorSheetViewModel>(ui.Main.Sheets.Current);
		Assert.True(sheet.HasGuide);

		await sheet.CopyDetailsCommand.ExecuteAsync(null);
		string copied = Assert.Single(ui.Dialogs.Copied);
		Assert.Contains("SDE for Mac " + AppVersion.Running, copied);
		Assert.Contains("Couldn't back up", copied);
		Assert.Contains("System.IO.IOException", copied);

		string path = Path.Combine(ui.Folder, "from-error.zip");
		ui.Dialogs.Answers.Enqueue(path);
		await sheet.ExportDiagnosticsCommand.ExecuteAsync(null);
		Assert.True(File.Exists(path));

		sheet.OpenGuideCommand.Execute(null);
		UserGuideSheetViewModel guide = Assert.IsType<UserGuideSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Contains("Automatic backups", guide.Selected.Title);

		ui.Services.Errors.Show("Couldn't do something", new IOException("x"));
		Assert.False(Assert.IsType<ErrorSheetViewModel>(ui.Main.Sheets.Current).HasGuide);
	}

	[AvaloniaFact]
	public async Task ReportProblem_OpensTheIssueForm_AndRevealsTheDiagnosticsFile()
	{
		using UiSession ui = new UiSession();
		await ui.Main.ReportProblemCommand.ExecuteAsync(null);
		Assert.Equal("https://github.com/mjs06-git/sde-for-mac/issues/new", ui.Dialogs.Opened[0]);
		string revealed = Assert.Single(ui.Dialogs.Opened, o => o.StartsWith("reveal:", StringComparison.Ordinal));
		string zip = revealed["reveal:".Length..];
		Assert.True(File.Exists(zip));
		Assert.EndsWith(".zip", zip, StringComparison.Ordinal);
	}
}
