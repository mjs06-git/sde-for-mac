using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Core.Exchange;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Recently deleted (soft delete with FEMA's Active flag, restore, purge after 30 days) and automatic backups.</summary>
public class TrashAndBackupTests
{
	private sealed class TestClock
	{
		public DateTime Now { get; set; } = new DateTime(2026, 10, 1, 9, 0, 0);
	}

	private static string Photo(TempDatabase t, AssessmentFile f, string name)
	{
		string source = Path.Combine(t.Folder, name);
		File.WriteAllBytes(source, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
		AttachmentRecord a = t.Store.ImportPhoto(f.Assessment.AssessmentID, source, name);
		f.Attachments.Add(a);
		t.Store.SaveAssessment(f);
		return t.Store.PhotoPath(a);
	}

	[Fact]
	public void TrashedStructure_IsHiddenEverywhere_AndComesBackWithItsAssessments()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		Guid pid = f.Property.PropertyID;
		AssessmentFile second = t.Store.CreateAssessment(pid, false);
		t.Store.TrashProperty(pid);

		Assert.Equal((0, 0), t.Store.Counts());
		Assert.Empty(t.Store.ListStructures());
		Assert.Empty(t.Store.LoadAllAssessments());
		Assert.Empty(new ExchangeService(t.Store).ReadDataset().Properties);
		DeletedItemRecord item = Assert.Single(t.Store.GetDeletedItems());
		Assert.Equal(DeletedKind.Structure, item.Value);
		Assert.Equal("123 River Street", item.Label);
		Assert.Equal(item.DeletedOn.AddDays(SdeStore.DefaultKeepDays), item.PurgeAfter);

		t.Store.Restore(item.ItemKey);
		Assert.Equal((1, 2), t.Store.Counts());
		Assert.Empty(t.Store.GetDeletedItems());
		Assert.Contains(t.Store.GetPropertyHistory(pid), h => h.Label == "Restored from Recently deleted");
		Assert.NotNull(t.Store.LoadAssessment(second.Assessment.AssessmentID));
	}

	[Fact]
	public void TrashedAssessment_RestoresItsStructure_IfThatWasDeletedToo()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		AssessmentFile other = t.Store.CreateAssessment(f.Property.PropertyID, false);
		t.Store.TrashAssessment(other.Assessment.AssessmentID);
		Assert.Equal((1, 1), t.Store.Counts());
		t.Store.TrashProperty(f.Property.PropertyID);
		Assert.Equal(2, t.Store.GetDeletedItems().Count);

		t.Store.Restore("A:" + other.Assessment.AssessmentID.ToString("D"));
		// Its structure was in Recently deleted, so it comes back too, with the assessment that was deleted with it.
		Assert.Equal((1, 2), t.Store.Counts());
		Assert.Empty(t.Store.GetDeletedItems());
	}

	[Fact]
	public void FinalAssessments_CantBeDeleted()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		t.Store.SetStatus(f.Assessment.AssessmentID, AssessmentStatus.Final);
		Assert.Throws<AssessmentLockedException>(() => t.Store.TrashAssessment(f.Assessment.AssessmentID));
		Assert.Throws<AssessmentLockedException>(() => t.Store.TrashProperty(f.Property.PropertyID));
		Assert.Equal((1, 1), t.Store.Counts());
	}

	[Fact]
	public void RemovedPhoto_GoesToRecentlyDeleted_AndCanBeRestored_OrPurged()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string path = Photo(t, f, "porch.png");
		f = t.Store.LoadAssessment(f.Assessment.AssessmentID);
		f.Attachments.Single().Active = false;      // what the editor's Remove does
		t.Store.SaveAssessment(f);

		Assert.Empty(t.Store.LoadAssessment(f.Assessment.AssessmentID).Attachments);
		Assert.Empty(new ExchangeService(t.Store).ReadDataset().Attachments);
		Assert.True(File.Exists(path));
		DeletedItemRecord item = Assert.Single(t.Store.GetDeletedItems());
		Assert.Equal(DeletedKind.Photo, item.Value);
		Assert.Contains(t.Store.GetHistory(f.Assessment.AssessmentID), h => h.Label == "Photo removed");

		// Saving again (the editor still has the inactive photo, or reloaded without it) keeps it restorable.
		t.Store.SaveAssessment(t.Store.LoadAssessment(f.Assessment.AssessmentID));
		t.Store.Restore(item.ItemKey);
		Assert.Single(t.Store.LoadAssessment(f.Assessment.AssessmentID).Attachments);

		f = t.Store.LoadAssessment(f.Assessment.AssessmentID);
		f.Attachments.Single().Active = false;
		t.Store.SaveAssessment(f);
		t.Store.Purge(Assert.Single(t.Store.GetDeletedItems()).ItemKey);
		Assert.False(File.Exists(path));
		using SqliteConnection c = t.Database.Connect();
		Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM Attachment"));
	}

	[Fact]
	public void PurgeExpired_RemovesOnlyWhatIsOlderThan30Days_WithItsFiles()
	{
		using TempDatabase t = new TempDatabase();
		TestClock clock = new TestClock();
		t.Store.Clock = () => clock.Now;
		AssessmentFile old = SampleCases.RanchFlood(t.Store);
		string oldPhoto = Photo(t, old, "old.png");
		t.Store.TrashProperty(old.Property.PropertyID);
		clock.Now = clock.Now.AddDays(10);
		AssessmentFile recent = SampleCases.RanchFlood(t.Store);
		t.Store.TrashProperty(recent.Property.PropertyID);

		clock.Now = clock.Now.AddDays(SdeStore.DefaultKeepDays - 5);
		Assert.Equal(1, t.Store.PurgeExpired());
		Assert.False(File.Exists(oldPhoto));
		Assert.Null(t.Store.GetProperty(old.Property.PropertyID));
		Assert.NotNull(t.Store.GetProperty(recent.Property.PropertyID));
		Assert.Single(t.Store.GetDeletedItems());
	}

	[Fact]
	public void TrashKeepDays_AppliesToNewItems_AndMovesWhatIsThereNow()
	{
		using TempDatabase t = new TempDatabase();
		TestClock clock = new TestClock();
		t.Store.Clock = () => clock.Now;
		Assert.Equal(SdeStore.DefaultKeepDays, t.Store.GetTrashKeepDays());
		AssessmentFile old = SampleCases.RanchFlood(t.Store);
		t.Store.TrashProperty(old.Property.PropertyID);

		t.Store.SetTrashKeepDays(90);
		Assert.Equal(90, t.Store.GetTrashKeepDays());
		DeletedItemRecord moved = Assert.Single(t.Store.GetDeletedItems());
		Assert.Equal(moved.DeletedOn.AddDays(90), moved.PurgeAfter);
		AssessmentFile recent = SampleCases.RanchFlood(t.Store);
		t.Store.TrashProperty(recent.Property.PropertyID);
		Assert.All(t.Store.GetDeletedItems(), i => Assert.Equal(i.DeletedOn.AddDays(90), i.PurgeAfter));

		clock.Now = clock.Now.AddDays(45);
		Assert.Equal(0, t.Store.PurgeExpired());   // the old default would have removed both by now

		t.Store.SetTrashKeepDays(7);
		Assert.Equal(2, t.Store.PurgeExpired());
		Assert.Empty(t.Store.GetDeletedItems());
	}

	[Fact]
	public void PurgeExpired_DropsRowsWhoseTargetAnOlderVersionDeleted()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		t.Store.TrashProperty(f.Property.PropertyID);
		t.Store.DeleteProperty(f.Property.PropertyID);   // what v1.5's Delete does
		t.Store.PurgeExpired();
		Assert.Empty(t.Store.GetDeletedItems());
	}

	[Fact]
	public void Import_ReplacesWhatIsInRecentlyDeleted_InsteadOfSkippingIt()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		ExchangeService x = new ExchangeService(t.Store);
		(string folder, _) = x.Export(x.ReadDataset(), t.Folder);
		t.Store.TrashProperty(f.Property.PropertyID);

		ImportResult r = x.ImportFolder(folder, ExistingRecordAction.Skip);
		Assert.Equal(1, r.AssessmentsAdded);
		Assert.Contains(r.Warnings, w => w.Contains("Recently deleted"));
		Assert.Equal((1, 1), t.Store.Counts());
		Assert.Empty(t.Store.GetDeletedItems());
	}

	[Fact]
	public void SaveImport_TakesTheLinkFromATrashedAssessment()
	{
		using TempDatabase t = new TempDatabase();
		PropertyRecord p = new PropertyRecord { Active = true, StreetNumber = "1", StreetName = "Oak", StructureTypeID = 1 };
		AssessmentFile first = AssessmentFile.CreateNew(p);
		t.Store.SaveImport(new[] { new ImportedAssessment { File = first, Link = new ExternalLinkRecord { Source = "Test", RecordId = "R-1" } } });
		t.Store.TrashAssessment(first.Assessment.AssessmentID);
		AssessmentFile again = AssessmentFile.CreateNew(new PropertyRecord { Active = true, StreetNumber = "1", StreetName = "Oak", StructureTypeID = 1 });
		t.Store.SaveImport(new[] { new ImportedAssessment { File = again, Link = new ExternalLinkRecord { Source = "Test", RecordId = "R-1" } } });
		Assert.Equal(again.Assessment.AssessmentID, Assert.Single(t.Store.GetExternalLinks("Test")).AssessmentID);
	}

	// ───────────── Backups ─────────────

	[Fact]
	public void BackUp_CopiesTheDatabaseAndPhotos_AndKeepsTheNewest14()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string photo = Photo(t, f, "front.png");
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now);

		BackupInfo first = b.BackUp("test");
		Assert.Equal((1, 1), (first.Structures, first.Assessments));
		Assert.Equal("test", first.Reason);
		Assert.True(File.Exists(Path.Combine(first.Folder, "attachments", Path.GetFileName(photo))));
		Assert.StartsWith(Path.Combine(t.Folder, BackupService.FolderName), first.Folder);

		for (int i = 0; i < 20; i++)
		{
			now = now.AddHours(1);
			b.BackUp(null);
		}
		List<BackupInfo> kept = b.List();
		Assert.Equal(BackupService.DefaultKeep, kept.Count);
		Assert.Equal(now, kept[0].TakenOn);
		Assert.DoesNotContain(kept, k => k.Reason == "test");
	}

	[Fact]
	public void BackUp_KeepsTheNumberAskedFor()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		for (int i = 0; i < 6; i++)
		{
			now = now.AddHours(1);
			new BackupService(t.Database, () => now, keep: 10).BackUp(null);
		}
		Assert.Equal(6, new BackupService(t.Database).List().Count);

		now = now.AddHours(1);
		new BackupService(t.Database, () => now, keep: 3).BackUp(null);
		List<BackupInfo> kept = new BackupService(t.Database).List();
		Assert.Equal(3, kept.Count);
		Assert.Equal(now, kept[0].TakenOn);
	}

	[Fact]
	public void AutomaticBackups_OncePerDayOnOpen_AndOnQuitOnlyWhenChanged()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		DateTime now = DateTime.Now.AddMinutes(1);
		BackupService b = new BackupService(t.Database, () => now);
		Assert.NotNull(b.BackUpIfNoneToday());
		now = now.AddMinutes(1);
		Assert.Null(b.BackUpIfNoneToday());
		Assert.Null(b.BackUpIfChanged());                 // nothing written since
		now = now.AddDays(1);
		Assert.NotNull(b.BackUpIfNoneToday());
	}

	[Fact]
	public void DivergedLegacyCopies_HaveIndependentUpgradesRetentionAndRestoreInBothFolders()
	{
		using TempDatabase original = new TempDatabase();
		string primary = Directory.CreateDirectory(Path.Combine(original.Folder, "Primary")).FullName;
		string second = Directory.CreateDirectory(Path.Combine(original.Folder, "Second")).FullName;
		string clone = Path.Combine(Directory.CreateDirectory(Path.Combine(original.Folder, "Clone")).FullName, "sde.sqlite");
		SampleCases.RanchFlood(original.Store);
		using (SqliteConnection c = original.Database.Connect())
		{
			c.Execute("""
				DELETE FROM MacSetting WHERE Key = 'DatabaseId';
				UPDATE SchemaInfo SET Value = '2' WHERE Key = 'MacSchemaVersion';
				VACUUM INTO @clone;
				UPDATE Property SET OwnerLastName = 'First';
				""", new { clone });
		}
		using (SqliteConnection c = new SqliteConnection($"Data Source={clone};Pooling=False"))
		{
			c.Open();
			c.Execute("UPDATE Property SET OwnerLastName = 'Second'");
		}
		DateTime now = DateTime.Now;
		BackupService Service(SdeDatabase db) => new BackupService(db, () => now, primary, keep: 1, secondFolder: second);
		void BeforeUpgrade(SdeDatabase db) => Service(db).BackUp(BackupService.BeforeUpgradeReason);
		SdeDatabase a = SdeDatabase.Open(original.Database.FilePath, BeforeUpgrade);
		SdeDatabase b = SdeDatabase.Open(clone, BeforeUpgrade);
		Assert.NotEqual(a.DatabaseId, b.DatabaseId);
		Assert.NotEqual(Service(a).BackupsFolder, Service(b).BackupsFolder);
		Assert.Throws<InvalidOperationException>(() => Service(a).Restore(Assert.Single(Service(b).Second.List())));
		foreach ((SdeDatabase db, string expected) in new[] { (b, "Second"), (a, "First") })
		{
			BackupService service = Service(db);
			foreach (BackupService folder in new[] { service, service.Second })
			{
				BackupInfo before = Assert.Single(folder.List(), item => item.Reason == BackupService.BeforeUpgradeReason);
				string snapshot = Path.Combine(before.Folder, "sde.sqlite");
				Assert.Equal(Guid.Empty, SdeDatabase.OpenReadOnly(snapshot).DatabaseId);
				db.InTransaction((c, tx) => c.Execute("UPDATE Property SET OwnerLastName = 'Edited'", transaction: tx));
				now = now.AddMinutes(1);
				service.Restore(before);
				SdeDatabase reopened = SdeDatabase.Open(db.FilePath);
				Assert.Equal(db.DatabaseId, reopened.DatabaseId);
				Assert.Equal(expected, reopened.Read(c => c.ExecuteScalar<string>("SELECT OwnerLastName FROM Property")));
				Assert.True(SdeDatabase.NeedsUpgrade(snapshot));
			}
			now = now.AddMinutes(1);
			service.BackUp("newest");
			Assert.Equal("newest", Assert.Single(service.List()).Reason);
			Assert.Equal("newest", Assert.Single(service.Second.List()).Reason);
		}
	}

	[Fact]
	public void LegacySnapshotWithoutOwnershipMetadata_KeepsTheLiveId()
	{
		using TempDatabase t = new TempDatabase();
		BackupService service = new BackupService(t.Database);
		Guid original = t.Database.DatabaseId;
		BackupInfo backup = service.BackUp("old");
		string path = Path.Combine(backup.Folder, "sde.sqlite");
		using (SqliteConnection c = new SqliteConnection($"Data Source={path};Pooling=False"))
		{
			c.Open();
			c.Execute("DELETE FROM MacSetting WHERE Key = 'DatabaseId'; UPDATE SchemaInfo SET Value = '2' WHERE Key = 'MacSchemaVersion'");
		}
		service.Restore(backup);
		Assert.Equal(original, SdeDatabase.Open(t.Database.FilePath).DatabaseId);
		Assert.Equal(Guid.Empty, SdeDatabase.OpenReadOnly(path).DatabaseId);
	}

	[Fact]
	public void DamagedLiveSettings_DoNotClaimTheHistoricalAllZeroFolder()
	{
		using TempDatabase t = new TempDatabase();
		string chosen = Directory.CreateDirectory(Path.Combine(t.Folder, "Chosen")).FullName;
		BackupInfo backup = new BackupService(t.Database).BackUp("old");
		string unowned = Directory.CreateDirectory(Path.Combine(chosen, "sde 00000000")).FullName;
		string historical = Path.Combine(unowned, Path.GetFileName(backup.Folder));
		Directory.Move(backup.Folder, historical);
		t.Database.InTransaction((c, tx) => c.Execute("DROP TABLE MacSetting", transaction: tx));
		BackupService cold = new BackupService(SdeDatabase.OpenReadOnly(t.Database.FilePath), folder: chosen);
		Assert.Empty(cold.List());
		Assert.True(Directory.Exists(historical));
	}

	[Fact]
	public void Restore_DoesNotRelyOnACachedIdAfterTheDatabaseAtThePathChanges()
	{
		using TempDatabase t = new TempDatabase();
		BackupService service = new BackupService(t.Database);
		BackupInfo original = service.BackUp("first");
		Guid cached = t.Database.DatabaseId;
		Guid replacement = Guid.NewGuid();
		t.Store.SetSetting(SdeDatabase.DatabaseIdKey, replacement);

		Assert.Equal(cached, t.Database.DatabaseId);
		Assert.False(service.CanRestore(original));
		Assert.Throws<InvalidOperationException>(() => service.Restore(original));
		Assert.Single(service.List());
		Assert.Equal(replacement, SdeDatabase.OpenReadOnly(t.Database.FilePath).DatabaseId);
	}

	[Fact]
	public void NewOwnerAtTheSamePath_NeitherReusesNorPrunesTheOtherDatabasesFiles()
	{
		using TempDatabase t = new TempDatabase();
		DateTime now = DateTime.Now;
		string live = Path.Combine(t.Database.AttachmentsFolder, "front.jpg");
		File.WriteAllText(live, "first");
		BackupInfo first = new BackupService(t.Database, () => now).BackUp("old");
		t.Store.SetSetting(SdeDatabase.DatabaseIdKey, Guid.NewGuid());
		File.Delete(live);
		File.WriteAllText(live, "other");
		BackupService next = new BackupService(SdeDatabase.Open(t.Database.FilePath), () => now.AddHours(1), keep: 1);

		BackupInfo other = next.BackUpIfNoneToday();

		Assert.NotNull(other);
		Assert.Equal("first", File.ReadAllText(Path.Combine(first.Folder, "attachments", "front.jpg")));
		Assert.Equal("other", File.ReadAllText(Path.Combine(other.Folder, "attachments", "front.jpg")));
		Assert.False(next.CanRestore(first));
		Assert.True(next.CanRestore(other));
	}

	[Fact]
	public void Restore_RejectsAnotherDatabasesBackupBeforeMakingASafetyCopy()
	{
		using TempDatabase a = new TempDatabase();
		using TempDatabase b = new TempDatabase();
		SampleCases.RanchFlood(a.Store);
		BackupInfo backup = new BackupService(a.Database).BackUp("A");
		BackupService target = new BackupService(b.Database);
		Guid id = b.Database.DatabaseId;
		Assert.Contains("different database", Assert.Throws<InvalidOperationException>(() => target.Restore(backup)).Message);
		Assert.Empty(target.List());
		Assert.Equal(id, SdeDatabase.Open(b.Database.FilePath).DatabaseId);
		Assert.Equal((0, 0), b.Store.Counts());
	}

	[Fact]
	public void Restore_PutsTheDataBack_AfterBackingUpWhatIsThere()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now);
		BackupInfo before = b.BackUp(null);
		t.Store.TrashProperty(f.Property.PropertyID);
		t.Store.EmptyTrash();
		Assert.Equal((0, 0), t.Store.Counts());

		now = now.AddMinutes(5);
		BackupInfo safety = b.Restore(before);
		Assert.Equal("before restore", safety.Reason);
		SdeStore reopened = new SdeStore(SdeDatabase.Open(t.Database.FilePath));
		Assert.Equal((1, 1), reopened.Counts());
		Assert.Equal(2, b.List().Count);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	public void Restore_TheOldestBackupAtTheKeepLimit_KeepsItAndPutsTheDataBack(int keep)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now, keep: keep);
		BackupInfo oldest = b.BackUp(null);
		for (int i = 1; i < keep; i++)
		{
			now = now.AddMinutes(1);
			b.BackUp(null);
		}
		t.Store.TrashProperty(f.Property.PropertyID);
		t.Store.EmptyTrash();

		now = now.AddMinutes(5);
		b.Restore(oldest);

		Assert.True(Directory.Exists(oldest.Folder));   // the "before restore" backup didn't rotate it out
		Assert.Equal((1, 1), new SdeStore(SdeDatabase.Open(t.Database.FilePath)).Counts());
	}

	[Fact]
	public void Restore_OverADatabaseWithADamagedTable_KeepsARawCopyAndPutsTheDataBack()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now);
		BackupInfo good = b.BackUp(null);

		DamagePage(t.Database.FilePath, "SELECT rootpage FROM sqlite_master WHERE type = 'table' AND name = 'Property'", SqliteConnection.ClearAllPools);
		Assert.ThrowsAny<SqliteException>(() => b.BackUp(null));   // VACUUM INTO can't read the table, so an ordinary backup fails

		now = now.AddMinutes(5);
		BackupInfo safety = b.Restore(good);

		Assert.Equal("before restore", safety.Reason);
		Assert.NotNull(safety.Problem);
		Assert.True(File.Exists(Path.Combine(safety.Folder, "sde.sqlite")));
		Assert.Equal("ok", BackupService.Check(t.Database.FilePath));
		Assert.Equal((1, 1), new SdeStore(SdeDatabase.Open(t.Database.FilePath)).Counts());
	}

	[Fact]
	public void Restore_OverDamagedMacSettings_PreservesTheSafetyBackupInBothChosenFolders()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		string chosen = Directory.CreateDirectory(Path.Combine(t.Folder, "Chosen")).FullName;
		string second = Directory.CreateDirectory(Path.Combine(t.Folder, "Second")).FullName;
		DateTime now = DateTime.Now;
		BackupService b = new BackupService(t.Database, () => now, chosen, keep: 1, secondFolder: second);
		BackupInfo good = b.BackUp("healthy");
		DamagePage(t.Database.FilePath, "SELECT rootpage FROM sqlite_master WHERE name = 'MacSetting'");
		byte[] damaged = File.ReadAllBytes(t.Database.FilePath);
		now = now.AddMinutes(5);

		// Simulate restoring without an identity already cached in the open database object.
		SdeDatabase cold = SdeDatabase.OpenReadOnly(t.Database.FilePath);
		BackupInfo safety = new BackupService(cold, () => now, chosen, keep: 1, secondFolder: second).Restore(good);

		Assert.NotNull(safety.Problem);
		Assert.Equal((1, 1), new SdeStore(SdeDatabase.Open(t.Database.FilePath)).Counts());
		foreach (BackupService folder in new[] { b, b.Second })
		{
			List<BackupInfo> copies = folder.List();
			Assert.Contains(copies, copy => copy.Reason == "healthy");
			BackupInfo before = Assert.Single(copies, copy => copy.Reason == "before restore");
			Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(before.Folder, "sde.sqlite")));
		}
	}

	/// <summary>Breaks the b-tree page of one index in a SQLite file (its type byte), the kind of damage quick_check finds.</summary>
	private static void DamageAnIndex(string path, Action beforeWriting = null) =>
		DamagePage(path, "SELECT rootpage FROM sqlite_master WHERE type = 'index' AND sql IS NOT NULL ORDER BY rootpage DESC LIMIT 1", beforeWriting);

	/// <summary>Breaks the root b-tree page that <paramref name="rootPageQuery"/> names (its type byte).</summary>
	private static void DamagePage(string path, string rootPageQuery, Action beforeWriting = null)
	{
		int pageSize;
		long rootPage;
		using (SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
		{
			c.Open();
			c.Execute("PRAGMA wal_checkpoint(TRUNCATE)");
			pageSize = c.ExecuteScalar<int>("PRAGMA page_size");
			rootPage = c.ExecuteScalar<long>(rootPageQuery);
		}
		beforeWriting?.Invoke();
		using FileStream f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
		f.Position = (rootPage - 1) * pageSize;
		f.WriteByte(0x00);   // no valid b-tree page has type 0
	}

	[Fact]
	public void DamagedDatabase_IsStillBackedUp_ButNoBackupIsRemoved()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now);
		for (int i = 0; i < BackupService.DefaultKeep; i++)
		{
			now = now.AddHours(1);
			Assert.Null(b.BackUp(null).Problem);
		}

		DamageAnIndex(t.Database.FilePath, SqliteConnection.ClearAllPools);
		now = now.AddHours(1);
		BackupInfo made = b.BackUp(null);

		Assert.NotNull(made.Problem);
		Assert.Equal(BackupService.DefaultKeep + 1, b.List().Count);   // the oldest good one is kept
		Assert.Equal("ok", BackupService.Check(Path.Combine(made.Folder, "sde.sqlite")));   // VACUUM INTO rebuilt the index
	}

	[Fact]
	public void FindProblems_IsEmptyForACleanDatabase_AndListsDamage()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		BackupService b = new BackupService(t.Database);
		Assert.Empty(b.FindProblems());

		DamageAnIndex(t.Database.FilePath, SqliteConnection.ClearAllPools);
		Assert.NotEmpty(b.FindProblems());
	}

	[Fact]
	public void Restore_RefusesADamagedBackup_AndChangesNothing()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now);
		BackupInfo backup = b.BackUp(null);
		DamageAnIndex(Path.Combine(backup.Folder, "sde.sqlite"));
		Assert.NotEqual("ok", BackupService.Check(Path.Combine(backup.Folder, "sde.sqlite")));

		now = now.AddMinutes(5);
		InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => b.Restore(backup));
		Assert.Contains("damaged", ex.Message);
		Assert.Single(b.List());                                 // no "before restore" backup was made
		Assert.Equal((1, 1), t.Store.Counts());
	}

	[Fact]
	public void ChosenBackupsFolder_HoldsAFolderPerDatabase_AndReusesThePreviousBackupsPhotos()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string photo = Photo(t, f, "front.png");
		string chosen = Path.Combine(t.Folder, "Other disk");
		Directory.CreateDirectory(chosen);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now, chosen);

		byte[] original = File.ReadAllBytes(photo);
		BackupInfo first = b.BackUp(null);
		// A new file of the same size under the same name: photos never change once added, so the second backup takes
		// the first backup's copy rather than reading the live one again (which, on another disk, would copy it).
		File.Delete(photo);
		File.WriteAllBytes(photo, new byte[original.Length]);
		now = now.AddHours(1);
		BackupInfo second = b.BackUp(null);

		Assert.Equal(chosen, Path.GetDirectoryName(b.BackupsFolder));
		Assert.StartsWith(Path.GetFileNameWithoutExtension(t.Database.FilePath) + " ", Path.GetFileName(b.BackupsFolder));
		Assert.StartsWith(b.BackupsFolder, first.Folder);
		Assert.Equal(original, File.ReadAllBytes(Path.Combine(second.Folder, "attachments", Path.GetFileName(photo))));
	}

	[Theory]
	[InlineData("/Users/pat/Library/Mobile Documents/com~apple~CloudDocs/SDE/sde.sqlite", "iCloud Drive")]
	[InlineData("/Users/pat/Library/CloudStorage/OneDrive-Personal/sde.sqlite", "OneDrive")]
	[InlineData("/Users/pat/Library/CloudStorage/Dropbox/Floods/sde.sqlite", "Dropbox")]
	[InlineData("/Users/pat/Library/Application Support/SDE/sde.sqlite", null)]
	public void SharedPlace_NamesSyncedFolders(string path, string expected)
	{
		Assert.Equal(expected, DatabaseFiles.SharedPlace(path, "/Users/pat"));
	}

	[Fact]
	public void SharedPlace_KnowsDocumentsIsInICloud_OnlyWhenICloudDriveHasIt()
	{
		using TempDatabase t = new TempDatabase();
		string home = t.Folder;
		string db = Path.Combine(home, "Documents", "sde.sqlite");
		Assert.Null(DatabaseFiles.SharedPlace(db, home));

		Directory.CreateDirectory(Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs", "Documents"));
		Assert.Equal("iCloud Drive", DatabaseFiles.SharedPlace(db, home));
	}

	[Fact]
	public void SecondFolder_GetsEachBackupInAFolderForTheDatabase_AndKeepsOnlyTheNewest()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		string second = Path.Combine(t.Folder, "Cloud");
		Directory.CreateDirectory(second);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		List<bool> outcomes = new List<bool>();
		BackupService b = new BackupService(t.Database, () => now, keep: 2, secondFolder: second) { SecondCopied = outcomes.Add };
		for (int i = 0; i < 3; i++)
		{
			b.BackUp(null);
			now = now.AddDays(1);
		}

		Assert.Equal(new[] { true, true, true }, outcomes);
		Assert.StartsWith(second, b.Second.BackupsFolder);
		Assert.Contains(t.Database.DatabaseId.ToString("N")[..8], b.Second.BackupsFolder);
		Assert.Equal(2, b.List().Count);
		List<BackupInfo> copies = b.Second.List();
		Assert.Equal(b.List().Select(x => Path.GetFileName(x.Folder)), copies.Select(x => Path.GetFileName(x.Folder)));
		Assert.All(copies, c => Assert.True(b.IsInSecond(c)));
		Assert.Empty(Directory.GetDirectories(b.Second.BackupsFolder, "*.partial"));
	}

	[Fact]
	public void SecondFolder_LinksPhotosItAlreadyHas_InsteadOfCopyingThemAgain()
	{
		using TempDatabase t = new TempDatabase();
		Directory.CreateDirectory(t.Database.AttachmentsFolder);
		File.WriteAllText(Path.Combine(t.Database.AttachmentsFolder, "photo.jpg"), "photo");
		string second = Path.Combine(t.Folder, "Cloud");
		Directory.CreateDirectory(second);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now, secondFolder: second);
		b.BackUp(null);
		now = now.AddDays(1);
		b.BackUp(null);

		List<string> copies = b.Second.List().Select(x => Path.Combine(x.Folder, "attachments", "photo.jpg")).ToList();
		Assert.Equal(2, copies.Count);
		// Linked copies are one file on disk: a write through one shows in the other.
		File.AppendAllText(copies[0], " changed");
		Assert.Equal("photo changed", File.ReadAllText(copies[1]));
	}

	[Fact]
	public void MissingSecondFolder_DoesNotStopTheMainBackup_IsReported_AndIsNotCreated()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		string second = Path.Combine(t.Folder, "Unplugged disk");
		List<bool> outcomes = new List<bool>();
		BackupService b = new BackupService(t.Database, () => new DateTime(2026, 10, 1, 8, 0, 0), secondFolder: second) { SecondCopied = outcomes.Add };

		BackupInfo made = b.BackUp("opened");

		Assert.True(Directory.Exists(made.Folder));
		Assert.Equal(new[] { false }, outcomes);
		Assert.False(Directory.Exists(second));

		// Plugged in again: the next launch catches up with the newest backup even though nothing changed.
		Directory.CreateDirectory(second);
		Assert.Null(b.BackUpIfNoneToday());
		Assert.Equal(new[] { false, true }, outcomes);
		Assert.Single(b.Second.List());
	}

	[Theory]
	[InlineData(true, false, false)]
	[InlineData(false, false, false)]
	[InlineData(true, true, false)]
	[InlineData(false, true, false)]
	[InlineData(true, false, true)]
	[InlineData(false, false, true)]
	public void CatchingUpTheSecondFolder_PrunesOnlyWhenTheBackupAndLiveFilesAreHealthy(bool onOpen, bool damagedBackup, bool damagedLive)
	{
		using TempDatabase t = new TempDatabase();
		string second = Directory.CreateDirectory(Path.Combine(t.Folder, "Second")).FullName;
		DateTime now = DateTime.Now.AddMinutes(1);
		BackupService b = new BackupService(t.Database, () => now, keep: 1, secondFolder: second);
		b.BackUp("older");
		now = now.AddMinutes(1);
		BackupInfo newest = new BackupService(t.Database, () => now, keep: 1).BackUp("newest");
		if (damagedBackup)
		{
			DamageAnIndex(Path.Combine(newest.Folder, "sde.sqlite"));
		}
		if (damagedLive)
		{
			DamageAnIndex(t.Database.FilePath);
		}

		Assert.Null(onOpen ? b.BackUpIfNoneToday() : b.BackUpIfChanged());

		Assert.Equal(damagedBackup || damagedLive ? new[] { "newest", "older" } : new[] { "newest" }, b.Second.List().Select(copy => copy.Reason));
	}

	[Fact]
	public void BackupInTheSecondFolder_CanBeListedAndRestored()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string second = Path.Combine(t.Folder, "Cloud");
		Directory.CreateDirectory(second);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now, secondFolder: second);
		b.BackUp(null);
		Directory.Delete(b.BackupsFolder, recursive: true);   // the main folder is gone
		Assert.Empty(b.List());
		BackupInfo copy = Assert.Single(b.Second.List(withCounts: true));
		Assert.Equal(1, copy.Structures);
		t.Store.TrashProperty(f.Property.PropertyID);
		Assert.Equal((0, 0), t.Store.Counts());
		now = now.AddMinutes(5);

		b.Restore(copy);

		Assert.Equal((1, 1), t.Store.Counts());
	}

	[Fact]
	public void Recheck_FindsADamagedBackupInEitherFolder_OnceAWeekHasPassed_AndNotAgainWithinTheWeek()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		string second = Path.Combine(t.Folder, "Cloud");
		Directory.CreateDirectory(second);
		DateTime now = new DateTime(2026, 10, 1, 8, 0, 0);
		BackupService b = new BackupService(t.Database, () => now, secondFolder: second);
		b.BackUp(null);
		BackupInfo copy = Assert.Single(b.Second.List());
		DamageAnIndex(Path.Combine(copy.Folder, "sde.sqlite"));

		Assert.Equal(0, b.Recheck().Checked);   // made today: nothing is due

		now = now.AddDays(8);
		BackupService.RecheckResult first = b.Recheck();
		Assert.Equal(2, first.Checked);
		Assert.Equal(copy.Folder, Assert.Single(first.NewProblems).Backup.Folder);

		now = now.AddDays(3);
		BackupService.RecheckResult again = b.Recheck();
		Assert.Equal(0, again.Checked);          // checked within the week
		Assert.Empty(again.NewProblems);
		Assert.Single(again.AllProblems);        // but still known to be damaged

		now = now.AddDays(5);
		BackupService.RecheckResult later = b.Recheck();
		Assert.Equal(2, later.Checked);
		Assert.Empty(later.NewProblems);         // told once
		Assert.Single(later.AllProblems);
	}
}
