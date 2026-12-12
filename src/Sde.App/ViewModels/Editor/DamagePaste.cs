using System.Globalization;

namespace Sde.App.ViewModels.Editor;

/// <summary>Reads a column of percentages copied from a spreadsheet: "40", "40%" or "12.5", one per line (or tab).</summary>
public static class DamagePaste
{
	/// <summary>
	/// The percentages in <paramref name="text"/>, in order, or null with <paramref name="error"/> saying which line was refused.
	/// Values are percents as typed (0.4 is 0.4 percent, not 40). Blank lines at the end are ignored; a blank one between values is refused.
	/// </summary>
	public static IReadOnlyList<decimal> Parse(string text, out string error)
	{
		error = null;
		List<string> cells = (text ?? "").Replace("\r\n", "\n").Split('\n', '\r', '\t').Select(c => c.Trim()).ToList();
		while (cells.Count > 0 && cells[^1].Length == 0)
		{
			cells.RemoveAt(cells.Count - 1);
		}
		if (cells.Count == 0)
		{
			error = "There is nothing to paste.";
			return null;
		}
		List<decimal> values = new();
		foreach (string cell in cells)
		{
			if (!decimal.TryParse(cell.TrimEnd('%').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal v))
			{
				error = cell.Length == 0 ? "A line is blank." : $"“{cell}” isn't a number.";
				return null;
			}
			if (v is < 0 or > 100)
			{
				error = $"{cell} is outside 0 to 100 percent.";
				return null;
			}
			values.Add(v);
		}
		return values;
	}
}
