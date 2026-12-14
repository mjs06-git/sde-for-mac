using System.Text.RegularExpressions;

namespace Sde.Tests.Release;

/// <summary>
/// Every image the user guide and the README link is a file in the repository. Read-only: the screenshots folder is
/// rewritten by the App tests, so this only checks that the files are there.
/// </summary>
public sealed class DocImageLinkTests
{
	/// <summary>Markdown images, HTML img src, and the source tags' srcset (each candidate's URL), without web links.</summary>
	private static List<string> ImageLinks(string text)
	{
		List<string> links = new List<string>();
		links.AddRange(Regex.Matches(text, @"!\[[^\]]*\]\(\s*<?([^)\s>]+)").Select(m => m.Groups[1].Value));
		links.AddRange(Regex.Matches(text, @"<img\b[^>]*?\bsrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value));
		foreach (Match set in Regex.Matches(text, @"\bsrcset\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase))
		{
			links.AddRange(set.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split(' ')[0]));
		}
		return links.Where(l => !Regex.IsMatch(l, @"^[A-Za-z][A-Za-z0-9+.\-]*:")).ToList();
	}

	[Theory]
	[InlineData("docs/USER-GUIDE.md")]
	[InlineData("README.md")]
	public void EveryLinkedImage_IsAFileInTheRepository(string doc)
	{
		string docPath = Path.Combine(TestPaths.Root, doc);
		List<string> links = ImageLinks(File.ReadAllText(docPath));
		Assert.NotEmpty(links);
		string[] missing = links
			.Where(l => !File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(docPath)!, Uri.UnescapeDataString(l.Split('#', '?')[0])))))
			.ToArray();
		Assert.True(missing.Length == 0, $"{doc} links images that do not exist: {string.Join(", ", missing)}");
	}
}
