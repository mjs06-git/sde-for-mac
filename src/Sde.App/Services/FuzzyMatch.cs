namespace Sde.App.Services;

/// <summary>
/// Ranks how well a typed search fits a title, for the ⌘K palette. Best to worst: the whole title, its start, the start
/// of a word in it, the text anywhere inside it, then the letters in order with gaps ("pfm" finds "Phone form").
/// Shorter titles win a tie. Several words must each fit; the weakest one sets the rank.
/// </summary>
public static class FuzzyMatch
{
	/// <summary>Letters in order need at least this many typed characters, or two letters would match nearly everything.</summary>
	private const int MinSubsequenceLength = 3;

	/// <summary>The lowest score for a match that starts at a word (or better).</summary>
	public const int WordStart = 3000;

	/// <summary>0 when <paramref name="text"/> does not match <paramref name="query"/>; otherwise higher is better. An empty search matches everything equally.</summary>
	public static int Score(string query, string text)
	{
		string q = (query ?? "").Trim().ToLowerInvariant();
		string t = (text ?? "").ToLowerInvariant();
		if (q.Length == 0)
		{
			return 1;
		}
		int tier;
		if (t == q)
		{
			tier = 5;
		}
		else if (t.StartsWith(q, StringComparison.Ordinal))
		{
			tier = 4;
		}
		else
		{
			tier = q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Min(w => WordTier(w, t));
		}
		return tier == 0 ? 0 : tier * 1000 + Math.Max(0, 999 - t.Length);
	}

	/// <summary>3 for the start of a word, 2 for inside a word, 1 for letters in order (when long enough), 0 for no match.</summary>
	private static int WordTier(string word, string text)
	{
		int at = text.IndexOf(word, StringComparison.Ordinal);
		while (at > 0 && char.IsLetterOrDigit(text[at - 1]))
		{
			at = text.IndexOf(word, at + 1, StringComparison.Ordinal);
		}
		if (at >= 0)
		{
			return 3;
		}
		if (text.Contains(word, StringComparison.Ordinal))
		{
			return 2;
		}
		return word.Length >= MinSubsequenceLength && IsSubsequence(word, text) ? 1 : 0;
	}

	private static bool IsSubsequence(string word, string text)
	{
		int next = 0;
		foreach (char c in text)
		{
			if (c == word[next] && ++next == word.Length)
			{
				return true;
			}
		}
		return false;
	}
}
