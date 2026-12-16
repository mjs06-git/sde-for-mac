using System.Globalization;
using System.Text;
using Sde.Core.Depth;
using Sde.Core.Records;

namespace Sde.Core.Costs;

/// <summary>A set of base costs a community brings (Mac-only CostDataSet table, never exported). Its rows are <see cref="CostDataRowRecord"/>.</summary>
[Table("CostDataSet")]
public sealed class CostDataSetRecord
{
	[Key] public Guid SetID { get; set; }

	/// <summary>Also written to each assessment's Cost data text when the set is applied.</summary>
	public string Name { get; set; }

	public int? Year { get; set; }

	/// <summary>Where the numbers came from, e.g. "County cost schedule".</summary>
	public string Source { get; set; }

	/// <summary>When the set was imported; also written to each assessment's Cost data date when applied.</summary>
	public DateTime ImportedOn { get; set; }

	public string ImportedBy { get; set; }

	/// <summary>The geographic (region) factor the set gives, or null when it gives none.</summary>
	public decimal? GeographicFactor { get; set; }

	public int RowCount { get; set; }
}

/// <summary>
/// One base cost per sq ft. The key is the building characteristics every structure already has: the structure type
/// (1 residential, 2 non-residential, always given), then the residence type (residential), the number of stories, and
/// the structure use (non-residential). 0 in a part means "any", so a row can be as general or as specific as the
/// source is.
/// </summary>
[Table("CostDataRow")]
public sealed class CostDataRowRecord
{
	[Key] public Guid SetID { get; set; }
	[Key] public int StructureTypeID { get; set; }
	[Key] public int ResidenceTypeID { get; set; }
	[Key] public int StoriesID { get; set; }
	[Key] public int StructureUseID { get; set; }

	public decimal CostPerSqFt { get; set; }

	/// <summary>
	/// The most specific row that fits the structure: the structure type must match, and each other part must match or be
	/// "any". A residence type or structure use counts more than the number of stories. Null when no row fits.
	/// </summary>
	public static CostDataRowRecord Find(IEnumerable<CostDataRowRecord> rows, PropertyRecord p)
	{
		int type = p.StructureTypeID ?? 0;
		int residence = type == 1 ? p.ResidenceTypeID ?? 0 : 0;
		int stories = p.StoryTypeID ?? 0;
		int use = type == 2 ? p.StructureUseID ?? 0 : 0;
		CostDataRowRecord best = null;
		int bestScore = -1;
		foreach (CostDataRowRecord r in rows)
		{
			if (r.StructureTypeID != type || (r.ResidenceTypeID != 0 && r.ResidenceTypeID != residence)
				|| (r.StoriesID != 0 && r.StoriesID != stories) || (r.StructureUseID != 0 && r.StructureUseID != use))
			{
				continue;
			}
			int score = (r.ResidenceTypeID != 0 || r.StructureUseID != 0 ? 4 : 0) + (r.StoriesID != 0 ? 2 : 0);
			if (score > bestScore)
			{
				best = r;
				bestScore = score;
			}
		}
		return best;
	}
}

/// <summary>A cost data file read, with the rows that can't be used and why.</summary>
public sealed class CostDataFile
{
	public List<CostDataRowRecord> Rows { get; } = new List<CostDataRowRecord>();

	/// <summary>Plain-English problems, each starting with its row number ("Row 4: ..."), at most <see cref="CostDataCsv.MaxProblems"/>.</summary>
	public List<string> Problems { get; } = new List<string>();

	/// <summary>How many problems there are in all, including those not listed.</summary>
	public int ProblemCount { get; private set; }

	/// <summary>True when every row is usable and there is at least one. A file with any problem isn't saved.</summary>
	public bool IsValid => ProblemCount == 0 && Rows.Count > 0;

	public void Add(string problem)
	{
		ProblemCount++;
		if (Problems.Count < CostDataCsv.MaxProblems)
		{
			Problems.Add(problem);
		}
	}
}

/// <summary>
/// Reads a cost data CSV. Columns are found by header (ignoring case, spaces and punctuation): "Structure type"
/// (Residential or Non-Residential), "Residence type", "Stories", "Structure use" and "Cost per sq ft"; only the first
/// and last are required. Residence type, stories and use are the names SDE's own lists use, or blank for any.
/// </summary>
public static class CostDataCsv
{
	public const int MaxProblems = 50;

	private static readonly string[] TypeNames = { "structuretype", "buildingtype", "type" };
	private static readonly string[] ResidenceNames = { "residencetype", "residence" };
	private static readonly string[] StoriesNames = { "stories", "numberofstories", "story" };
	private static readonly string[] UseNames = { "structureuse", "use" };
	private static readonly string[] CostNames = { "costpersqft", "basecostpersqft", "costpersquarefoot", "basecost", "cost", "persqft" };

	public static CostDataFile Read(string path, ReferenceData reference)
	{
		using StreamReader reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
		return ReadCsv(reader.ReadToEnd(), reference);
	}

	public static CostDataFile ReadCsv(string text, ReferenceData reference)
	{
		CostDataFile result = new CostDataFile();
		List<List<string>> rows = HighWaterMarkFiles.ParseCsv((text ?? "").TrimStart('﻿'));
		if (rows.Count == 0 || rows[0].All(string.IsNullOrWhiteSpace))
		{
			result.Add("The file is empty.");
			return result;
		}
		List<string> header = rows[0].Select(HighWaterMarkFiles.Squash).ToList();
		int type = HighWaterMarkFiles.Find(header, TypeNames);
		int cost = HighWaterMarkFiles.Find(header, CostNames);
		if (type < 0 || cost < 0)
		{
			result.Add("The first row must name the columns, including \"Structure type\" and \"Cost per sq ft\".");
			return result;
		}
		int residence = HighWaterMarkFiles.Find(header, ResidenceNames);
		int stories = HighWaterMarkFiles.Find(header, StoriesNames);
		int use = HighWaterMarkFiles.Find(header, UseNames);
		HashSet<(int, int, int, int)> seen = new HashSet<(int, int, int, int)>();
		for (int r = 1; r < rows.Count; r++)
		{
			List<string> row = rows[r];
			if (row.All(string.IsNullOrWhiteSpace))
			{
				continue;
			}
			string Cell(int i) => i >= 0 && i < row.Count ? row[i]?.Trim() : null;
			string problem = null;
			int structureType = StructureType(Cell(type));
			if (structureType == 0)
			{
				problem = $"\"{Cell(type)}\" isn't a structure type. Use Residential or Non-Residential.";
			}
			int res = 0;
			int sto = 0;
			int usage = 0;
			if (problem == null)
			{
				res = Lookup(reference.OfType(LookupTypes.ResidenceType), Cell(residence), "residence type", ref problem);
			}
			if (problem == null && res != 0 && structureType != 1)
			{
				problem = "A residence type only applies to residential structures.";
			}
			if (problem == null)
			{
				IEnumerable<LookupRecord> choices = reference.StoriesFor(structureType);
				sto = Lookup(choices, Cell(stories), "number of stories for this structure type", ref problem);
				if (problem != null)
				{
					problem += $" Use {string.Join(", ", choices.Select(l => l.LookupFieldName))} or leave it blank for any.";
				}
			}
			if (problem == null)
			{
				usage = Lookup(reference.OfType(LookupTypes.StructureUse), Cell(use), "structure use", ref problem);
			}
			if (problem == null && usage != 0 && structureType != 2)
			{
				problem = "A structure use only applies to non-residential structures.";
			}
			string rawCost = (Cell(cost) ?? "").Replace("$", "").Trim();
			bool badComma = rawCost.Contains(',') && !System.Text.RegularExpressions.Regex.IsMatch(rawCost, @"^\d{1,3}(,\d{3})+(\.\d+)?$");
			string costText = rawCost.Replace(",", "");
			if (problem == null && badComma)
			{
				problem = $"{rawCost} isn't a number SDE can read: use a decimal point (12.50).";
			}
			decimal amount = 0m;
			if (problem == null && !decimal.TryParse(costText, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
			{
				problem = $"\"{Cell(cost)}\" isn't a cost.";
			}
			else if (problem == null && amount <= 0m)
			{
				problem = "The cost per sq ft must be more than zero.";
			}
			if (problem == null && !seen.Add((structureType, res, sto, usage)))
			{
				problem = "Another row has the same structure type, residence type, stories and use.";
			}
			if (problem != null)
			{
				result.Add($"Row {(r + 1).ToString(CultureInfo.InvariantCulture)}: {problem}");
				continue;
			}
			result.Rows.Add(new CostDataRowRecord { StructureTypeID = structureType, ResidenceTypeID = res, StoriesID = sto, StructureUseID = usage, CostPerSqFt = amount });
		}
		if (result.ProblemCount == 0 && result.Rows.Count == 0)
		{
			result.Add("The file has no rows of costs.");
		}
		return result;
	}

	private static int StructureType(string text) => HighWaterMarkFiles.Squash(text) switch
	{
		"residential" or "1" => 1,
		"nonresidential" or "2" => 2,
		_ => 0,
	};

	/// <summary>The lookup's ID for a name in SDE's list; 0 (any) for blank. A name that isn't in the list sets <paramref name="problem"/>.</summary>
	private static int Lookup(IEnumerable<LookupRecord> choices, string text, string what, ref string problem)
	{
		string wanted = HighWaterMarkFiles.Squash(text);
		if (wanted.Length == 0 || wanted == "any")
		{
			return 0;
		}
		LookupRecord found = choices.FirstOrDefault(l => HighWaterMarkFiles.Squash(l.LookupFieldName) == wanted);
		if (found == null)
		{
			problem = $"\"{text}\" isn't a valid {what}.";
			return 0;
		}
		return found.LookupID;
	}
}
