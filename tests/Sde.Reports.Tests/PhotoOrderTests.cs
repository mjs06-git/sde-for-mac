using System.Text;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Reports.Internal;

namespace Sde.Reports.Tests;

/// <summary>The photo order set in the editor (saved as the attachment order) is the order reports print the photos in.</summary>
public class PhotoOrderTests : IDisposable
{
	private readonly TempDatabase _db = new TempDatabase();

	public void Dispose() => _db.Dispose();

	[Fact]
	public void SavedOrder_IsTheReportOrder_StarredPhotoFirst()
	{
		AssessmentFile f = SampleCases.RanchFlood(_db.Store);
		foreach (string name in new[] { "front", "kitchen", "basement", "garage" })
		{
			string path = Path.Combine(_db.Folder, name + ".jpg");
			File.WriteAllBytes(path, Encoding.UTF8.GetBytes(name));
			AttachmentRecord a = _db.Store.ImportPhoto(f.Assessment.AssessmentID, path, name);
			a.DefaultImage = name == "front";
			f.Attachments.Add(a);
		}
		_db.Store.SaveAssessment(f);

		// The editor's list: front (starred) first, then garage, basement, kitchen.
		AssessmentFile edit = _db.Store.LoadAssessment(f.Assessment.AssessmentID);
		edit.Attachments = new[] { "front", "garage", "basement", "kitchen" }.Select(n => edit.Attachments.Single(a => a.Description == n)).ToList();
		_db.Store.SaveAssessment(edit);

		AssessmentFile saved = _db.Store.LoadAssessment(f.Assessment.AssessmentID);
		Assert.Equal(new[] { "front", "garage", "basement", "kitchen" }, PhotoLibrary.Ordered(saved).Select(a => a.Description));

		// The detail report's second photo follows the order too.
		PhotoLibrary library = new PhotoLibrary(_db.Store.AttachmentsFolder);
		Assert.Equal("garage", library.Pair(saved).Additional.Description);

		// Moving the star: the starred photo prints first, the rest keep their order.
		saved.Attachments.ForEach(a => a.DefaultImage = a.Description == "basement");
		_db.Store.SaveAssessment(saved);
		Assert.Equal(new[] { "basement", "front", "garage", "kitchen" }, PhotoLibrary.Ordered(_db.Store.LoadAssessment(f.Assessment.AssessmentID)).Select(a => a.Description));
	}

	/// <summary>Preparing in parallel must not mix up the structures: each row's photo has a height of its own.</summary>
	[Fact]
	public void TheLists_PrintEachStructuresOwnPhoto_InOrder_AtTheirSize()
	{
		List<AssessmentFile> files = new();
		for (int i = 0; i < 12; i++)
		{
			AssessmentFile f = SampleCases.RanchFlood(_db.Store);
			Fixtures.AddPhoto(_db.Store, f, Fixtures.SolidPng(_db.Folder, 1200, 400 + i * 20, 200, 40, 40), isDefault: true);
			files.Add(f);
		}
		File.Delete(Path.Combine(_db.Store.AttachmentsFolder, files[3].Attachments[0].FileName));
		File.WriteAllText(Path.Combine(_db.Store.AttachmentsFolder, files[5].Attachments[0].FileName), "not a photo");
		foreach (ReportKind kind in new[] { ReportKind.PercentDamaged, ReportKind.Community })
		{
			string pdf = Path.Combine(_db.Folder, kind + ".pdf");
			ReportGenerator.RenderToFile(new ReportRequest { Kind = kind, Assessments = files, PhotosFolder = _db.Store.AttachmentsFolder }, _db.Store.Reference, pdf);
			Assert.Equal(new[] { 0, 1, 2, 4, 6, 7, 8, 9, 10, 11 }.Select(i => (600, 200 + i * 10)), Poppler.Images(pdf).Select(x => (x.Width, x.Height)));
			string text = Poppler.Text(pdf);
			Assert.Contains("Photo file not found", text);
			Assert.Contains("Photo format not supported", text);
		}
	}

	[Fact]
	public void Prepare_ReadsThePhotosBeforeTheLayoutAsks_AndStops()
	{
		AssessmentFile f = SampleCases.RanchFlood(_db.Store);
		Fixtures.AddPhoto(_db.Store, f, Fixtures.SolidPng(_db.Folder, 40, 30, 200, 40, 40), isDefault: true);
		PhotoLibrary library = new PhotoLibrary(_db.Store.AttachmentsFolder);
		Assert.Throws<OperationCanceledException>(() => library.Prepare(new[] { f }, 1, new CancellationToken(canceled: true)));
		library.Prepare(new[] { f }, 1, TestContext.Current.CancellationToken);
		File.Delete(Path.Combine(_db.Store.AttachmentsFolder, f.Attachments[0].FileName));
		Assert.Equal(PhotoStatus.Ok, library.Primary(f).Status);
	}
}
