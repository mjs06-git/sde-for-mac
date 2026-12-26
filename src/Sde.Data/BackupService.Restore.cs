using Dapper;
using Microsoft.Data.Sqlite;

namespace Sde.Data;

public sealed partial class BackupService
{
	/// <summary>
	/// Checks a backup and replaces the live files under the caller's exclusive lease, taking one here if needed.
	/// A "before restore" backup keeps the current state, including damaged files and their logs, without pruning.
	/// Photos and documents added since the backup stay in place. Reopen the database after a successful restore.
	/// </summary>
	public BackupInfo Restore(BackupInfo backup, DatabaseLease lease = null) => Restore(backup, lease, null);

	/// <summary>
	/// Keeps the original files through reopening and the caller's final database checks. Throw from
	/// <paramref name="reopen"/> to roll back. Before replacement, <paramref name="preserveEdits"/> can put a
	/// separate recovery copy of unsaved work in the staging folder, kept if rollback fails.
	/// </summary>
	public BackupInfo Restore(BackupInfo backup, DatabaseLease lease, Action<SdeDatabase> reopen, Action<string> preserveEdits = null)
	{
		DatabaseLease own = lease == null ? DatabaseLease.TryExclusive(_database.LockPath) : null;
		bool exclusive = own != null || lease?.TryUpgrade() == true || OperatingSystem.IsWindows();
		string staging = _database.RestoreFolder;
		bool staged = false;
		try
		{
			if (!exclusive)
			{
				throw new InvalidOperationException("This database is also open in another copy of SDE (another window, or an AI assistant connected to it). Close that first, then restore.");
			}
			Guid owner = ValidateSnapshot(backup.Folder, _database.VerifiedDatabaseId());
			if (Directory.Exists(staging))
			{
				throw new IOException($"A previous restore folder is still at {staging}. Keep it for recovery.");
			}
			Directory.CreateDirectory(staging);
			staged = true;
			string main = Path.Combine(staging, "sde.sqlite");
			string layers = Path.Combine(backup.Folder, LayersFileName);
			if (File.Exists(layers))
			{
				StageSqliteFile(layers, Path.Combine(staging, LayersFileName));
			}
			StageSqliteFile(Path.Combine(backup.Folder, "sde.sqlite"), main);
			// Run migrations on a disposable copy. The source may be the only remaining pre-upgrade snapshot.
			SdeDatabase prepared = SdeDatabase.Open(main, null, SdeDatabase.Migrations, owner);
			StageFiles(backup.Folder, "attachments", _database.AttachmentsFolder);
			StageFiles(backup.Folder, "documents", _database.DocumentsFolder);
			ValidateSnapshot(staging, owner, _database);
			preserveEdits?.Invoke(staging);
			_database.RecoverDatabaseId(prepared.DatabaseId);
			BackupInfo before = BackUpInternal(BeforeRestoreReason, List(), beforeRestore: true);
			try
			{
				if (_database.Read(c => c.ExecuteScalar<int>("PRAGMA wal_checkpoint(TRUNCATE)")) != 0)
				{
					throw new IOException("The database is still in use. Close it in other programs before restoring.");
				}
			}
			catch (SqliteException) when (before.Problem != null)
			{
				// A damaged database may not checkpoint. Preserve its log together with its original file.
			}
			SqliteConnection.ClearAllPools();
			PublishRestore(reopen);
			return before;
		}
		finally
		{
			if (staged && !_database.RestorePending)
			{
				WorkPackages.TryDelete(staging);
			}
			own?.Dispose();
			lease?.Downgrade();
		}
	}

	private void StageFiles(string backup, string name, string live)
	{
		string source = Path.Combine(backup, name);
		if (!Directory.Exists(source))
		{
			return;
		}
		string target = Directory.CreateDirectory(Path.Combine(_database.RestoreFolder, name)).FullName;
		foreach (string file in Directory.EnumerateFiles(source))
		{
			string fileName = Path.GetFileName(file);
			if (!File.Exists(Path.Combine(live, fileName)))
			{
				LinkOrCopy(file, Path.Combine(target, fileName));
			}
		}
	}

	/// <summary>
	/// Rename the originals, including SQLite side files, on their own volume. The original folder also blocks
	/// ordinary opens until publication or rollback finishes. A crash leaves it and the safety backup for recovery.
	/// </summary>
	private void PublishRestore(Action<SdeDatabase> reopen)
	{
		string staging = _database.RestoreFolder;
		string original = _database.OriginalFiles;
		List<(string Path, string Saved, long Bytes)> saved = new();
		List<string> added = new();
		bool installing = false;
		SdeDatabase reopened = null;
		Directory.CreateDirectory(original);
		try
		{
			foreach (string file in LiveSqliteFiles())
			{
				FileInfo info = new FileInfo(file);
				if (info.Exists)
				{
					string previous = Path.Combine(original, info.Name);
					long length = info.Length;
					File.Move(file, previous);
					saved.Add((file, previous, length));
				}
			}
			installing = true;
			string layers = Path.Combine(staging, LayersFileName);
			if (File.Exists(layers))
			{
				File.Move(layers, _database.LayersPath);
			}
			File.Move(Path.Combine(staging, "sde.sqlite"), _database.FilePath);
			InstallFiles("attachments", _database.AttachmentsFolder);
			InstallFiles("documents", _database.DocumentsFolder);
			reopened = SdeDatabase.Open(_database.FilePath, null, SdeDatabase.Migrations, verifyingRestore: true);
			reopen?.Invoke(reopened);
			Directory.Move(original, Path.Combine(staging, "committed"));
		}
		catch (Exception failure)
		{
			try
			{
				SqliteConnection.ClearAllPools();
				if (installing)
				{
					foreach (string file in LiveSqliteFiles())
					{
						File.Delete(file);
					}
				}
				foreach ((string path, string previous, long length) in saved)
				{
					File.Move(previous, path);
					if (new FileInfo(path).Length != length)
					{
						throw new IOException("The original file changed during restore.");
					}
				}
				foreach (string file in added)
				{
					File.Delete(file);
				}
				Directory.Delete(original);
			}
			catch (Exception rollback)
			{
				throw new IOException($"SDE couldn't put the original files back. Stop using this database. Keep {staging} and the before restore backup for recovery.",
					new AggregateException(failure, rollback));
			}
			throw;
		}
		finally
		{
			if (reopened != null)
			{
				reopened.VerifyingRestore = false;
			}
		}

		void InstallFiles(string name, string live)
		{
			string source = Path.Combine(staging, name);
			if (!Directory.Exists(source))
			{
				return;
			}
			Directory.CreateDirectory(live);
			foreach (string file in Directory.EnumerateFiles(source))
			{
				string path = Path.Combine(live, Path.GetFileName(file));
				File.Move(file, path);
				added.Add(path);
			}
		}
	}

	private IEnumerable<string> LiveSqliteFiles()
	{
		foreach (string path in new[] { _database.FilePath, _database.LayersPath })
		{
			yield return path;
			yield return path + "-wal";
			yield return path + "-shm";
			yield return path + "-journal";
		}
	}
}
