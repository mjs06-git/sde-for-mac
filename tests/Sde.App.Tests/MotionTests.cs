using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;

namespace Sde.App.Tests;

/// <summary>
/// Reduce Motion: the app animates only under the window's "motion" class (Services/Motion), which is left off when the
/// Mac's Reduce Motion is on and in the tests. So every transition and animation in the styles must sit in a style whose
/// selector (or an enclosing style's) starts from ".motion" or ":is(Window).motion" (the same class, looked for on the window
/// only, which is cheaper for Avalonia to check); one anywhere else would still move with Reduce Motion on.
/// </summary>
public class MotionTests
{
	private static IEnumerable<string> XamlFiles()
	{
		string app = Path.Combine(TestPaths.Root, "src", "Sde.App");
		return Directory.GetFiles(Path.Combine(app, "Styles"), "*.axaml")
			.Concat(Directory.GetFiles(Path.Combine(app, "Views"), "*.axaml"))
			.Append(Path.Combine(app, "App.axaml"))
			.OrderBy(f => f, StringComparer.Ordinal);
	}

	/// <summary>An element that makes something move: a Transitions list, an Animation, a style's animations, or a setter of a *Transitions property.</summary>
	private static bool Moves(XElement e) =>
		e.Name.LocalName is "Transitions" or "Animation" or "Style.Animations" ||
		e.Name.LocalName == "Setter" && ((string)e.Attribute("Property"))?.EndsWith("Transitions", StringComparison.Ordinal) == true;

	/// <summary>A selector that applies only under the window's "motion" class.</summary>
	private static bool IsMotionGate(string selector) =>
		selector.StartsWith(".motion", StringComparison.Ordinal) || selector.StartsWith(":is(Window).motion", StringComparison.Ordinal);

	/// <summary>"Styles/Sheets.axaml:84 Animation" for every moving part with no ".motion" style round it.</summary>
	internal static List<string> UngatedMotion(IEnumerable<string> files)
	{
		List<string> found = new();
		foreach (string file in files)
		{
			XDocument doc = XDocument.Load(file, LoadOptions.SetLineInfo);
			foreach (XElement e in doc.Descendants().Where(Moves))
			{
				// A setter's own Transitions element is reported once, as the setter
				if (e.Name.LocalName == "Transitions" && e.Parent?.Name.LocalName == "Setter")
				{
					continue;
				}
				bool gated = e.Ancestors().Where(a => a.Name.LocalName == "Style")
					.Any(s => ((string)s.Attribute("Selector"))?.Split(',').All(part => IsMotionGate(part.Trim())) == true);
				if (!gated)
				{
					int line = ((System.Xml.IXmlLineInfo)e).LineNumber;
					found.Add($"{Path.GetFileName(Path.GetDirectoryName(file))}/{Path.GetFileName(file)}:{line} {e.Name.LocalName} {(string)e.Attribute("Property")}".TrimEnd());
				}
			}
		}
		return found;
	}

	[Fact]
	public void EveryTransitionAndAnimation_IsUnderTheMotionClass()
	{
		List<string> found = UngatedMotion(XamlFiles());
		Assert.True(found.Count == 0, "Moves even with Reduce Motion on:\n" + string.Join("\n", found));
	}

	[Fact]
	public void TheStylesDoAnimate_SoTheCheckHasSomethingToCheck()
	{
		int moving = XamlFiles().Sum(f => XDocument.Load(f).Descendants().Count(Moves));
		Assert.True(moving >= 8, $"Only {moving} transitions and animations found");
	}

	/// <summary>The check itself: an animation outside ".motion" is caught, one inside is not.</summary>
	[Fact]
	public void TheCheck_CatchesAnAnimationOutsideTheMotionClass()
	{
		string file = Path.Combine(Path.GetTempPath(), $"motion-check-{Guid.NewGuid():N}.axaml");
		File.WriteAllText(file, """
			<Styles xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
			  <Style Selector=".motion Button">
			    <Setter Property="Transitions"><Transitions><BrushTransition Property="Background" Duration="0:0:0.1" /></Transitions></Setter>
			  </Style>
			  <Style Selector="Border.sheet">
			    <Style.Animations><Animation Duration="0:0:0.2" /></Style.Animations>
			  </Style>
			  <ControlTheme x:Key="Switch" TargetType="ToggleSwitch">
			    <Setter Property="KnobTransitions"><Transitions /></Setter>
			  </ControlTheme>
			</Styles>
			""");
		try
		{
			List<string> found = UngatedMotion(new[] { file });
			Assert.Equal(3, found.Count);                   // the style's animations, its Animation, and the knob's setter
			Assert.Contains(found, f => f.EndsWith("Setter KnobTransitions", StringComparison.Ordinal));
			Assert.DoesNotContain(found, f => f.Contains(":3 ", StringComparison.Ordinal));
		}
		finally
		{
			File.Delete(file);
		}
	}

	/// <summary>"Styles/Sheets.axaml:88: Duration=..." for every literal duration outside Tokens.axaml (the durations are tokens: Motion*).</summary>
	internal static List<string> LiteralDurations(IEnumerable<string> files)
	{
		List<string> found = new();
		foreach (string file in files.Where(f => Path.GetFileName(f) != "Tokens.axaml"))
		{
			string[] lines = File.ReadAllLines(file);
			for (int i = 0; i < lines.Length; i++)
			{
				foreach (Match m in Regex.Matches(lines[i], "Duration=\"0:"))
				{
					found.Add($"{Path.GetFileName(file)}:{i + 1}");
				}
			}
		}
		return found;
	}

	[Fact]
	public void NoLiteralDurationIsLeftInTheStylesOrViews()
	{
		List<string> found = LiteralDurations(XamlFiles());
		Assert.True(found.Count == 0, "Use a Motion* token from Tokens.axaml:\n" + string.Join("\n", found));
	}

	[Fact]
	public void TheLiteralDurationCheck_CatchesOneAndLetsATokenThrough()
	{
		string file = Path.Combine(Path.GetTempPath(), $"duration-check-{Guid.NewGuid():N}.axaml");
		File.WriteAllText(file, "<A Duration=\"0:0:0.1\" />\n<A Duration=\"{StaticResource MotionFast}\" />");
		try
		{
			Assert.Equal(new[] { Path.GetFileName(file) + ":1" }, LiteralDurations(new[] { file }));
		}
		finally
		{
			File.Delete(file);
		}
	}

	/// <summary>The animations take their length from the tokens: a token that did not resolve would leave a zero.</summary>
	[AvaloniaFact]
	public void TheAnimationsGetTheirLengthFromTheTokens()
	{
		List<Avalonia.Animation.Animation> animations = new();
		void Walk(IEnumerable<IStyle> styles)
		{
			foreach (IStyle st in styles)
			{
				if (st is Style style)
				{
					animations.AddRange(style.Animations.OfType<Avalonia.Animation.Animation>());
				}
				if (st is Styles nested)
				{
					Walk(nested);
				}
			}
		}
		Walk(Application.Current!.Styles);
		Assert.True(animations.Count >= 3, $"Only {animations.Count} animations found");
		Assert.All(animations, a => Assert.True(a.Duration > TimeSpan.Zero));
		Assert.Contains(animations, a => a.Duration == TimeSpan.FromMilliseconds(180));
	}
}
