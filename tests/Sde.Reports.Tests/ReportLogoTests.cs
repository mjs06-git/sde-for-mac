using Sde.Core.Assessments;

namespace Sde.Reports.Tests;

/// <summary>The logo is one setting for the whole process, so these tests run on their own, after the parallel ones.</summary>
[CollectionDefinition(nameof(ReportLogoTests), DisableParallelization = true)]
public sealed class ReportLogoCollection;

/// <summary>The community's logo at the top left of every PDF report.</summary>
[Collection(nameof(ReportLogoTests))]
public sealed class ReportLogoTests
{
	[Fact]
	public void IsUsable_TakesPngAndJpegUpTo1Mb()
	{
		Assert.True(ReportLogo.IsUsable(File.ReadAllBytes(Fixtures.Asset("office.png"))));
		Assert.True(ReportLogo.IsUsable(File.ReadAllBytes(Fixtures.Asset("house.jpg"))));
		Assert.False(ReportLogo.IsUsable(null));
		Assert.False(ReportLogo.IsUsable("GIF89a-not-a-png"u8.ToArray()));
		byte[] big = new byte[ReportLogo.MaxBytes + 1];
		File.ReadAllBytes(Fixtures.Asset("office.png")).CopyTo(big, 0);
		Assert.False(ReportLogo.IsUsable(big));
	}

	[Fact]
	public void Normalized_MakesA1BitLogoUsable_AndRefusesWhatSkiaCantRead()
	{
		using TempDatabase db = new TempDatabase();
		AssessmentFile f = Fixtures.Ranch(db.Store);
		byte[] gray = File.ReadAllBytes(Fixtures.Asset("logo-1bit-gray.png"));
		byte[] logo = ReportLogo.Normalized(gray);
		Assert.NotNull(logo);
		Assert.Equal(6, logo[25]); // PNG color type 6: 8-bit RGBA, which the PDF writer always embeds
		try
		{
			ReportLogo.Image = logo;
			string path = Path.Combine(db.Folder, "gray.pdf");
			ReportGenerator.RenderToFile(new ReportRequest { Kind = ReportKind.Detail, Assessments = new[] { f }, GeneratedOn = new DateTime(2026, 10, 7) }, db.Store.Reference, path);
			Assert.Equal(Enumerable.Range(1, Poppler.Pages(path)), Poppler.Images(path).Select(i => i.Page));
		}
		finally
		{
			ReportLogo.Image = null;
		}

		// A PNG header with nothing readable after it is refused.
		byte[] broken = gray[..40];
		Assert.True(ReportLogo.IsUsable(broken));
		Assert.Null(ReportLogo.Normalized(broken));
		Assert.Null(ReportLogo.Normalized(null));
	}

	[Fact]
	public void Use_ReencodesAStoredLogo_AndKeepsOneSkiaCantRead()
	{
		byte[] gray = File.ReadAllBytes(Fixtures.Asset("logo-1bit-gray.png"));
		byte[] broken = gray[..40];
		try
		{
			ReportLogo.Use(gray);
			Assert.Equal(ReportLogo.Normalized(gray), ReportLogo.Image);
			ReportLogo.Use(broken);
			Assert.Same(broken, ReportLogo.Image);
			ReportLogo.Use(null);
			Assert.Null(ReportLogo.Image);
		}
		finally
		{
			ReportLogo.Image = null;
		}
	}

	[Fact]
	public void TheLogo_IsDrawnInEveryPagesHeader_OnlyWhenSet()
	{
		using TempDatabase db = new TempDatabase();
		AssessmentFile f = Fixtures.Ranch(db.Store);
		string Render(string name)
		{
			string path = Path.Combine(db.Folder, name + ".pdf");
			ReportGenerator.RenderToFile(new ReportRequest { Kind = ReportKind.Detail, Assessments = new[] { f }, GeneratedOn = new DateTime(2026, 10, 7) }, db.Store.Reference, path);
			return path;
		}
		try
		{
			ReportLogo.Image = null;
			string plain = Render("plain");
			Assert.Empty(Poppler.Images(plain));

			ReportLogo.Image = File.ReadAllBytes(Fixtures.Asset("office.png"));
			string branded = Render("branded");
			int pages = Poppler.Pages(branded);
			Assert.True(pages > 1);
			Assert.Equal(Enumerable.Range(1, pages), Poppler.Images(branded).Select(i => i.Page));
			// The words and pages are unchanged: the logo sits beside the header text and doesn't push the page down.
			static string[] Lines(string pdf) => Poppler.Text(pdf).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
			Assert.Equal(Lines(plain), Lines(branded));
			Assert.Equal(Poppler.Pages(plain), pages);
		}
		finally
		{
			ReportLogo.Image = null;
		}
	}
}
