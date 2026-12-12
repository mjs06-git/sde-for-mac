using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Sde.App.Services;

namespace Sde.App.Tests;

/// <summary>
/// Text tokens keep at least 4.5:1 contrast (WCAG AA for body text) on the backgrounds they are used on, in the light
/// and the dark theme. The colours are read from the app's resources (Styles/Tokens.axaml), so this checks what ships.
/// </summary>
public class ContrastTests
{
	/// <summary>Text (or icon) token, background token. Every pair is checked in both themes.</summary>
	public static readonly (string Text, string Background)[] Pairs =
	{
		("TextPrimary", "BgApp"), ("TextPrimary", "BgSidebar"), ("TextPrimary", "BgSurface"), ("TextPrimary", "BgSubtle"), ("TextPrimary", "BgHover"), ("TextPrimary", "AccentSoft"),
		("TextSecondary", "BgApp"), ("TextSecondary", "BgSidebar"), ("TextSecondary", "BgSurface"), ("TextSecondary", "BgSubtle"), ("TextSecondary", "BgHover"), ("TextSecondary", "AccentSoft"),
		("TextTertiary", "BgApp"), ("TextTertiary", "BgSidebar"), ("TextTertiary", "BgSurface"), ("TextTertiary", "BgSubtle"), ("TextTertiary", "BgHover"),
		("Accent", "BgApp"), ("Accent", "BgSidebar"), ("Accent", "BgSurface"), ("Accent", "AccentSoft"),
		("OnAccent", "AccentFill"), ("OnAccent", "AccentFillHover"), ("OnAccent", "AccentFillPressed"), ("OnAccent", "DangerFill"), ("OnAccent", "DangerFillHover"),
		("DangerFg", "DangerBg"), ("DangerFg", "BgSurface"), ("DangerFg", "BgApp"),
		("WarningFg", "WarningBg"), ("WarningFg", "BgSurface"), ("WarningFg", "BgApp"),
		("SuccessFg", "SuccessBg"), ("SuccessFg", "BgSurface"), ("SuccessFg", "BgApp"),
		("InfoFg", "InfoBg"), ("InfoFg", "BgSurface"), ("VioletFg", "VioletBg"), ("NeutralFg", "NeutralBg"),
		("TextPrimary", "DangerBg"), ("TextPrimary", "WarningBg"), ("TextPrimary", "SuccessBg"), ("TextPrimary", "InfoBg"), ("TextPrimary", "NeutralBg"),
		("TextOnTooltip", "BgTooltip"),
		// The inspector panes (Structures, the editor's result), the selected table row and the sidebar's step outline
		("TextPrimary", "BgInspector"), ("TextSecondary", "BgInspector"), ("TextTertiary", "BgInspector"), ("Accent", "BgInspector"), ("DangerFg", "BgInspector"),
		("DangerFg", "AccentSoft"), ("DangerFg", "BgSidebar"), ("TextTertiary", "AccentSoft"),
		// The navy frame (the sidebar and the title band) and the result panel have their own text colours
		("TextOnFrame", "BgFrame"), ("TextOnFrame", "BgFrameHover"), ("TextOnFrame", "BgFramePressed"), ("TextOnFrame", "BgFrameField"),
		("TextOnFrameSecondary", "BgFrame"), ("TextOnFrameSecondary", "BgFrameHover"), ("TextOnFrameSecondary", "BgFrameField"),
		("TextOnFrameTertiary", "BgFrame"), ("TextOnFrameTertiary", "BgFrameHover"), ("TextOnFrameTertiary", "BgFrameField"),
		("AccentOnFrame", "BgFrame"), ("AccentOnFrame", "BgFrameHover"), ("DangerOnFrame", "BgFrame"), ("DangerOnFrame", "BgFrameHover"),
		("TextOnHero", "BgHero"), ("TextOnHeroSecondary", "BgHero"), ("DangerOnFrame", "BgHero"),
		// 3.5's frame in use: the selected sidebar row (white on the accent), the chosen segment of the view switch, the
		// step showing (a lighter navy row), a required count on its capsule; and the tables' tinted header row
		("OnAccent", "AccentFill"), ("TextOnFrame", "BgFrameSelected"),
		("TextOnFrameSecondary", "BgFramePressed"), ("DangerOnFrame", "BgFrameField"), ("DangerOnFrame", "BgFramePressed"),
		("TextPrimary", "BgTableHeader"), ("TextSecondary", "BgTableHeader"),
		// The older names the result colours are looked up by
		("StatusSubstantialFg", "StatusSubstantialBg"), ("StatusCloseFg", "StatusCloseBg"), ("StatusNotSubstantialFg", "StatusNotSubstantialBg"),
		("StatusIncompleteFg", "StatusIncompleteBg"), ("StatusUndeterminedFg", "StatusUndeterminedBg"),
		("StatusSubstantialFg", "CardBg"), ("StatusCloseFg", "CardBg"), ("StatusNotSubstantialFg", "CardBg"), ("StatusIncompleteFg", "CardBg"),
		("RequiredFg", "CardBg"), ("RecommendedFg", "CardBg"), ("SuggestedFg", "CardBg"), ("TextMuted", "CardBg"), ("TextMuted", "SidebarBg"),
	};

	private static Color ColorOf(string key, ThemeVariant theme)
	{
		Assert.True(Application.Current!.TryGetResource(key, theme, out object value), $"No resource \"{key}\" in the {theme} theme");
		ISolidColorBrush brush = Assert.IsAssignableFrom<ISolidColorBrush>(value);
		return brush.Color;
	}

	private static double Luminance(Color c)
	{
		static double Channel(byte v)
		{
			double s = v / 255.0;
			return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
		}
		return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
	}

	public static double Ratio(Color a, Color b)
	{
		double la = Luminance(a);
		double lb = Luminance(b);
		return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
	}

	[AvaloniaFact]
	public void TextTokens_HaveAtLeast4Point5To1_InBothThemes()
	{
		List<string> failures = new();
		foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
		{
			foreach ((string text, string background) in Pairs)
			{
				Color bg = ColorOf(background, theme);
				Assert.Equal(255, bg.A);                     // backgrounds are opaque, so the ratio is exact
				double ratio = Ratio(ColorOf(text, theme), bg);
				if (ratio < 4.5)
				{
					failures.Add($"{theme}: {text} on {background} is {ratio:0.00}:1");
				}
			}
		}
		Assert.True(failures.Count == 0, string.Join("\n", failures));
	}

	/// <summary>Primary text: held to 7:1 (WCAG AAA) while Increase Contrast is on; the rest keeps 4.5:1.</summary>
	public static readonly string[] PrimaryText = { "TextPrimary", "TextOnFrame", "TextOnHero", "TextOnTooltip" };

	/// <summary>A colour with Increase Contrast's dictionary over the tokens: its own brush if it has one, else the tokens'.</summary>
	private static Color HighContrastColorOf(IResourceProvider highContrast, string key, ThemeVariant theme) =>
		highContrast.TryGetResource(key, theme, out object value) && value is ISolidColorBrush brush ? brush.Color : ColorOf(key, theme);

	/// <summary>Every pair again with Styles/Contrast.High.axaml applied: 7:1 for primary text, 4.5:1 for the rest.</summary>
	[AvaloniaFact]
	public void WithIncreaseContrast_PrimaryTextHas7To1_AndTheRest4Point5To1()
	{
		IResourceProvider hc = HighContrast.Load();
		List<string> failures = new();
		foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
		{
			foreach ((string text, string background) in Pairs)
			{
				double need = PrimaryText.Contains(text) ? 7 : 4.5;
				double ratio = Ratio(HighContrastColorOf(hc, text, theme), HighContrastColorOf(hc, background, theme));
				if (ratio < need)
				{
					failures.Add($"{theme}: {text} on {background} is {ratio:0.00}:1, needs {need}:1");
				}
			}
		}
		Assert.True(failures.Count == 0, string.Join("\n", failures));
	}

	/// <summary>With Increase Contrast, borders, dividers and secondary text stand out more, and cards lose their shadow.</summary>
	[AvaloniaFact]
	public void WithIncreaseContrast_BordersAndSecondaryText_AreStronger_AndCardsLoseTheirShadow()
	{
		IResourceProvider hc = HighContrast.Load();
		foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
		{
			Color surface = ColorOf("BgSurface", theme);
			foreach (string border in new[] { "BorderDefault", "BorderStrong", "BorderSubtle", "BorderCard", "TextControlBorderBrush", "ButtonBorderBrush", "DataGridGridLinesBrush" })
			{
				Assert.True(Ratio(HighContrastColorOf(hc, border, theme), surface) > Ratio(ColorOf(border, theme), surface) + 0.5, $"{theme} {border}");
			}
			// Inputs and cards are outlined clearly enough to see (WCAG's 3:1 for a control's edge)
			Assert.True(Ratio(HighContrastColorOf(hc, "BorderStrong", theme), surface) >= 3, $"{theme} input edges");
			Assert.True(Ratio(HighContrastColorOf(hc, "BorderCard", theme), surface) >= 3, $"{theme} card edges");
			foreach (string text in new[] { "TextSecondary", "TextTertiary", "TextOnFrameSecondary", "TextOnFrameTertiary" })
			{
				string background = text.Contains("Frame") ? "BgFrame" : "BgSurface";
				Assert.True(Ratio(HighContrastColorOf(hc, text, theme), ColorOf(background, theme)) > Ratio(ColorOf(text, theme), ColorOf(background, theme)), $"{theme} {text}");
			}
			Assert.True(hc.TryGetResource("ShadowCard", theme, out object shadow));
			BoxShadows shadows = (BoxShadows)shadow!;
			for (int i = 0; i < shadows.Count; i++)
			{
				Assert.Equal(0, shadows[i].Color.A);
			}
		}
		Assert.True(hc.TryGetResource("FocusRingOpacity", null, out object opacity));
		Assert.Equal(1.0, (double)opacity!);
	}

	/// <summary>
	/// Every brush in the tokens made from a colour Increase Contrast changes is repeated in its dictionary, so no border
	/// or label stays faint (a new brush added to the tokens fails this until it is added there too).
	/// </summary>
	[Fact]
	public void IncreaseContrast_RepeatsEveryBrushMadeFromAColourItChanges()
	{
		string styles = Path.Combine(TestPaths.Root, "src", "Sde.App", "Styles");
		string tokens = File.ReadAllText(Path.Combine(styles, "Tokens.axaml"));
		string high = File.ReadAllText(Path.Combine(styles, "Contrast.High.axaml"));
		List<string> missing = new();
		foreach (string theme in new[] { "Light", "Dark" })
		{
			string ThemeBlock(string xaml)
			{
				int start = xaml.IndexOf($"<ResourceDictionary x:Key=\"{theme}\">", StringComparison.Ordinal);
				Assert.True(start >= 0, theme);
				return xaml[start..xaml.IndexOf("</ResourceDictionary>", start, StringComparison.Ordinal)];
			}
			string highBlock = ThemeBlock(high);
			HashSet<string> changed = System.Text.RegularExpressions.Regex.Matches(highBlock, "<Color x:Key=\"([A-Za-z0-9]+)\">").Select(m => m.Groups[1].Value).ToHashSet();
			Assert.Contains("BorderStrongColor", changed);
			HashSet<string> repeated = System.Text.RegularExpressions.Regex.Matches(highBlock, "<SolidColorBrush x:Key=\"([A-Za-z0-9]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
			foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ThemeBlock(tokens), "<SolidColorBrush x:Key=\"([A-Za-z0-9]+)\" Color=\"\\{StaticResource ([A-Za-z0-9]+)\\}\""))
			{
				if (changed.Contains(m.Groups[2].Value) && !repeated.Contains(m.Groups[1].Value))
				{
					missing.Add($"{theme}: {m.Groups[1].Value} (made from {m.Groups[2].Value})");
				}
			}
		}
		Assert.True(missing.Count == 0, "Not repeated in Styles/Contrast.High.axaml:\n" + string.Join("\n", missing));
	}

	/// <summary>Turning Increase Contrast on merges the stronger colours over the tokens at once; turning it off takes them out.</summary>
	[AvaloniaFact]
	public void IncreaseContrast_ChangesTheColoursAtOnce_AndBack()
	{
		Application app = Application.Current!;
		Color normal = ColorOf("BorderCard", ThemeVariant.Light);
		bool? was = MacNative.IncreaseContrastOverride;
		try
		{
			MacNative.IncreaseContrastOverride = false;
			HighContrast.Apply(app, setting: true);
			Assert.True(HighContrast.IsOn);
			Assert.NotEqual(normal, ColorOf("BorderCard", ThemeVariant.Light));
			Assert.Equal(1.0, (double)app.FindResource("FocusRingOpacity")!);
			HighContrast.Apply(app, setting: false);
			Assert.False(HighContrast.IsOn);
			Assert.Equal(normal, ColorOf("BorderCard", ThemeVariant.Light));
			// The Mac's own Increase Contrast turns it on without the setting
			MacNative.IncreaseContrastOverride = true;
			HighContrast.Apply(app, setting: false);
			Assert.True(HighContrast.IsOn);
		}
		finally
		{
			MacNative.IncreaseContrastOverride = was;
			HighContrast.Set(app, false);
		}
		Assert.Equal(0.5, (double)app.FindResource("FocusRingOpacity")!);
	}

	[AvaloniaFact]
	public void TheThemesDiffer_AndTheAccentIsSdesWaterBlue()
	{
		Assert.NotEqual(ColorOf("BgSurface", ThemeVariant.Light), ColorOf("BgSurface", ThemeVariant.Dark));
		Assert.Equal(SystemAccent.Fallback, ColorOf("AccentFill", ThemeVariant.Light));
		Assert.True(Application.Current!.TryGetResource("AccentFallbackColor", null, out object fallback));
		Assert.Equal(SystemAccent.Fallback, (Color)fallback);
		// Fluent's own accent (check boxes, sliders, switches) starts from the same colour.
		Assert.True(Application.Current.TryGetResource("SystemAccentColor", ThemeVariant.Light, out object fluent));
		Assert.Equal(SystemAccent.Fallback, (Color)fluent);
	}

	/// <summary>Whatever accent the Mac is set to, the colours derived from it keep text at 4.5:1.</summary>
	[Theory]
	[InlineData("#007AFF")] // blue (and multicolour)
	[InlineData("#A550A7")] // purple
	[InlineData("#F74F9E")] // pink
	[InlineData("#FF5257")] // red
	[InlineData("#F7821B")] // orange
	[InlineData("#FFC600")] // yellow
	[InlineData("#62BA46")] // green
	[InlineData("#8C8C8C")] // graphite
	public void EveryMacAccent_DerivesReadableColours(string accent)
	{
		List<string> failures = new();
		foreach ((ThemeVariant theme, Dictionary<string, Color> c) in SystemAccent.Derive(Color.Parse(accent)))
		{
			Color sidebar = theme == ThemeVariant.Light ? SystemAccent.LightSidebar : SystemAccent.DarkSidebar;
			Color surface = theme == ThemeVariant.Light ? SystemAccent.LightSurface : SystemAccent.DarkSurface;
			void Check(string what, Color a, Color b)
			{
				if (Ratio(a, b) < 4.5)
				{
					failures.Add($"{accent} {theme}: {what} is {Ratio(a, b):0.00}:1");
				}
			}
			Check("white on AccentFill", Colors.White, c["AccentFill"]);
			Check("Accent on the sidebar", c["Accent"], sidebar);
			Check("Accent on the surface", c["Accent"], surface);
			Check("Accent on AccentSoft", c["Accent"], c["AccentSoft"]);
		}
		Assert.True(failures.Count == 0, string.Join("\n", failures));
	}

	/// <summary>The surfaces the Mac's accent is checked against are the tokens' own sidebar and surface colours.</summary>
	[AvaloniaFact]
	public void TheSurfacesAnAccentIsCheckedAgainst_AreTheTokens()
	{
		Assert.Equal(ColorOf("BgSidebar", ThemeVariant.Light), SystemAccent.LightSidebar);
		Assert.Equal(ColorOf("BgSurface", ThemeVariant.Light), SystemAccent.LightSurface);
		Assert.Equal(ColorOf("BgSidebar", ThemeVariant.Dark), SystemAccent.DarkSidebar);
		Assert.Equal(ColorOf("BgSurface", ThemeVariant.Dark), SystemAccent.DarkSurface);
	}

	/// <summary>Styles/Contrast.High.axaml is written by tools/make_high_contrast.py: a hand edit or a changed token leaves it stale.</summary>
	[Fact]
	public void HighContrastFile_MatchesWhatTheScriptWritesFromTheTokens()
	{
		ProcessStartInfo start = new("python3", "tools/make_high_contrast.py --check")
		{
			WorkingDirectory = TestPaths.Root,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		using Process process = Process.Start(start)!;
		Task<string> error = process.StandardError.ReadToEndAsync();
		string output = process.StandardOutput.ReadToEnd();
		process.WaitForExit();
		Assert.True(process.ExitCode == 0, output + error.GetAwaiter().GetResult());
	}

	/// <summary>
	/// Colours that must be told apart from one another at a glance (the result dots and the chart colours), by palette.
	/// The map and the legends use the result dots; the stacked bars the dots and the accent; the histogram the gauge colours.
	/// </summary>
	public static readonly (string Palette, string[] Keys)[] Palettes =
	{
		("result dots", new[] { "StatusSubstantialDot", "StatusCloseDot", "StatusNotSubstantialDot", "StatusIncompleteDot", "StatusUndeterminedDot" }),
		("histogram bands", new[] { "GaugeWater", "GaugeNear", "GaugeDanger" }),
		("progress bars", new[] { "Accent", "StatusIncompleteDot" }),
		("cumulative line", new[] { "Accent", "DangerFg" }),
	};

	/// <summary>Machado, Oliveira and Fernandes (2009), full severity, applied to linear RGB: protanopia, deuteranopia, tritanopia.</summary>
	private static readonly (string Name, double[] M)[] Deficiencies =
	{
		("protanopia", new[] { 0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998 }),
		("deuteranopia", new[] { 0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881 }),
		("tritanopia", new[] { 1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900 }),
	};

	/// <summary>The smallest CIE76 distance (Lab, D65) allowed between two colours of a palette as a colour-blind person sees them. Marker shapes and bar patterns add to it; this is the colour's own share.</summary>
	private const double MinColourDistance = 10;

	private static double Linear(byte v)
	{
		double s = v / 255.0;
		return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
	}

	/// <summary>CIE Lab of a colour after a colour-vision deficiency is simulated (null: normal vision).</summary>
	private static (double L, double A, double B) Lab(Color c, double[] m)
	{
		double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
		if (m != null)
		{
			(r, g, b) = (m[0] * r + m[1] * g + m[2] * b, m[3] * r + m[4] * g + m[5] * b, m[6] * r + m[7] * g + m[8] * b);
		}
		r = Math.Clamp(r, 0, 1);
		g = Math.Clamp(g, 0, 1);
		b = Math.Clamp(b, 0, 1);
		double x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047;
		double y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b;
		double z = (0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883;
		static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
		return (116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
	}

	private static double Distance(Color a, Color b, double[] m)
	{
		(double l1, double a1, double b1) = Lab(a, m);
		(double l2, double a2, double b2) = Lab(b, m);
		return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
	}

	/// <summary>Every pair in every palette stays apart under simulated protanopia, deuteranopia and tritanopia, in both themes and with Increase Contrast.</summary>
	[AvaloniaFact]
	public void PalettesStayDistinguishable_ForColourBlindViewers()
	{
		IResourceProvider hc = HighContrast.Load();
		List<string> failures = new();
		foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
		{
			foreach (bool high in new[] { false, true })
			{
				foreach ((string palette, string[] keys) in Palettes)
				{
					for (int i = 0; i < keys.Length; i++)
					{
						for (int j = i + 1; j < keys.Length; j++)
						{
							Color a = high ? HighContrastColorOf(hc, keys[i], theme) : ColorOf(keys[i], theme);
							Color b = high ? HighContrastColorOf(hc, keys[j], theme) : ColorOf(keys[j], theme);
							foreach ((string name, double[] m) in Deficiencies)
							{
								double d = Distance(a, b, m);
								if (d < MinColourDistance)
								{
									failures.Add($"{theme}{(high ? " high contrast" : "")}, {palette}: {keys[i]} and {keys[j]} are {d:0.0} apart as {name} (needs {MinColourDistance})");
								}
							}
						}
					}
				}
			}
		}
		Assert.True(failures.Count == 0, string.Join("\n", failures));
	}

	[Fact]
	public void TheColourVisionSimulation_KeepsGreyGrey_AndCollapsesRedAgainstGreen()
	{
		Color grey = Color.Parse("#808080");
		foreach ((string _, double[] m) in Deficiencies)
		{
			(double _, double a, double b) = Lab(grey, m);
			Assert.True(Math.Abs(a) < 1 && Math.Abs(b) < 1);
		}
		Color red = Color.Parse("#FF0000");
		Color green = Color.Parse("#00FF00");
		Assert.True(Distance(red, green, Deficiencies[1].M) < Distance(red, green, null) / 2);
	}

	[Fact]
	public void TheRatioIsComputedAsWcagSays()
	{
		Assert.Equal(21.0, Ratio(Colors.Black, Colors.White), 2);
		Assert.Equal(1.0, Ratio(Colors.Gray, Colors.Gray), 2);
	}
}
