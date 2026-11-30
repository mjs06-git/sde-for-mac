using System.IO.Compression;
using Avalonia.Headless.XUnit;
using Sde.App.Services;

namespace Sde.App.Tests;

/// <summary>Help, then Export Diagnostics: a zip with the logs, settings and versions, and nothing personal.</summary>
public class DiagnosticsUiTests
{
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

	[AvaloniaFact]
	public async Task ExportDiagnostics_Cancelled_WritesNothing()
	{
		using UiSession ui = new UiSession();
		await ui.Main.ExportDiagnosticsCommand.ExecuteAsync(null);
		Assert.Empty(ui.Dialogs.Opened);
		Assert.Empty(Directory.GetFiles(ui.Folder, "*.zip"));
	}
}
