using System.Globalization;

namespace Sde.Core.Assessments;

/// <summary>
/// The rules a depth table must meet, for a table that comes from outside the editor (a community profile or a CSV
/// file). The editor itself keeps a percent between 0 and 100 by clamping what is typed; a file is checked instead,
/// so a typo is reported rather than quietly changed.
/// </summary>
public static class DepthTableChecks
{
	public const int MaxProblems = 20;

	/// <summary>The most rows a table may have.</summary>
	public const int MaxRows = 500;

	/// <summary>The shallowest depth above the lowest floor a row may have, in feet (water below the floor is negative).</summary>
	public const decimal MinDepthFt = -10m;

	/// <summary>The deepest depth a row may have, in feet.</summary>
	public const decimal MaxDepthFt = 100m;

	public const int MaxNameLength = 100;

	/// <summary>
	/// What is wrong with the table, in plain English, or an empty list. The name is not empty, there is at least one
	/// row, depths are between <see cref="MinDepthFt"/> and <see cref="MaxDepthFt"/> and increase from one row to the
	/// next, every percent is from 0 to 100, and every element is one the building type's Damage step has.
	/// </summary>
	public static List<string> Problems(DepthDamageTable table, ReferenceData reference)
	{
		List<string> problems = new List<string>();
		void Add(string text)
		{
			if (problems.Count < MaxProblems)
			{
				problems.Add(text);
			}
		}
		if (table == null)
		{
			Add("The table is empty.");
			return problems;
		}
		if (string.IsNullOrWhiteSpace(table.Name) || table.Name.Trim().Length > MaxNameLength)
		{
			Add($"A depth table needs a name of up to {MaxNameLength} characters.");
		}
		if (!Enum.IsDefined(table.BuildingType))
		{
			Add("The building type must be residential or non-residential.");
			return problems;
		}
		if (table.Rows == null || table.Rows.Count == 0)
		{
			Add("The table needs at least one row.");
			return problems;
		}
		if (table.Rows.Count > MaxRows)
		{
			Add($"The table has {table.Rows.Count:N0} rows. The most allowed is {MaxRows}.");
			return problems;
		}
		HashSet<string> elements = DepthDamageTable.ElementNames(table.BuildingType, reference).ToHashSet(StringComparer.Ordinal);
		string kind = table.BuildingType == DepthTableBuildingType.Residential ? "residential" : "non-residential";
		decimal? previous = null;
		for (int i = 0; i < table.Rows.Count; i++)
		{
			DepthDamageRow row = table.Rows[i];
			string where = "Row " + (i + 1).ToString(CultureInfo.InvariantCulture);
			if (row == null)
			{
				Add($"{where}: the row is empty.");
				continue;
			}
			if (row.DepthFt < MinDepthFt || row.DepthFt > MaxDepthFt)
			{
				Add($"{where}: the depth must be from {MinDepthFt:0} to {MaxDepthFt:0} feet.");
			}
			else if (previous is decimal p && row.DepthFt <= p)
			{
				Add($"{where}: depths must increase from one row to the next, with no repeats ({row.DepthFt:0.##} ft follows {p:0.##} ft).");
			}
			previous = row.DepthFt;
			foreach (KeyValuePair<string, decimal?> cell in row.Percents ?? new Dictionary<string, decimal?>())
			{
				if (!elements.Contains(cell.Key ?? ""))
				{
					Add($"{where}: \"{cell.Key}\" isn't a building element for a {kind} table.");
				}
				else if (cell.Value is decimal v && (v < 0m || v > 100m))
				{
					Add($"{where}: {cell.Key} must be from 0 to 100 percent.");
				}
			}
		}
		return problems;
	}
}
