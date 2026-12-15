using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

public class SharedFileTests
{
	private static void Attach(SdeStore store, AssessmentFile file, params string[] names)
	{
		file.Attachments.AddRange(names.Select(name => new AttachmentRecord { FileName = name, Active = true, AttachmentType = "Photo" }));
		store.SaveAssessment(file);
	}

	private static string WriteFile(string folder, string name)
	{
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, name);
		File.WriteAllText(path, name);
		return path;
	}

	private static Guid RecordDocument(SdeStore store, AssessmentFile file, string name)
	{
		Guid id = Guid.NewGuid();
		store.Database.InTransaction((c, tx) => c.Execute(
			"INSERT INTO Document (DocumentID, PropertyID, AssessmentID, Kind, FileName) VALUES (@id, @p, @a, 'Other', @name)",
			new { id, p = file.Property.PropertyID, a = file.Assessment.AssessmentID, name }, tx));
		return id;
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Storage_ProtectsSiblingPhotosAndDocumentsInTrash(bool move)
	{
		using TempDatabase t = new TempDatabase();
		string photo = WriteFile(t.Database.AttachmentsFolder, "shared.jpg");
		string document = WriteFile(t.Database.DocumentsFolder, "shared.pdf");
		string stray = WriteFile(t.Database.AttachmentsFolder, "stray.jpg");
		List<UnusedFile> oldList = StorageService.FindUnused(t.Store);
		Assert.Equal(3, oldList.Count);
		SdeStore sibling = new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "sibling.SQLITE")));
		AssessmentFile file = SampleCases.RanchFlood(sibling);
		Attach(sibling, file, "SHARED.JPG");
		RecordDocument(sibling, file, "SHARED.PDF");
		sibling.TrashAssessment(file.Assessment.AssessmentID);

		List<UnusedFile> remaining = move ? StorageService.RemoveUnused(t.Store, oldList, File.Delete) : StorageService.FindUnused(t.Store);

		Assert.Equal(stray, Assert.Single(remaining).Path);
		Assert.Equal(!move, File.Exists(stray));
		Assert.True(File.Exists(photo));
		Assert.True(File.Exists(document));
	}

	[Fact]
	public void UnicodeAliases_ProtectSiblingPhotosAndDocumentsThroughCleanupPurgeAndMove()
	{
		using TempDatabase t = new TempDatabase();
		const string name = "Café";
		const string alias = "Cafe\u0301";
		string photo = WriteFile(t.Database.AttachmentsFolder, name + ".jpg");
		string document = WriteFile(t.Database.DocumentsFolder, alias + ".pdf");
		List<UnusedFile> oldList = StorageService.FindUnused(t.Store);
		Assert.Equal(2, oldList.Count);
		SdeStore sibling = new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "sibling.sqlite")));
		AssessmentFile kept = SampleCases.RanchFlood(sibling);
		Attach(sibling, kept, alias + ".jpg");
		RecordDocument(sibling, kept, name + ".pdf");
		Assert.Empty(StorageService.FindUnused(t.Store));
		Assert.Empty(StorageService.RemoveUnused(t.Store, oldList, File.Delete));

		AssessmentFile removed = SampleCases.RanchFlood(t.Store);
		Attach(t.Store, removed, name + ".jpg");
		t.Store.RemoveDocument(RecordDocument(t.Store, removed, alias + ".pdf"));
		t.Store.TrashAssessment(removed.Assessment.AssessmentID);
		t.Store.EmptyTrash();
		Assert.True(File.Exists(photo));
		Assert.True(File.Exists(document));

		AssessmentFile moved = SampleCases.RanchFlood(t.Store);
		Attach(t.Store, moved, name + ".jpg");
		RecordDocument(t.Store, moved, alias + ".pdf");
		DatabaseFiles.Move(t.Database, Path.Combine(t.Folder, "New", "moved.sqlite"));
		Assert.True(File.Exists(photo));
		Assert.True(File.Exists(document));
	}

	[Fact]
	public void Storage_ReadsOlderSiblingDatabasesWithoutMacFileTables()
	{
		using TempDatabase t = new TempDatabase();
		string photo = WriteFile(t.Database.AttachmentsFolder, "old.jpg");
		string stray = WriteFile(t.Database.AttachmentsFolder, "stray.jpg");
		using SqliteConnection old = new SqliteConnection($"Data Source={Path.Combine(t.Folder, "older.sqlite")};Pooling=False");
		old.Open();
		old.Execute("CREATE TABLE Attachment (FileName TEXT); INSERT INTO Attachment VALUES ('old.jpg')");

		Assert.Equal(stray, Assert.Single(StorageService.FindUnused(t.Store)).Path);
		Assert.True(File.Exists(photo));
		Assert.Equal(new[] { "Attachment" }, old.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'"));
	}

	[Theory]
	[InlineData("EmptyTrash", true)]
	[InlineData("PurgeExpired", true)]
	[InlineData("DeleteProperty", true)]
	[InlineData("DeleteAssessment", true)]
	[InlineData("EmptyTrash", false)]
	[InlineData("PurgeExpired", false)]
	[InlineData("DeleteProperty", false)]
	[InlineData("DeleteAssessment", false)]
	public void PermanentDeletion_PreservesPhotosUsedByAnotherAssessment(string operation, bool sibling)
	{
		using TempDatabase t = new TempDatabase();
		SdeStore other = sibling ? new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "other.sqlite"))) : t.Store;
		AssessmentFile kept = SampleCases.RanchFlood(other);
		AssessmentFile removed = SampleCases.RanchFlood(t.Store);
		string shared = WriteFile(t.Database.AttachmentsFolder, "shared.jpg");
		string exclusive = WriteFile(t.Database.AttachmentsFolder, "exclusive.jpg");
		Attach(other, kept, "SHARED.JPG");
		Attach(t.Store, removed, "shared.jpg", "exclusive.jpg");
		if (sibling)
		{
			other.TrashAssessment(kept.Assessment.AssessmentID);
		}

		switch (operation)
		{
			case "EmptyTrash":
				t.Store.TrashAssessment(removed.Assessment.AssessmentID);
				t.Store.EmptyTrash();
				break;
			case "PurgeExpired":
				t.Store.Clock = () => new DateTime(2026, 1, 1);
				t.Store.TrashProperty(removed.Property.PropertyID);
				t.Store.Clock = () => new DateTime(2026, 3, 1);
				Assert.Equal(1, t.Store.PurgeExpired());
				break;
			case "DeleteProperty":
				t.Store.DeleteProperty(removed.Property.PropertyID);
				break;
			case "DeleteAssessment":
				t.Store.DeleteAssessment(removed.Assessment.AssessmentID);
				break;
		}

		Assert.Null(t.Store.LoadAssessment(removed.Assessment.AssessmentID));
		Assert.False(File.Exists(exclusive));
		Assert.True(File.Exists(shared));
	}

	[Fact]
	public void DeletingAnAssessment_KeepsNoTrashReferenceToItsRemovedPhoto()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		string photo = WriteFile(t.Database.AttachmentsFolder, "alone.jpg");
		Attach(t.Store, file, "alone.jpg");
		file.Attachments.Single().Active = false;
		t.Store.SaveAssessment(file);
		Assert.Single(t.Store.GetDeletedItems());

		t.Store.DeleteAssessment(file.Assessment.AssessmentID);

		Assert.Empty(t.Store.GetDeletedItems());
		Assert.False(File.Exists(photo));
	}

	[Fact]
	public void DeletingAnAssessment_RespectsPhotoDetailsFromAnotherDatabase()
	{
		using TempDatabase t = new TempDatabase();
		SdeStore sibling = new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "sibling.sqlite")));
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		string photo = WriteFile(t.Database.AttachmentsFolder, "shared.jpg");
		Attach(t.Store, file, "shared.jpg");
		sibling.SavePhotoInfo(new PhotoInfoRecord { FileName = "shared.jpg", OriginalName = "field.jpg" });

		t.Store.DeleteAssessment(file.Assessment.AssessmentID);

		Assert.True(File.Exists(photo));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RemovingADocument_KeepsTheFileUntilItsLastReferenceIsGone(bool sibling)
	{
		using TempDatabase t = new TempDatabase();
		SdeStore other = sibling ? new SdeStore(SdeDatabase.Create(Path.Combine(t.Folder, "other.sqlite"))) : t.Store;
		AssessmentFile kept = SampleCases.RanchFlood(other);
		AssessmentFile removed = SampleCases.RanchFlood(t.Store);
		string path = WriteFile(t.Database.DocumentsFolder, "shared.pdf");
		Guid remove = RecordDocument(t.Store, removed, "shared.pdf");
		Guid keep = RecordDocument(other, kept, "shared.pdf");

		t.Store.RemoveDocument(remove);

		Assert.Null(t.Store.GetDocument(remove));
		Assert.True(File.Exists(path));
		other.RemoveDocument(keep);
		Assert.False(File.Exists(path));
	}

	[Fact]
	public void PurgingARemovedPhoto_KeepsAnInactiveAttachmentOfAnotherAssessment()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile one = SampleCases.RanchFlood(t.Store);
		AssessmentFile two = SampleCases.RanchFlood(t.Store);
		string shared = WriteFile(t.Database.AttachmentsFolder, "shared.jpg");
		Attach(t.Store, one, "shared.jpg");
		Attach(t.Store, two, "shared.jpg");
		foreach (AssessmentFile file in new[] { one, two })
		{
			file.Attachments.Single().Active = false;
			t.Store.SaveAssessment(file);
		}
		Assert.Equal(2, t.Store.CountDeletedItems());
		DeletedItemRecord removed = Assert.Single(t.Store.GetDeletedItems(), x => x.AssessmentID == one.Assessment.AssessmentID);
		Assert.Throws<ArgumentException>(() => t.Store.Purge("P:shared.jpg"));

		t.Store.Purge(removed.ItemKey);

		Assert.Equal(new[] { two.Assessment.AssessmentID }, t.Database.Read(c =>
			c.Query<Guid>("SELECT AssessmentID FROM Attachment WHERE FileName = 'shared.jpg'")));
		Assert.True(File.Exists(shared));
		Assert.Equal(two.Assessment.AssessmentID, Assert.Single(t.Store.GetDeletedItems()).AssessmentID);
		t.Store.EmptyTrash();
		Assert.Empty(t.Store.GetDeletedItems());
		Assert.Equal(0, t.Database.Read(c => c.ExecuteScalar<int>("SELECT COUNT(*) FROM Attachment")));
		Assert.False(File.Exists(shared));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void SharedPhoto_RemovalsRestoreIndependentlyEvenOnOneAssessment(bool restoreSecond)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		Attach(t.Store, file, "same.jpg", "same.jpg");
		foreach (AttachmentRecord photo in file.Attachments)
		{
			photo.Description = photo == file.Attachments[0] ? "First" : "Second";
			photo.Active = false;
		}
		t.Store.SaveAssessment(file);
		Assert.Equal(2, t.Store.CountDeletedItems());
		string label = restoreSecond ? "Second" : "First";
		t.Store.Restore(Assert.Single(t.Store.GetDeletedItems(), i => i.Label.StartsWith(label)).ItemKey);
		Assert.Equal(label, Assert.Single(t.Store.LoadAssessment(file.Assessment.AssessmentID).Attachments).Description);
		Assert.Single(t.Store.GetDeletedItems());
		t.Store.Restore("P:same.jpg");
		Assert.Equal(2, t.Store.LoadAssessment(file.Assessment.AssessmentID).Attachments.Count);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Upgrade_RecoversMissingPhotoEntriesWithoutAssigningAnotherPersonsDeletion(bool firstStillInTrash)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = SampleCases.RanchFlood(t.Store);
		Attach(t.Store, first, "shared.jpg");
		Attach(t.Store, second, "shared.jpg");
		t.Store.SetTrashKeepDays(21);
		t.Database.InTransaction((c, tx) =>
		{
			c.Execute("""
				UPDATE SchemaInfo SET Value = '4' WHERE Key = 'MacSchemaVersion';
				UPDATE Attachment SET Active = 0;
				""", transaction: tx);
			if (firstStillInTrash)
			{
				c.Execute("""
					INSERT INTO DeletedItem (ItemKey, Kind, PropertyID, AssessmentID, FileName, DeletedBy, DeletedOn, PurgeAfter)
					VALUES ('P:shared.jpg', 'Photo', @PropertyID, @AssessmentID, 'shared.jpg', 'Inspector', '2020-01-01', '2020-01-22')
					""", new { first.Property.PropertyID, first.Assessment.AssessmentID }, tx);
			}
			else
			{
				c.Execute("DELETE FROM Attachment WHERE AssessmentID = @AssessmentID", new { first.Assessment.AssessmentID }, tx);
			}
		});
		SdeStore upgraded = new SdeStore(SdeDatabase.Open(t.Database.FilePath));
		DeletedItemRecord recovered = Assert.Single(upgraded.GetDeletedItems(), i => i.AssessmentID == second.Assessment.AssessmentID);
		Assert.Null(recovered.DeletedBy);
		Assert.Equal(recovered.DeletedOn.AddDays(21), recovered.PurgeAfter);
		Assert.True(recovered.PurgeAfter > DateTime.Now);
		if (firstStillInTrash)
		{
			DeletedItemRecord original = Assert.Single(upgraded.GetDeletedItems(), i => i.AssessmentID == first.Assessment.AssessmentID);
			Assert.Equal("Inspector", original.DeletedBy);
			Assert.Equal(new DateTime(2020, 1, 22), original.PurgeAfter);
			upgraded.Restore(original.ItemKey);
			Assert.Single(upgraded.LoadAssessment(first.Assessment.AssessmentID).Attachments);
		}
		Assert.Empty(upgraded.LoadAssessment(second.Assessment.AssessmentID).Attachments);
		Assert.Equal(0, upgraded.PurgeExpired());
		upgraded.Restore(recovered.ItemKey);
		Assert.Single(upgraded.LoadAssessment(second.Assessment.AssessmentID).Attachments);
		Assert.Empty(upgraded.GetDeletedItems());
	}

	[Fact]
	public void UnreadableSibling_StopsFileRemovalFromCleanupAndTrash()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		string photo = WriteFile(t.Database.AttachmentsFolder, "photo.jpg");
		string stray = WriteFile(t.Database.DocumentsFolder, "unknown.pdf");
		string document = WriteFile(t.Database.DocumentsFolder, "document.pdf");
		Attach(t.Store, file, "photo.jpg");
		Guid documentId = RecordDocument(t.Store, file, "document.pdf");
		List<UnusedFile> oldList = StorageService.FindUnused(t.Store);
		Assert.Equal(stray, Assert.Single(oldList).Path);
		WriteFile(t.Folder, "damaged.sqlite");
		t.Store.RemoveDocument(documentId);
		t.Store.TrashAssessment(file.Assessment.AssessmentID);
		t.Store.EmptyTrash();

		Assert.Null(t.Store.GetDocument(documentId));
		Assert.Empty(t.Store.GetDeletedItems());
		Assert.True(File.Exists(photo));
		Assert.True(File.Exists(document));
		Assert.Empty(StorageService.FindUnused(t.Store));
		Assert.Empty(StorageService.RemoveUnused(t.Store, oldList, File.Delete));
		Assert.True(File.Exists(stray));
	}
}
