using System.Text;
using System.Text.RegularExpressions;

namespace Sde.App.Help;

/// <summary>One part of the user guide: a heading and the plain-text lines under it (up to the next heading).</summary>
/// <param name="Title">The heading text.</param>
/// <param name="Blocks">The paragraphs, list items and table rows under the heading, with the Markdown marks removed.</param>
public sealed record GuideSection(string Title, IReadOnlyList<string> Blocks)
{
	/// <summary>True when every word is in the heading or the text, ignoring case.</summary>
	public bool Matches(IEnumerable<string> words)
	{
		string text = Title + "\n" + string.Join("\n", Blocks);
		return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
	}
}

/// <summary>
/// The user guide (docs/USER-GUIDE.md, embedded in the app) split into sections by its headings. This is not a full
/// Markdown reader: it keeps the words and drops the marks, so each section reads as plain text.
/// </summary>
public static partial class UserGuide
{
	private static readonly Lazy<IReadOnlyList<GuideSection>> Loaded = new(() =>
	{
		using Stream stream = typeof(UserGuide).Assembly.GetManifestResourceStream("USER-GUIDE.md")
			?? throw new InvalidOperationException("The user guide isn't built into Sde.App.");
		using StreamReader reader = new(stream, Encoding.UTF8);
		return Parse(reader.ReadToEnd());
	});

	/// <summary>Every section of the shipped guide, in order.</summary>
	public static IReadOnlyList<GuideSection> Sections => Loaded.Value;

	[GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
	private static partial Regex Heading();

	[GeneratedRegex(@"^(\s*)([-*+]|\d+\.)\s+(.*)$")]
	private static partial Regex ListItem();

	[GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)")]
	private static partial Regex Image();

	[GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
	private static partial Regex Link();

	/// <summary>Splits Markdown on its headings; text before the first heading is dropped.</summary>
	public static IReadOnlyList<GuideSection> Parse(string markdown)
	{
		List<GuideSection> sections = new();
		string title = null;
		List<string> blocks = new();
		bool inCode = false;
		bool open = false; // the last block can still take more text (no blank line since it began)
		foreach (string raw in markdown.Replace("\r", "").Split('\n'))
		{
			string line = raw.TrimEnd();
			if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
			{
				inCode = !inCode;
				open = false;
				continue;
			}
			Match h = inCode ? Match.Empty : Heading().Match(line);
			if (h.Success)
			{
				if (title != null)
				{
					sections.Add(new GuideSection(title, blocks));
				}
				title = Clean(h.Groups[2].Value);
				blocks = new List<string>();
				open = false;
				continue;
			}
			if (title == null)
			{
				continue;
			}
			if (inCode)
			{
				blocks.Add(line);
				continue;
			}
			if (line.Length == 0 || line == "---")
			{
				open = false;
				continue;
			}
			Match li = ListItem().Match(line);
			if (line.StartsWith('|'))
			{
				string row = line.Trim('|').Trim();
				if (row.Replace("-", "").Replace("|", "").Replace(":", "").Trim().Length > 0)
				{
					blocks.Add(string.Join("  |  ", row.Split('|').Select(c => Clean(c.Trim()))));
				}
				open = false;
			}
			else if (li.Success)
			{
				string bullet = char.IsDigit(li.Groups[2].Value[0]) ? li.Groups[2].Value : "•";
				blocks.Add(li.Groups[1].Value + bullet + " " + Clean(li.Groups[3].Value));
				open = true;
			}
			else if (open)
			{
				blocks[^1] += " " + Clean(line.TrimStart('>', ' '));
			}
			else
			{
				blocks.Add(Clean(line.TrimStart('>', ' ')));
				open = true;
			}
		}
		if (title != null)
		{
			sections.Add(new GuideSection(title, blocks));
		}
		return sections;
	}

	/// <summary>Drops bold and code marks, shows an image's description and a link's words.</summary>
	private static string Clean(string s)
	{
		s = Image().Replace(s, "$1");
		s = Link().Replace(s, "$1");
		return s.Replace("**", "").Replace("`", "");
	}
}
