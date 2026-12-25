using System.Text.RegularExpressions;

namespace Sde.App.Tests;

/// <summary>
/// Keeps the views on the design tokens: no colour, font size or font weight is written into a view (Views/*.axaml),
/// only token names (Styles/Tokens.axaml) and the classes in Styles/. Menus show a chevron icon, not a typed "▾" or "⋯".
/// </summary>
public class StyleGuardTests
{
	private static IEnumerable<string> ViewFiles() =>
		Directory.GetFiles(Path.Combine(TestPaths.Root, "src", "Sde.App", "Views"), "*.axaml").OrderBy(f => f, StringComparer.Ordinal);

	/// <summary>"MainWindow.axaml:12: FontSize=&quot;12&quot;" for every line of every view that <paramref name="pattern"/> matches.</summary>
	private static List<string> Find(Regex pattern)
	{
		List<string> found = new();
		foreach (string file in ViewFiles())
		{
			string[] lines = File.ReadAllLines(file);
			for (int i = 0; i < lines.Length; i++)
			{
				foreach (Match m in pattern.Matches(lines[i]))
				{
					found.Add($"{Path.GetFileName(file)}:{i + 1}: {m.Value}");
				}
			}
		}
		return found;
	}

	private static void AssertNone(List<string> found, string what) =>
		Assert.True(found.Count == 0, $"{found.Count} {what} in Views (use the tokens and classes in Styles/):\n" + string.Join("\n", found));

	/// <summary>
	/// The most literal Margin, Padding, Spacing, RowSpacing and ColumnSpacing values the views may hold (a value that does
	/// not start with "{"; "0" counts as a literal). Use the Gap, Space and Space* tokens in Styles/Tokens.axaml instead.
	/// </summary>
	private const int MaxSpacingLiterals = 258;

	private static readonly Regex SpacingLiteral = new("\\b(Margin|Padding|Spacing|RowSpacing|ColumnSpacing)=\"(?!\\{)[^\"]*\"");

	[Fact]
	public void LiteralSpacingOnlyGoesDown()
	{
		int count = Find(SpacingLiteral).Count;
		Assert.True(count <= MaxSpacingLiterals, $"{count} literal spacing values in Views, more than the {MaxSpacingLiterals} allowed: use the tokens in Styles/Tokens.axaml (GapAfter8, SpaceAbove6, Space8 ...) or add one. When the count drops, lower MaxSpacingLiterals to the new count.");
	}

	/// <summary>A grid column (a DataGridTemplateColumn or DataGridTextColumn element) that shows money or a percent.</summary>
	private static readonly Regex GridColumn = new("<DataGrid(?:Template|Text)Column\\b.*?(?:</DataGridTemplateColumn>|/>)", RegexOptions.Singleline);
	private static readonly Regex MoneyOrPercentBinding = new("Binding\\s+[^}]*?(?:Cost|Value|Percent|Damage)|StringFormat=[^,}]*?(?:C0|C2|P0|P1|\\$|%)|Converters\\.Money", RegexOptions.IgnoreCase);
	private static readonly Regex TabularClass = new("Classes=\"[^\"]*\\b(?:num|money|cellFigure)\\b");

	/// <summary>Columns that match by name but are not money or a percent, each with its reason. Add one only with a reason.</summary>
	private static readonly Dictionary<string, string> TabularAllowlist = new();

	/// <summary>The grid columns in <paramref name="xaml"/> that show money or a percent without a tabular class.</summary>
	private static List<string> UntabularFigureColumns(string xaml) =>
		GridColumn.Matches(xaml).Select(m => m.Value)
			.Where(c => MoneyOrPercentBinding.IsMatch(c) && !TabularClass.IsMatch(c))
			.Select(c => c.Split('\n')[0].Trim()).ToList();

	/// <summary>Money and percent cells in a grid line their digits up: they use the num or money class, or the percent style (cellFigure).</summary>
	[Fact]
	public void GridMoneyAndPercentCellsAreTabular()
	{
		List<string> bad = new();
		foreach (string file in ViewFiles())
		{
			foreach (string column in UntabularFigureColumns(File.ReadAllText(file)))
			{
				string key = Path.GetFileName(file) + ": " + column;
				if (!TabularAllowlist.ContainsKey(key))
				{
					bad.Add(key);
				}
			}
		}
		Assert.True(bad.Count == 0, "Grid columns showing money or a percent without the num, money or cellFigure class:\n" + string.Join("\n", bad));
	}

	[Theory]
	[InlineData("<DataGridTemplateColumn Header=\"Cost\"><DataTemplate><TextBlock Text=\"{Binding Cost}\" /></DataTemplate></DataGridTemplateColumn>", 1)]
	[InlineData("<DataGridTemplateColumn Header=\"Cost\"><DataTemplate><TextBlock Classes=\"cell money\" Text=\"{Binding Cost}\" /></DataTemplate></DataGridTemplateColumn>", 0)]
	[InlineData("<DataGridTemplateColumn><DataTemplate><TextBlock Text=\"{Binding Amount, StringFormat=C0}\" /></DataTemplate></DataGridTemplateColumn>", 1)]
	[InlineData("<DataGridTemplateColumn><DataTemplate><TextBlock Classes=\"cellFigure\" Text=\"{Binding PercentText}\" /></DataTemplate></DataGridTemplateColumn>", 0)]
	[InlineData("<DataGridTextColumn Header=\"Damaged\" Binding=\"{Binding PercentValue, StringFormat=P1}\" />", 1)]
	[InlineData("<DataGridTemplateColumn><DataTemplate><TextBlock Text=\"{Binding Owner}\" /></DataTemplate></DataGridTemplateColumn>", 0)]
	public void TheMoneyAndPercentGuardSpotsAnUntabularColumn(string xaml, int expected) =>
		Assert.Equal(expected, UntabularFigureColumns(xaml).Count);

	[Fact]
	public void TheViewsAreFound() => Assert.True(ViewFiles().Count() > 20);

	private static readonly Regex HexColourLiteral = new Regex("#[0-9A-Fa-f]{3,8}\\b");
	private static readonly Regex NamedColourLiteral = new Regex("\\b(Foreground|Background|BorderBrush|Fill|Stroke|Color)=\"(?!\\{)(?!Transparent\")[^\"]*\"");
	private static readonly Regex FontSizeLiteral = new Regex("\\bFontSize=\"(?!\\{)[^\"]*\"");
	private static readonly Regex FontWeightLiteral = new Regex("\\bFontWeight=\"(?!\\{)[^\"]*\"");
	private static readonly Regex TypedGlyphLiteral = new Regex("[▾⋯]");

	[Fact]
	public void NoHexColours() => AssertNone(Find(HexColourLiteral), "hex colours");

	/// <summary>A brush written as a colour name ("White", "Red") is as fixed as a hex value; only Transparent is allowed.</summary>
	[Fact]
	public void NoNamedColours() =>
		AssertNone(Find(NamedColourLiteral), "colour literals");

	[Fact]
	public void NoFontSizeLiterals() => AssertNone(Find(FontSizeLiteral), "font sizes");

	[Fact]
	public void NoFontWeightLiterals() => AssertNone(Find(FontWeightLiteral), "font weights");

	[Fact]
	public void NoTypedChevronsOrEllipsisButtons() => AssertNone(Find(TypedGlyphLiteral), "typed ▾ or ⋯ (use DropDownButton or the More icon)");

	// ───────────── The v3.0 anti-slop guard (docs/design/UNSLOP-CHECKLIST.md) ─────────────

	/// <summary>Results show as a coloured dot and their name, not a tinted pill.</summary>
	[Fact]
	public void NoStatusPills() => AssertNone(Find(new Regex("Classes=\"[^\"]*\\bpill\\b[^\"]*\"")), "status pills (use a dot: StackPanel.result with Ellipse.dot)");

	/// <summary>No big dashboard numbers: counts sit in the sidebar, status bars and small filter buttons.</summary>
	[Fact]
	public void NoKpiNumbers() => AssertNone(Find(new Regex("Classes=\"[^\"]*\\bkpi\\b[^\"]*\"")), "KPI numbers");

	/// <summary>Labels are in title or sentence case, as on the Mac, never shouted in capitals.</summary>
	[Fact]
	public void NoAllCapsLabels()
	{
		HashSet<string> allowed = new() { "OH, KY", "DR-0000", "PIN", "SDE", "GIS", "ICC", "PDF", "CSV", "ID", "ZIP" };
		List<string> found = Find(new Regex("\\b(Text|Content|Header)=\"([A-Z][A-Z0-9 &%/,.()'-]{2,})\"")).Where(f => !allowed.Any(a => f.EndsWith("\"" + a + "\""))).ToList();
		AssertNone(found, "all-caps labels");
	}

	/// <summary>An empty state is a short grey line, not a paragraph.</summary>
	[Fact]
	public void EmptyStatesAreShort() => AssertNone(Find(new Regex("<c:(EmptyState|ErrorState)[^>]*\\bText=\"[^\"{]{61,}\"")), "empty states with a paragraph (60 characters at most)");

	/// <summary>No paragraphs of explanation in the window: the user guide and the field help hold those.</summary>
	[Fact]
	public void NoParagraphs() => AssertNone(Find(new Regex("\\bText=\"[^\"{]{201,}\"")), "paragraphs over 200 characters");

	/// <summary>A colour written in C#: Color.Parse/FromRgb/FromArgb/FromUInt32, Colors.X or a "#RRGGBB" string.</summary>
	private static readonly Regex CodeColour = new Regex("\\bColor\\.Parse\\(\\s*\"|\\bColor\\.(FromRgb|FromArgb|FromUInt32)\\(\\s*(0x)?[0-9]|\\bColors\\.[A-Z]|\"#[0-9A-Fa-f]{6,8}\"");

	/// <summary>The only C# files that may hold a colour, each with the reason. Everything else looks colours up from the tokens.</summary>
	private static readonly Dictionary<string, string> CodeColourAllowed = new()
	{
		["MapColors.cs"] = "stand-ins for a missing token, and colours baked into files, web pages and printed maps",
		["SystemAccent.cs"] = "computes accent shades from the Mac's accent colour",
		["TeamSheetViewModel.cs"] = "the palette a team colour is picked from (saved as hex)",
		["PhotoMarkupSheetViewModel.cs"] = "the palette a markup colour is picked from (saved as hex)",
	};

	[Fact]
	public void NoColoursInCode()
	{
		List<string> found = new();
		foreach (string file in Directory.GetFiles(Path.Combine(TestPaths.Root, "src", "Sde.App"), "*.cs", SearchOption.AllDirectories))
		{
			string rel = Path.GetRelativePath(TestPaths.Root, file);
			if (rel.Contains("/obj/") || rel.Contains("/bin/") || CodeColourAllowed.ContainsKey(Path.GetFileName(file)))
			{
				continue;
			}
			string[] lines = File.ReadAllLines(file);
			for (int i = 0; i < lines.Length; i++)
			{
				if (CodeColour.IsMatch(lines[i]))
				{
					found.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
				}
			}
		}
		Assert.True(found.Count == 0, $"{found.Count} colour literals in C# (look up a token, or add the file to CodeColourAllowed with a reason):\n" + string.Join("\n", found));
	}

	[Theory]
	[InlineData("var c = Color.Parse(\"#C62828\");", true)]
	[InlineData("var c = Color.FromArgb(50, a.R, a.G, a.B);", true)]
	[InlineData("var c = Colors.Gray;", true)]
	[InlineData("string s = \"#2F6FB3\";", true)]
	[InlineData("var c = Color.FromArgb(c.A, c.R, c.G, c.B);", false)]
	[InlineData("var c = SKColors.White;", false)]
	[InlineData("var c = (Color)Resource(\"Accent\");", false)]
	[InlineData("string s = \"#fff\";", false)]
	public void TheCodeGuardCatchesLiterals(string code, bool caught) => Assert.Equal(caught, CodeColour.IsMatch(code));

	/// <summary>The guard itself: each rule catches what it should and lets tokens through.</summary>
	[Theory]
	[InlineData("<TextBlock FontSize=\"12\" />", true)]
	[InlineData("<TextBlock FontSize=\"{StaticResource FontSizeBody}\" />", false)]
	[InlineData("<TextBlock FontWeight=\"SemiBold\" />", true)]
	[InlineData("<Border Background=\"#66000000\" />", true)]
	[InlineData("<TextBlock Foreground=\"White\" />", true)]
	[InlineData("<Border Background=\"Transparent\" />", false)]
	[InlineData("<Border Background=\"{DynamicResource CardBg}\" />", false)]
	[InlineData("<Button Content=\"Export ▾\" />", true)]
	[InlineData("<StackPanel Margin=\"0,6,0,0\" />", true)]
	[InlineData("<StackPanel Spacing=\"8\" />", true)]
	[InlineData("<Grid ColumnSpacing=\"16\" RowSpacing=\"4\" />", true)]
	[InlineData("<Border Padding=\"0\" />", true)]
	[InlineData("<StackPanel Margin=\"{StaticResource SpaceAbove6}\" />", false)]
	[InlineData("<StackPanel Spacing=\"{StaticResource Space8}\" />", false)]
	public void TheGuardCatchesLiterals(string xaml, bool caught)
	{
		Regex[] rules = { HexColourLiteral, NamedColourLiteral, FontSizeLiteral, FontWeightLiteral, TypedGlyphLiteral, SpacingLiteral };
		Assert.Equal(caught, rules.Any(r => r.IsMatch(xaml)));
	}

	/// <summary>
	/// Sheets whose footer has no Return key (IsPrimaryDefault="False") on purpose: each applies a change to many records
	/// or holds a list, a search box or text the Return key belongs to, so a stray Return must not commit it.
	/// </summary>
	private static readonly HashSet<string> SheetsWithoutReturn = new()
	{
		"ApplyCostDataSheetView", "AssignTeamSheetView", "AutoFillSheetView", "BulkAutoFillSheetView", "BulkEditSheetView",
		"CommentsSheetView", "CopyFromSheetView", "DocumentsSheetView", "EcFolderSheetView", "ExcelRoundTripSheetView",
		"ImprovementsSheetView", "LayerStyleSheetView", "OnlineLayerSheetView", "OwnerLettersSheetView", "PermitImportSheetView",
		"PhotoFolderSheetView", "QuickLookSheetView", "RecalculateSheetView", "ReopenSheetView", "SearchReplaceSheetView",
		"SelectByAttributeSheetView", "SplitTeamsSheetView", "SubmissionSheetView", "WebMapSheetView",
	};

	/// <summary>
	/// Every sheet has one shape: the window draws the title and the close button, the view holds its content and exactly one
	/// SheetFooter, and the footer owns the buttons (Cancel, then the default, Return and Esc). A view must not draw its own
	/// title band or buttons with IsDefault or IsCancel, and may drop the Return key only if it is listed above.
	/// </summary>
	[Fact]
	public void EverySheetView_UsesTheOneFooter_AndTheShellsTitle()
	{
		List<string> problems = new();
		List<string> files = ViewFiles().Where(f => f.EndsWith("SheetView.axaml", StringComparison.Ordinal)).ToList();
		Assert.True(files.Count >= 60, $"only {files.Count} sheet views found");
		foreach (string file in files)
		{
			string name = Path.GetFileNameWithoutExtension(file);
			string xaml = File.ReadAllText(file);
			int footers = Regex.Matches(xaml, @"<c:SheetFooter\b").Count;
			if (footers != 1)
			{
				problems.Add($"{name}: {footers} footers");
			}
			if (Regex.IsMatch(xaml, @"\bIsDefault=|\bIsCancel=") || xaml.Contains("sheetHeading"))
			{
				problems.Add($"{name}: draws its own title or Return/Esc button (use the footer and the window's title band)");
			}
			bool noReturn = Regex.IsMatch(xaml, "<c:SheetFooter[^>]*IsPrimaryDefault=\"(False|\\{)");
			if (noReturn != SheetsWithoutReturn.Contains(name))
			{
				problems.Add($"{name}: " + (noReturn ? "has no Return key but is not in SheetsWithoutReturn" : "is in SheetsWithoutReturn but has a Return key"));
			}
		}
		Assert.Empty(problems);
	}

	/// <summary>The footer itself: Cancel sits left of the default button, which alone has IsDefault.</summary>
	[Fact]
	public void TheSheetFooter_PutsCancelBeforeTheDefault()
	{
		string xaml = File.ReadAllText(Path.Combine(TestPaths.Root, "src", "Sde.App", "Styles", "Sheets.axaml"));
		int cancel = xaml.IndexOf("Name=\"PART_Cancel\"", StringComparison.Ordinal);
		int primary = xaml.IndexOf("Name=\"PART_Primary\"", StringComparison.Ordinal);
		Assert.True(cancel > 0 && cancel < primary, "Cancel must come before the default button");
		Assert.Single(Regex.Matches(xaml, "IsDefault="));
	}
}
