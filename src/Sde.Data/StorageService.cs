using Dapper;

namespace Sde.Data;

/// <summary>One line of the storage page: what it is, how many files, how many bytes.</summary>
public sealed record StorageRow(string Name, int Files, long Bytes);

/// <summary>A photo or document file that no row of the database refers to.</summary>
public sealed record UnusedFile(string Path, long Bytes);

/// <summary>
/// What the database's files take up, and which photo and document files nothing refers to. Photos and documents are
/// never deleted here: <see cref="RemoveUnused"/> hands each one to the caller's mover (the Trash).
/// </summary>
public static class StorageService
{
	/// <summary>
	/// The database file, photos, documents, map layers and backups. Backups count their database and layers copies
	/// only: the photos and documents in a backup are links to the same files, so they aren't counted twice.
	/// </summary>
	public static List<StorageRow> Measure(SdeDatabase database, string backupsFolder)
	{
		string db = database.FilePath;
		List<string> backups = new List<string>();
		if (Directory.Exists(backupsFolder))
		{
			// Tested inside the backups folder only, so a backups folder under one named "documents" still counts.
			string s = Path.DirectorySeparatorChar.ToString();
			backups.AddRange(Directory.EnumerateFiles(backupsFolder, "*", SearchOption.AllDirectories)
				.Where(f =>
				{
					string inside = s + Path.GetRelativePath(backupsFolder, f);
					return !inside.Contains(s + "attachments" + s) && !inside.Contains(s + "documents" + s);
				}));
		}
		return new List<StorageRow>
		{
			Row("Database", new[] { db, db + "-wal" }),
			Row("Photos", Files(database.AttachmentsFolder)),
			Row("Documents", Files(database.DocumentsFolder)),
			Row("Map layers", new[] { database.LayersPath, database.LayersPath + "-wal" }),
			Row("Backups", backups),
		};
	}

	private static string[] Files(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder) : Array.Empty<string>();

	private static StorageRow Row(string name, IEnumerable<string> paths)
	{
		List<FileInfo> files = paths.Select(p => new FileInfo(p)).Where(f => f.Exists).ToList();
		return new StorageRow(name, files.Count, files.Sum(f => f.Length));
	}

	/// <summary>
	/// Every file name a row of this database refers to: photos (also those in Recently Deleted, and the details and
	/// markup kept by file name), documents and letters, plus files an import is about to delete. A name counts for
	/// both folders, so a file is never listed because it sits in the other one.
	/// </summary>
	public static HashSet<string> ReferencedNames(SdeStore store)
	{
		string[] tables = { "Attachment", "DeletedItem", "PhotoInfo", "PhotoMarkup", "Document", "LetterLog" };
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		store.Database.Read(c =>
		{
			foreach (string table in tables)
			{
				foreach (string f in c.Query<string>($"SELECT FileName FROM {table} WHERE FileName IS NOT NULL"))
				{
					names.Add(Path.GetFileName(f));
				}
			}
			return 0;
		});
		names.UnionWith(store.PendingFileNames().Select(Path.GetFileName));
		return names;
	}

	/// <summary>Files in the photos and documents folders that nothing refers to, largest first.</summary>
	public static List<UnusedFile> FindUnused(SdeStore store)
	{
		HashSet<string> referenced = ReferencedNames(store);
		return Files(store.Database.AttachmentsFolder).Concat(Files(store.Database.DocumentsFolder))
			.Where(f => !referenced.Contains(Path.GetFileName(f)) && Path.GetFileName(f) != ".DS_Store")
			.Select(f => new UnusedFile(f, new FileInfo(f).Length))
			.OrderByDescending(f => f.Bytes).ToList();
	}

	/// <summary>
	/// Hands each listed file to <paramref name="move"/> (the Trash), after checking again that it is still there, still
	/// in the photos or documents folder and still unreferenced. Returns what was moved.
	/// </summary>
	public static List<UnusedFile> RemoveUnused(SdeStore store, IEnumerable<UnusedFile> listed, Action<string> move)
	{
		HashSet<string> referenced = ReferencedNames(store);
		string[] folders = { Path.GetFullPath(store.Database.AttachmentsFolder), Path.GetFullPath(store.Database.DocumentsFolder) };
		List<UnusedFile> moved = new List<UnusedFile>();
		foreach (UnusedFile f in listed)
		{
			string full = Path.GetFullPath(f.Path);
			if (File.Exists(full) && folders.Contains(Path.GetDirectoryName(full)) && !referenced.Contains(Path.GetFileName(full)))
			{
				move(full);
				moved.Add(f);
			}
		}
		return moved;
	}
}
