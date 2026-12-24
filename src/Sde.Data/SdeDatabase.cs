using System.Data;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>
/// An SDE database file (SQLite) plus its attachments folder. Replaces FEMA's SDEDatabase.mdb, which lived
/// next to the .exe; here it lives wherever the app puts it (default: ~/Library/Application Support/SDE).
/// </summary>
public sealed class SdeDatabase
{
	public const int SchemaVersion = 1;

	/// <summary>
	/// The version of the Mac-only tables (2 = v2.0, 3 = v2.5 and v3.0, 4 = v3.5, 5 = photo trash keys). Kept apart from
	/// <see cref="SchemaVersion"/>, which an older version of this app checks before opening a file: adding Mac-only
	/// tables never stops an older version from opening it.
	/// </summary>
	public const int MacSchemaVersion = 5;

	/// <summary>
	/// Changes Schema.sql can't make by running again: moving or rewriting data, rebuilding a table. Each runs once, in
	/// order, on a database whose MacSchemaVersion is below its number, in the same transaction as Schema.sql and after it,
	/// so it can use the newest tables and columns. Number a step one above the last and raise <see cref="MacSchemaVersion"/>
	/// to it. Adding a table, column or index needs no step: put it in Schema.sql.
	/// </summary>
	internal static readonly Migration[] Migrations =
	[
		new Migration(5, "One Recently Deleted item per removed attachment", SdeStore.MigratePhotoTrash),
	];

	/// <summary>The per-database setting holding <see cref="DatabaseId"/>.</summary>
	public const string DatabaseIdKey = "DatabaseId";

	private static readonly string SchemaSql = ReadResource("Schema.sql");

	/// <summary>A hash of Schema.sql. When a database's stored hash differs, Schema.sql runs again on opening it.</summary>
	public static readonly string SchemaHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SchemaSql))).ToLowerInvariant();

	private long _commits;

	private long _connections;

	private Guid _databaseId;

	/// <summary>Reference tables copied from FEMA's SDEDatabase.mdb into every new database (src/Sde.Data/Seed).</summary>
	public static readonly string[] SeedTables =
	{
		"LookupType", "Lookup", "State", "County", "StreetSuffixAbbreviation", "CostAdjustment_ResidenceType",
		"DepreciationValue", "ValidationRule", "LatLongValidation", "InspectionStatus", "ResidenceType",
		"RoofCoveringType", "StructureShape", "CustomField", "UserDefault", "DatabaseInfo",
	};

	private readonly string _connectionString;

	/// <summary>
	/// Also turns off SQLite's memory statistics, which nothing here reads. To keep them, SQLite takes one lock around
	/// every allocation in the process, so threads that each have a connection of their own wait for each other. This can
	/// only be set before SQLite is first used; after that the call is refused and changes nothing.
	/// </summary>
	static SdeDatabase()
	{
		SQLitePCL.Batteries_V2.Init();
		SQLitePCL.raw.sqlite3_config(SQLitePCL.raw.SQLITE_CONFIG_MEMSTATUS, 0);
		SqliteTypeHandlers.Register();
	}

	private SdeDatabase(string path, bool readOnly = false)
	{
		FilePath = Path.GetFullPath(path);
		IsReadOnly = readOnly;
		SqliteConnectionStringBuilder builder = new SqliteConnectionStringBuilder
		{
			DataSource = FilePath,
			ForeignKeys = true,
			Pooling = false,
		};
		if (readOnly)
		{
			builder.Mode = SqliteOpenMode.ReadOnly;
		}
		_connectionString = builder.ToString();
	}

	public string FilePath { get; }

	internal string RestoreFolder => FilePath + ".restoring";

	internal string OriginalFiles => Path.Combine(RestoreFolder, "original");

	/// <summary>True while the files are changing or a failed restore still needs recovery.</summary>
	public bool RestorePending => Directory.Exists(OriginalFiles);

	// Only the connection used to verify the replacement can open it before the restore commits.
	internal bool VerifyingRestore { get; set; }

	/// <summary>True when every connection is opened read-only (see <see cref="OpenReadOnly"/>): any write fails.</summary>
	public bool IsReadOnly { get; }

	/// <summary>Photos and other attachments, next to the database file (FEMA used "&lt;db parent&gt;/attachments").</summary>
	public string AttachmentsFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "attachments");

	/// <summary>Documents kept with structures (elevation certificates, permits), next to the attachments folder.</summary>
	public string DocumentsFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "documents");

	/// <summary>The map's feature data: a GeoPackage beside the database ("sde.sqlite.layers.gpkg"), which QGIS and ArcGIS can open.</summary>
	public string LayersPath => FilePath + ".layers.gpkg";

	/// <summary>The file every running copy of SDE holds a lease on while it has this database open (see <see cref="DatabaseLease"/>).</summary>
	public string LockPath => FilePath + ".lock";

	/// <summary>Names this open copy of the database in <c>RowVersion.WriterId</c>, so it can tell its own saves from others'.</summary>
	public string WriterId { get; } = Guid.NewGuid().ToString("N");

	/// <summary>How many write transactions this copy has committed (the change watcher ignores its own).</summary>
	public long CommitCount => Interlocked.Read(ref _commits);

	/// <summary>How many connections this copy has opened (tests check that loading many assessments uses one).</summary>
	public long ConnectionsOpened => Interlocked.Read(ref _connections);

	/// <summary>
	/// This database's own ID, made when it is created or first opened by v2.5. Copied into side files (the layers
	/// GeoPackage, work packages) so a side file that belongs to another database is noticed.
	/// </summary>
	public Guid DatabaseId
	{
		get
		{
			Guid id = _databaseId;
			if (id != Guid.Empty)
			{
				return id;
			}
			id = ReadStoredId();
			if (id != Guid.Empty)
			{
				_databaseId = id;
			}
			return id;
		}
	}

	private Guid ReadStoredId()
	{
		try
		{
			return Read(c => SdeStore.GetSetting<Guid>(c, DatabaseIdKey));
		}
		catch (SqliteException)
		{
			// MacSetting may predate the ID, be missing in v1.x, or be unreadable on a damaged database.
			return Guid.Empty;
		}
	}

	/// <summary>Checks for a different database at this path before relying on a cached or pre-upgrade ID.</summary>
	internal Guid VerifiedDatabaseId()
	{
		if (!File.Exists(FilePath))
		{
			throw new FileNotFoundException("SDE database not found", FilePath);
		}
		// A background backup check must never recreate a database that moved while it was running.
		Guid recorded = new SdeDatabase(FilePath, readOnly: true).ReadStoredId();
		if (recorded != Guid.Empty && _databaseId != Guid.Empty && recorded != _databaseId)
		{
			throw new InvalidOperationException("The database at this location changed. Reopen it before continuing.");
		}
		return recorded == Guid.Empty ? _databaseId : recorded;
	}

	/// <summary>Recovers the backup folder identity when the live database's settings cannot be read.</summary>
	internal void RecoverDatabaseId(Guid owner)
	{
		if (DatabaseId == Guid.Empty)
		{
			_databaseId = owner;
		}
	}

	/// <summary>
	/// The default location: ~/Library/Application Support/SDE/sde.sqlite. SDE_HOME, when set, names a folder to use
	/// instead of ~/Library/Application Support/SDE; the tests set it, so they can never reach a person's own SDE folder
	/// (settings, backups and the other files kept beside the database follow it).
	/// </summary>
	public static string DefaultPath => Path.Combine(
		Environment.GetEnvironmentVariable("SDE_HOME") is string home && home.Length > 0
			? home
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SDE"),
		"sde.sqlite");

	/// <summary>Opens an existing database, or creates and seeds a new one.</summary>
	/// <param name="beforeUpgrade">See <see cref="Open(string, Action{SdeDatabase})"/>.</param>
	public static SdeDatabase OpenOrCreate(string path, Action<SdeDatabase> beforeUpgrade = null)
	{
		return File.Exists(path) ? Open(path, beforeUpgrade) : Create(path);
	}

	/// <summary>Opens an existing database, first bringing its tables up to this version's (see <see cref="EnsureSchema"/>).</summary>
	/// <param name="beforeUpgrade">
	/// Called with the upgrade's write lock held, before the tables are changed and only when they will be. The app
	/// reads the database through a separate connection to make the backup that can undo the upgrade.
	/// </param>
	public static SdeDatabase Open(string path, Action<SdeDatabase> beforeUpgrade = null) => Open(path, beforeUpgrade, Migrations);

	internal static SdeDatabase Open(string path, Action<SdeDatabase> beforeUpgrade, IReadOnlyList<Migration> migrations,
		Guid legacyOwner = default, bool verifyingRestore = false)
	{
		if (!File.Exists(path))
		{
			throw new FileNotFoundException("SDE database not found", path);
		}
		SdeDatabase db = new SdeDatabase(path) { VerifyingRestore = verifyingRestore };
		using SqliteConnection c = db.Connect();
		CheckSchema(c, path);
		// After the checks: this changes the file, which may be another app's.
		c.Execute("PRAGMA journal_mode = WAL;");
		EnsureSchema(c, db, beforeUpgrade, migrations, legacyOwner);
		return db;
	}

	/// <summary>
	/// Opens an existing, up-to-date database for reading only (the AI assistant server's read tools). Its tables are
	/// never updated: check <see cref="NeedsUpgrade"/> first.
	/// </summary>
	public static SdeDatabase OpenReadOnly(string path)
	{
		if (!File.Exists(path))
		{
			throw new FileNotFoundException("SDE database not found", path);
		}
		SdeDatabase db = new SdeDatabase(path, readOnly: true);
		using SqliteConnection c = db.Connect();
		CheckSchema(c, path);
		return db;
	}

	private static void CheckSchema(SqliteConnection c, string path)
	{
		if (!HasSchemaInfo(c))
		{
			throw new InvalidOperationException($"{path} isn't an SDE database.");
		}
		int version = c.ExecuteScalar<int?>("SELECT CAST(Value AS INTEGER) FROM SchemaInfo WHERE Key = 'SchemaVersion'") ?? 0;
		if (version > SchemaVersion)
		{
			throw new InvalidOperationException($"{path} was created by a newer version of this app (schema {version}).");
		}
	}

	/// <summary>
	/// Adds tables and columns introduced after a database was created: <see cref="AddMissingColumns"/> adds the columns a
	/// table gained since, then Schema.sql runs again. Every statement in it is CREATE … IF NOT EXISTS, so it only adds the
	/// tables and indexes that are missing. FEMA's tables never gain columns. Then the <see cref="Migrations"/> the
	/// database hasn't had run, all in one transaction, so a step that fails leaves the database as it was. Runs only when
	/// the database's MacSchemaVersion is older than this version's, or the same but made from a different Schema.sql (a
	/// new index or column), so opening an up-to-date database doesn't write to it. A database made by a newer version is
	/// left alone.
	/// </summary>
	private static void EnsureSchema(SqliteConnection c, SdeDatabase db, Action<SdeDatabase> beforeUpgrade,
		IReadOnlyList<Migration> migrations, Guid legacyOwner)
	{
		if (!NeedsSchemaUpdate(c))
		{
			return;
		}
		using SqliteTransaction tx = c.BeginTransaction(deferred: false);
		if (!NeedsSchemaUpdate(c, tx))
		{
			return;   // another opener upgraded the database while this connection waited for the write lock
		}
		if (db.DatabaseId == Guid.Empty)
		{
			// A first upgrade gets its own ID, even on copies with identical creation stamps.
			// A restored legacy snapshot stays with the database whose history it came from.
			db._databaseId = legacyOwner == Guid.Empty ? Guid.NewGuid() : legacyOwner;
		}
		beforeUpgrade?.Invoke(db);
		int from = StoredMacSchemaVersion(c, tx);
		// Columns first: Schema.sql's indexes may name a column an older table doesn't have yet.
		AddMissingColumns(c, tx);
		c.Execute(SchemaSql, transaction: tx);
		foreach (Migration step in migrations.Where(m => m.Version > from && m.Version <= MacSchemaVersion).OrderBy(m => m.Version))
		{
			step.Run(c, tx);
		}
		WriteMacSchemaVersion(c, tx, db._databaseId);
		tx.Commit();
	}

	/// <summary>A column as Schema.sql makes it, with the foreign key it has there (null when none).</summary>
	private sealed record SchemaColumn(string Name, string Type, bool NotNull, string Default, bool IsKey, string References);

	/// <summary>Every table and its columns as a fresh run of Schema.sql makes them (read once, from a database in memory).</summary>
	private static readonly Lazy<Dictionary<string, List<SchemaColumn>>> FreshSchema = new(() =>
	{
		using SqliteConnection memory = new SqliteConnection("Data Source=:memory:");
		memory.Open();
		memory.Execute(SchemaSql);
		Dictionary<string, List<SchemaColumn>> tables = new(StringComparer.OrdinalIgnoreCase);
		foreach (string table in memory.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'"))
		{
			// A single-column foreign key is kept with its column; ADD COLUMN can't add one over several columns.
			Dictionary<string, string> references = memory.Query<(long Id, long Seq, string Table, string From, string To, string OnDelete)>(
					"SELECT id, seq, \"table\", \"from\", \"to\", on_delete FROM pragma_foreign_key_list(@table)", new { table })
				.GroupBy(f => f.Id).Where(g => g.Count() == 1).Select(g => g.Single())
				.ToDictionary(f => f.From, f => $"REFERENCES {Quote(f.Table)}({Quote(f.To)})" + (f.OnDelete is null or "NO ACTION" ? "" : " ON DELETE " + f.OnDelete), StringComparer.OrdinalIgnoreCase);
			tables[table] = memory.Query<(string Name, string Type, long NotNull, string Default, long Pk)>(
					"SELECT name, type, \"notnull\", dflt_value, pk FROM pragma_table_info(@table)", new { table })
				.Select(col => new SchemaColumn(col.Name, col.Type, col.NotNull != 0, col.Default, col.Pk != 0, references.GetValueOrDefault(col.Name)))
				.ToList();
		}
		return tables;
	});

	/// <summary>
	/// Adds to each table the columns Schema.sql gives it that the database's copy lacks: a column added to a Mac table
	/// in a later version reaches databases made before it. A new column must be one SQLite can add to a table with rows
	/// in it: not a key, and NOT NULL only with a default.
	/// </summary>
	private static void AddMissingColumns(SqliteConnection c, IDbTransaction tx)
	{
		foreach ((string table, List<SchemaColumn> columns) in FreshSchema.Value)
		{
			HashSet<string> present = c.Query<string>("SELECT name FROM pragma_table_info(@table)", new { table }, tx).ToHashSet(StringComparer.OrdinalIgnoreCase);
			if (present.Count == 0)
			{
				continue;
			}
			foreach (SchemaColumn col in columns.Where(x => !present.Contains(x.Name)))
			{
				if (col.IsKey || (col.NotNull && col.Default == null))
				{
					throw new InvalidOperationException($"{table}.{col.Name} can't be added to an existing table: a new column can't be a key, and needs a default to be NOT NULL.");
				}
				string definition = string.Join(" ", new[]
				{
					Quote(col.Name), col.Type, col.NotNull ? "NOT NULL" : null, col.Default == null ? null : "DEFAULT " + col.Default, col.References,
				}.Where(x => !string.IsNullOrEmpty(x)));
				c.Execute($"ALTER TABLE {Quote(table)} ADD COLUMN {definition}", transaction: tx);
			}
		}
	}

	private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

	/// <summary>True when <see cref="EnsureSchema"/> would change the database (the AI assistant server refuses to).</summary>
	private static bool NeedsSchemaUpdate(SqliteConnection c, IDbTransaction tx = null)
	{
		int mac = StoredMacSchemaVersion(c, tx);
		string hash = c.ExecuteScalar<string>("SELECT Value FROM SchemaInfo WHERE Key = 'MacSchemaHash'", transaction: tx);
		return mac < MacSchemaVersion || (mac == MacSchemaVersion && hash != SchemaHash);
	}

	/// <summary>False when the file isn't an SDE database: every version of SDE made this table.</summary>
	private static bool HasSchemaInfo(SqliteConnection c) =>
		c.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'SchemaInfo'") > 0;

	/// <summary>The database's MacSchemaVersion; versions before 2.0 didn't record one, so 1.</summary>
	private static int StoredMacSchemaVersion(SqliteConnection c, IDbTransaction tx) =>
		c.ExecuteScalar<int?>("SELECT CAST(Value AS INTEGER) FROM SchemaInfo WHERE Key = 'MacSchemaVersion'", transaction: tx) ?? 1;

	/// <summary>
	/// True when opening <paramref name="path"/> would update its tables first (it was last opened by an older version).
	/// The AI assistant server checks this and asks for the database to be opened in SDE first instead. Throws, as
	/// <see cref="Open"/> does, if the file isn't an SDE database.
	/// </summary>
	public static bool NeedsUpgrade(string path)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
		c.Open();
		CheckSchema(c, path);
		return NeedsSchemaUpdate(c);
	}

	private static void WriteMacSchemaVersion(SqliteConnection c, IDbTransaction tx, Guid databaseId)
	{
		c.Execute("INSERT INTO SchemaInfo (Key, Value) VALUES ('MacSchemaVersion', @v) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value",
			new { v = MacSchemaVersion.ToString(CultureInfo.InvariantCulture) }, tx);
		c.Execute("INSERT INTO SchemaInfo (Key, Value) VALUES ('MacSchemaHash', @h) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value",
			new { h = SchemaHash }, tx);
		if (SdeStore.GetSetting<Guid>(c, DatabaseIdKey, tx: tx) == Guid.Empty)
		{
			c.Execute("INSERT INTO MacSetting (Key, Value) VALUES (@key, @value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value",
				new { key = DatabaseIdKey, value = Newtonsoft.Json.JsonConvert.SerializeObject(databaseId.ToString("D")) }, tx);
		}
	}

	/// <summary>Creates a new, empty SDE database seeded with FEMA's reference data (like a fresh SDE install).</summary>
	public static SdeDatabase Create(string path)
	{
		if (File.Exists(path))
		{
			throw new IOException(path + " already exists");
		}
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		SdeDatabase db = new SdeDatabase(path);
		Directory.CreateDirectory(db.AttachmentsFolder);
		using SqliteConnection c = db.Connect();
		c.Execute("PRAGMA journal_mode = WAL;");
		using SqliteTransaction tx = c.BeginTransaction(deferred: false);
		c.Execute(SchemaSql, transaction: tx);
		foreach (string table in SeedTables)
		{
			using StreamReader csv = new StreamReader(Resource($"Seed.{table}.csv"));
			CsvTableLoader.Load(c, tx, table, csv);
		}
		c.Execute("INSERT INTO SchemaInfo (Key, Value) VALUES ('SchemaVersion', @v), ('CreatedUtc', @t), ('Source', 'FEMA SDE 3.0.0 reference data')",
			new { v = SchemaVersion.ToString(CultureInfo.InvariantCulture), t = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }, tx);
		WriteMacSchemaVersion(c, tx, Guid.NewGuid());
		tx.Commit();
		return db;
	}

	public SqliteConnection Connect()
	{
		if (!VerifyingRestore && RestorePending)
		{
			throw new IOException($"A restore is unfinished. Keep the files in {RestoreFolder} for recovery before using this database.");
		}
		SqliteConnection c = new SqliteConnection(_connectionString);
		c.Open();
		Interlocked.Increment(ref _connections);
		c.Execute("PRAGMA busy_timeout = 5000;");
		// Connections aren't pooled, so each read starts with SQLite's 2 MB cache. 16 MB cut loading 10,000 assessments
		// in full from about 1.5 s to 1.1 s; temp_store and mmap_size made no measurable difference (and mmap is unsafe
		// on network disks), and journal_mode and synchronous stay as they are for databases on external disks.
		c.Execute("PRAGMA cache_size = -16384;");
		return c;
	}

	/// <summary>
	/// Lets SQLite refresh the statistics its query planner uses (cheap when nothing changed; the app calls it as a
	/// database closes). Never throws: a read-only or missing database, or one another program holds locked, just
	/// returns false with the reason in <paramref name="error"/>.
	/// </summary>
	public bool TryOptimize(out string error)
	{
		error = null;
		if (RestorePending)
		{
			error = "a restore is unfinished";
			return false;
		}
		if (IsReadOnly || !File.Exists(FilePath))
		{
			// A database just moved or deleted must not be brought back as an empty file at its old path.
			error = IsReadOnly ? "the database is open read-only" : "the file is no longer there";
			return false;
		}
		try
		{
			// ReadWrite, never ReadWriteCreate: the file can't be created here even if it goes between the check and the open.
			using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder(_connectionString) { Mode = SqliteOpenMode.ReadWrite }.ToString());
			c.Open();
			c.Execute("PRAGMA busy_timeout = 5000;");
			// A sample of each index is enough for the planner and keeps a large database from being scanned in full.
			c.Execute("PRAGMA analysis_limit = 1000; PRAGMA optimize;");
			return true;
		}
		catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
		{
			error = ex.Message;
			return false;
		}
	}

	/// <summary>
	/// Runs <paramref name="work"/> in one transaction (the original saved each tab separately with no transaction). The
	/// transaction takes the write lock when it starts (BEGIN IMMEDIATE), so a version check made inside it can't be
	/// overtaken by another program saving at the same moment.
	/// </summary>
	public T InTransaction<T>(Func<SqliteConnection, IDbTransaction, T> work)
	{
		using SqliteConnection c = Connect();
		using SqliteTransaction tx = c.BeginTransaction(deferred: false);
		T result = work(c, tx);
		tx.Commit();
		Interlocked.Increment(ref _commits);
		return result;
	}

	/// <summary>
	/// Runs <paramref name="work"/> in one transaction with another SQLite file attached as <paramref name="alias"/>
	/// (SQLite can't attach inside a transaction, so it is attached first and detached after).
	/// </summary>
	public void InTransactionWithAttached(string attachPath, string alias, Action<SqliteConnection, IDbTransaction> work)
	{
		using SqliteConnection c = Connect();
		c.Execute($"ATTACH DATABASE @attachPath AS {alias}", new { attachPath });
		try
		{
			using SqliteTransaction tx = c.BeginTransaction(deferred: false);
			work(c, tx);
			tx.Commit();
			Interlocked.Increment(ref _commits);
		}
		finally
		{
			c.Execute($"DETACH DATABASE {alias}");
		}
	}

	public void InTransaction(Action<SqliteConnection, IDbTransaction> work) =>
		InTransaction<bool>((c, tx) =>
		{
			work(c, tx);
			return true;
		});

	public T Read<T>(Func<SqliteConnection, T> work)
	{
		using SqliteConnection c = Connect();
		return work(c);
	}

	private static Stream Resource(string name)
	{
		Assembly asm = typeof(SdeDatabase).Assembly;
		return asm.GetManifestResourceStream("Sde.Data." + name)
			?? throw new InvalidOperationException("Missing embedded resource Sde.Data." + name);
	}

	private static string ReadResource(string name)
	{
		using StreamReader r = new StreamReader(Resource(name));
		return r.ReadToEnd();
	}
}

/// <summary>
/// One numbered step of <see cref="SdeDatabase.Migrations"/>. Like everything in Schema.sql, it must leave the database
/// readable by the previous release (CONTRIBUTING.md), which never runs it.
/// </summary>
internal sealed record Migration(int Version, string Name, Action<SqliteConnection, IDbTransaction> Run);
