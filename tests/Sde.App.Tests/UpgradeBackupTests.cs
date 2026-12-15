using Avalonia.Headless.XUnit;
using Dapper;
using Microsoft.Data.Sqlite;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.App.Tests;

public class UpgradeBackupTests
{
	[AvaloniaFact]
	public void OpeningAnOlderDatabase_LeavesABeforeUpgradeBackup()
	{
		using UiSession ui = new UiSession();
		using TempDatabase old = new TempDatabase();
		using (SqliteConnection c = old.Database.Connect())
		{
			c.Execute("""
				DROP INDEX IX_PropertyTag_Tag; DROP TABLE PropertyTag; DROP TABLE Tag;
				UPDATE SchemaInfo SET Value = '3' WHERE Key = 'MacSchemaVersion';
				UPDATE SchemaInfo SET Value = 'v3.0 schema' WHERE Key = 'MacSchemaHash';
				""");
		}
		SqliteConnection.ClearAllPools();
		Assert.True(SdeDatabase.NeedsUpgrade(old.Database.FilePath));

		ui.Services.Open(old.Database.FilePath);
		ui.Pump();

		Assert.False(SdeDatabase.NeedsUpgrade(old.Database.FilePath));
		BackupInfo backup = Assert.Single(new BackupService(old.Database).List(), b => b.Reason == BackupService.BeforeUpgradeReason);
		Assert.Null(backup.Problem);
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task OpeningALegacyDatabase_KeepsItsOriginalContentsInBothBackupFolders(bool hadMacSettings)
	{
		using UiSession ui = new UiSession();
		using TempDatabase old = new TempDatabase();
		await ui.Services.OpeningBackup;
		string primary = Directory.CreateDirectory(Path.Combine(old.Folder, "Primary")).FullName;
		string secondary = Directory.CreateDirectory(Path.Combine(old.Folder, "Secondary")).FullName;
		SampleCases.RanchFlood(old.Store);
		using (SqliteConnection c = old.Database.Connect())
		{
			c.Execute("""
				DROP TABLE PropertyTag;
				DROP TABLE Tag;
				DELETE FROM SchemaInfo WHERE Key IN ('MacSchemaVersion', 'MacSchemaHash');
				""");
			if (hadMacSettings)
			{
				c.Execute("""
					DELETE FROM MacSetting WHERE Key = 'DatabaseId';
					INSERT INTO MacSetting VALUES ('LegacySetting', '"original"');
					INSERT INTO SchemaInfo VALUES ('MacSchemaVersion', '2');
					""");
			}
			else
			{
				c.Execute("DROP TABLE MacSetting");
			}
		}

		AppSettings settings = ui.Services.Settings;
		(string originalPrimary, string originalSecondary, int originalKeep) = (settings.BackupFolder, settings.SecondBackupFolder, settings.BackupsToKeep);
		try
		{
			settings.BackupFolder = primary;
			settings.SecondBackupFolder = secondary;
			settings.BackupsToKeep = 1;
			ui.Services.Open(old.Database.FilePath);
			Guid id = ui.Store.Database.DatabaseId;
			Assert.NotEqual(Guid.Empty, id);
			// The pre-upgrade copy reports its own ID before the opening backup's UI callback can run.
			Assert.NotNull(settings.SecondBackups[id.ToString()].LastCopied);
			await ui.Services.OpeningBackup;
			Assert.Equal(id, SdeDatabase.OpenReadOnly(old.Database.FilePath).DatabaseId);
			Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.Contains("No Backup Before Updating"));
			RestoreBackupSheetViewModel sheet = new RestoreBackupSheetViewModel(ui.Services);
			BackupInfo[] upgrades = sheet.Backups.Select(row => row.Backup).Where(b => b.Reason == BackupService.BeforeUpgradeReason).ToArray();
			Assert.Equal(2, upgrades.Length);
			BackupInfo before = Assert.Single(upgrades, b => !ui.Services.Backups.IsInSecond(b));
			Assert.All(upgrades, b =>
			{
				using SqliteConnection copy = SdeDatabase.OpenReadOnly(Path.Combine(b.Folder, "sde.sqlite")).Connect();
				Assert.Equal(1, copy.ExecuteScalar<int>("SELECT COUNT(*) FROM Property"));
				Assert.Equal(0, copy.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'Tag'"));
				Assert.Equal(hadMacSettings ? "2" : null, copy.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaVersion'"));
				Assert.Equal(hadMacSettings ? 1 : 0, copy.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'MacSetting'"));
				if (hadMacSettings)
				{
					Assert.Equal("\"original\"", copy.ExecuteScalar<string>("SELECT Value FROM MacSetting WHERE Key = 'LegacySetting'"));
					Assert.Null(copy.ExecuteScalar<string>("SELECT Value FROM MacSetting WHERE Key = 'DatabaseId'"));
				}
			});

			Assert.True(ui.Services.RestoreBackup(before));
			await ui.Services.OpeningBackup;
			Assert.Equal(id, ui.Store.Database.DatabaseId);
			Assert.Contains(ui.Services.Backups.List(), b => b.Reason == "before restore");
			Assert.Contains(ui.Services.Backups.Second.List(), b => b.Reason == "before restore");
		}
		finally
		{
			(settings.BackupFolder, settings.SecondBackupFolder, settings.BackupsToKeep) = (originalPrimary, originalSecondary, originalKeep);
			settings.Save();
		}
	}

	[AvaloniaFact]
	public async Task RestoringWhenTheSettingsTableIsUnreadable_ReopensTheDatabaseWithAiEditsOff()
	{
		using UiSession ui = new UiSession();
		using TempDatabase live = new TempDatabase();
		ui.Services.Open(live.Database.FilePath);
		await ui.Services.OpeningBackup;
		Sde.Mcp.AiAssistantSettings.SetAllowEdits(ui.Store, true);
		BackupInfo good = ui.Services.Backups.BackUp("healthy");
		Guid id = SdeDatabase.OpenReadOnly(Path.Combine(good.Folder, "sde.sqlite")).DatabaseId;
		using (SqliteConnection c = ui.Store.Database.Connect())
		{
			c.Execute("DROP TABLE MacSetting");
		}

		string second = Directory.CreateDirectory(Path.Combine(live.Folder, "Second")).FullName;
		string previousSecond = ui.Services.Settings.SecondBackupFolder;
		try
		{
			ui.Services.SetSecondBackupFolder(second);
			Assert.Equal(Guid.Empty, ui.Store.Database.DatabaseId);
			Assert.True(ui.Services.RestoreBackup(good));
			Assert.NotNull(ui.Services.Settings.SecondBackups[id.ToString()].LastCopied);
			Assert.DoesNotContain(Guid.Empty.ToString(), ui.Services.Settings.SecondBackups.Keys);
			Assert.Contains(ui.Services.Backups.Second.List(), b => b.Reason == "before restore");
			await ui.Services.OpeningBackup;
			Assert.False(Sde.Mcp.AiAssistantSettings.AllowEdits(ui.Store));
		}
		finally
		{
			ui.Services.SetSecondBackupFolder(previousSecond);
		}
	}
}
