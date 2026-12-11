using System.Globalization;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>One section of a profile file as the import sheet lists it: what it holds and what choosing it would replace.</summary>
public sealed record ProfileSectionPreview(ProfileSection Section, string Name, string Detail);

/// <summary>What an import did.</summary>
public sealed record ProfileApplyResult(IReadOnlyList<string> Lines, BackupInfo Backup, string ReplacedFolderNote);

/// <summary>
/// Community profile export and import for the app: the sections in the database (<see cref="SdeStore.ReadProfile"/>
/// and <see cref="SdeStore.ApplyProfile"/>) plus the two kept as files, depth tables and letter templates. Letter
/// templates are carried inside the profile (as base64 in the JSON), so the Mac that imports it gets the real files.
/// </summary>
public sealed class CommunityProfileService(SdeStore store, DepthTables depthTables, string templatesFolder, Func<BackupService> backups)
{
	/// <summary>Every section, in the order they are listed.</summary>
	public static readonly IReadOnlyList<ProfileSection> AllSections = new[]
	{
		ProfileSection.Methods, ProfileSection.DepthTables, ProfileSection.CostData, ProfileSection.TaxFactors, ProfileSection.SavedViews, ProfileSection.LetterTemplates,
	};

	/// <summary>The profile of what this Mac has, with the chosen sections. Refuses (with the reason) when a section can't be read back by an import.</summary>
	public CommunityProfile Build(IReadOnlyCollection<ProfileSection> sections)
	{
		CommunityProfile profile = store.ReadProfile(sections);
		if (sections.Contains(ProfileSection.DepthTables))
		{
			// Rows in depth order: the editor lets them be typed in any order, and a profile keeps them in order.
			profile.DepthTables = depthTables.All().Select(t => new DepthDamageTable
			{
				Name = t.Name,
				BuildingType = t.BuildingType,
				Rows = t.Rows.OrderBy(r => r.DepthFt).ToList(),
			}).ToList();
		}
		if (sections.Contains(ProfileSection.LetterTemplates))
		{
			profile.LetterTemplates = TemplateFiles().Select(n => new ProfileLetterTemplate { Name = n, Content = File.ReadAllBytes(Path.Combine(templatesFolder, n)) }).ToList();
		}
		CommunityProfileFile.Validate(profile, store.Reference);
		return profile;
	}

	/// <summary>Builds the profile and writes it to <paramref name="path"/>.</summary>
	public CommunityProfile Export(string path, IReadOnlyCollection<ProfileSection> sections)
	{
		if (sections.Count == 0)
		{
			throw new CommunityProfileException("Choose at least one section.");
		}
		CommunityProfile profile = Build(sections);
		CommunityProfileFile.Write(path, profile);
		return profile;
	}

	/// <summary>How many of each section this Mac has now, for the export list.</summary>
	public string Describe(ProfileSection section) => section switch
	{
		ProfileSection.Methods => $"Substantial damage at {store.GetMethods().SubstantialPercent:0.##} percent, and the check limits",
		ProfileSection.DepthTables => Count(depthTables.Names().Count, "table"),
		ProfileSection.CostData => Count(store.GetCostDataSets().Count, "set"),
		ProfileSection.TaxFactors => Count(store.GetTaxFactors().Count, "year"),
		ProfileSection.SavedViews => Count(store.GetSavedViews().Count, "view"),
		_ => Count(TemplateFiles().Count, "template"),
	};

	/// <summary>
	/// For each section in the profile, what it holds and what importing it would replace here. Nothing is changed.
	/// </summary>
	public IReadOnlyList<ProfileSectionPreview> Preview(CommunityProfile profile)
	{
		List<ProfileSectionPreview> list = new List<ProfileSectionPreview>();
		foreach (ProfileSection s in AllSections.Where(profile.Sections.Contains))
		{
			string detail = s switch
			{
				ProfileSection.Methods => MethodsDetail(profile.Methods),
				ProfileSection.DepthTables => Replaces("table", depthTables.Names(), profile.DepthTables.Select(t => t.Name).ToList()),
				ProfileSection.CostData => Replaces("set", store.GetCostDataSets().Select(c => c.Name).ToList(), profile.CostDataSets.Select(c => c.Name).ToList()),
				ProfileSection.TaxFactors => Replaces("year", store.GetTaxFactors().Keys.Order().Select(Year).ToList(), profile.TaxFactors.Keys.Order().Select(Year).ToList()),
				ProfileSection.SavedViews => Replaces("view", store.GetSavedViews().Select(v => v.Name).ToList(), profile.SavedViews.Select(v => v.Name).ToList()),
				_ => Replaces("template", TemplateFiles(), profile.LetterTemplates.Select(t => t.Name).ToList()),
			};
			list.Add(new ProfileSectionPreview(s, CommunityProfile.Label(s), detail));
		}
		return list;
	}

	/// <summary>
	/// Backs the database up, then replaces each chosen section (the ones in the database in one transaction). Files
	/// the import replaces are moved into a "Replaced" folder beside them rather than deleted. If the backup fails,
	/// nothing is changed.
	/// </summary>
	public ProfileApplyResult Apply(CommunityProfile profile, IReadOnlyCollection<ProfileSection> sections)
	{
		List<ProfileSection> chosen = sections.Where(profile.Sections.Contains).ToList();
		if (chosen.Count == 0)
		{
			throw new CommunityProfileException("Choose at least one section.");
		}
		// Each table is saved as a file named after it, so two names that clean up to one file name would overwrite each other.
		if (chosen.Contains(ProfileSection.DepthTables)
			&& profile.DepthTables.GroupBy(t => ImportProfiles.SafeName(t.Name), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is IGrouping<string, DepthDamageTable> clash)
		{
			throw new CommunityProfileException($"Depth tables: \"{clash.First().Name}\" and \"{clash.Skip(1).First().Name}\" would be saved as the same file. Rename one and export again.");
		}
		BackupInfo backup = (backups() ?? new BackupService(store.Database)).BackUp("before profile import");
		store.ApplyProfile(profile, chosen);
		List<string> moved = new List<string>();
		if (chosen.Contains(ProfileSection.DepthTables))
		{
			ReplaceFiles(depthTables.Folder, "*.json", moved, () =>
			{
				foreach (DepthDamageTable t in profile.DepthTables)
				{
					depthTables.Save(t);
				}
			});
		}
		if (chosen.Contains(ProfileSection.LetterTemplates))
		{
			ReplaceFiles(templatesFolder, "*.docx", moved, () =>
			{
				foreach (ProfileLetterTemplate t in profile.LetterTemplates)
				{
					File.WriteAllBytes(Path.Combine(templatesFolder, t.Name), t.Content);
				}
			});
		}
		List<string> lines = chosen.Select(s => $"{CommunityProfile.Label(s)}: {Applied(profile, s)}").ToList();
		return new ProfileApplyResult(lines, backup, moved.Count == 0 ? null : "Files that were replaced were moved to: " + string.Join(", ", moved.Distinct()));
	}

	private static string Applied(CommunityProfile p, ProfileSection s) => s switch
	{
		ProfileSection.Methods => "replaced",
		ProfileSection.DepthTables => Count(p.DepthTables.Count, "table"),
		ProfileSection.CostData => Count(p.CostDataSets.Count, "set"),
		ProfileSection.TaxFactors => Count(p.TaxFactors.Count, "year"),
		ProfileSection.SavedViews => Count(p.SavedViews.Count, "view"),
		_ => Count(p.LetterTemplates.Count, "template"),
	};

	/// <summary>Moves the files of <paramref name="pattern"/> in the folder into "Replaced yyyy-MM-dd HHmmss", then writes the new ones.</summary>
	private static void ReplaceFiles(string folder, string pattern, List<string> moved, Action write)
	{
		Directory.CreateDirectory(folder);
		string[] existing = Directory.GetFiles(folder, pattern).Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal)).ToArray();
		if (existing.Length > 0)
		{
			string aside = Path.Combine(folder, "Replaced " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
			Directory.CreateDirectory(aside);
			foreach (string f in existing)
			{
				File.Move(f, Path.Combine(aside, Path.GetFileName(f)));
			}
			moved.Add(aside);
		}
		write();
	}

	private IReadOnlyList<string> TemplateFiles() =>
		Directory.Exists(templatesFolder)
			? Directory.GetFiles(templatesFolder, "*.docx").Select(Path.GetFileName).Where(n => !n.StartsWith("~$", StringComparison.Ordinal)).Order(StringComparer.OrdinalIgnoreCase).ToList()
			: Array.Empty<string>();

	private string MethodsDetail(Sde.Core.MethodsSettings file)
	{
		Sde.Core.MethodsSettings mine = store.GetMethods();
		return $"Replaces substantial damage at {mine.SubstantialPercent:0.##} percent (Close at {mine.ClosePercent:0.##}) with {file.SubstantialPercent:0.##} percent (Close at {file.ClosePercent:0.##}), and your check limits with the file's.";
	}

	private static string Year(int year) => year.ToString(CultureInfo.InvariantCulture);

	private static string Count(int n, string noun) => $"{n:N0} {noun}{(n == 1 ? "" : "s")}";

	private static string Names(IReadOnlyList<string> names) => names.Count <= 5 ? string.Join(", ", names) : string.Join(", ", names.Take(5)) + $", and {names.Count - 5:N0} more";

	/// <summary>"Replaces 3 tables (A, B, C) with 4 (D, E, F, G)." and its variants when either side has none.</summary>
	private static string Replaces(string noun, IReadOnlyList<string> current, IReadOnlyList<string> incoming)
	{
		if (current.Count == 0 && incoming.Count == 0)
		{
			return "You have none and the file has none, so nothing changes.";
		}
		if (current.Count == 0)
		{
			return $"You have none. Brings in {Count(incoming.Count, noun)}: {Names(incoming)}.";
		}
		if (incoming.Count == 0)
		{
			return $"The file has none. Removes your {Count(current.Count, noun)} ({Names(current)}).";
		}
		return $"Replaces {Count(current.Count, noun)} ({Names(current)}) with {incoming.Count:N0} ({Names(incoming)}).";
	}
}
