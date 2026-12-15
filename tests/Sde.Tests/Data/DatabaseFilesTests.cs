using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>
/// The files that belong to a database beside it (photos, documents, the layers GeoPackage, the lease file): backups,
/// restores, and moving or copying a database take them along, and restores and moves wait for the database to be free.
/// </summary>
public class DatabaseFilesTests
{
	[Theory]
	[InlineData("/Volumes/Team/sde.sqlite", "/Volumes/Team")]
	[InlineData("/Volumes/Team", "/Volumes/Team")]
	[InlineData("/Volumes/TeamBackup/sde.sqlite", "/")]
	[InlineData("/Volumes/Team/Work/sde.sqlite", "/Volumes/Team/Work")]
	[InlineData("/Volumes/Team/Workshop/sde.sqlite", "/Volumes/Team")]
	public void SharedPlace_MatchesOnlyWholeDriveRoots(string path, string expected)
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		DriveInfo[] drives = { new DriveInfo("/"), new DriveInfo("/Volumes/Team"), new DriveInfo("/Volumes/Team/Work") };

		Assert.Equal(expected, DatabaseFiles.DriveForPath(path, drives).RootDirectory.FullName);
	}

	private static void MakeLayers(SdeDatabase db, string name)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.LayersPath, Pooling = false }.ToString());
		c.Open();
		c.Execute("CREATE TABLE IF NOT EXISTS layer_names (name TEXT); DELETE FROM layer_names; INSERT INTO layer_names VALUES (@name)", new { name });
	}

	private static string LayerName(string gpkg)
	{
		using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = gpkg, Pooling = false }.ToString());
		c.Open();
		return c.ExecuteScalar<string>("SELECT name FROM layer_names");
	}

	private static void AddDocument(TempDatabase t, AssessmentFile f, string fileName)
	{
		Directory.CreateDirectory(t.Database.DocumentsFolder);
		File.WriteAllText(Path.Combine(t.Database.DocumentsFolder, fileName), "pdf");
		using SqliteConnection c = t.Database.Connect();
		c.Execute("INSERT INTO Document (DocumentID, PropertyID, Kind, FileName) VALUES (@id, @pid, 'ElevationCertificate', @fileName)",
			new { id = Guid.NewGuid().ToString("D"), pid = f.Property.PropertyID.ToString("D"), fileName });
	}

	private static void AddPhoto(TempDatabase t, AssessmentFile f, string fileName)
	{
		Directory.CreateDirectory(t.Store.AttachmentsFolder);
		File.WriteAllText(Path.Combine(t.Store.AttachmentsFolder, fileName), "photo");
		AssessmentFile loaded = t.Store.LoadAssessment(f.Assessment.AssessmentID);
		loaded.Attachments.Add(new AttachmentRecord { FileName = fileName, Active = true, AttachmentType = "Photo" });
		t.Store.SaveAssessment(loaded);
	}

	[Fact]
	public void Lease_SharedLeasesLiveTogether_ButExclusiveNeedsTheDatabaseToItself()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		using TempDatabase t = new TempDatabase();
		using DatabaseLease app = DatabaseLease.TryShared(t.Database.LockPath);
		Assert.NotNull(app);
		using (DatabaseLease assistant = DatabaseLease.TryShared(t.Database.LockPath))
		{
			Assert.NotNull(assistant);
			Assert.Null(DatabaseLease.TryExclusive(t.Database.LockPath));
			Assert.False(app.TryUpgrade());
		}
		Assert.True(app.TryUpgrade());
		Assert.Null(DatabaseLease.TryShared(t.Database.LockPath));
		app.Downgrade();
		using DatabaseLease later = DatabaseLease.TryShared(t.Database.LockPath);
		Assert.NotNull(later);
	}

	[Fact]
	public void Restore_IsRefused_WhileAnotherCopyOfSdeHasTheDatabaseOpen()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		using TempDatabase t = new TempDatabase();
		BackupService backups = new BackupService(t.Database);
		BackupInfo empty = backups.BackUp("test");
		SampleCases.RanchFlood(t.Store);
		using DatabaseLease app = DatabaseLease.TryShared(t.Database.LockPath);
		using (DatabaseLease assistant = DatabaseLease.TryShared(t.Database.LockPath))
		{
			Assert.Throws<InvalidOperationException>(() => backups.Restore(empty, app));
			Assert.Equal((1, 1), t.Store.Counts());
		}
		backups.Restore(empty, app);
		Assert.Equal((0, 0), new SdeStore(SdeDatabase.Open(t.Database.FilePath)).Counts());
		Assert.False(app.IsExclusive);
	}

	[Fact]
	public void BackUp_TakesTheLayersAndDocuments_AndLinksUnchangedLayers()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		AddDocument(t, f, "ec.pdf");
		MakeLayers(t.Database, "first");
		BackupService backups = new BackupService(t.Database, () => new DateTime(2026, 10, 1, 9, 0, 0));
		BackupInfo one = backups.BackUp("one");
		Assert.True(File.Exists(Path.Combine(one.Folder, "documents", "ec.pdf")));
		Assert.Equal("first", LayerName(Path.Combine(one.Folder, BackupService.LayersFileName)));

		Thread.Sleep(1100);
		BackupInfo two = new BackupService(t.Database, () => new DateTime(2026, 10, 1, 10, 0, 0)).BackUp("two");
		string copyOne = Path.Combine(one.Folder, BackupService.LayersFileName);
		string copyTwo = Path.Combine(two.Folder, BackupService.LayersFileName);
		// Unchanged since the last backup: the same file, not a second copy.
		Assert.Equal(File.GetLastWriteTimeUtc(copyOne), File.GetLastWriteTimeUtc(copyTwo));
		Assert.Equal("first", LayerName(copyTwo));
	}

	[Fact]
	public void NewBackup_DoesNotReuseDamagedLayersEvenWhenTheyLookNewer()
	{
		using TempDatabase t = new TempDatabase();
		MakeLayers(t.Database, "healthy");
		DateTime now = DateTime.Now;
		BackupService backups = new BackupService(t.Database, () => now, keep: 1);
		string layers = Path.Combine(backups.BackUp("first").Folder, BackupService.LayersFileName);
		File.WriteAllText(layers, "damaged");
		File.SetLastWriteTime(layers, now.AddHours(1));

		now = now.AddMinutes(1);
		BackupInfo current = backups.BackUp("current");
		Assert.True(backups.CanRestore(current));
		Assert.Equal("healthy", LayerName(Path.Combine(current.Folder, BackupService.LayersFileName)));
		Assert.Equal("current", Assert.Single(backups.List()).Reason);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void CatchingUpWithDamagedLayers_KeepsTheUsableSecondCopy(bool onOpen)
	{
		using TempDatabase t = new TempDatabase();
		string second = Directory.CreateDirectory(Path.Combine(t.Folder, "Second")).FullName;
		DateTime now = DateTime.Now.AddMinutes(1);
		BackupService backups = new BackupService(t.Database, () => now, keep: 1, secondFolder: second);
		MakeLayers(t.Database, "older");
		backups.BackUp("older");
		now = now.AddMinutes(1);
		MakeLayers(t.Database, "newest");
		BackupInfo newest = new BackupService(t.Database, () => now, keep: 1).BackUp("newest");
		string layers = Path.Combine(newest.Folder, BackupService.LayersFileName);
		File.Delete(layers);
		File.WriteAllText(layers, "corrupt");
		Assert.Equal("ok", BackupService.Check(Path.Combine(newest.Folder, "sde.sqlite")));

		Assert.Null(onOpen ? backups.BackUpIfNoneToday() : backups.BackUpIfChanged());

		BackupInfo bad = Assert.Single(backups.Second.List(), b => b.Reason == "newest");
		Assert.False(backups.CanRestore(bad));
		Assert.Throws<InvalidOperationException>(() => backups.Restore(bad));
		Assert.Equal("newest", LayerName(t.Database.LayersPath));
		BackupInfo good = Assert.Single(backups.Second.List(), b => b.Reason == "older");
		backups.Restore(good);
		Assert.Equal("older", LayerName(t.Database.LayersPath));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void MissingReferencedFile_PreventsRestoreAndRotationAtBothDestinations(bool photo)
	{
		using TempDatabase t = new TempDatabase();
		string second = Directory.CreateDirectory(Path.Combine(t.Folder, "Second")).FullName;
		DateTime now = DateTime.Now;
		BackupService backups = new BackupService(t.Database, () => now, keep: 1, secondFolder: second);
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		backups.BackUp("older");
		if (photo)
		{
			AddPhoto(t, file, "camera.jpg");
			File.Delete(Path.Combine(t.Database.AttachmentsFolder, "camera.jpg"));
		}
		else
		{
			AddDocument(t, file, "survey.pdf");
			File.Delete(Path.Combine(t.Database.DocumentsFolder, "survey.pdf"));
		}
		now = now.AddMinutes(1);
		backups.BackUp("incomplete");
		foreach (BackupService folder in new[] { backups, backups.Second })
		{
			BackupInfo incomplete = Assert.Single(folder.List(), b => b.Reason == "incomplete");
			Assert.False(backups.CanRestore(incomplete));
			Assert.Throws<InvalidOperationException>(() => backups.Restore(incomplete));
			Assert.True(backups.CanRestore(Assert.Single(folder.List(), b => b.Reason == "older")));
			Assert.Equal(2, folder.List().Count);
		}
	}

	[Fact]
	public void Restore_PutsBackTheLayers_AndListingIsCheapUnlessCountsAreAsked()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		MakeLayers(t.Database, "before");
		BackupService backups = new BackupService(t.Database);
		BackupInfo taken = backups.BackUp("test");
		MakeLayers(t.Database, "after");

		BackupInfo listed = Assert.Single(backups.List());
		Assert.Null(listed.Structures);
		Assert.Equal(1, Assert.Single(backups.List(withCounts: true)).Structures);

		backups.Restore(taken);
		Assert.Equal("before", LayerName(t.Database.LayersPath));
		Assert.False(File.Exists(t.Database.LayersPath + ".restoring"));
		Assert.False(File.Exists(t.Database.FilePath + ".restoring"));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Restore_ReopenFailureReversesLayerInstallationOrRemovalAndAddedAssets(bool backupHasLayers)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		AddPhoto(t, file, "front.jpg");
		AddDocument(t, file, "survey.pdf");
		if (backupHasLayers)
		{
			MakeLayers(t.Database, "backup");
		}
		BackupService service = new BackupService(t.Database);
		BackupInfo backup = service.BackUp("original");
		string photo = Path.Combine(t.Database.AttachmentsFolder, "front.jpg");
		string document = Path.Combine(t.Database.DocumentsFolder, "survey.pdf");
		File.Delete(photo);
		File.Delete(document);
		t.Store.SetSetting("Generation", "live");
		MakeLayers(t.Database, "live");
		using DatabaseLease lease = DatabaseLease.TryShared(t.Database.LockPath);
		InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => service.Restore(backup, lease, reopened =>
		{
			Assert.True(OperatingSystem.IsWindows() || lease.IsExclusive);
			Assert.Null(new SdeStore(reopened).GetSetting<string>("Generation"));
			Assert.Equal(backupHasLayers, File.Exists(reopened.LayersPath));
			Assert.Equal("photo", File.ReadAllText(photo));
			Assert.Equal("pdf", File.ReadAllText(document));
			Assert.Throws<IOException>(() => t.Store.SetSetting("Generation", "stale"));
			throw new InvalidOperationException("reopening failed");
		}));
		Assert.Equal("reopening failed", error.Message);
		Assert.False(t.Database.RestorePending);
		Assert.False(File.Exists(photo));
		Assert.False(File.Exists(document));
		Assert.Equal("live", t.Store.GetSetting<string>("Generation"));
		Assert.Equal("live", LayerName(t.Database.LayersPath));
		Assert.False(Directory.Exists(t.Database.RestoreFolder));
	}

	[Fact]
	public void Restore_FailedRollbackKeepsRecoveryFilesAndBlocksOrdinaryWrites()
	{
		using TempDatabase t = new TempDatabase();
		BackupService service = new BackupService(t.Database);
		BackupInfo backup = service.BackUp("original");
		SampleCases.RanchFlood(t.Store);
		MakeLayers(t.Database, "live");
		IOException error = Assert.Throws<IOException>(() => service.Restore(backup, null, reopened =>
		{
			// Block the return of the old file after the new one was installed.
			File.Delete(reopened.FilePath);
			Directory.CreateDirectory(reopened.FilePath);
			throw new InvalidOperationException("reopening failed");
		}, folder => File.WriteAllText(Path.Combine(folder, "pending.txt"), "unsaved")));

		Assert.Contains("recovery", error.Message);
		Assert.True(t.Database.RestorePending);
		Assert.Throws<IOException>(() => t.Store.SetSetting("Generation", "stale"));
		Assert.False(t.Database.TryOptimize(out _));
		Assert.Equal("unsaved", File.ReadAllText(Path.Combine(t.Database.RestoreFolder, "pending.txt")));
		string previous = Path.Combine(t.Database.OriginalFiles, "sde.sqlite");
		Assert.Equal("ok", BackupService.Check(previous));
		Assert.Equal("live", LayerName(previous + ".layers.gpkg"));
		Directory.Delete(t.Database.FilePath);
		Assert.Throws<IOException>(() => SdeDatabase.OpenOrCreate(t.Database.FilePath));
		Assert.False(File.Exists(t.Database.FilePath));
		Assert.Contains(service.List(), b => b.Reason == "before restore");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Restore_OverDamagedLayers_KeepsTheOriginalBytesAndLog(bool looksUnchanged)
	{
		using TempDatabase t = new TempDatabase();
		string second = Directory.CreateDirectory(Path.Combine(t.Folder, "Second")).FullName;
		DateTime now = DateTime.Now;
		BackupService backups = new BackupService(t.Database, () => now, keep: 1, secondFolder: second);
		MakeLayers(t.Database, "healthy");
		BackupInfo good = backups.BackUp("healthy");
		byte[] damaged = "Not a SQLite GeoPackage"u8.ToArray();
		byte[] log = "Damaged layers log"u8.ToArray();
		File.WriteAllBytes(t.Database.LayersPath, damaged);
		File.WriteAllBytes(t.Database.LayersPath + "-wal", log);
		DateTime earlier = File.GetLastWriteTime(Path.Combine(good.Folder, BackupService.LayersFileName));
		DateTime written = looksUnchanged ? earlier.AddMinutes(-1) : earlier.AddMinutes(1);
		File.SetLastWriteTime(t.Database.LayersPath, written);
		File.SetLastWriteTime(t.Database.LayersPath + "-wal", written);
		now = now.AddMinutes(5);

		BackupInfo safety = backups.Restore(good);

		Assert.Equal("healthy", LayerName(t.Database.LayersPath));
		Assert.False(File.Exists(t.Database.LayersPath + "-wal"));
		foreach (BackupService folder in new[] { backups, backups.Second })
		{
			List<BackupInfo> copies = folder.List();
			Assert.Contains(copies, copy => copy.Reason == "healthy");
			BackupInfo before = Assert.Single(copies, copy => copy.Reason == "before restore");
			string layers = Path.Combine(before.Folder, BackupService.LayersFileName);
			Assert.Equal(damaged, File.ReadAllBytes(layers));
			Assert.Equal(log, File.ReadAllBytes(layers + "-wal"));
		}
		Assert.Throws<InvalidOperationException>(() => backups.Restore(safety));
		Assert.Equal("healthy", LayerName(t.Database.LayersPath));

		now = now.AddMinutes(5);
		BackupInfo next = backups.BackUp("after restore");
		Assert.Equal("healthy", LayerName(Path.Combine(next.Folder, BackupService.LayersFileName)));
	}

	[Fact]
	public void CopyingADatabase_TakesItsPhotosDocumentsAndLayers()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		AddPhoto(t, f, "a.jpg");
		AddDocument(t, f, "ec.pdf");
		MakeLayers(t.Database, "layers");
		File.WriteAllText(Path.Combine(t.Store.AttachmentsFolder, "someone-elses.jpg"), "photo");
		string copy = Path.Combine(t.Folder, "elsewhere", "copy.sqlite");

		DatabaseFiles.Copy(t.Database, copy);

		string folder = Path.GetDirectoryName(copy)!;
		Assert.True(File.Exists(Path.Combine(folder, "attachments", "a.jpg")));
		Assert.False(File.Exists(Path.Combine(folder, "attachments", "someone-elses.jpg")));
		Assert.True(File.Exists(Path.Combine(folder, "documents", "ec.pdf")));
		Assert.Equal("layers", LayerName(copy + ".layers.gpkg"));
		SdeDatabase opened = SdeDatabase.Open(copy);
		Assert.Equal((1, 1), new SdeStore(opened).Counts());
		Assert.Equal(t.Database.DatabaseId, opened.DatabaseId);
		Assert.True(File.Exists(t.Database.FilePath));
		Assert.Throws<IOException>(() => DatabaseFiles.Copy(t.Database, copy));
	}

	[Fact]
	public void MovingADatabase_RemovesTheOriginal_ButKeepsPhotosAnotherDatabaseUses()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		AddPhoto(t, f, "mine.jpg");
		AddPhoto(t, f, "shared.jpg");
		// Another database in the same folder uses one of the photos too (they share the attachments folder).
		SdeStore neighbour = new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "neighbour.sqlite")));
		AssessmentFile n = SampleCases.RanchFlood(neighbour);
		n.Attachments.Add(new AttachmentRecord { FileName = "shared.jpg", Active = true, AttachmentType = "Photo" });
		neighbour.SaveAssessment(n);
		string moved = Path.Combine(t.Folder, "moved", "sde.sqlite");

		using (DatabaseLease other = DatabaseLease.TryShared(t.Database.LockPath))
		{
			Assert.Throws<InvalidOperationException>(() => DatabaseFiles.Move(t.Database, moved));
			Assert.False(File.Exists(moved));
		}
		DatabaseFiles.Move(t.Database, moved);

		Assert.False(File.Exists(t.Database.FilePath));
		Assert.False(File.Exists(Path.Combine(t.Store.AttachmentsFolder, "mine.jpg")));
		Assert.True(File.Exists(Path.Combine(t.Store.AttachmentsFolder, "shared.jpg")));
		Assert.True(File.Exists(Path.Combine(t.Folder, "moved", "attachments", "mine.jpg")));
		Assert.Equal((1, 1), new SdeStore(SdeDatabase.Open(moved)).Counts());
	}
	[Fact]
	public void Move_KeepsTheOriginalIfTheDestinationCannotReopen()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		using TempDatabase source = new TempDatabase();
		AssessmentFile assessment = SampleCases.RanchFlood(source.Store);
		AddPhoto(source, assessment, "wall.jpg");
		string destination = Path.Combine(source.Folder, "moved", "sde.sqlite");

		Assert.Throws<IOException>(() => DatabaseFiles.Move(source.Database, destination,
			beforeRemovingSource: () => throw new IOException("Destination unavailable.")));

		Assert.Equal((1, 1), source.Store.Counts());
		Assert.True(File.Exists(Path.Combine(source.Store.AttachmentsFolder, "wall.jpg")));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Move_ReopensTheDestinationBeforePruningFilesSharedWithASibling(bool unreadableSibling)
	{
		using TempDatabase source = new TempDatabase();
		AssessmentFile assessment = SampleCases.RanchFlood(source.Store);
		AddPhoto(source, assessment, "shared.jpg");
		AddDocument(source, assessment, "unshared.pdf");
		string siblingPath = Path.Combine(source.Folder, "neighbour.SQLITE");
		if (unreadableSibling)
		{
			File.WriteAllText(siblingPath, "Not a database");
		}
		else
		{
			SdeStore sibling = new SdeStore(SdeDatabase.Create(siblingPath));
			AssessmentFile neighbour = SampleCases.RanchFlood(sibling);
			neighbour.Attachments.Add(new AttachmentRecord { FileName = "SHARED.JPG", Active = true, AttachmentType = "Photo" });
			sibling.SaveAssessment(neighbour);
		}
		string destination = Path.Combine(source.Folder, "moved", "sde.sqlite");
		string photo = Path.Combine(source.Database.AttachmentsFolder, "shared.jpg");
		string document = Path.Combine(source.Database.DocumentsFolder, "unshared.pdf");

		DatabaseFiles.Move(source.Database, destination, beforeRemovingSource: () =>
		{
			Assert.True(File.Exists(source.Database.FilePath));
			Assert.True(File.Exists(photo));
			Assert.True(File.Exists(document));
			SdeStore reopened = new SdeStore(SdeDatabase.Open(destination));
			Assert.Equal((1, 1), reopened.Counts());
			Assert.True(File.Exists(Path.Combine(reopened.Database.AttachmentsFolder, "shared.jpg")));
			Assert.True(File.Exists(Path.Combine(reopened.Database.DocumentsFolder, "unshared.pdf")));
		});

		Assert.False(File.Exists(source.Database.FilePath));
		Assert.True(File.Exists(photo));
		Assert.Equal(unreadableSibling, File.Exists(document));
	}
}
