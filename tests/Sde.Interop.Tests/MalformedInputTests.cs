using ClosedXML.Excel;
using Sde.Core.ElevationCertificates;
using Sde.Interop.ElevationCertificates;

namespace Sde.Interop.Tests;

/// <summary>
/// Files from the user that are cut short or damaged. An elevation certificate comes back as a result the entry sheet
/// shows; a spreadsheet may only fail with something the import page's catch shows as "Can't read that file".
/// </summary>
public class MalformedInputTests
{
	private static string Sheets(string name) => Path.Combine(TestPaths.Root, "tests", "fixtures", "sheets", name);

	public static TheoryData<string> EcForms()
	{
		return new TheoryData<string>
		{
			"xfa", "xfa-unencrypted", "acroform", "plain", "saved-like-reader",
		};
	}

	private static byte[] EcForm(string kind)
	{
		string datasets = EcTestForms.Datasets(EcTestForms.FilledValues());
		return kind switch
		{
			"xfa" => EcTestForms.Xfa(datasets),
			"xfa-unencrypted" => EcTestForms.Xfa(datasets, encrypt: false),
			"acroform" => EcTestForms.AcroForm(EcTestForms.FilledValues()),
			"plain" => EcTestForms.Plain(),
			_ => EcTestForms.SaveLikeReader(EcTestForms.Xfa(EcTestForms.Datasets(EcTestForms.BlankValues())), datasets),
		};
	}

	/// <summary>The reader hands every problem back as a result (never throws), from bytes or from a file.</summary>
	[Theory]
	[MemberData(nameof(EcForms))]
	public void ElevationCertificate_DamagedPdf_ComesBackAsAResult(string kind)
	{
		Malformed.CheckBytes(EcForm(kind), "ec.pdf", path =>
		{
			EcReadResult r = EcReader.Read(path);
			Assert.NotNull(r);
			Assert.NotNull(r.Message);
			EcReader.Read(File.ReadAllBytes(path));
		}, _ => false);
	}

	[Theory]
	[InlineData("parcels.xls")]
	[InlineData("parcels.dbf")]
	[InlineData("parcels-utf8.dbf")]
	[InlineData("cyrillic.dbf")]
	public void Sheet_DamagedFile_FailsCleanly(string file)
	{
		Malformed.CheckFile(Sheets(file), ReadSheet, IsCleanSheetFailure);
	}

	[Theory]
	[InlineData("accela", "inspections-wide.xls")]
	[InlineData("accela", "checklist-long.csv")]
	[InlineData("import", "county-parcels.csv")]
	public void Sheet_DamagedFixtureFile_FailsCleanly(string folder, string file)
	{
		Malformed.CheckFile(Path.Combine(TestPaths.Root, "tests", "fixtures", folder, file), ReadSheet, IsCleanSheetFailure);
	}

	[Fact]
	public void Sheet_DamagedXlsx_FailsCleanly()
	{
		using MemoryStream ms = new MemoryStream();
		using (XLWorkbook wb = new XLWorkbook())
		{
			IXLWorksheet ws = wb.AddWorksheet("Parcels");
			ws.Cell(1, 1).Value = "Address";
			ws.Cell(1, 2).Value = "Value";
			for (int i = 2; i < 12; i++)
			{
				ws.Cell(i, 1).Value = $"{i} Example Road";
				ws.Cell(i, 2).Value = i * 1000;
			}
			wb.AddWorksheet("Second").Cell(1, 1).Value = "x";
			wb.SaveAs(ms);
		}
		Malformed.CheckBytes(ms.ToArray(), "parcels.xlsx", ReadSheet, IsCleanSheetFailure);
	}

	private static void ReadSheet(string path)
	{
		foreach (string sheet in EnterpriseImport.SheetNames(path))
		{
			EnterpriseImport.ReadTable(path, sheet);
		}
	}

	/// <summary>The import page shows any message but a memory failure, so what matters is a plain error type rather than a bug in the reader.</summary>
	private static bool IsCleanSheetFailure(Exception ex) =>
		ex is not (NullReferenceException or IndexOutOfRangeException or InvalidCastException or KeyNotFoundException or ArgumentOutOfRangeException
			or OutOfMemoryException or StackOverflowException or InsufficientMemoryException or DivideByZeroException or OverflowException);
}
