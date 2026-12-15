using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Core.Depth;
using Sde.Core.Quality;
using Sde.Core.Records;

namespace Sde.Data;

/// <summary>The kinds of settings a community profile can carry. Each is one section of the file.</summary>
public enum ProfileSection
{
	/// <summary>The substantial-damage threshold, the Close line, the quality check limits and the high-water-mark limits.</summary>
	Methods,

	DepthTables,

	CostData,

	TaxFactors,

	SavedViews,

	LetterTemplates,
}

/// <summary>One cost data set in a profile: its details and every row.</summary>
public sealed class ProfileCostSet
{
	public string Name { get; set; }

	public int? Year { get; set; }

	public string Source { get; set; }

	public DateTime ImportedOn { get; set; }

	public string ImportedBy { get; set; }

	public decimal? GeographicFactor { get; set; }

	public List<ProfileCostRow> Rows { get; set; }
}

/// <summary>One base cost per sq ft in a profile's cost data set (see <see cref="CostDataRowRecord"/>).</summary>
public sealed class ProfileCostRow
{
	public int StructureTypeID { get; set; }

	public int ResidenceTypeID { get; set; }

	public int StoriesID { get; set; }

	public int StructureUseID { get; set; }

	public decimal CostPerSqFt { get; set; }
}

/// <summary>A saved Structures view in a profile.</summary>
public sealed class ProfileSavedView
{
	public string Name { get; set; }

	/// <summary>The view's filters, sort and columns as the Structures list wrote them (JSON).</summary>
	public string State { get; set; }
}

/// <summary>A letter template (a Word .docx file) carried inside a profile, so it reaches the other Mac with the rest.</summary>
public sealed class ProfileLetterTemplate
{
	/// <summary>The file name, such as "Substantial damage.docx".</summary>
	public string Name { get; set; }

	/// <summary>The file's bytes (written as base64 text in the JSON).</summary>
	public byte[] Content { get; set; }
}

/// <summary>
/// What one community has set up, to carry to another Mac in one file: thresholds and methods, depth tables, cost data
/// sets, tax factors, saved views and letter templates. Every section is optional; one that is present replaces the
/// receiving Mac's own when imported. Nothing here is specific to a community: the file holds what the person set.
/// Separate from FEMA's settings file (<c>UserSettingsFile</c>), which keeps FEMA's format.
/// </summary>
public sealed class CommunityProfile
{
	/// <summary>The name every profile file carries, to tell it from other JSON.</summary>
	public const string FormatName = "SDE community profile";

	/// <summary>The version of the file layout this app writes and reads. A file with a higher one is refused.</summary>
	public const int CurrentVersion = 1;

	/// <summary>The file extension, without the dot.</summary>
	public const string Extension = "sdeprofile";

	public string Format { get; set; } = FormatName;

	public int FormatVersion { get; set; } = CurrentVersion;

	/// <summary>The version of SDE that wrote the file.</summary>
	public string AppVersion { get; set; }

	public DateTime WrittenOn { get; set; }

	/// <summary>The NFIP community name from the database's default values, when it has one.</summary>
	public string CommunityName { get; set; }

	// A section that isn't in the file is null. One that is in it but empty (no saved views) replaces the current one with none.

	public MethodsSettings Methods { get; set; }

	public List<DepthDamageTable> DepthTables { get; set; }

	public List<ProfileCostSet> CostDataSets { get; set; }

	/// <summary>Damage year to tax value factor.</summary>
	public Dictionary<int, decimal> TaxFactors { get; set; }

	public List<ProfileSavedView> SavedViews { get; set; }

	public List<ProfileLetterTemplate> LetterTemplates { get; set; }

	/// <summary>The sections this file carries.</summary>
	[JsonIgnore]
	public IReadOnlyList<ProfileSection> Sections
	{
		get
		{
			List<ProfileSection> found = new List<ProfileSection>();
			if (Methods != null)
			{
				found.Add(ProfileSection.Methods);
			}
			if (DepthTables != null)
			{
				found.Add(ProfileSection.DepthTables);
			}
			if (CostDataSets != null)
			{
				found.Add(ProfileSection.CostData);
			}
			if (TaxFactors != null)
			{
				found.Add(ProfileSection.TaxFactors);
			}
			if (SavedViews != null)
			{
				found.Add(ProfileSection.SavedViews);
			}
			if (LetterTemplates != null)
			{
				found.Add(ProfileSection.LetterTemplates);
			}
			return found;
		}
	}

	/// <summary>The section's name as people see it.</summary>
	public static string Label(ProfileSection section) => section switch
	{
		ProfileSection.Methods => "Thresholds and methods",
		ProfileSection.DepthTables => "Depth tables",
		ProfileSection.CostData => "Cost data sets",
		ProfileSection.TaxFactors => "Tax factors",
		ProfileSection.SavedViews => "Saved views",
		ProfileSection.LetterTemplates => "Letter templates",
		_ => section.ToString(),
	};
}

/// <summary>Thrown when a profile file can't be used. The message says why, in plain English.</summary>
public sealed class CommunityProfileException(string message, ProfileSection? section = null) : Exception(message)
{
	public ProfileSection? Section { get; } = section;
}

/// <summary>
/// Reads, checks and writes community profile files. A file from another Mac is untrusted: <see cref="Read"/> checks
/// every section (types, ranges, sizes) before it returns, so nothing is applied from a file that fails any check.
/// </summary>
public static class CommunityProfileFile
{
	/// <summary>The largest file read. The letter templates are most of it.</summary>
	public const long MaxFileBytes = 40L * 1024 * 1024;

	public const int MaxDepthTables = 100;
	public const int MaxCostSets = 100;
	public const int MaxCostRows = 5000;
	public const int MaxTaxFactors = 200;
	public const int MaxSavedViews = 200;
	public const int MaxViewStateChars = 20_000;
	public const int MaxTemplates = 50;
	public const int MaxTemplateBytes = 5 * 1024 * 1024;
	public const long MaxTemplateTotalBytes = 20L * 1024 * 1024;
	public const int MaxNameLength = 120;

	private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
	{
		Formatting = Formatting.Indented,
		Converters = { new StringEnumConverter() },
		NullValueHandling = NullValueHandling.Ignore,
		MaxDepth = 32,
		DateParseHandling = DateParseHandling.DateTime,
	};

	/// <summary>Writes the profile, formatted so a person can read it.</summary>
	public static void Write(string path, CommunityProfile profile)
	{
		File.WriteAllText(path, JsonConvert.SerializeObject(profile, Settings));
	}

	/// <summary>
	/// Reads a profile file and checks every section in it. Throws <see cref="CommunityProfileException"/> with a plain
	/// message when the file isn't a profile, is from a newer SDE, is too large, or has a value that isn't allowed.
	/// </summary>
	public static CommunityProfile Read(string path, ReferenceData reference)
	{
		long length;
		try
		{
			length = new FileInfo(path).Length;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			throw new CommunityProfileException("That file can't be opened: " + ex.Message);
		}
		if (length > MaxFileBytes)
		{
			throw new CommunityProfileException($"That file is {length / (1024 * 1024):N0} MB. A community profile is never more than {MaxFileBytes / (1024 * 1024)} MB, so this isn't one.");
		}
		string text;
		try
		{
			text = File.ReadAllText(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			throw new CommunityProfileException("That file can't be opened: " + ex.Message);
		}
		return Parse(text, reference);
	}

	/// <summary>The same as <see cref="Read"/>, from text.</summary>
	public static CommunityProfile Parse(string text, ReferenceData reference)
	{
		CommunityProfile profile;
		try
		{
			JObject root = JObject.Parse(text, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
			// Conversion matches by name ignoring case. Check that it can't see a second header value.
			foreach (string key in new[] { nameof(CommunityProfile.Format), nameof(CommunityProfile.FormatVersion) })
			{
				if (root.Properties().Count(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) > 1)
				{
					throw new CommunityProfileException($"The profile lists {key} more than once.");
				}
			}
			JToken format = root["format"] ?? root["Format"];
			if (format?.Type != JTokenType.String || !string.Equals((string)format, CommunityProfile.FormatName, StringComparison.Ordinal))
			{
				throw new CommunityProfileException("That isn't an SDE community profile.");
			}
			JToken versionToken = root["formatVersion"] ?? root["FormatVersion"];
			if (versionToken == null || versionToken.Type != JTokenType.Integer)
			{
				throw new CommunityProfileException("That profile doesn't say which version of the format it uses, so SDE can't read it safely.");
			}
			long version = (long)versionToken;
			if (version > CommunityProfile.CurrentVersion)
			{
				throw new CommunityProfileException($"That profile uses format version {version}, which is newer than this version of SDE reads ({CommunityProfile.CurrentVersion}). Update SDE, then try again.");
			}
			if (version < 1)
			{
				throw new CommunityProfileException($"That profile uses format version {version}, which SDE doesn't know.");
			}
			profile = root.ToObject<CommunityProfile>(JsonSerializer.Create(Settings));
		}
		catch (Exception ex) when (ex is JsonException or ArgumentException or OverflowException)
		{
			throw new CommunityProfileException("That file isn't a readable SDE community profile (" + ex.Message.Split('.')[0] + ").");
		}
		Validate(profile, reference);
		return profile;
	}

	/// <summary>Checks every section in the profile; throws <see cref="CommunityProfileException"/> at the first problem.</summary>
	public static void Validate(CommunityProfile p, ReferenceData reference)
	{
		if (p == null)
		{
			throw new CommunityProfileException("The profile is empty.");
		}
		if (p.Sections.Count == 0)
		{
			throw new CommunityProfileException("That profile has nothing in it.");
		}
		if (p.Methods != null)
		{
			CheckMethods(p.Methods);
		}
		if (p.DepthTables != null)
		{
			CheckDepthTables(p.DepthTables, reference);
		}
		if (p.CostDataSets != null)
		{
			CheckCostSets(p.CostDataSets, reference);
		}
		if (p.TaxFactors != null)
		{
			CheckTaxFactors(p.TaxFactors);
		}
		if (p.SavedViews != null)
		{
			CheckViews(p.SavedViews);
		}
		if (p.LetterTemplates != null)
		{
			CheckTemplates(p.LetterTemplates);
		}
	}

	private static CommunityProfileException Problem(ProfileSection section, string text) =>
		new CommunityProfileException($"{CommunityProfile.Label(section)}: {text}", section);

	/// <summary>The limits Settings, Methods allows for each value.</summary>
	private static void CheckMethods(MethodsSettings m)
	{
		const ProfileSection S = ProfileSection.Methods;
		if (m.Qa == null || m.Marks == null)
		{
			throw Problem(S, "the quality check limits or the high-water-mark limits are missing.");
		}
		static decimal D(double v) => double.IsFinite(v) && Math.Abs(v) < 1e9 ? (decimal)v : decimal.MaxValue;
		void Range(string name, decimal value, decimal min, decimal max)
		{
			if (value < min || value > max)
			{
				throw Problem(S, $"{name} is {value.ToString("0.##", CultureInfo.InvariantCulture)}. It must be from {min.ToString("0.##", CultureInfo.InvariantCulture)} to {max.ToString("0.##", CultureInfo.InvariantCulture)}.");
			}
		}
		Range("The substantial-damage threshold", m.SubstantialPercent, 1m, 50m);
		if (m.ClosePercent < 0m || m.ClosePercent >= m.SubstantialPercent)
		{
			throw Problem(S, "the Close line must be 0 or more and below the substantial-damage threshold.");
		}
		QaOptions q = m.Qa;
		Range("The duplicate distance", D(q.DuplicateDistanceMeters), 0m, 100m);
		Range("The minimum for the value check", q.MinimumForValueCheck, 3m, 100m);
		Range("The MAD limit", D(q.MadLimit), 1m, 10m);
		Range("The neighbor radius", D(q.NeighbourRadiusMeters), 10m, 5000m);
		Range("The minimum neighbors", q.MinimumNeighbours, 1m, 20m);
		Range("The neighbor tolerance", q.NeighbourToleranceFt, 0.1m, 20m);
		Range("The high-water-mark tolerance", q.HighWaterMarkToleranceFt, 0.1m, 20m);
		Range("The flood look-up move distance", D(q.FloodLookupMoveMeters), 1m, 1000m);
		Range("The near-threshold margin", q.NearThresholdMargin, 0m, 20m);
		Range("The cost data age limit", q.CostDataMaxAgeYears, 0m, 30m);
		Range("The photo distance", D(q.PhotoDistanceMeters), 10m, 5000m);
		HighWaterMarkOptions k = m.Marks;
		Range("The number of nearest marks", k.NearestCount, 1m, 20m);
		Range("The mark radius", D(k.RadiusMeters), 50m, 20000m);
		Range("The distance weight power", D(k.Power), 0m, 6m);
		Range("The worst mark quality", k.WorstQuality, 1m, 6m);
	}

	private static void CheckDepthTables(List<DepthDamageTable> tables, ReferenceData reference)
	{
		const ProfileSection S = ProfileSection.DepthTables;
		if (tables.Count > MaxDepthTables)
		{
			throw Problem(S, $"the file has {tables.Count:N0} tables. The most allowed is {MaxDepthTables}.");
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (DepthDamageTable t in tables)
		{
			List<string> problems = DepthTableChecks.Problems(t, reference);
			if (problems.Count > 0)
			{
				throw Problem(S, $"\"{t?.Name}\": {problems[0]}");
			}
			t.Name = t.Name.Trim();
			if (!names.Add(t.Name))
			{
				throw Problem(S, $"two tables are named \"{t.Name}\".");
			}
		}
	}

	private static void CheckCostSets(List<ProfileCostSet> sets, ReferenceData reference)
	{
		const ProfileSection S = ProfileSection.CostData;
		if (sets.Count > MaxCostSets)
		{
			throw Problem(S, $"the file has {sets.Count:N0} sets. The most allowed is {MaxCostSets}.");
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ProfileCostSet set in sets)
		{
			string name = set?.Name?.Trim();
			if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
			{
				throw Problem(S, $"every set needs a name of up to {MaxNameLength} characters.");
			}
			if (!names.Add(name))
			{
				throw Problem(S, $"two sets are named \"{name}\".");
			}
			set.Name = name;
			if (set.Year is int year && (year < 1900 || year > 2200))
			{
				throw Problem(S, $"\"{name}\" has the year {year}.");
			}
			if (set.GeographicFactor is decimal factor && (factor <= 0m || factor > 100m))
			{
				throw Problem(S, $"\"{name}\" has a geographic factor of {factor.ToString("0.####", CultureInfo.InvariantCulture)}. It must be more than 0 and at most 100.");
			}
			if (set.ImportedOn.Year < 1990 || set.ImportedOn.Year > 2200)
			{
				throw Problem(S, $"\"{name}\" has an import date that isn't a real date.");
			}
			if ((set.Source?.Length ?? 0) > 500 || (set.ImportedBy?.Length ?? 0) > MaxNameLength)
			{
				throw Problem(S, $"\"{name}\" has a source or an author that is too long.");
			}
			if (set.Rows == null || set.Rows.Count == 0 || set.Rows.Count > MaxCostRows)
			{
				throw Problem(S, $"\"{name}\" needs from 1 to {MaxCostRows:N0} rows.");
			}
			HashSet<(int, int, int, int)> seen = new HashSet<(int, int, int, int)>();
			foreach (ProfileCostRow r in set.Rows)
			{
				if (r == null || r.StructureTypeID is not (1 or 2))
				{
					throw Problem(S, $"\"{name}\" has a row whose structure type isn't residential or non-residential.");
				}
				if (r.CostPerSqFt <= 0m || r.CostPerSqFt > 100_000m)
				{
					throw Problem(S, $"\"{name}\" has a cost of {r.CostPerSqFt.ToString("0.##", CultureInfo.InvariantCulture)} per sq ft. It must be more than 0 and at most 100,000.");
				}
				if (!IsLookup(reference, LookupTypes.ResidenceType, r.ResidenceTypeID) || !IsLookup(reference, LookupTypes.StructureUse, r.StructureUseID))
				{
					throw Problem(S, $"\"{name}\" has a row with a residence type or structure use that SDE doesn't have.");
				}
				IEnumerable<LookupRecord> stories = reference.StoriesFor(r.StructureTypeID);
				if (r.StoriesID != 0 && !stories.Any(l => l.LookupID == r.StoriesID))
				{
					string value = reference.LookupName(r.StoriesID) ?? r.StoriesID.ToString(CultureInfo.InvariantCulture);
					throw Problem(S, $"\"{name}\" has a row whose structure type doesn't have the stories value \"{value}\". Use {string.Join(", ", stories.Select(l => l.LookupFieldName))} or 0 for any.");
				}
				if ((r.ResidenceTypeID != 0 && r.StructureTypeID != 1) || (r.StructureUseID != 0 && r.StructureTypeID != 2))
				{
					throw Problem(S, $"\"{name}\" has a residence type on a non-residential row, or a structure use on a residential one.");
				}
				if (!seen.Add((r.StructureTypeID, r.ResidenceTypeID, r.StoriesID, r.StructureUseID)))
				{
					throw Problem(S, $"\"{name}\" has two rows for the same structure type, residence type, stories and use.");
				}
			}
		}
	}

	/// <summary>0 ("any") or the ID of a lookup of this type.</summary>
	private static bool IsLookup(ReferenceData reference, int type, int id) => id == 0 || reference.OfType(type).Any(l => l.LookupID == id);

	private static void CheckTaxFactors(Dictionary<int, decimal> factors)
	{
		const ProfileSection S = ProfileSection.TaxFactors;
		if (factors.Count > MaxTaxFactors)
		{
			throw Problem(S, $"the file has {factors.Count:N0} years. The most allowed is {MaxTaxFactors}.");
		}
		foreach (KeyValuePair<int, decimal> f in factors)
		{
			if (f.Key is < 1900 or > 2200)
			{
				throw Problem(S, $"{f.Key} isn't a damage year.");
			}
			if (Math.Round(f.Value, 2) is <= 0m or > 100m)
			{
				throw Problem(S, $"the factor for {f.Key} is {f.Value.ToString("0.####", CultureInfo.InvariantCulture)}. It must be more than 0 and at most 100.");
			}
		}
	}

	private static void CheckViews(List<ProfileSavedView> views)
	{
		const ProfileSection S = ProfileSection.SavedViews;
		if (views.Count > MaxSavedViews)
		{
			throw Problem(S, $"the file has {views.Count:N0} views. The most allowed is {MaxSavedViews}.");
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ProfileSavedView v in views)
		{
			string name = v?.Name?.Trim();
			if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
			{
				throw Problem(S, $"every view needs a name of up to {MaxNameLength} characters.");
			}
			if (!names.Add(name))
			{
				throw Problem(S, $"two views are named \"{name}\".");
			}
			v.Name = name;
			if (string.IsNullOrWhiteSpace(v.State) || v.State.Length > MaxViewStateChars)
			{
				throw Problem(S, $"\"{name}\" has no filters or more than {MaxViewStateChars:N0} characters of them.");
			}
			try
			{
				if (JToken.Parse(v.State).Type != JTokenType.Object)
				{
					throw Problem(S, $"\"{name}\" doesn't hold a view.");
				}
			}
			catch (JsonException)
			{
				throw Problem(S, $"\"{name}\" doesn't hold a view.");
			}
		}
	}

	private static void CheckTemplates(List<ProfileLetterTemplate> templates)
	{
		const ProfileSection S = ProfileSection.LetterTemplates;
		if (templates.Count > MaxTemplates)
		{
			throw Problem(S, $"the file has {templates.Count:N0} templates. The most allowed is {MaxTemplates}.");
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		long total = 0;
		foreach (ProfileLetterTemplate t in templates)
		{
			string name = t?.Name;
			if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || name != Path.GetFileName(name) || name.StartsWith('.') || name.StartsWith("~$", StringComparison.Ordinal)
				|| name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
			{
				throw Problem(S, $"\"{name}\" isn't a usable template name. It must be a plain file name ending in .docx.");
			}
			if (!names.Add(name))
			{
				throw Problem(S, $"two templates are named \"{name}\".");
			}
			byte[] bytes = t.Content;
			if (bytes == null || bytes.Length == 0 || bytes.Length > MaxTemplateBytes)
			{
				throw Problem(S, $"\"{name}\" is empty or larger than {MaxTemplateBytes / (1024 * 1024)} MB.");
			}
			// A .docx is a zip file.
			if (bytes.Length < 4 || bytes[0] != (byte)'P' || bytes[1] != (byte)'K' || bytes[2] != 3 || bytes[3] != 4)
			{
				throw Problem(S, $"\"{name}\" isn't a Word document.");
			}
			total += bytes.Length;
			if (total > MaxTemplateTotalBytes)
			{
				throw Problem(S, $"the templates add up to more than {MaxTemplateTotalBytes / (1024 * 1024)} MB.");
			}
		}
	}
}
