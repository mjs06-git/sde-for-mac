using Dapper;
using Newtonsoft.Json;
using Sde.Core;
using Sde.Core.Costs;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>
/// The database's part of a community profile (see <see cref="CommunityProfile"/>): thresholds and methods, cost data
/// sets, tax factors and saved views. Depth tables and letter templates are files outside the database, so the app
/// reads and replaces those itself.
/// </summary>
public sealed partial class SdeStore
{
	/// <summary>
	/// A profile holding the chosen sections that live in the database (the others are left null for the caller to
	/// fill). The header has the app version, the time and the community name from the database's default values.
	/// </summary>
	public CommunityProfile ReadProfile(IReadOnlyCollection<ProfileSection> sections)
	{
		CommunityProfile profile = new CommunityProfile
		{
			AppVersion = AppVersion,
			WrittenOn = Clock(),
			CommunityName = GetDefaults()?.NFIPCommunityName,
		};
		if (sections.Contains(ProfileSection.Methods))
		{
			profile.Methods = GetMethods();
		}
		if (sections.Contains(ProfileSection.CostData))
		{
			profile.CostDataSets = GetCostDataSets().Select(s => GetCostDataSet(s.SetID)).Where(d => d != null).Select(d => new ProfileCostSet
			{
				Name = d.Set.Name,
				Year = d.Set.Year,
				Source = d.Set.Source,
				ImportedOn = d.Set.ImportedOn,
				ImportedBy = d.Set.ImportedBy,
				GeographicFactor = d.Set.GeographicFactor,
				Rows = d.Rows.Select(r => new ProfileCostRow
				{
					StructureTypeID = r.StructureTypeID,
					ResidenceTypeID = r.ResidenceTypeID,
					StoriesID = r.StoriesID,
					StructureUseID = r.StructureUseID,
					CostPerSqFt = r.CostPerSqFt,
				}).ToList(),
			}).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
		}
		if (sections.Contains(ProfileSection.TaxFactors))
		{
			profile.TaxFactors = GetTaxFactors();
		}
		if (sections.Contains(ProfileSection.SavedViews))
		{
			profile.SavedViews = GetSavedViews().Select(v => new ProfileSavedView { Name = v.Name, State = v.State }).ToList();
		}
		return profile;
	}

	/// <summary>The last community profile file replacement that committed with the database.</summary>
	public const string ProfileImportKey = "Profile.FileImport";

	/// <summary>
	/// Replaces the chosen sections in the database with the profile's, all in one transaction: either every one is
	/// replaced or none is. A section the profile doesn't have is skipped. Each replaces what was there (nothing is
	/// merged), so a section with no items empties it. Depth tables and letter templates are not in the database and
	/// are ignored here. The profile must already have passed <see cref="CommunityProfileFile.Validate"/>.
	/// </summary>
	public void ApplyProfile(CommunityProfile profile, IReadOnlyCollection<ProfileSection> sections, Guid? fileImportId = null)
	{
		ArgumentNullException.ThrowIfNull(profile);
		Database.InTransaction((c, tx) =>
		{
			if (fileImportId is Guid id)
			{
				TableMap<MacSettingRecord>.Upsert(c, new MacSettingRecord { Key = ProfileImportKey, Value = JsonConvert.SerializeObject(id) }, tx);
			}
			if (sections.Contains(ProfileSection.Methods) && profile.Methods != null)
			{
				TableMap<MacSettingRecord>.Upsert(c, new MacSettingRecord { Key = MethodsKey, Value = JsonConvert.SerializeObject(profile.Methods.Checked()) }, tx);
			}
			if (sections.Contains(ProfileSection.CostData) && profile.CostDataSets != null)
			{
				c.Execute("DELETE FROM CostDataRow", transaction: tx);
				c.Execute("DELETE FROM CostDataSet", transaction: tx);
				foreach (ProfileCostSet s in profile.CostDataSets)
				{
					CostDataSetRecord set = new CostDataSetRecord
					{
						SetID = Guid.NewGuid(),
						Name = s.Name,
						Year = s.Year,
						Source = s.Source,
						ImportedOn = s.ImportedOn,
						ImportedBy = s.ImportedBy,
						GeographicFactor = s.GeographicFactor,
						RowCount = s.Rows.Count,
					};
					TableMap<CostDataSetRecord>.Insert(c, set, tx);
					foreach (ProfileCostRow r in s.Rows)
					{
						TableMap<CostDataRowRecord>.Insert(c, new CostDataRowRecord
						{
							SetID = set.SetID,
							StructureTypeID = r.StructureTypeID,
							ResidenceTypeID = r.ResidenceTypeID,
							StoriesID = r.StoriesID,
							StructureUseID = r.StructureUseID,
							CostPerSqFt = r.CostPerSqFt,
						}, tx);
					}
				}
			}
			if (sections.Contains(ProfileSection.TaxFactors) && profile.TaxFactors != null)
			{
				Dictionary<int, decimal> clean = profile.TaxFactors.ToDictionary(f => f.Key, f => Math.Round(f.Value, 2));
				if (clean.Count == 0)
				{
					TableMap<MacSettingRecord>.Delete(c, "Key = @key", new { key = TaxFactorsKey }, tx);
				}
				else
				{
					TableMap<MacSettingRecord>.Upsert(c, new MacSettingRecord { Key = TaxFactorsKey, Value = JsonConvert.SerializeObject(clean) }, tx);
				}
			}
			if (sections.Contains(ProfileSection.SavedViews) && profile.SavedViews != null)
			{
				c.Execute("DELETE FROM SavedView", transaction: tx);
				foreach (ProfileSavedView v in profile.SavedViews)
				{
					TableMap<SavedViewRecord>.Insert(c, new SavedViewRecord { Name = v.Name, State = v.State, UpdatedOn = Clock() }, tx);
				}
			}
		});
	}
}
