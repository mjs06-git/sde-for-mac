using System.Globalization;

namespace Sde.App.Services;

/// <summary>
/// The link that opens a structure: sde://structure/&lt;structure ID&gt;, with ?db=&lt;database ID&gt; so a link made from one
/// database isn't taken for a structure in another. Pure text in, text out; the app decides what to do with it.
/// </summary>
public static class SdeLink
{
	public const string Scheme = "sde";

	private const string Host = "structure";

	/// <summary>The link for a structure; <paramref name="databaseId"/> is left out when it is empty.</summary>
	public static string Format(Guid structureId, Guid databaseId) =>
		$"{Scheme}://{Host}/{structureId:D}" + (databaseId == Guid.Empty ? "" : $"?db={databaseId:D}");

	/// <summary>
	/// Reads a link. On success <paramref name="databaseId"/> is null when the link names no database. On failure
	/// <paramref name="problem"/> says what is wrong, in a sentence for the user.
	/// </summary>
	public static bool TryParse(string text, out Guid structureId, out Guid? databaseId, out string problem)
	{
		structureId = Guid.Empty;
		databaseId = null;
		problem = null;
		if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out Uri uri) || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase))
		{
			problem = "That isn't an SDE link.";
			return false;
		}
		string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
		if (!string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase) || parts.Length != 1)
		{
			problem = "That SDE link doesn't name a structure.";
			return false;
		}
		if (!Guid.TryParse(parts[0], out structureId) || structureId == Guid.Empty)
		{
			structureId = Guid.Empty;
			problem = "That SDE link has no valid structure ID.";
			return false;
		}
		foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			string[] kv = pair.Split('=', 2);
			if (!string.Equals(kv[0], "db", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			if (kv.Length != 2 || !Guid.TryParse(Uri.UnescapeDataString(kv[1]), CultureInfo.InvariantCulture, out Guid db))
			{
				structureId = Guid.Empty;
				problem = "That SDE link has no valid database ID.";
				return false;
			}
			databaseId = db;
		}
		return true;
	}
}
