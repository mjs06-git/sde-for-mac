using Sde.Interop.Internal;

namespace Sde.Interop.Tests;

/// <summary>The CSV reader: where the header is, which encoding, and how odd lines split into fields.</summary>
public class CsvReaderTests
{
	private static string Sheets(string name) => Path.Combine(TestPaths.Root, "tests", "fixtures", "sheets", name);

	[Fact]
	public void QuotedLineEndingsSurviveFileReadback()
	{
		using TempDatabase db = new TempDatabase();
		string path = Path.Combine(db.Folder, "results.csv");
		File.WriteAllText(path, "Value,Note\r\n\"'\r123\",\"a\r\nb\"\"c\"\rnext,row\n");
		SourceTable table = SourceTable.Read(path);
		Assert.Equal("'\r123", table.Rows[0][0]);
		Assert.Equal("a\r\nb\"c", table.Rows[0][1]);
		Assert.Equal(5, table.Rows[1].RowNumber);
	}

	[Fact]
	public void BlankLinesBeforeTheHeader_AreSkipped()
	{
		SourceTable table = EnterpriseImport.ReadTable(Sheets("blank-first-line.csv"));
		Assert.Equal(new[] { "Address", "Zip", "Damage" }, table.Columns);
		SourceRow row = Assert.Single(table.Rows);
		Assert.Equal(4, row.RowNumber);
		Assert.Equal("123 Example Road", row[0]);
	}

	[Fact]
	public void ACsvSavedByExcelOnWindows_KeepsItsCurlyQuotesAndDashes()
	{
		SourceTable table = EnterpriseImport.ReadTable(Sheets("windows-1252.csv"));
		Assert.Equal("“Front porch” – café", Assert.Single(table.Rows)[table.IndexOf("Notes")]);
	}

	/// <summary>Rows as "number: field|field", with \n and \r spelled out.</summary>
	[Theory]
	[InlineData("a,\"b\nc\"\nd,e\n", "1: a|b\\nc ; 3: d|e")]           // a line break inside quotes stays in the field
	[InlineData("a,b\r\nc,d", "1: a|b ; 2: c|d")]                      // Windows line endings, no final line break
	[InlineData("a,b\rc,d\r", "1: a|b ; 2: c|d")]                    // Excel's "CSV (Macintosh)" ends lines with a lone carriage return
	[InlineData("a,\"b\rc\"\rd,e", "1: a|b\\rc ; 3: d|e")]          // inside quotes it is a line break in the field
	[InlineData("\"ab\"cd,e\n", "1: abcd|e")]                          // text after a closing quote joins the field, as Excel reads it
	[InlineData("a,\"\"\n,\n", "1: a| ; 2: |")]                        // an empty quoted field, and a line of only a comma
	public void ParseCsv_SplitsOddLinesTheWayExcelDoes(string text, string expected)
	{
		string Show(string v) => v.Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);
		string actual = string.Join(" ; ", SheetReader.ParseCsv(text).Select(r => r.Item1 + ": " + string.Join("|", r.Item2.Select(Show))));
		Assert.Equal(expected, actual);
	}
}
