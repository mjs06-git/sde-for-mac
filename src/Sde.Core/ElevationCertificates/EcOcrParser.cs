using System.Globalization;
using System.Text.RegularExpressions;

namespace Sde.Core.ElevationCertificates;

/// <summary>One piece of text recognized on a scanned page. The box is as Apple's Vision gives it: 0 to 1, origin at the page's bottom left.</summary>
public sealed record EcOcrLine(int Page, string Text, double Left, double Bottom, double Width, double Height);

/// <summary>
/// Reads values off the text recognized on a scanned elevation certificate. A value is taken only when its label and
/// a number are on the same line, or the number is alone on the line right after the label; a label seen twice with
/// different numbers is left blank. Check boxes can't be read from a scan, so a datum is taken only when the line
/// names exactly one, and feet are assumed (with a note) when no unit is written beside the number.
/// </summary>
public static class EcOcrParser
{
	public const string ScanNote = "Read from a scan by text recognition, which can misread digits. Check each value against the certificate.";

	private static readonly Regex Number = new Regex(@"(?<![\d.A-Za-z])-?\d{1,5}(?:,\d{3})*(?:\.\d+)?(?![\d])", RegexOptions.Compiled | RegexOptions.CultureInvariant);
	private static readonly Regex DatumWords = new Regex(@"\b(N[GA]VD)\s*(?:19)?(29|88)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
	private static readonly Regex UnitAfter = new Regex(@"^\s*(ft\.?|feet|meters?|metres?|m)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	// The form prints both "feet" and "meters" beside each elevation (check boxes a scan can't read), so a unit counts as written only when one alone follows.
	private static readonly Regex BothUnits = new Regex(@"\b(feet|ft)\b.*\b(meters?|metres?)\b|\b(meters?|metres?)\b.*\b(feet|ft)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
	private static readonly Regex Diagram = new Regex(@"(?<![A-Za-z0-9])(1A|1B|2A|2B|[3-9])(?![A-Za-z0-9])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex TopOfBottomFloor = Label(@"top of bottom floor");
	private static readonly Regex LowestAdjacentGrade = Label(@"lowest adjacent(?: \(finished\))? grade(?!\s+at\b)");
	private static readonly Regex Bfe = Label(@"base flood elevation");
	private static readonly Regex DiagramLabel = Label(@"building diagram number");
	private static readonly Regex DatumLabel = Label(@"vertical datum");

	/// <summary>Every label the form has near the ones read, so a number under a different label is never taken.</summary>
	private static readonly Regex AnyLabel = Label(@"top of (?:bottom|next higher) floor|bottom of lowest|attached garage|machinery|lowest adjacent|highest adjacent|base flood elevation|building diagram|vertical datum|^\W*[a-h]\)");

	private static Regex Label(string pattern) => new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

	/// <summary>The values found; <see cref="ElevationCertificateValues.HasAnyValue"/> is false when nothing was.</summary>
	public static ElevationCertificateValues Parse(IReadOnlyList<EcOcrLine> lines)
	{
		List<string> rows = Rows(lines ?? Array.Empty<EcOcrLine>());
		Dictionary<string, string> fields = new Dictionary<string, string>(StringComparer.Ordinal);
		bool unitSeen = true;

		string a = NumberAfter(rows, TopOfBottomFloor, out bool metersA, out bool unitA);
		if (a != null)
		{
			fields[ElevationCertificateValues.Names.C2a] = a;
			fields[ElevationCertificateValues.Names.C2aMeters] = metersA ? "1" : "0";
			unitSeen &= unitA;
		}
		string f = NumberAfter(rows, LowestAdjacentGrade, out bool metersF, out bool unitF);
		if (f != null)
		{
			fields[ElevationCertificateValues.Names.C2f] = f;
			fields[ElevationCertificateValues.Names.C2fMeters] = metersF ? "1" : "0";
			unitSeen &= unitF;
		}
		string bfe = NumberAfter(rows, Bfe, out _, out _);
		if (bfe != null)
		{
			fields[ElevationCertificateValues.Names.Bfe] = bfe;
		}
		string diagram = TokenAfter(rows, DiagramLabel, Diagram);
		if (diagram != null)
		{
			fields[ElevationCertificateValues.Names.BuildingDiagram] = diagram;
		}
		string datum = DatumNear(rows);
		if (datum != null)
		{
			fields[datum == "NGVD 1929" ? ElevationCertificateValues.Names.Ngvd29 : ElevationCertificateValues.Names.Navd88] = "1";
		}

		ElevationCertificateValues v = ElevationCertificateValues.FromFields(fields);
		if (v.HasAnyValue)
		{
			v.Notes.Add(ScanNote);
			if (!unitSeen)
			{
				v.Notes.Add("No unit was written beside an elevation, so feet were assumed. Check it.");
			}
		}
		return v;
	}

	/// <summary>Joins pieces on the same line (centers within half a text height) left to right, and the lines top to bottom, page by page.</summary>
	private static List<string> Rows(IReadOnlyList<EcOcrLine> lines)
	{
		List<string> rows = new List<string>();
		foreach (IGrouping<int, EcOcrLine> page in lines.Where(l => !string.IsNullOrWhiteSpace(l.Text)).GroupBy(l => l.Page).OrderBy(g => g.Key))
		{
			List<List<EcOcrLine>> grouped = new List<List<EcOcrLine>>();
			foreach (EcOcrLine l in page.OrderByDescending(l => l.Bottom + l.Height / 2))
			{
				List<EcOcrLine> row = grouped.Count == 0 ? null : grouped[^1];
				if (row != null && Math.Abs(row[0].Bottom + row[0].Height / 2 - (l.Bottom + l.Height / 2)) <= Math.Max(row[0].Height, l.Height) / 2)
				{
					row.Add(l);
				}
				else
				{
					grouped.Add(new List<EcOcrLine> { l });
				}
			}
			rows.AddRange(grouped.Select(r => string.Join(" ", r.OrderBy(l => l.Left).Select(l => l.Text.Trim()))));
		}
		return rows;
	}

	/// <summary>The one number found for a label (same line after it, or alone on the next line), or null when none or when two differ.</summary>
	private static string NumberAfter(List<string> rows, Regex label, out bool meters, out bool unitWritten)
	{
		HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
		meters = false;
		unitWritten = false;
		for (int i = 0; i < rows.Count; i++)
		{
			Match m = label.Match(rows[i]);
			if (!m.Success)
			{
				continue;
			}
			string after = DatumWords.Replace(rows[i][(m.Index + m.Length)..], " ");
			MatchCollection n = Number.Matches(after);
			if (n.Count == 0 && i + 1 < rows.Count && !AnyLabel.IsMatch(rows[i + 1]))
			{
				after = DatumWords.Replace(rows[i + 1], " ");
				n = Number.Matches(after);
			}
			if (n.Count != 1)
			{
				continue;
			}
			string rest = after[(n[0].Index + n[0].Length)..];
			Match unit = BothUnits.IsMatch(rest) ? Match.Empty : UnitAfter.Match(rest);
			if (found.Add(n[0].Value) && found.Count == 1)
			{
				unitWritten = unit.Success;
				meters = unit.Success && unit.Groups[1].Value.StartsWith("m", StringComparison.OrdinalIgnoreCase);
			}
		}
		return found.Count == 1 ? found.First() : null;
	}

	private static string TokenAfter(List<string> rows, Regex label, Regex token)
	{
		HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
		foreach (string row in rows)
		{
			Match m = label.Match(row);
			if (!m.Success)
			{
				continue;
			}
			MatchCollection t = token.Matches(row[(m.Index + m.Length)..]);
			if (t.Count == 1)
			{
				found.Add(t[0].Value);
			}
		}
		return found.Count == 1 ? found.First() : null;
	}

	/// <summary>The datum on the "Vertical Datum" line (or the line after) when it names exactly one.</summary>
	private static string DatumNear(List<string> rows)
	{
		HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
		for (int i = 0; i < rows.Count; i++)
		{
			if (!DatumLabel.IsMatch(rows[i]))
			{
				continue;
			}
			string text = rows[i] + (i + 1 < rows.Count && !AnyLabel.IsMatch(rows[i + 1]) ? " " + rows[i + 1] : "");
			found.UnionWith(DatumWords.Matches(text).Select(d => d.Groups[2].Value == "29" ? "NGVD 1929" : "NAVD 1988"));
		}
		return found.Count == 1 ? found.First() : null;
	}
}
