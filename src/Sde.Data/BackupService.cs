using System.Globalization;
using System.Runtime.InteropServices;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Sde.Data;

/// <summary>
/// One automatic or manual backup: a folder with a copy of the database, its photos and documents, and its map layers.
/// The counts are only filled in by <see cref="BackupService.List(bool)"/> when asked for (they mean opening the copy).
/// </summary>
/// <param name="Problem">
/// Set on a backup just made when SQLite's integrity check found a problem in the database (its first complaint);
/// null when the database checked out.
/// </param>
public sealed record BackupInfo(string Folder, DateTime TakenOn, string Reason, long DatabaseBytes, int? Structures = null, int? Assessments = null, string Problem = null);

/// <summary>
/// Automatic backups, kept in a Backups folder beside the database (or a folder chosen in Settings): one when a
/// database is first opened each day and one on quitting when something changed, keeping the newest <see cref="Keep"/> (14 unless Settings says otherwise).
/// Each backup is a consistent copy of the database (SQLite VACUUM INTO) plus the photos and documents, which are hard
/// links to the originals, or to the previous backup's copies on another disk (they never change once added, so a link
/// costs no space and survives the original being deleted). The map layers GeoPackage is copied the same way when it
/// changed since the previous backup, and otherwise linked to that backup's copy (backup copies never change either).
/// The database is integrity-checked first: while it fails, backups are still made but none is removed, so the good
/// ones before the damage are never rotated out. Restoring a backup checks it, then backs up the current state first.
/// </summary>
public sealed class BackupService
{
	public const int DefaultKeep = 14;

	/// <summary>How many backups are kept; older ones are removed after each new backup.</summary>
	public int Keep { get; }

	public const string FolderName = "Backups";

	/// <summary>The reason given to the backup taken before a database is upgraded for a new version.</summary>
	public const string BeforeUpgradeReason = "before upgrade";

	private const string Stamp = "yyyy-MM-dd HHmmss";

	private readonly SdeDatabase _database;

	private readonly string _folder;

	/// <param name="folder">A folder chosen for backups (another disk, say); null keeps them beside the database.</param>
	/// <param name="keep">How many backups to keep (at least 1).</param>
	/// <param name="secondFolder">A second place (an external disk, a cloud folder) every backup is also copied to; null for none.</param>
	public BackupService(SdeDatabase database, Func<DateTime> clock = null, string folder = null, int keep = DefaultKeep, string secondFolder = null)
	{
		Keep = Math.Max(1, keep);
		if (!string.IsNullOrWhiteSpace(secondFolder))
		{
			Second = new BackupService(database, clock, secondFolder, keep);
		}
		_database = database;
		Clock = clock ?? (() => DateTime.Now);
		_folder = string.IsNullOrWhiteSpace(folder) ? null : folder;
	}

	public Func<DateTime> Clock { get; }

	/// <summary>
	/// The backups in the second folder, laid out like this service's own so they can be listed, checked and restored;
	/// null when there is no second folder.
	/// </summary>
	public BackupService Second { get; }

	/// <summary>Called after each try at copying a backup to the second folder, with whether it worked.</summary>
	public Action<bool> SecondCopied { get; set; }

	/// <summary>True when <paramref name="backup"/> is in the second folder.</summary>
	public bool IsInSecond(BackupInfo backup) => Second != null && Path.GetDirectoryName(backup.Folder) == Second.BackupsFolder;

	/// <summary>
	/// Where this database's backups go: the Backups folder beside it, or in a chosen folder, a folder named for this
	/// database (its file name and the start of its ID), so several databases can share the choice.
	/// </summary>
	public string BackupsFolder => _folder == null
		? Path.Combine(Path.GetDirectoryName(_database.FilePath)!, FolderName)
		: Path.Combine(_folder, $"{Path.GetFileNameWithoutExtension(_database.FilePath)} {_database.DatabaseId.ToString("N")[..8]}");

	/// <summary>
	/// "ok", or the first problem SQLite's quick integrity check (PRAGMA quick_check) finds in the database file at
	/// <paramref name="path"/>, including one that can't be read at all.
	/// </summary>
	public static string Check(string path)
	{
		try
		{
			using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
			c.Open();
			return c.ExecuteScalar<string>("PRAGMA quick_check(1)") ?? "no answer from the check";
		}
		catch (SqliteException ex)
		{
			return ex.Message;
		}
	}

	/// <summary>
	/// The full check for File, then Check Database: SQLite's integrity check and its foreign key check on the open
	/// database, through its own connection. Returns the first <paramref name="max"/> problems in plain words, or an
	/// empty list when there are none. Slower than <see cref="Check"/> on a large database, so run it as a job.
	/// </summary>
	public List<string> FindProblems(int max = 5)
	{
		try
		{
			return _database.Read(c =>
			{
				List<string> found = new List<string>();
				using (SqliteCommand integrity = c.CreateCommand())
				{
					integrity.CommandText = $"PRAGMA integrity_check({max})";
					using SqliteDataReader r = integrity.ExecuteReader();
					while (r.Read() && found.Count < max)
					{
						string line = r.GetString(0);
						if (line != "ok")
						{
							found.Add(line);
						}
					}
				}
				using (SqliteCommand keys = c.CreateCommand())
				{
					keys.CommandText = "PRAGMA foreign_key_check";
					using SqliteDataReader r = keys.ExecuteReader();
					while (r.Read() && found.Count < max)
					{
						found.Add($"A row in {r.GetString(0)} points to a {r.GetString(2)} row that is missing.");
					}
				}
				return found;
			});
		}
		catch (SqliteException ex)
		{
			return new List<string> { ex.Message };
		}
	}

	/// <summary><see cref="Check"/> on the open database, through its own connection (which sees the write-ahead log).</summary>
	private string CheckLive()
	{
		try
		{
			return _database.Read(c => c.ExecuteScalar<string>("PRAGMA quick_check(1)")) ?? "no answer from the check";
		}
		catch (SqliteException ex)
		{
			return ex.Message;
		}
	}

	/// <summary>
	/// Backups of this database, newest first. Cheap: only the folder names and sizes are read, unless
	/// <paramref name="withCounts"/> asks for the number of structures and assessments in each (the Restore sheet).
	/// </summary>
	public List<BackupInfo> List(bool withCounts = false)
	{
		if (!Directory.Exists(BackupsFolder))
		{
			return new List<BackupInfo>();
		}
		List<BackupInfo> found = new List<BackupInfo>();
		string prefix = Prefix;
		foreach (string dir in Directory.GetDirectories(BackupsFolder, prefix + "*"))
		{
			if (dir.EndsWith(".partial", StringComparison.Ordinal))
			{
				continue;   // still being written, or left by a crash
			}
			string rest = Path.GetFileName(dir)[prefix.Length..];
			string stamp = rest.Length >= Stamp.Length ? rest[..Stamp.Length] : rest;
			if (!DateTime.TryParseExact(stamp, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime taken))
			{
				continue;
			}
			string db = Path.Combine(dir, "sde.sqlite");
			if (!File.Exists(db))
			{
				continue;
			}
			string reason = rest.Length > Stamp.Length ? rest[Stamp.Length..].Trim(' ', '(', ')') : "";
			if (withCounts)
			{
				(int structures, int assessments) = Counts(db);
				found.Add(new BackupInfo(dir, taken, reason, new FileInfo(db).Length, structures, assessments));
			}
			else
			{
				found.Add(new BackupInfo(dir, taken, reason, new FileInfo(db).Length));
			}
		}
		return found.OrderByDescending(b => b.TakenOn).ToList();
	}

	/// <summary>"sde " for sde.sqlite, so several databases can share a folder.</summary>
	private string Prefix => Path.GetFileNameWithoutExtension(_database.FilePath) + " ";

	/// <summary>Backs up now and removes the oldest beyond <see cref="Keep"/> (none while the database fails its check).</summary>
	public BackupInfo BackUp(string reason) => BackUpInternal(reason, List());

	/// <param name="beforeRestore">
	/// The backup <see cref="Restore"/> takes first: it removes no backup (the one being restored may be the oldest), and
	/// when the database is too damaged for VACUUM INTO to read, its files are copied as they are instead.
	/// </param>
	private BackupInfo BackUpInternal(string reason, List<BackupInfo> existing, bool beforeRestore = false)
	{
		string health = CheckLive();
		Directory.CreateDirectory(BackupsFolder);
		DateTime now = Clock();
		DateTime takenOn = now;
		string suffix = string.IsNullOrEmpty(reason) ? "" : " (" + reason + ")";
		string folder = Path.Combine(BackupsFolder, Prefix + takenOn.ToString(Stamp, CultureInfo.InvariantCulture) + suffix);
		for (int n = 2; Directory.Exists(folder); n++)
		{
			takenOn = now.AddSeconds(n - 1);
			folder = Path.Combine(BackupsFolder, Prefix + takenOn.ToString(Stamp, CultureInfo.InvariantCulture) + suffix);
		}
		string partial = folder + ".partial";
		Directory.CreateDirectory(partial);
		try
		{
			BackupInfo previous = existing.FirstOrDefault();
			string dbCopy = Path.Combine(partial, "sde.sqlite");
			try
			{
				_database.Read(c => c.Execute("VACUUM INTO @dbCopy", new { dbCopy }));
			}
			catch (SqliteException) when (beforeRestore && health != "ok")
			{
				CopyDamagedDatabase(dbCopy);
			}
			LinkFolder(_database.AttachmentsFolder, Path.Combine(partial, "attachments"), previous == null ? null : Path.Combine(previous.Folder, "attachments"));
			LinkFolder(_database.DocumentsFolder, Path.Combine(partial, "documents"), previous == null ? null : Path.Combine(previous.Folder, "documents"));
			BackUpLayers(previous, Path.Combine(partial, LayersFileName));
			Directory.Move(partial, folder);
		}
		catch
		{
			TryDelete(partial);
			throw;
		}
		string finalDb = Path.Combine(folder, "sde.sqlite");
		DateTime parsedTaken = new DateTime(takenOn.Year, takenOn.Month, takenOn.Day, takenOn.Hour, takenOn.Minute, takenOn.Second);
		BackupInfo made = new BackupInfo(folder, parsedTaken, reason ?? "", new FileInfo(finalDb).Length);
		existing.Insert(0, made);
		existing.Sort((a, b) => b.TakenOn.CompareTo(a.TakenOn));
		bool damaged = health != "ok";
		bool prune = !damaged && !beforeRestore;
		if (prune)
		{
			PruneList(existing);
		}
		CopyToSecond(made, prune);
		(int structures, int assessments) = Counts(finalDb);
		return made with { Structures = structures, Assessments = assessments, Problem = damaged ? health : null };
	}

	/// <summary>
	/// Copies a finished backup to the second folder (when there is one and it doesn't have it yet), then removes the
	/// second folder's oldest beyond <see cref="Keep"/>. It is built under a temporary name and renamed, so a half-copied
	/// backup is never listed. A folder that isn't there (an unplugged disk) is never created, and nothing here throws:
	/// the main backup is already safe, so a failure is only reported through <see cref="SecondCopied"/>.
	/// </summary>
	private void CopyToSecond(BackupInfo backup, bool prune)
	{
		if (Second == null)
		{
			return;
		}
		string target = Path.Combine(Second.BackupsFolder, Path.GetFileName(backup.Folder));
		bool exists = false;
		try
		{
			exists = Directory.Exists(target);
			if (!exists)
			{
				if (!Directory.Exists(Path.GetDirectoryName(Second.BackupsFolder)))
				{
					throw new DirectoryNotFoundException("The second backup folder isn't available.");
				}
				Directory.CreateDirectory(Second.BackupsFolder);
				string partial = target + ".partial";
				TryDelete(partial);
				try
				{
					CopyFolder(backup.Folder, partial);
					Directory.Move(partial, target);
				}
				catch
				{
					TryDelete(partial);
					throw;
				}
			}
			if (prune)
			{
				Second.Prune();
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			SecondCopied?.Invoke(false);
			return;
		}
		if (!exists)
		{
			SecondCopied?.Invoke(true);
		}
	}

	/// <summary>
	/// Copies a backup into the second folder. Photos and documents the second folder's newest backup already has are
	/// linked to that copy, as the main backups are, so each new backup there copies only what changed.
	/// </summary>
	private void CopyFolder(string source, string target)
	{
		BackupInfo previous = Second.List().FirstOrDefault();
		Directory.CreateDirectory(target);
		foreach (string f in Directory.GetFiles(source))
		{
			File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
		}
		foreach (string d in Directory.GetDirectories(source))
		{
			string name = Path.GetFileName(d);
			LinkFolder(d, Path.Combine(target, name), previous == null ? null : Path.Combine(previous.Folder, name));
		}
	}

	/// <summary>A backup not checked for this long (counting from when it was made) is checked again by <see cref="Recheck"/>.</summary>
	public static readonly TimeSpan RecheckAfter = TimeSpan.FromDays(7);

	private const string CheckedFileName = "checked.txt";

	/// <summary>What <see cref="Recheck"/> did: how many backups it checked, the ones that failed for the first time, and every backup now known to be damaged.</summary>
	public sealed record RecheckResult(int Checked, List<(BackupInfo Backup, string Problem)> NewProblems, List<(BackupInfo Backup, string Problem)> AllProblems);

	/// <summary>
	/// Runs <see cref="Check(string)"/> on every backup, in both folders, that hasn't been checked for a week (a backup
	/// counts as checked when it was made), and writes each result and time into the backup's own folder, so nothing
	/// is stored in the database (which would make it look changed). A backup already known to fail isn't reported as
	/// new. Stops early when <paramref name="stop"/> says so.
	/// </summary>
	public RecheckResult Recheck(Func<bool> stop = null)
	{
		DateTime now = Clock();
		int checkedCount = 0;
		List<(BackupInfo Backup, string Problem)> fresh = new List<(BackupInfo Backup, string Problem)>();
		List<(BackupInfo Backup, string Problem)> all = new List<(BackupInfo Backup, string Problem)>();
		foreach (BackupInfo b in List().Concat(Second?.List() ?? new List<BackupInfo>()))
		{
			string marker = Path.Combine(b.Folder, CheckedFileName);
			string[] last = File.Exists(marker) ? File.ReadAllLines(marker) : Array.Empty<string>();
			DateTime when = b.TakenOn;
			string result = "ok";
			if (last.Length >= 2 && DateTime.TryParse(last[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime lastTime))
			{
				when = lastTime;
				result = last[1];
			}
			if (now - when >= RecheckAfter && stop?.Invoke() != true)
			{
				string was = result;
				result = Check(Path.Combine(b.Folder, "sde.sqlite"));
				if (!Directory.Exists(b.Folder))
				{
					continue;   // removed while it was being checked
				}
				checkedCount++;
				try
				{
					File.WriteAllLines(marker, new[] { now.ToString("s", CultureInfo.InvariantCulture), result });
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
				}
				if (result != "ok" && was == "ok")
				{
					fresh.Add((b, result));
				}
			}
			if (result != "ok")
			{
				all.Add((b, result));
			}
		}
		return new RecheckResult(checkedCount, fresh, all);
	}

	/// <summary>The map layers GeoPackage's name inside a backup folder.</summary>
	public const string LayersFileName = "layers.gpkg";

	/// <summary>
	/// Hard-links (or copies) every file of a folder into a backup. A file the previous backup already has is linked to
	/// that copy instead (files here never change once added), so backups on another disk copy only what's new.
	/// </summary>
	private static void LinkFolder(string source, string target, string previous)
	{
		Directory.CreateDirectory(target);
		if (Directory.Exists(source))
		{
			foreach (string f in Directory.GetFiles(source))
			{
				string name = Path.GetFileName(f);
				string earlier = previous == null ? null : Path.Combine(previous, name);
				bool reuse = earlier != null && File.Exists(earlier) && new FileInfo(earlier).Length == new FileInfo(f).Length;
				LinkOrCopy(reuse ? earlier : f, Path.Combine(target, name));
			}
		}
	}

	/// <summary>
	/// Copies the layers GeoPackage into a backup: a consistent copy (VACUUM INTO) when it changed since the previous
	/// backup, otherwise a link to the previous backup's copy.
	/// </summary>
	private void BackUpLayers(BackupInfo previous, string target)
	{
		string live = _database.LayersPath;
		if (!File.Exists(live))
		{
			return;
		}
		string earlier = previous == null ? null : Path.Combine(previous.Folder, LayersFileName);
		if (earlier != null && File.Exists(earlier) && LastWrite(live) < File.GetLastWriteTime(earlier))
		{
			LinkOrCopy(earlier, target);
			return;
		}
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = live, Pooling = false }.ToString());
		c.Open();
		c.Execute("VACUUM INTO @target", new { target });
	}

	/// <summary>The automatic backup when a database is opened: once a day.</summary>
	public BackupInfo BackUpIfNoneToday()
	{
		List<BackupInfo> existing = List();
		BackupInfo newest = existing.FirstOrDefault();
		if (newest != null && newest.TakenOn.Date == Clock().Date)
		{
			CopyToSecond(newest, false);
			return null;
		}
		return BackUpInternal("opened", existing);
	}

	/// <summary>The automatic backup on quitting: only when the database changed since the newest backup.</summary>
	public BackupInfo BackUpIfChanged()
	{
		List<BackupInfo> existing = List();
		BackupInfo newest = existing.FirstOrDefault();
		DateTime changed = LastWrite();
		if (newest != null && changed <= newest.TakenOn)
		{
			CopyToSecond(newest, false);
			return null;
		}
		return BackUpInternal("quit", existing);
	}

	/// <summary>When the database (or its layers GeoPackage) was last written.</summary>
	private DateTime LastWrite()
	{
		DateTime t = LastWrite(_database.FilePath);
		if (File.Exists(_database.LayersPath))
		{
			DateTime layers = LastWrite(_database.LayersPath);
			if (layers > t)
			{
				t = layers;
			}
		}
		return t;
	}

	/// <summary>When a SQLite file (or its write-ahead log) was last written.</summary>
	private static DateTime LastWrite(string path)
	{
		DateTime t = File.GetLastWriteTime(path);
		FileInfo wal = new FileInfo(path + "-wal");
		if (wal.Exists && wal.Length > 0 && wal.LastWriteTime > t)
		{
			t = wal.LastWriteTime;
		}
		return t;
	}

	/// <summary>Keeps the newest <see cref="Keep"/> backups.</summary>
	public void Prune() => PruneList(List());

	private void PruneList(List<BackupInfo> list)
	{
		for (int i = Keep; i < list.Count; i++)
		{
			TryDelete(list[i].Folder);
		}
		if (Directory.Exists(BackupsFolder))
		{
			foreach (string partial in Directory.GetDirectories(BackupsFolder, Prefix + "*.partial"))
			{
				TryDelete(partial);
			}
		}
	}

	/// <summary>
	/// Replaces the database, its layers and its photos and documents with a backup. Refused while another copy of SDE
	/// (the AI assistant server, another window) has the database open: <paramref name="lease"/> is the caller's own
	/// lease, which must be the only one; without one, a lease is taken here. The current state is backed up first
	/// ("before restore"), so a restore can itself be undone. That backup removes no older one, and a database too
	/// damaged to copy cleanly is copied as it is (with <see cref="BackupInfo.Problem"/> set), so a damaged database can
	/// still be restored over. The write-ahead log is checkpointed, then each file is
	/// copied beside its target and renamed over it (the layers first, then the database), so a failure part-way never
	/// leaves a half-written database. The caller must reopen the database afterwards; every connection is closed here.
	/// Photos and documents added since the backup are kept (unused).
	/// </summary>
	public BackupInfo Restore(BackupInfo backup, DatabaseLease lease = null)
	{
		DatabaseLease own = lease == null ? DatabaseLease.TryExclusive(_database.LockPath) : null;
		bool exclusive = own != null || lease?.TryUpgrade() == true || OperatingSystem.IsWindows();
		try
		{
			if (!exclusive)
			{
				throw new InvalidOperationException("This database is also open in another copy of SDE (another window, or an AI assistant connected to it). Close that first, then restore.");
			}
			string health = Check(Path.Combine(backup.Folder, "sde.sqlite"));
			if (health != "ok")
			{
				throw new InvalidOperationException($"This backup is damaged, so nothing was changed. Choose an earlier one. (SQLite: {health})");
			}
			BackupInfo before = BackUpInternal("before restore", List(), beforeRestore: true);
			try
			{
				_database.Read(c => c.Execute("PRAGMA wal_checkpoint(TRUNCATE)"));
			}
			catch (SqliteException) when (before.Problem != null)
			{
				// A damaged database may not checkpoint; its log is in the raw copy and is replaced below.
			}
			SqliteConnection.ClearAllPools();

			string layers = Path.Combine(backup.Folder, LayersFileName);
			if (File.Exists(layers))
			{
				ReplaceSqliteFile(layers, _database.LayersPath);
			}
			else
			{
				DeleteSqliteFile(_database.LayersPath);
			}
			ReplaceSqliteFile(Path.Combine(backup.Folder, "sde.sqlite"), _database.FilePath);
			RestoreFolder(Path.Combine(backup.Folder, "attachments"), _database.AttachmentsFolder);
			RestoreFolder(Path.Combine(backup.Folder, "documents"), _database.DocumentsFolder);
			return before;
		}
		finally
		{
			own?.Dispose();
			lease?.Downgrade();
		}
	}

	/// <summary>Copies a SQLite file beside its target, removes the target's write-ahead log, and renames the copy over it.</summary>
	private static void ReplaceSqliteFile(string source, string target)
	{
		string temp = target + ".restoring";
		File.Copy(source, temp, overwrite: true);
		try
		{
			foreach (string side in new[] { target + "-wal", target + "-shm" })
			{
				if (File.Exists(side))
				{
					File.Delete(side);
				}
			}
			File.Move(temp, target, overwrite: true);
		}
		catch
		{
			File.Delete(temp);
			throw;
		}
	}

	/// <summary>Copies the database file and its write-ahead log as they are, for a database VACUUM INTO can't read.</summary>
	private void CopyDamagedDatabase(string target)
	{
		SqliteConnection.ClearAllPools();
		File.Copy(_database.FilePath, target, overwrite: true);
		if (File.Exists(_database.FilePath + "-wal"))
		{
			File.Copy(_database.FilePath + "-wal", target + "-wal", overwrite: true);
		}
	}

	private static void DeleteSqliteFile(string path)
	{
		foreach (string f in new[] { path, path + "-wal", path + "-shm" })
		{
			if (File.Exists(f))
			{
				File.Delete(f);
			}
		}
	}

	/// <summary>Puts back files from a backup folder that are missing from the live one (they never change, so existing ones are the same).</summary>
	private static void RestoreFolder(string source, string target)
	{
		if (!Directory.Exists(source))
		{
			return;
		}
		Directory.CreateDirectory(target);
		foreach (string f in Directory.GetFiles(source))
		{
			string to = Path.Combine(target, Path.GetFileName(f));
			if (!File.Exists(to))
			{
				LinkOrCopy(f, to);
			}
		}
	}

	private static (int Structures, int Assessments) Counts(string db)
	{
		try
		{
			using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
			c.Open();
			return (c.ExecuteScalar<int>("SELECT COUNT(*) FROM Property WHERE Active = 1"),
				c.ExecuteScalar<int>("SELECT COUNT(*) FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.Active = 1 AND p.Active = 1"));
		}
		catch (SqliteException)
		{
			return (0, 0);
		}
	}

	[DllImport("libc", EntryPoint = "link", SetLastError = true)]
	private static extern int HardLink(string existing, string newPath);

	/// <summary>A hard link where the file system allows one (same disk, macOS or Linux); otherwise a copy.</summary>
	private static void LinkOrCopy(string source, string target)
	{
		if (!OperatingSystem.IsWindows())
		{
			try
			{
				if (HardLink(source, target) == 0)
				{
					return;
				}
			}
			catch (DllNotFoundException)
			{
			}
			catch (EntryPointNotFoundException)
			{
			}
		}
		File.Copy(source, target, overwrite: true);
	}

	private static void TryDelete(string folder)
	{
		try
		{
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, recursive: true);
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}
}
