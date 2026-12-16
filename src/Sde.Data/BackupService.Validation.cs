using Dapper;
using Microsoft.Data.Sqlite;

namespace Sde.Data;

public sealed partial class BackupService
{
	/// <summary>Whether this backup passes the checks used before restoring or retiring an older backup.</summary>
	public bool CanRestore(BackupInfo backup) => BackupProblem(backup.Folder) == null;

	private string BackupProblem(string folder)
	{
		try
		{
			ValidateSnapshot(folder, _database.VerifiedDatabaseId());
			return null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
		{
			return ex.Message;
		}
	}

	/// <summary>A reused filename or a collision in the eight-digit folder suffix can mix backup histories.</summary>
	private bool SameOwner(BackupInfo backup)
	{
		try
		{
			Guid live = _database.VerifiedDatabaseId();
			SdeDatabase snapshot = SdeDatabase.OpenReadOnly(Path.Combine(backup.Folder, "sde.sqlite"));
			return live != Guid.Empty && BackupOwner(backup.Folder, snapshot, Guid.Empty) == live;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
		{
			return false;
		}
	}

	private static bool HealthyLayers(string path) => new FileInfo(path).Length > 0 && Check(path) == "ok";

	/// <summary>Checks the database, any layers and the files its rows need, in the snapshot itself.</summary>
	private static Guid ValidateSnapshot(string folder, Guid live, SdeDatabase existingFiles = null)
	{
		string source = Path.Combine(folder, "sde.sqlite");
		string layers = Path.Combine(folder, LayersFileName);
		string health = Check(source);
		if (health != "ok")
		{
			throw new InvalidOperationException($"This backup is damaged. Choose an earlier one. (SQLite: {health})");
		}
		if (Directory.Exists(layers) || (File.Exists(layers) && !HealthyLayers(layers)))
		{
			throw new InvalidOperationException("The map layers in this backup are damaged. Choose an earlier backup.");
		}
		SdeDatabase db = SdeDatabase.OpenReadOnly(source);
		using SqliteConnection c = db.Connect();
		HashSet<string> tables = TableNames(c);
		if (!tables.Contains("SchemaInfo") || !tables.Contains("Property") || !tables.Contains("Assessment") || !tables.Contains("Attachment"))
		{
			throw new InvalidOperationException("This backup is missing required SDE tables.");
		}
		Guid owner = BackupOwner(folder, db, live);
		if (db.DatabaseId == Guid.Empty && c.ExecuteScalar<int>("SELECT CAST(Value AS INTEGER) FROM SchemaInfo WHERE Key = 'MacSchemaVersion'") >= 3)
		{
			throw new InvalidOperationException("This backup is missing its database ID. Choose an earlier backup.");
		}
		CheckFiles("Attachment", db.AttachmentsFolder, existingFiles?.AttachmentsFolder);
		if (tables.Contains("Document"))
		{
			CheckFiles("Document", db.DocumentsFolder, existingFiles?.DocumentsFolder);
		}
		if (tables.Contains("MapLayer"))
		{
			List<string> required = c.Query<string>("SELECT TableName FROM MapLayer WHERE TableName <> ''").ToList();
			if (required.Count != 0)
			{
				if (!File.Exists(layers))
				{
					throw new InvalidOperationException("This backup is missing its map layers file.");
				}
				using SqliteConnection map = new SqliteConnection(new SqliteConnectionStringBuilder
				{
					DataSource = layers, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
				}.ToString());
				map.Open();
				if (!TableNames(map).IsSupersetOf(required))
				{
					throw new InvalidOperationException("This backup is missing a map layer.");
				}
			}
		}
		return owner;

		void CheckFiles(string table, string directory, string existing)
		{
			foreach (string file in c.Query<string>($"SELECT DISTINCT FileName FROM {table} WHERE FileName <> ''"))
			{
				string name = Path.GetFileName(file);
				if (!File.Exists(Path.Combine(directory, name)) && (existing == null || !File.Exists(Path.Combine(existing, name))))
				{
					throw new InvalidOperationException("This backup is missing a photo or document. Choose another backup.");
				}
			}
		}
	}

	private static HashSet<string> TableNames(SqliteConnection c) =>
		c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'").ToHashSet(StringComparer.OrdinalIgnoreCase);

	/// <summary>A backup's owner. Pre-ID snapshots made by older releases have no marker and retain the live ID.</summary>
	private static Guid BackupOwner(string folder, SdeDatabase db, Guid live)
	{
		Guid owner = db.DatabaseId;
		string marker = Path.Combine(folder, OwnerFileName);
		if (File.Exists(marker))
		{
			if (!Guid.TryParse(File.ReadAllText(marker), out Guid recorded) || recorded == Guid.Empty
				|| (owner != Guid.Empty && owner != recorded))
			{
				throw new InvalidOperationException("This backup's database ID is inconsistent. Choose another backup.");
			}
			owner = recorded;
		}
		if (owner != Guid.Empty && live != Guid.Empty && owner != live)
		{
			throw new InvalidOperationException("This backup belongs to a different database. Nothing was changed.");
		}
		return owner == Guid.Empty ? live : owner;
	}
}
