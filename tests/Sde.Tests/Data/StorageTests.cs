using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>The storage page's numbers and the unused-files cleanup.</summary>
public class StorageTests
{
	private static string Photo(TempDatabase t, AssessmentFile f, string name, int size = 10)
	{
		string source = Path.Combine(t.Folder, name);
		File.WriteAllBytes(source, new byte[size]);
		AttachmentRecord a = t.Store.ImportPhoto(f.Assessment.AssessmentID, source, name);
		f.Attachments.Add(a);
		t.Store.SaveAssessment(f);
		return t.Store.PhotoPath(a);
	}

	private static string Stray(string folder, string name, int size)
	{
		Directory.CreateDirectory(folder);
		string path = Path.Combine(folder, name);
		File.WriteAllBytes(path, new byte[size]);
		return path;
	}

	[Fact]
	public void Sizes_CountEachKindOfFile()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		Photo(t, f, "a.jpg", 100);
		Photo(t, f, "b.jpg", 50);
		Stray(t.Database.DocumentsFolder, "d.pdf", 7);
		string backups = Path.Combine(t.Folder, "Backups", "one");
		Stray(backups, "sde.sqlite", 20);
		Stray(Path.Combine(backups, "attachments"), "a.jpg", 100);

		List<StorageRow> rows = StorageService.Measure(t.Database, Path.Combine(t.Folder, "Backups"));

		Assert.Equal((2, 150L), (rows.Single(r => r.Name == "Photos").Files, rows.Single(r => r.Name == "Photos").Bytes));
		Assert.Equal((1, 7L), (rows.Single(r => r.Name == "Documents").Files, rows.Single(r => r.Name == "Documents").Bytes));
		Assert.Equal((1, 20L), (rows.Single(r => r.Name == "Backups").Files, rows.Single(r => r.Name == "Backups").Bytes));
		Assert.True(rows.Single(r => r.Name == "Database").Bytes > 0);
		Assert.Equal(0, rows.Single(r => r.Name == "Map layers").Files);
	}

	[Fact]
	public void Backups_UnderAFolderNamedDocuments_AreCounted()
	{
		using TempDatabase t = new TempDatabase();
		string folder = Path.Combine(t.Folder, "documents", "SDE Backups");
		Stray(Path.Combine(folder, "one"), "sde.sqlite", 20);
		Stray(Path.Combine(folder, "one", "documents"), "d.pdf", 7);

		StorageRow backups = StorageService.Measure(t.Database, folder).Single(r => r.Name == "Backups");

		Assert.Equal((1, 20L), (backups.Files, backups.Bytes));
	}

	[Fact]
	public void UnusedFiles_AreListed_ButNothingARowRefersToIs_NotEvenInRecentlyDeleted()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string kept = Photo(t, f, "kept.jpg");
		string trashed = Photo(t, f, "trashed.jpg");
		f = t.Store.LoadAssessment(f.Assessment.AssessmentID);
		f.Attachments.Single(a => a.FileName == Path.GetFileName(trashed)).Active = false;
		t.Store.SaveAssessment(f);
		Assert.Single(t.Store.GetDeletedItems());
		string source = Path.Combine(t.Folder, "cert.pdf");
		File.WriteAllBytes(source, new byte[5]);
		DocumentRecord doc = t.Store.AddDocument(f.Property.PropertyID, source, DocumentKinds.Other);
		string orphanPhoto = Stray(t.Database.AttachmentsFolder, "orphan.jpg", 30);
		string orphanDocument = Stray(t.Database.DocumentsFolder, "old.pdf", 9);
		Stray(t.Database.AttachmentsFolder, ".DS_Store", 3);

		List<UnusedFile> unused = StorageService.FindUnused(t.Store);

		Assert.Equal(new[] { orphanPhoto, orphanDocument }, unused.Select(u => u.Path).ToArray());
		Assert.Equal(39, unused.Sum(u => u.Bytes));
		Assert.True(File.Exists(kept) && File.Exists(trashed) && File.Exists(t.Store.DocumentPath(doc)));
	}

	[Fact]
	public void Cleanup_MovesOnlyListedFiles_AndSkipsOneThatBecameUsed()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		string a = Stray(t.Database.AttachmentsFolder, "a.jpg", 4);
		string b = Stray(t.Database.AttachmentsFolder, "b.jpg", 4);
		string c = Stray(t.Database.AttachmentsFolder, "c.jpg", 4);
		List<UnusedFile> listed = StorageService.FindUnused(t.Store).Where(u => u.Path != c).ToList();
		// b gets used after the list was shown.
		AttachmentRecord row = new AttachmentRecord { AssessmentID = f.Assessment.AssessmentID, FileName = "b.jpg", Active = true, AttachmentType = "Photo" };
		f.Attachments.Add(row);
		t.Store.SaveAssessment(f);
		List<string> moved = new List<string>();

		List<UnusedFile> result = StorageService.RemoveUnused(t.Store, listed, moved.Add);

		Assert.Equal(new[] { a }, moved.ToArray());
		Assert.Single(result);
		Assert.True(File.Exists(b) && File.Exists(c));
	}

	[Fact]
	public void Cleanup_RefusesAFileOutsideThePhotosAndDocumentsFolders()
	{
		using TempDatabase t = new TempDatabase();
		string outside = Stray(t.Folder, "notes.txt", 2);
		List<string> moved = new List<string>();

		StorageService.RemoveUnused(t.Store, new[] { new UnusedFile(outside, 2) }, moved.Add);

		Assert.Empty(moved);
	}
}
