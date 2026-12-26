using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>The numbered migrations run when opening a database made by an older version.</summary>
public class MigrationTests
{
	private const string MarkerSql = "SELECT COUNT(*) FROM Property WHERE OwnerLastName = 'Migrated'";

	private static string Dump(SqliteConnection c) =>
		string.Join("\n", c.Query<string>("SELECT name || ':' || COALESCE(sql, '') FROM sqlite_master ORDER BY name"))
		+ "\n" + string.Join("\n", c.Query<string>("SELECT Key || '=' || Value FROM SchemaInfo ORDER BY Key"));

	/// <summary>A v3.0 database with data in it: no tag tables, MacSchemaVersion 3, a hash that is not this version's.</summary>
	private static void MakeV3(TempDatabase t) => MakeOlder(t, "3");

	internal static void MakeOlder(TempDatabase t, string version)
	{
		SampleCases.RanchFlood(t.Store);
		using (SqliteConnection c = t.Database.Connect())
		{
			c.Execute($"""
				DROP INDEX IX_PropertyTag_Tag; DROP TABLE PropertyTag; DROP TABLE Tag;
				UPDATE SchemaInfo SET Value = '{version}' WHERE Key = 'MacSchemaVersion';
				UPDATE SchemaInfo SET Value = 'old schema' WHERE Key = 'MacSchemaHash';
				""");
		}
		SqliteConnection.ClearAllPools();
	}

	private static string DumpOf(string path)
	{
		using SqliteConnection c = new SqliteConnection($"Data Source={path};Pooling=False");
		c.Open();
		return Dump(c);
	}

	private static Migration Mark(int version, Action onRun = null) =>
		new Migration(version, "mark", (c, tx) =>
		{
			onRun?.Invoke();
			c.Execute("UPDATE Property SET OwnerLastName = 'Migrated'", transaction: tx);
		});

	[Fact]
	public void UpgradingAV3Database_RunsTheMigrationOnce_AfterBeforeUpgrade()
	{
		using TempDatabase t = new TempDatabase();
		MakeV3(t);
		int calls = 0;
		int runs = 0;
		string versionInCallback = null;

		SdeDatabase db = SdeDatabase.Open(t.Database.FilePath, d =>
		{
			calls++;
			using SqliteConnection inside = d.Connect();
			versionInCallback = inside.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaVersion'");
		}, new[] { Mark(4, onRun: () => runs++) });

		Assert.Equal(1, calls);
		Assert.Equal(1, runs);
		Assert.Equal("3", versionInCallback);
		using SqliteConnection c = db.Connect();
		Assert.Equal(SdeDatabase.MacSchemaVersion.ToString(), c.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaVersion'"));
		Assert.Equal(SdeDatabase.SchemaHash, c.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaHash'"));
		Assert.True(c.ExecuteScalar<int>(MarkerSql) > 0);

		// Opened again, it is up to date: nothing runs a second time.
		SqliteConnection.ClearAllPools();
		SdeDatabase.Open(t.Database.FilePath, _ => calls++, new[] { Mark(4, onRun: () => runs++) });
		Assert.Equal(1, calls);
		Assert.Equal(1, runs);
	}

	[Fact]
	public void AnUpToDateOrNewDatabase_NeverCallsBeforeUpgradeOrRunsAMigration()
	{
		int calls = 0;
		int runs = 0;
		Migration step = Mark(4, onRun: () => runs++);
		using TempDatabase t = new TempDatabase();
		SqliteConnection.ClearAllPools();
		SdeDatabase.Open(t.Database.FilePath, _ => calls++, new[] { step });

		string fresh = Path.Combine(t.Folder, "new.sqlite");
		SdeDatabase.OpenOrCreate(fresh, _ => calls++);
		SqliteConnection.ClearAllPools();
		SdeDatabase.OpenOrCreate(fresh, _ => calls++);

		Assert.Equal(0, calls);
		Assert.Equal(0, runs);
	}

	[Fact]
	public void AMigrationThatThrows_LeavesTheDatabaseAsItWas()
	{
		using TempDatabase t = new TempDatabase();
		MakeV3(t);
		string before = DumpOf(t.Database.FilePath);
		Migration bad = new Migration(4, "bad", (c, tx) =>
		{
			c.Execute("UPDATE Property SET OwnerLastName = 'Migrated'", transaction: tx);
			throw new FormatException("boom");
		});

		FormatException ex = Assert.Throws<FormatException>(() => SdeDatabase.Open(t.Database.FilePath, null, new[] { bad }));
		Assert.Equal("boom", ex.Message);

		SqliteConnection.ClearAllPools();
		string after = DumpOf(t.Database.FilePath);
		Assert.Equal(before, after);
		Assert.DoesNotContain("PropertyTag:", after);
		using SqliteConnection c = new SqliteConnection($"Data Source={t.Database.FilePath};Pooling=False");
		c.Open();
		Assert.Equal(0, c.ExecuteScalar<int>(MarkerSql));
	}

	[Fact]
	public void AMigrationNotAboveTheStoredVersion_IsSkipped()
	{
		using TempDatabase t = new TempDatabase();
		MakeOlder(t, SdeDatabase.MacSchemaVersion.ToString()); // same version, different hash: the schema reruns, but step 4 already ran
		int runs = 0;

		SdeDatabase db = SdeDatabase.Open(t.Database.FilePath, null, new[] { Mark(4, onRun: () => runs++) });

		Assert.Equal(0, runs);
		using SqliteConnection c = db.Connect();
		Assert.Equal(0, c.ExecuteScalar<int>(MarkerSql));
		Assert.Equal(SdeDatabase.SchemaHash, c.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaHash'"));
		Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'Tag'"));
	}

	[Fact]
	public void TheRealMigrationList_IsUniqueAscendingAndWithinTheSchemaVersion()
	{
		int[] versions = SdeDatabase.Migrations.Select(m => m.Version).ToArray();
		Assert.Equal(versions.Distinct().Count(), versions.Length);
		Assert.Equal(versions.OrderBy(v => v), versions);
		Assert.All(versions, v => Assert.InRange(v, 5, SdeDatabase.MacSchemaVersion));
	}
}
