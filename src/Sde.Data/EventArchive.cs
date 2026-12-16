using Dapper;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Sde.Core.Records;

namespace Sde.Data;

/// <summary>What <see cref="EventArchive.Write"/> put in the archive, taken from the finished file.</summary>
public sealed class EventArchiveResult
{
	/// <summary>The archive database.</summary>
	public string Path { get; set; }

	public Guid EventID { get; set; }

	public string EventName { get; set; }

	/// <summary>The event's assessments that went in (active ones of active structures).</summary>
	public List<Guid> AssessmentIds { get; set; } = new();

	public int Assessments { get; set; }

	/// <summary>Structures of those assessments, including ones that also have assessments outside the event.</summary>
	public int Structures { get; set; }

	public int Photos { get; set; }

	public int Documents { get; set; }

	public int HistoryRows { get; set; }

	/// <summary>Rows of every table that has any, by table name.</summary>
	public SortedDictionary<string, int> Tables { get; } = new(StringComparer.Ordinal);

	/// <summary>Photo and document files copied beside the archive.</summary>
	public int FilesCopied { get; set; }
}

/// <summary>What <see cref="EventArchive.MoveToRecentlyDeleted"/> did.</summary>
public sealed class EventArchiveMove
{
	public int Moved { get; set; }

	/// <summary>Why some assessments stayed (Final or Letter sent, checked out).</summary>
	public List<string> Left { get; } = new();
}

/// <summary>
/// Event archive: saves one event as its own SDE database file. The archive is a copy of this database (so it keeps the
/// reference data, thresholds, methods, cost data and tax factors that affect results) with everything that doesn't
/// belong to the event taken out: other events' assessments, structures nothing in the event uses, and every Mac-only
/// row (history, quality checks, letters, status, appeals, compliance, comments, tags, documents, markup, flood
/// look-ups, high-water marks) of those. A structure shared with an assessment outside the event is kept, since the
/// archive needs it; it stays in this database too. This database is never changed here.
/// </summary>
public static class EventArchive
{
	/// <summary>
	/// Writes the archive to <paramref name="path"/> with the photos and documents it uses in "attachments" and
	/// "documents" beside it. The database is built under a temporary name, checked, compared with what was meant to go
	/// in, and only then renamed. A stop (<paramref name="cancel"/>) or any failure removes what was written and leaves
	/// this database as it was.
	/// </summary>
	public static EventArchiveResult Write(SdeStore store, Guid eventId, string path, IProgress<(int Done, int Total, string Step)> progress = null, CancellationToken cancel = default)
	{
		path = System.IO.Path.GetFullPath(path);
		EventRecord ev = store.GetEvent(eventId) ?? throw new ArgumentException("That event no longer exists.");
		string folder = System.IO.Path.GetDirectoryName(path)!;
		string attachmentsFolder = System.IO.Path.Combine(folder, "attachments");
		string documentsFolder = System.IO.Path.Combine(folder, "documents");
		StringComparer folderComparison = OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
		HashSet<string> liveFolders = new HashSet<string>(folderComparison)
		{
			ResolveFolder(System.IO.Path.GetDirectoryName(store.Database.FilePath)!),
			ResolveFolder(store.Database.AttachmentsFolder),
			ResolveFolder(store.Database.DocumentsFolder),
		};
		if (liveFolders.Overlaps(new[] { ResolveFolder(folder), ResolveFolder(attachmentsFolder), ResolveFolder(documentsFolder) }))
		{
			throw new IOException("Save the archive in its own folder so it has its own photos and documents.");
		}
		if (File.Exists(path))
		{
			throw new IOException("There's already a file at " + path + ". Choose another name.");
		}
		if (Directory.Exists(folder) && SharedFileReferences.DatabasePaths(folder).Any())
		{
			throw new IOException("Save the archive in its own folder. There's already a database in this folder.");
		}
		int expected = store.EventCounts().GetValueOrDefault(eventId);
		if (expected == 0)
		{
			throw new InvalidOperationException("This event has no assessments to archive.");
		}
		Guid archiveId = Guid.NewGuid();
		string partial = path + ".partial";
		List<string> created = new List<string>();
		try
		{
			progress?.Report((0, 0, "Copying the database…"));
			Directory.CreateDirectory(folder);
			DeleteDatabaseFiles(partial);
			store.Database.Read(c => c.Execute("VACUUM INTO @partial", new { partial }));
			cancel.ThrowIfCancellationRequested();

			progress?.Report((0, 0, "Taking out everything outside the event…"));
			EventArchiveResult result = Prune(partial, ev, archiveId);
			cancel.ThrowIfCancellationRequested();
			if (result.Assessments != expected)
			{
				throw new InvalidDataException($"The archive holds {result.Assessments} assessments but the event has {expected}.");
			}
			// Rewrites the file so the pages the deletes freed, which still hold other events' rows, are gone.
			using (SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = partial, Pooling = false }.ToString()))
			{
				c.Open();
				c.Execute("VACUUM");
			}

			progress?.Report((0, 0, "Checking the archive…"));
			SqliteConnection.ClearAllPools();
			string check = BackupService.Check(partial);
			if (check != "ok")
			{
				throw new InvalidDataException("The archive failed its integrity check: " + check);
			}
			cancel.ThrowIfCancellationRequested();

			(List<string> photos, List<string> documents) = FilesUsed(partial);
			int total = photos.Count + documents.Count;
			int done = 0;
			CopyFiles(photos, store.Database.AttachmentsFolder, attachmentsFolder);
			CopyFiles(documents, store.Database.DocumentsFolder, documentsFolder);
			if (File.Exists(store.Database.LayersPath))
			{
				string layers = path + ".layers.gpkg";
				created.Add(layers);
				using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = store.Database.LayersPath, Pooling = false }.ToString());
				c.Open();
				c.Execute("VACUUM INTO @layers", new { layers });
				RestampLayers(layers, store.Database.DatabaseId, archiveId);
			}
			cancel.ThrowIfCancellationRequested();
			File.Move(partial, path);
			result.Path = path;
			return result;

			void CopyFiles(List<string> names, string from, string to)
			{
				Directory.CreateDirectory(to);
				foreach (string name in names)
				{
					cancel.ThrowIfCancellationRequested();
					string source = System.IO.Path.Combine(from, name);
					string target = System.IO.Path.Combine(to, name);
					if (File.Exists(source) && !File.Exists(target))
					{
						created.Add(target);
						File.Copy(source, target);
						result.FilesCopied++;
					}
					progress?.Report((++done, total, "Copying photos and documents…"));
				}
			}
		}
		catch
		{
			SqliteConnection.ClearAllPools();
			DeleteDatabaseFiles(partial);
			foreach (string f in created)
			{
				TryDelete(f);
			}
			throw;
		}
	}

	/// <summary>
	/// Moves the archived assessments to Recently deleted through the ordinary delete (so each can be restored there).
	/// An assessment that can't be deleted (Final or Letter sent, checked out) stays and is listed. Structures stay.
	/// Call this only after <see cref="Write"/> has returned.
	/// </summary>
	public static EventArchiveMove MoveToRecentlyDeleted(SdeStore store, IEnumerable<Guid> assessmentIds, SaveContext context = null)
	{
		EventArchiveMove move = new EventArchiveMove();
		foreach (Guid id in assessmentIds)
		{
			try
			{
				store.TrashAssessment(id, context);
				move.Moved++;
			}
			catch (Exception ex) when (ex is AssessmentLockedException or AssessmentCheckedOutException or ArgumentException)
			{
				move.Left.Add(ex.Message);
			}
		}
		return move;
	}

	/// <summary>
	/// Removes from the copy everything that isn't the event's, then counts what is left against what the same rules
	/// said should stay (a mismatch means a delete cascaded further than meant).
	/// </summary>
	private static EventArchiveResult Prune(string path, EventRecord ev, Guid archiveId)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
		c.Open();
		c.Execute("PRAGMA foreign_keys = ON;");
		using SqliteTransaction tx = c.BeginTransaction(deferred: false);
		c.Execute("""
			INSERT INTO MacSetting (Key, Value) VALUES (@key, @value)
			ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value
			""", new { key = SdeDatabase.DatabaseIdKey, value = JsonConvert.SerializeObject(archiveId.ToString("D")) }, tx);
		c.Execute("""
			CREATE TEMP TABLE keepA (id TEXT PRIMARY KEY COLLATE NOCASE);
			CREATE TEMP TABLE keepP (id TEXT PRIMARY KEY COLLATE NOCASE);
			CREATE TEMP TABLE keepE (id TEXT PRIMARY KEY COLLATE NOCASE);
			""", transaction: tx);
		c.Execute("INSERT INTO keepE (id) SELECT EventID FROM Event WHERE EventID = @id", new { id = ev.EventID }, tx);
		c.Execute("""
			INSERT INTO keepA (id) SELECT e.AssessmentID FROM EventAssessment e
			JOIN Assessment a ON a.AssessmentID = e.AssessmentID AND a.Active = 1
			JOIN Property p ON p.PropertyID = a.PropertyID AND p.Active = 1
			WHERE e.EventID IN (SELECT id FROM keepE);
			INSERT INTO keepP (id) SELECT DISTINCT a.PropertyID FROM Assessment a WHERE a.AssessmentID IN (SELECT id FROM keepA);
			""", transaction: tx);

		List<string> tables = c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name", transaction: tx).ToList();
		Dictionary<string, string> rules = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (string table in tables)
		{
			HashSet<string> columns = c.Query<string>($"SELECT name FROM pragma_table_info('{table}')", transaction: tx).ToHashSet(StringComparer.OrdinalIgnoreCase);
			string rule = RuleFor(table, columns);
			if (rule != null)
			{
				rules[table] = rule;
			}
		}
		// What should stay, counted before anything is removed.
		Dictionary<string, int> expected = rules.ToDictionary(r => r.Key, r => c.ExecuteScalar<int>($"SELECT COUNT(*) FROM \"{r.Key}\" WHERE {r.Value}", transaction: tx));

		// Children first, then assessments, structures and the other events.
		string[] last = { "Assessment", "Property", "Event" };
		foreach (string table in rules.Keys.Where(t => !last.Contains(t)).Concat(last.Where(rules.ContainsKey)))
		{
			c.Execute($"DELETE FROM \"{table}\" WHERE NOT ({rules[table]})", transaction: tx);
		}

		EventArchiveResult result = new EventArchiveResult { EventID = ev.EventID, EventName = ev.Name };
		foreach (KeyValuePair<string, int> e in expected)
		{
			int actual = c.ExecuteScalar<int>($"SELECT COUNT(*) FROM \"{e.Key}\"", transaction: tx);
			if (actual != e.Value)
			{
				throw new InvalidDataException($"The archive's {e.Key} rows came to {actual} where {e.Value} were meant to stay.");
			}
			if (actual > 0)
			{
				result.Tables[e.Key] = actual;
			}
		}
		result.AssessmentIds = c.Query<Guid>("SELECT id FROM keepA", transaction: tx).ToList();
		result.Assessments = result.Tables.GetValueOrDefault("Assessment");
		result.Structures = result.Tables.GetValueOrDefault("Property");
		result.Photos = result.Tables.GetValueOrDefault("Attachment");
		result.Documents = result.Tables.GetValueOrDefault("Document");
		result.HistoryRows = result.Tables.GetValueOrDefault("EditHistory");
		tx.Commit();
		return result;
	}

	/// <summary>
	/// The SQL condition a row must meet to stay in the archive, or null for a table that is kept whole (reference data,
	/// cost data, tax factors, teams, tags and map layers). Tables naming an assessment, structure or event are
	/// pruned by those columns even if they are not listed here.
	/// </summary>
	private static string RuleFor(string table, HashSet<string> columns)
	{
		const string a = "(SELECT id FROM keepA)", p = "(SELECT id FROM keepP)", e = "(SELECT id FROM keepE)";
		switch (table)
		{
			case "Assessment":
				return $"AssessmentID COLLATE NOCASE IN {a}";
			case "Property":
				return $"PropertyID COLLATE NOCASE IN {p}";
			case "Event":
				return $"EventID COLLATE NOCASE IN {e}";
			case "Assignment":
				return $"PropertyID COLLATE NOCASE IN {p} AND (EventID IS NULL OR EventID COLLATE NOCASE IN {e})";
			case "CheckOut":
				return "0";   // The archive is not out in the field.
			case "HighWaterMarkSet":
				return $"(EventID IS NULL OR EventID COLLATE NOCASE IN {e})";
			case "HighWaterMarkRow":
				return $"SetID IN (SELECT SetID FROM HighWaterMarkSet WHERE EventID IS NULL OR EventID COLLATE NOCASE IN {e})";
			case "ComplianceEntry":
				return $"CaseID IN (SELECT CaseID FROM ComplianceCase WHERE (AssessmentID IS NULL OR AssessmentID COLLATE NOCASE IN {a}) AND PropertyID COLLATE NOCASE IN {p})";
			case "PhotoMarkup":
				return $"FileName IN (SELECT FileName FROM Attachment WHERE AssessmentID COLLATE NOCASE IN {a})";
			case "RowVersion":
			case "QaDismissal":
				return $"(ObjectID COLLATE NOCASE IN {a} OR ObjectID COLLATE NOCASE IN {p} OR ObjectID COLLATE NOCASE IN {e})";
			case "CustomField_Results":
				return $"(ObjectIdentifier COLLATE NOCASE IN {a} OR ObjectIdentifier COLLATE NOCASE IN {p})";
			case "MacSetting":
				// A merge's undo record holds the merged structure's rows, so none comes along. A revert mark is kept while
				// its batch still has history in the archive (the same rule EditHistory gets), so Activity still shows it.
				return $"""
					(Key NOT LIKE 'Merge.%' AND (Key NOT LIKE 'Reverted.%' OR substr(Key, 10) IN
						(SELECT BatchId FROM EditHistory WHERE BatchId IS NOT NULL AND {RuleFor("EditHistory", new HashSet<string> { "AssessmentID", "PropertyID" })})))
					AND Key NOT IN ('Ui.RevertedAiChanges', 'Ui.PinnedStructures', 'Pinned.Structures')
					AND (Key NOT IN ('Ui.EventScope', 'Ui.Event') OR COALESCE(Value, '') COLLATE NOCASE IN (SELECT json_quote(id) FROM keepE))
					""";
		}
		List<string> parts = new List<string>();
		if (columns.Contains("AssessmentID"))
		{
			parts.Add($"(AssessmentID IS NULL OR AssessmentID COLLATE NOCASE IN {a})");
		}
		if (columns.Contains("PropertyID"))
		{
			parts.Add($"(PropertyID IS NULL OR PropertyID COLLATE NOCASE IN {p})");
		}
		if (columns.Contains("EventID"))
		{
			parts.Add($"(EventID IS NULL OR EventID COLLATE NOCASE IN {e})");
		}
		return parts.Count == 0 ? null : string.Join(" AND ", parts);
	}

	private static string ResolveFolder(string folder)
	{
		DirectoryInfo directory = new DirectoryInfo(folder);
		if (directory.Parent is not DirectoryInfo parent)
		{
			return directory.FullName;
		}
		string path = System.IO.Path.Combine(ResolveFolder(parent.FullName), directory.Name);
		return Directory.Exists(path) && Directory.ResolveLinkTarget(path, returnFinalTarget: true) is FileSystemInfo target
			? ResolveFolder(target.FullName)
			: path;
	}

	private static void RestampLayers(string path, Guid sourceId, Guid archiveId)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
		c.Open();
		if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'gpkg_metadata'") == 0)
		{
			return;
		}
		// Update the LayersStore metadata on the copy. A GeoPackage stamped for a different database keeps its warning.
		c.Execute("""
			UPDATE gpkg_metadata SET metadata = json_set(metadata, '$.DatabaseId', @archive)
			WHERE id = (SELECT id FROM gpkg_metadata WHERE md_standard_uri = 'urn:sde-for-mac:layers' ORDER BY id LIMIT 1)
			AND CASE WHEN json_valid(metadata) THEN json_extract(metadata, '$.DatabaseId') COLLATE NOCASE = @source ELSE 0 END
			""", new { archive = archiveId.ToString("D"), source = sourceId.ToString("D") });
	}

	/// <summary>The photo and document files the archive's rows name.</summary>
	private static (List<string> Photos, List<string> Documents) FilesUsed(string path)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
		c.Open();
		return (c.Query<string>("SELECT DISTINCT FileName FROM Attachment WHERE FileName IS NOT NULL AND FileName <> ''").Select(System.IO.Path.GetFileName).ToList(),
			c.Query<string>("SELECT DISTINCT FileName FROM Document WHERE FileName IS NOT NULL AND FileName <> ''").Select(System.IO.Path.GetFileName).ToList());
	}

	private static void DeleteDatabaseFiles(string path)
	{
		foreach (string f in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
		{
			TryDelete(f);
		}
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}
}
