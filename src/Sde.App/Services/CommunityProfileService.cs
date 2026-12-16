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
	// The file sections may be shared by services for different databases.
	private static readonly object ApplyGate = new object();

	private readonly ProfileFileJournal _journal = new ProfileFileJournal(store, depthTables.Folder, templatesFolder);

	/// <summary>On opening the database, finishes any interrupted file replacement on this Mac.</summary>
	internal void RecoverFiles()
	{
		if (_journal.Pending)
		{
			using FileStream held = _journal.TakeLock();
			_journal.Recover();
		}
	}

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
		try
		{
			CommunityProfileFile.Validate(profile, store.Reference);
		}
		catch (CommunityProfileException ex) when (ex.Section == ProfileSection.CostData)
		{
			throw new CommunityProfileException(ex.Message
				+ " Import a corrected CSV in Settings > Cost Data, or uncheck Cost data sets to export the other sections.", ex.Section);
		}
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
	/// Backs the database up and stages the new files. Replaces the selected files, then commits the selected database
	/// sections in one transaction. Replaced files are kept in nearby "Replaced" folders and restored if the import fails.
	/// </summary>
	public ProfileApplyResult Apply(CommunityProfile profile, IReadOnlyCollection<ProfileSection> sections)
	{
		List<ProfileSection> chosen = sections.Where(profile.Sections.Contains).ToList();
		if (chosen.Count == 0)
		{
			throw new CommunityProfileException("Choose at least one section.");
		}
		lock (ApplyGate)
		{
			CommunityProfileFile.Validate(profile, store.Reference);
			bool files = chosen.Contains(ProfileSection.DepthTables) || chosen.Contains(ProfileSection.LetterTemplates);
			using FileStream held = files || _journal.Pending ? _journal.TakeLock() : null;
			if (held != null)
			{
				_journal.Recover();
			}
			return ApplyChosen(profile, chosen);
		}
	}

	private ProfileApplyResult ApplyChosen(CommunityProfile profile, List<ProfileSection> chosen)
	{
		if (chosen.Contains(ProfileSection.DepthTables)
			&& profile.DepthTables.GroupBy(t => depthTables.PathFor(DepthTables.SavedName(t.Name)), StringComparer.OrdinalIgnoreCase)
				.FirstOrDefault(g => g.Count() > 1) is IGrouping<string, DepthDamageTable> clash)
		{
			throw new CommunityProfileException($"Depth tables: \"{clash.First().Name}\" and \"{clash.Skip(1).First().Name}\" would be saved as the same file. Rename one and export again.");
		}
		BackupService backupService = backups() ?? new BackupService(store.Database);
		BackupInfo backup = backupService.BackUp("before profile import");
		List<(string Folder, string Extension, string Staged)> replacements = new();
		List<string> createdFolders = new();
		List<string> archives = new();
		Guid id = Guid.NewGuid();
		List<ProfileFileJournal.Replacement> plan = new();
		bool pending = false;
		bool applied = false;
		try
		{
			if (chosen.Contains(ProfileSection.DepthTables))
			{
				DepthTables staged = new DepthTables(Stage(depthTables.Folder, ".json"));
				foreach (DepthDamageTable t in profile.DepthTables)
				{
					staged.SaveNew(new DepthDamageTable { Name = t.Name, BuildingType = t.BuildingType, Rows = t.Rows });
				}
			}
			if (chosen.Contains(ProfileSection.LetterTemplates))
			{
				string staged = Stage(templatesFolder, ".docx");
				foreach (ProfileLetterTemplate t in profile.LetterTemplates)
				{
					using FileStream file = File.Open(Path.Combine(staged, t.Name), FileMode.CreateNew, FileAccess.Write);
					file.Write(t.Content);
				}
			}

			string replaced = "Replaced " + backupService.Clock().ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
			foreach ((string folder, string extension, string staged) in replacements)
			{
				string[] existing = ProfileFiles(folder, extension).ToArray();
				string archive = existing.Length == 0 ? null : CreateArchive(folder, replaced);
				if (archive != null)
				{
					archives.Add(archive);
				}
				plan.Add(ProfileFileJournal.Describe(extension, archive, existing, staged));
			}
			if (plan.Count > 0)
			{
				_journal.Begin(id, plan);
				pending = true;
				_journal.Publish(id, plan);
			}
			store.ApplyProfile(profile, chosen, pending ? id : null);
			applied = true;
		}
		catch (Exception ex)
		{
			if (pending)
			{
				try
				{
					_journal.RollBack(id, plan);
					_journal.Finish();
					pending = false;
				}
				catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
				{
					AppLog.Write("Couldn't undo the community profile import", new AggregateException(ex, rollback));
					throw new CommunityProfileException("Some profile files couldn't be restored. Check the Replaced folders for the originals. Reopen this database to retry recovery.");
				}
			}
			throw;
		}
		finally
		{
			if (pending && applied)
			{
				try
				{
					_journal.Finish();
					pending = false;
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					AppLog.Write("Couldn't remove the completed profile import record", ex);
				}
			}
			if (!pending)
			{
				foreach (string staged in replacements.Select(r => r.Staged))
				{
					TryRemoveFolder(staged, recursive: true);
				}
			}
			if (!applied && !pending)
			{
				foreach (string folder in archives.Concat(Enumerable.Reverse(createdFolders)))
				{
					// Leave any original files that couldn't be restored available for recovery.
					TryRemoveFolder(folder, recursive: false);
				}
			}
		}
		List<string> lines = chosen.Select(s => $"{CommunityProfile.Label(s)}: {Applied(profile, s)}").ToList();
		return new ProfileApplyResult(lines, backup, archives.Count == 0 ? null : "Files that were replaced were moved to: " + string.Join(", ", archives));

		string Stage(string folder, string extension)
		{
			if (!Directory.Exists(folder))
			{
				Directory.CreateDirectory(folder);
				createdFolders.Add(folder);
			}
			// Use the destination's filesystem so publishing each staged file only requires a move.
			string staged = Path.Combine(folder, ProfileFileJournal.StageName(id));
			Directory.CreateDirectory(staged);
			replacements.Add((folder, extension, staged));
			return staged;
		}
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

	private static string CreateArchive(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		for (int i = 2; Path.Exists(path); i++)
		{
			path = Path.Combine(folder, $"{name} ({i.ToString(CultureInfo.InvariantCulture)})");
		}
		Directory.CreateDirectory(path);
		return path;
	}

	private static void TryRemoveFolder(string folder, bool recursive)
	{
		try
		{
			Directory.Delete(folder, recursive);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't remove the profile import folder " + folder, ex);
		}
	}

	private static IEnumerable<string> ProfileFiles(string folder, string extension) => Directory.EnumerateFiles(folder)
		.Where(f => string.Equals(Path.GetExtension(f), extension, StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal));

	private IReadOnlyList<string> TemplateFiles() =>
		Directory.Exists(templatesFolder)
			? ProfileFiles(templatesFolder, ".docx").Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToList()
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
