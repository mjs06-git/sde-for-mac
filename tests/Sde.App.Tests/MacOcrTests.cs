using System.Text;
using Sde.App.Services;
using Sde.Core.ElevationCertificates;

namespace Sde.App.Tests;

/// <summary>Text recognition through Apple's Vision, on a small PDF drawn with a few elevation certificate lines.</summary>
public sealed class MacOcrTests
{
	/// <summary>A one-page letter PDF with each line in Helvetica 14 point, top to bottom (a standard font, so nothing is embedded).</summary>
	private static byte[] Pdf(bool turned, params string[] lines)
	{
		// A turned page has /Rotate 90 and its text drawn sideways, so it shows upright.
		StringBuilder content = new StringBuilder(turned ? "BT /F1 14 Tf 0 1 -1 0 50 40 Tm 30 TL\n" : "BT /F1 14 Tf 40 740 Td 30 TL\n");
		foreach (string l in lines)
		{
			content.Append('(').Append(l.Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
		}
		content.Append("ET");
		string[] objects =
		{
			"<< /Type /Catalog /Pages 2 0 R >>",
			"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
			$"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] {(turned ? "/Rotate 90 " : "")}/Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
			$"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
			"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
		};
		StringBuilder pdf = new StringBuilder("%PDF-1.4\n");
		List<int> offsets = new List<int>();
		for (int i = 0; i < objects.Length; i++)
		{
			offsets.Add(pdf.Length);
			pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
		}
		int xref = pdf.Length;
		pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
		foreach (int o in offsets)
		{
			pdf.Append($"{o:D10} 00000 n \n");
		}
		pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
		return Encoding.ASCII.GetBytes(pdf.ToString());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Reads_back_the_lines_of_a_drawn_certificate(bool turned)
	{
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "Text recognition uses Apple's Vision framework.");
		string path = Path.Combine(Path.GetTempPath(), "ocr-" + Guid.NewGuid().ToString("N") + ".pdf");
		File.WriteAllBytes(path, Pdf(turned,
			"A7. Building Diagram Number 1B",
			"B9. Base Flood Elevation(s): 741.5",
			"a) Top of bottom floor (including basement) 742.3 feet",
			"f) Lowest adjacent grade next to building (LAG) 738.9 feet"));
		try
		{
			ElevationCertificateValues v = EcOcrParser.Parse(MacOcr.Recognize(path));
			Assert.Equal("1B", v.BuildingDiagram);
			Assert.Equal(741.5m, v.Bfe);
			Assert.Equal(742.3m, v.TopOfBottomFloor?.Value);
			Assert.Equal(738.9m, v.LowestAdjacentGrade?.Value);
		}
		finally
		{
			File.Delete(path);
		}
	}
}
