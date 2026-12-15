using Sde.Core;
using Sde.Core.Assessments;

namespace Sde.Reports.Tests;

/// <summary>The Detail report's section choice and photos per page (Output Settings).</summary>
public sealed class DetailLayoutTests : IDisposable
{
	private static readonly DateTime Printed = new DateTime(2026, 10, 7, 14, 30, 0);

	private readonly TempDatabase _db = new TempDatabase();

	public void Dispose() => _db.Dispose();

	private string Render(AssessmentFile file, DetailLayout layout, bool explain = false, bool photos = false)
	{
		string path = Path.Combine(_db.Folder, $"layout-{Guid.NewGuid():N}.pdf");
		ReportGenerator.RenderToFile(new ReportRequest
		{
			Kind = ReportKind.Detail,
			Assessments = new[] { file },
			IncludePhotos = photos,
			IncludeExplanation = explain,
			DetailLayout = layout,
			Methods = new MethodsSettings(),
			PhotosFolder = _db.Store.AttachmentsFolder,
			GeneratedOn = Printed,
		}, _db.Store.Reference, path);
		return path;
	}

	[Fact]
	public void TheDefaultLayout_PrintsWhatPrintedBefore()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		string plain = Path.Combine(_db.Folder, "plain.pdf");
		ReportGenerator.RenderToFile(new ReportRequest { Kind = ReportKind.Detail, Assessments = new[] { ranch }, IncludePhotos = false, GeneratedOn = Printed }, _db.Store.Reference, plain);

		string text = Poppler.Text(Render(ranch, new DetailLayout()));

		Assert.Equal(Poppler.Text(plain), text);
		Assert.DoesNotContain("Why This Number", text);
		Assert.DoesNotContain("Methods", text);
	}

	[Fact]
	public void ReportsMadeAtTheSameTime_PrintTheSameAsOneMadeAlone()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		string alone = Poppler.Text(Render(ranch, new DetailLayout()));
		string[] together = new string[8];
		using Barrier start = new Barrier(together.Length);
		Thread[] threads = Enumerable.Range(0, together.Length).Select(i => new Thread(() =>
		{
			start.SignalAndWait();
			together[i] = Render(ranch, new DetailLayout());
		})).ToArray();
		Array.ForEach(threads, t => t.Start());
		Array.ForEach(threads, t => t.Join());

		Assert.All(together, pdf => Assert.Equal(alone, Poppler.Text(pdf)));
	}

	[Fact]
	public void Sections_CanBeLeftOut_AndMoved()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		DetailLayout layout = new DetailLayout();
		layout.LeftOut.Add(DetailSection.SquareFootage);
		layout.Order.Remove(DetailSection.OptionalUserData);
		layout.Order.Insert(layout.Order.IndexOf(DetailSection.StructureInformation), DetailSection.OptionalUserData);

		string text = Poppler.Text(Render(ranch, layout));

		Assert.DoesNotContain("Square Footage", text);
		Assert.Contains("Signature", text);   // the signature lines always print
		Assert.True(text.IndexOf("Optional User Entered Data", StringComparison.Ordinal) < text.IndexOf("Damage Summary", StringComparison.Ordinal));
		Assert.True(text.IndexOf("Optional User Entered Data", StringComparison.Ordinal) < text.IndexOf("Cost Adjustments", StringComparison.Ordinal));
	}

	[Fact]
	public void TheTraceAndMethodsPages_PrintWhenTicked_InTheOrderChosen()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		DetailLayout layout = new DetailLayout();
		layout.LeftOut.Clear();
		layout.Order.Remove(DetailSection.Methods);
		layout.Order.Insert(layout.Order.IndexOf(DetailSection.WhyThisNumber), DetailSection.Methods);
		string pdf = Render(ranch, layout);

		int pages = Poppler.Pages(pdf);
		string methods = Poppler.Text(pdf, pages - 1);
		string why = Poppler.Text(pdf, pages);

		Assert.Contains("Result classes used in this summary", methods);
		Assert.Contains("Why This Number", why);
		Assert.DoesNotContain("Methods", why);
	}

	[Fact]
	public void TheExplainedReport_AddsTheTracePage_EvenWhenTheLayoutLeavesItOut()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);

		string pdf = Render(ranch, new DetailLayout(), explain: true);

		Assert.Contains("Why This Number", Poppler.Text(pdf, Poppler.Pages(pdf)));
	}

	[Fact]
	public void TheLayout_IsKeptInTheDatabase()
	{
		Assert.Equal(DetailLayout.DefaultOrder, DetailLayout.Load(_db.Store).Printed().Concat(new[] { DetailSection.WhyThisNumber, DetailSection.Methods }));
		DetailLayout layout = new DetailLayout { PhotosPerPage = 6 };
		layout.Order.Reverse();
		layout.LeftOut.Add(DetailSection.Photos);

		layout.Save(_db.Store);
		DetailLayout back = DetailLayout.Load(_db.Store);

		Assert.Equal(layout.Order, back.Order);
		Assert.Equal(layout.LeftOut, back.LeftOut);
		Assert.Equal(6, back.PhotosPerPage);
		Assert.DoesNotContain(DetailSection.Photos, back.Printed());
	}

	[Theory]
	[InlineData(4, 5, 2)]
	[InlineData(6, 7, 2)]
	[InlineData(6, 6, 1)]
	public void FourOrSixPhotosPerPage_PrintEveryPhoto_OnPagesOfTheirOwn(int perPage, int photoCount, int photoPages)
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		for (int i = 0; i < photoCount; i++)
		{
			Fixtures.AddPhoto(_db.Store, ranch, Fixtures.Asset("house.jpg"), isDefault: i == 0);
		}

		string pdf = Render(ranch, new DetailLayout { PhotosPerPage = perPage }, photos: true);

		List<(int Page, int Width, int Height)> images = Poppler.Images(pdf);
		Assert.Equal(photoCount, images.Count);
		Assert.Equal(photoPages, images.Select(i => i.Page).Distinct().Count());
		Assert.Equal(Math.Min(perPage, photoCount), images.Count(i => i.Page == images[0].Page));
		string text = Poppler.Text(pdf);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"\(Default Image\)"));
		Assert.Equal(photoCount - 1, System.Text.RegularExpressions.Regex.Matches(text, @"\(Additional Image\)").Count);
	}

	[Fact]
	public void TwoPhotosPerPage_IsTheFixedPair()
	{
		AssessmentFile ranch = Fixtures.Ranch(_db.Store);
		for (int i = 0; i < 3; i++)
		{
			Fixtures.AddPhoto(_db.Store, ranch, Fixtures.Asset("house.jpg"), isDefault: i == 0);
		}

		Assert.Equal(2, Poppler.Images(Render(ranch, new DetailLayout(), photos: true)).Count);
	}
}
