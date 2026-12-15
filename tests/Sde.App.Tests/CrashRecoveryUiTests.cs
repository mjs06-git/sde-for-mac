using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>File, then Check Database; the sheet after SDE quit unexpectedly; the notice when settings couldn't be read.</summary>
public class CrashRecoveryUiTests
{
	/// <summary>Breaks the type byte of one index's page, the kind of damage the integrity check finds.</summary>
	private static void DamageAnIndex(string path)
	{
		int pageSize;
		long rootPage;
		using (SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
		{
			c.Open();
			using SqliteCommand cmd = c.CreateCommand();
			cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
			cmd.ExecuteNonQuery();
			cmd.CommandText = "PRAGMA page_size";
			pageSize = Convert.ToInt32(cmd.ExecuteScalar());
			cmd.CommandText = "SELECT rootpage FROM sqlite_master WHERE type = 'index' AND sql IS NOT NULL ORDER BY rootpage DESC LIMIT 1";
			rootPage = Convert.ToInt64(cmd.ExecuteScalar());
		}
		SqliteConnection.ClearAllPools();
		using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
		f.Position = (rootPage - 1) * pageSize;
		f.WriteByte(0x00);
	}

	[AvaloniaFact]
	public async Task CheckDatabase_OnACleanDatabase_SaysNoProblemsFound()
	{
		using UiSession ui = new UiSession();

		await ui.Main.CheckDatabaseCommand.ExecuteAsync(null);

		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("No problems found"));
		Assert.Empty(ui.Dialogs.Confirmations);
	}

	[AvaloniaFact]
	public async Task CheckDatabase_OnADamagedDatabase_OffersTheNewestGoodBackup_AndRestoresIt()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		SampleCases.RanchFlood(ui.Store);
		DamageAnIndex(ui.Store.Database.FilePath);

		await ui.Main.CheckDatabaseCommand.ExecuteAsync(null);

		string asked = Assert.Single(ui.Dialogs.Confirmations);
		Assert.StartsWith("Problems found", asked);
		Assert.Contains("newest backup that passes the check", asked);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Backup restored"));
		Assert.Empty(ui.Services.Backups.FindProblems());
	}

	[AvaloniaFact]
	public async Task CheckDatabase_AcceptingAfterOpenRecentLeavesTheNewDatabaseAndItsBackupsAlone()
	{
		using UiSession ui = new UiSession();
		using TempDatabase other = new TempDatabase();
		SampleCases.RanchFlood(other.Store);
		Guid otherId = other.Database.DatabaseId;
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		using (SqliteConnection c = ui.Store.Database.Connect())
		{
			using SqliteCommand cmd = c.CreateCommand();
			cmd.CommandText = "PRAGMA foreign_keys = OFF; INSERT INTO AssessmentStatus (AssessmentID, Status) VALUES ('missing', 'Draft')";
			cmd.ExecuteNonQuery();
		}
		TaskCompletionSource<bool> confirm = new TaskCompletionSource<bool>();
		ui.Dialogs.Answers.Enqueue(confirm.Task);
		Task checking = ui.Main.CheckDatabaseCommand.ExecuteAsync(null);
		using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
		while (ui.Dialogs.Confirmations.Count == 0 && !checking.IsCompleted)
		{
			await Task.Delay(10, timeout.Token);
		}
		Assert.StartsWith("Problems found", Assert.Single(ui.Dialogs.Confirmations));
		await ui.Main.Settings.OpenRecentCommand.ExecuteAsync(other.Database.FilePath);
		await ui.Services.OpeningBackup;
		SdeStore opened = ui.Store;
		Assert.Equal(other.Database.FilePath, opened.Database.FilePath);
		List<BackupInfo> before = ui.Services.Backups.List();

		confirm.SetResult(true);
		await checking.WaitAsync(timeout.Token);

		Assert.Same(opened, ui.Store);
		Assert.Equal(otherId, SdeDatabase.OpenReadOnly(other.Database.FilePath).DatabaseId);
		Assert.Equal((1, 1), opened.Counts());
		Assert.Equal(before, ui.Services.Backups.List());
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("The Database Changed"));
		Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.StartsWith("Backup restored"));
	}

	[AvaloniaFact]
	public async Task CheckDatabase_WhenTheChoiceIsNo_RestoresNothing()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		DamageAnIndex(ui.Store.Database.FilePath);
		ui.Dialogs.Answers.Enqueue(false);

		await ui.Main.CheckDatabaseCommand.ExecuteAsync(null);

		Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.StartsWith("Backup restored"));
		Assert.NotEmpty(new BackupService(ui.Store.Database).FindProblems());
	}

	[Fact]
	public void SessionMarker_IsSet_FoundAfterACrash_AndClearedOnACleanQuit()
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-test-" + Guid.NewGuid().ToString("N"));
		try
		{
			string path = Path.Combine(folder, "app-settings.json");
			Assert.False(AppSettings.Load(path).BeginSession());          // a first run

			AppSettings crashed = AppSettings.Load(path);
			Assert.True(crashed.BeginSession());                           // the marker was never cleared

			crashed.EndSession();
			Assert.False(AppSettings.Load(path).BeginSession());           // a clean quit left none
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public void Settings_ThatFellBackToTheBackupOrToDefaults_AreFlagged()
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-test-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, "app-settings.json");
			Assert.Null(AppSettings.Load(path).FallbackNotice);            // no file yet is a first run
			new AppSettings { YourName = "Reviewer A" }.Save(path);
			new AppSettings { YourName = "Reviewer A" }.Save(path);        // the second save keeps the first as ".bak"
			Assert.Null(AppSettings.Load(path).FallbackNotice);

			File.WriteAllText(path, "{ cut short");
			AppSettings fromBackup = AppSettings.Load(path);
			Assert.Equal(SettingsSource.BackupCopy, fromBackup.Source);
			Assert.Equal("Reviewer A", fromBackup.YourName);
			Assert.Contains("copy from the last save", fromBackup.FallbackNotice);

			File.WriteAllText(path + ".bak", "{ also cut short");
			AppSettings defaults = AppSettings.Load(path);
			Assert.Equal(SettingsSource.Defaults, defaults.Source);
			Assert.Contains("defaults", defaults.FallbackNotice);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[AvaloniaFact]
	public async Task AfterACrash_OneSheetOffersDiagnosticsAndReopen_AndReopenShowsWhereYouWere()
	{
		using UiSession ui = new UiSession();
		ui.Services.Settings.SetPlace(ui.Store.Database.FilePath, new PlaceState { Page = nameof(ViewModels.Page.Review) });

		Task recovery = ui.Main.RecoverFromCrashAsync(crashed: true);
		ui.Pump();
		CrashRecoverySheetViewModel sheet = Assert.IsType<CrashRecoverySheetViewModel>(ui.Main.Sheets.Current);
		Assert.Equal("SDE quit unexpectedly", sheet.Title);
		Assert.NotEqual(ViewModels.Page.Review, ui.Main.ActivePage);   // nothing is reopened until it is chosen
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		string zip = Path.Combine(ui.Folder, "crash.zip");
		ui.Dialogs.Answers.Enqueue(zip);
		await sheet.ExportDiagnosticsCommand.ExecuteAsync(null);
		Assert.True(File.Exists(zip));

		sheet.ReopenCommand.Execute(null);
		await recovery;
		Assert.Equal(ViewModels.Page.Review, ui.Main.ActivePage);
	}

	[AvaloniaFact]
	public async Task AfterACleanQuit_NoSheetOrNoticeShows()
	{
		using UiSession ui = new UiSession();

		await ui.Main.RecoverFromCrashAsync(crashed: false);

		Assert.Null(ui.Main.Sheets.Current);
		Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.Contains("Settings couldn't be read"));
	}
}
