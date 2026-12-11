using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Sde.Core.Depth;

namespace Sde.Core.Assessments;

/// <summary>What <see cref="DepthTableCsv.Read"/> found: the rows, or the problems that kept it from using the file.</summary>
public sealed class DepthCsvResult
{
	/// <summary>The rows in the file, shallowest first. Empty when there are problems.</summary>
	public List<DepthDamageRow> Rows { get; } = new List<DepthDamageRow>();

	/// <summary>Plain-English problems, each starting with its row in the file ("Row 4: ..."), at most <see cref="DepthTableChecks.MaxProblems"/>.</summary>
	public List<string> Problems { get; } = new List<string>();
}

/// <summary>
/// One depth table as a CSV file, for a spreadsheet. The first row names the columns: "Depth (ft)", then one column
/// per building element of the table's building type, spelled as the Damage step spells them. Each later row is a
/// depth in feet above the lowest floor, then the percent damaged (0 to 100) for each element at that depth. A blank
/// percent means the table gives no value for that element there. Depths must increase down the file with no repeats.
/// The table's name and building type stay with the table in SDE; the file carries only rows.
/// </summary>
public static class DepthTableCsv
{
	/// <summary>The largest file read.</summary>
	public const long MaxBytes = 1024 * 1024;

	/// <summary>The text of the table's rows as a CSV file (columns for the building type's elements, rows by depth).</summary>
	public static string Write(DepthDamageTable table, ReferenceData reference)
	{
		IReadOnlyList<string> elements = DepthDamageTable.ElementNames(table.BuildingType, reference);
		StringBuilder text = new StringBuilder();
		text.Append(string.Join(",", Enumerable.Repeat("Depth (ft)", 1).Concat(elements).Select(Quote))).Append("\r\n");
		foreach (DepthDamageRow row in table.Rows.OrderBy(r => r.DepthFt))
		{
			text.Append(Number(row.DepthFt));
			foreach (string e in elements)
			{
				text.Append(',');
				if (row.Percents != null && row.Percents.TryGetValue(e, out decimal? p) && p.HasValue)
				{
					text.Append(Number(p.Value));
				}
			}
			text.Append("\r\n");
		}
		return text.ToString();
	}

	/// <summary>
	/// Reads CSV text for a table of <paramref name="type"/>, checking it as <see cref="DepthTableChecks"/> checks any
	/// table: depths increase, percents are from 0 to 100, and every column is an element of that building type. A
	/// column the file leaves out has no values. When there is any problem, no rows are returned.
	/// </summary>
	public static DepthCsvResult Read(string text, DepthTableBuildingType type, ReferenceData reference)
	{
		DepthCsvResult result = new DepthCsvResult();
		List<List<string>> rows = HighWaterMarkFiles.ParseCsv((text ?? "").TrimStart('﻿'));
		if (rows.Count == 0 || rows[0].All(string.IsNullOrWhiteSpace))
		{
			result.Problems.Add("The file is empty.");
			return result;
		}
		List<string> header = rows[0];
		if (!HighWaterMarkFiles.Squash(header[0]).StartsWith("depth", StringComparison.Ordinal))
		{
			result.Problems.Add("The first column must be the depth in feet, headed \"Depth (ft)\".");
			return result;
		}
		Dictionary<string, string> elementBySquashed = DepthDamageTable.ElementNames(type, reference)
			.GroupBy(HighWaterMarkFiles.Squash).ToDictionary(g => g.Key, g => g.First());
		string kind = type == DepthTableBuildingType.Residential ? "residential" : "non-residential";
		string[] columns = new string[header.Count];
		HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
		for (int c = 1; c < header.Count; c++)
		{
			if (string.IsNullOrWhiteSpace(header[c]))
			{
				continue;
			}
			if (!elementBySquashed.TryGetValue(HighWaterMarkFiles.Squash(header[c]), out string element))
			{
				result.Problems.Add($"The column \"{header[c].Trim()}\" isn't a building element for a {kind} table.");
			}
			else if (!seen.Add(element))
			{
				result.Problems.Add($"The column \"{element}\" is in the file twice.");
			}
			else
			{
				columns[c] = element;
			}
		}
		if (result.Problems.Count == 0 && seen.Count == 0)
		{
			result.Problems.Add("The file has no element columns after the depth.");
		}
		if (result.Problems.Count > 0)
		{
			return result;
		}
		DepthDamageTable table = new DepthDamageTable { Name = "Imported", BuildingType = type };
		List<int> fileRow = new List<int>();
		for (int r = 1; r < rows.Count; r++)
		{
			List<string> cells = rows[r];
			if (cells.All(string.IsNullOrWhiteSpace))
			{
				continue;
			}
			string where = "Row " + (r + 1).ToString(CultureInfo.InvariantCulture);
			if (!TryNumber(cells[0], "ft", out decimal depth))
			{
				Add(result, $"{where}: \"{cells[0].Trim()}\" isn't a depth in feet.");
				continue;
			}
			DepthDamageRow row = new DepthDamageRow { DepthFt = depth };
			for (int c = 1; c < columns.Length && c < cells.Count; c++)
			{
				if (columns[c] == null || string.IsNullOrWhiteSpace(cells[c]))
				{
					continue;
				}
				if (!TryNumber(cells[c], "%", out decimal percent))
				{
					Add(result, $"{where}: \"{cells[c].Trim()}\" isn't a percent for {columns[c]}.");
					continue;
				}
				row.Percents[columns[c]] = percent;
			}
			table.Rows.Add(row);
			fileRow.Add(r + 1);
		}
		if (result.Problems.Count == 0 && table.Rows.Count == 0)
		{
			result.Problems.Add("The file has no rows of depths.");
		}
		if (result.Problems.Count == 0)
		{
			// The checker numbers the data rows from 1; the person counts rows in the file, header included.
			foreach (string p in DepthTableChecks.Problems(table, reference))
			{
				Add(result, Regex.Replace(p, @"^Row (\d+):", m => "Row " + fileRow[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) - 1].ToString(CultureInfo.InvariantCulture) + ":"));
			}
		}
		if (result.Problems.Count == 0)
		{
			result.Rows.AddRange(table.Rows);
		}
		return result;
	}

	private static void Add(DepthCsvResult result, string problem)
	{
		if (result.Problems.Count < DepthTableChecks.MaxProblems)
		{
			result.Problems.Add(problem);
		}
	}

	/// <summary>A plain number, optionally with the unit after it ("2.5 ft", "40%"). A comma is not a decimal mark here.</summary>
	private static bool TryNumber(string text, string unit, out decimal value)
	{
		string t = (text ?? "").Trim();
		if (t.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
		{
			t = t[..^unit.Length].Trim();
		}
		return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
	}

	private static readonly System.Buffers.SearchValues<char> Special = System.Buffers.SearchValues.Create(",\"\r\n");

	private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

	private static string Quote(string cell) => cell.AsSpan().IndexOfAny(Special) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
}
