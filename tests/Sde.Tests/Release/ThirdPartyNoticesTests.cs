using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Sde.Tests.Release;

/// <summary>
/// THIRD-PARTY-NOTICES.md lists every NuGet package SDE.app ships, with its version. These compare it with what the
/// build resolved (src/Sde.App/obj/project.assets.json, written by restore) and with Directory.Packages.props, so a
/// version bump or a new package that is not in the notices fails here. The notices are read, never written.
/// </summary>
public sealed class ThirdPartyNoticesTests
{
	/// <summary>
	/// Packages that are in the build's package graph or in Directory.Packages.props but not in SDE.app, so the
	/// notices do not list them. Each entry says why, and the last test fails if an entry goes stale.
	/// </summary>
	private static readonly Dictionary<string, string> NotShipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		// Mapsui names Svg.Skia; src/Sde.App/LeaveOutSvg.props excludes all of these assets (Svg.Custom is MS-PL) and NoSvgTests checks it.
		["Svg.Skia"] = "excluded by LeaveOutSvg.props",
		["Svg.Custom"] = "excluded by LeaveOutSvg.props",
		["Svg.Model"] = "excluded by LeaveOutSvg.props",
		["ShimSkiaSharp"] = "excluded by LeaveOutSvg.props",
		["ExCSS"] = "excluded by LeaveOutSvg.props",
		// Sde.App.csproj gives it IncludeAssets=None outside Debug builds.
		["AvaloniaUI.DiagnosticsSupport"] = "Debug builds only",
		// Referenced only by the test projects, and only on Linux (Sde.Tests, Sde.Mcp.Tests, Sde.Reports.Tests).
		["SkiaSharp.NativeAssets.Linux.NoDependencies"] = "Linux test projects only",
		// Test and benchmark projects only (tests/Directory.Build.props, Sde.App.Tests, Sde.Benchmarks).
		["Avalonia.Headless.XUnit"] = "test project only",
		["Microsoft.NET.Test.Sdk"] = "test project only",
		["xunit.v3"] = "test project only",
		["xunit.v3.assert"] = "test project only",
		["xunit.runner.visualstudio"] = "test project only",
		["coverlet.collector"] = "test project only",
		["BenchmarkDotNet"] = "benchmark project only",
	};

	private static readonly string NoticesPath = Path.Combine(TestPaths.Root, "THIRD-PARTY-NOTICES.md");

	/// <summary>Package name to the versions the notices give it (more than one row can name a package).</summary>
	private static Dictionary<string, List<string>> ReadNotices()
	{
		Dictionary<string, List<string>> versions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		bool inNuGetSection = false;
		foreach (string line in File.ReadLines(NoticesPath))
		{
			if (line.StartsWith("## "))
			{
				inNuGetSection = line.StartsWith("## NuGet packages shipped");
			}
			if (!inNuGetSection || !line.StartsWith("| ") || line.StartsWith("| Package ") || line.StartsWith("| ---"))
			{
				continue;
			}
			string[] cells = line.Split('|', StringSplitOptions.TrimEntries);
			string version = cells[2];
			foreach (string name in NamesIn(cells[1]))
			{
				if (!versions.TryGetValue(name, out List<string> list))
				{
					versions[name] = list = new List<string>();
				}
				list.Add(version);
			}
		}
		return versions;
	}

	/// <summary>
	/// The package names in a Package cell: the ones before any parenthesis, plus ".suffix" forms such as
	/// "SQLitePCLRaw.bundle_e_sqlite3, .core" and "SkiaSharp.NativeAssets.macOS (also .Linux, .Win32)", which are
	/// the first name with its last segments replaced. Words of prose that get picked up as names do no harm.
	/// </summary>
	private static IEnumerable<string> NamesIn(string cell)
	{
		int paren = cell.IndexOf(" (", StringComparison.Ordinal);
		string head = paren < 0 ? cell : cell[..paren];
		List<string> names = Regex.Matches(head, @"(?<![\w.])[A-Za-z][\w.\-]*").Select(m => m.Value.TrimEnd('.')).ToList();
		foreach (string name in names)
		{
			yield return name;
		}
		string first = names[0];
		List<string> prefixes = new List<string>();
		for (int i = first.IndexOf('.'); i >= 0; i = first.IndexOf('.', i + 1))
		{
			prefixes.Add(first[..i]);
		}
		foreach (Match suffix in Regex.Matches(cell, @"(?<=[\s(,])\.[A-Za-z][\w.]*"))
		{
			foreach (string prefix in prefixes)
			{
				yield return prefix + suffix.Value.TrimEnd('.');
			}
		}
	}

	/// <summary>The packages (not projects) the app's restore resolved, with versions.</summary>
	private static Dictionary<string, string> ReadResolved()
	{
		string path = Path.Combine(TestPaths.Root, "src", "Sde.App", "obj", "project.assets.json");
		Assert.True(File.Exists(path), $"{path} is missing; run dotnet restore (or build) first");
		using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
		Dictionary<string, string> resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (JsonProperty lib in doc.RootElement.GetProperty("libraries").EnumerateObject())
		{
			if (lib.Value.GetProperty("type").GetString() == "package")
			{
				int slash = lib.Name.LastIndexOf('/');
				resolved[lib.Name[..slash]] = lib.Name[(slash + 1)..];
			}
		}
		return resolved;
	}

	private static List<string> PropsPackages() =>
		XDocument.Load(Path.Combine(TestPaths.Root, "Directory.Packages.props"))
			.Descendants("PackageVersion").Select(e => (string)e.Attribute("Include")).ToList();

	[Fact]
	public void EveryResolvedPackage_IsInTheNotices_AtTheVersionTheAppShips()
	{
		Dictionary<string, List<string>> notices = ReadNotices();
		List<string> problems = new List<string>();
		foreach ((string name, string version) in ReadResolved().Where(p => !NotShipped.ContainsKey(p.Key)))
		{
			if (!notices.TryGetValue(name, out List<string> listed))
			{
				problems.Add($"{name} {version} is shipped but not in the notices");
			}
			else if (listed.Any(v => v != version))
			{
				problems.Add($"{name}: notices say {string.Join("/", listed)}, the build resolves {version}");
			}
		}
		Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
	}

	[Fact]
	public void EveryPackageInDirectoryPackagesProps_IsInTheNotices_OrListedAsNotShipped()
	{
		Dictionary<string, List<string>> notices = ReadNotices();
		string[] missing = PropsPackages().Where(n => !notices.ContainsKey(n) && !NotShipped.ContainsKey(n)).ToArray();
		Assert.True(missing.Length == 0, "In Directory.Packages.props but neither in the notices nor in NotShipped: " + string.Join(", ", missing));
	}

	[Fact]
	public void NotShippedList_HasNoStaleEntries()
	{
		HashSet<string> known = new HashSet<string>(PropsPackages().Concat(ReadResolved().Keys), StringComparer.OrdinalIgnoreCase);
		Dictionary<string, List<string>> notices = ReadNotices();
		string[] gone = NotShipped.Keys.Where(n => !known.Contains(n)).ToArray();
		string[] listed = NotShipped.Keys.Where(notices.ContainsKey).ToArray();
		Assert.True(gone.Length == 0, "NotShipped names a package that is no longer used: " + string.Join(", ", gone));
		Assert.True(listed.Length == 0, "NotShipped names a package the notices list: " + string.Join(", ", listed));
	}
}
