using Avalonia.Headless.XUnit;
using Dapper;
using Microsoft.Data.Sqlite;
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
}
