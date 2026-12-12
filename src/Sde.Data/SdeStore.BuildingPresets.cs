namespace Sde.Data;

/// <summary>A named set of building characteristics (type, stories, foundation and so on) to apply to a structure. Values are by property name.</summary>
public sealed class BuildingPreset
{
	public string Name { get; set; }

	/// <summary>Property name (such as FoundationTypeID) to its stored value as text.</summary>
	public Dictionary<string, string> Values { get; set; } = new();
}

public sealed partial class SdeStore
{
	/// <summary>The MacSetting key of this database's building presets, so they travel with it.</summary>
	public const string BuildingPresetsKey = "Editor.BuildingPresets";

	/// <summary>The building presets saved in this database, by name.</summary>
	public List<BuildingPreset> GetBuildingPresets() =>
		(GetSetting<List<BuildingPreset>>(BuildingPresetsKey) ?? new List<BuildingPreset>()).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

	/// <summary>Saves a preset; one with the same name (ignoring case) is replaced.</summary>
	public void SaveBuildingPreset(BuildingPreset preset)
	{
		List<BuildingPreset> all = GetBuildingPresets();
		all.RemoveAll(p => string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
		all.Add(preset);
		SetSetting(BuildingPresetsKey, all);
	}

	public void DeleteBuildingPreset(string name)
	{
		List<BuildingPreset> all = GetBuildingPresets();
		if (all.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0)
		{
			SetSetting(BuildingPresetsKey, all);
		}
	}
}
