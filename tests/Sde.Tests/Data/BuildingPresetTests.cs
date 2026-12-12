using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Building presets are kept in the database's own settings, so they travel with it.</summary>
public class BuildingPresetTests
{
	[Fact]
	public void Presets_AreSavedByName_ReplacedAndDeleted_AndStayWithTheDatabase()
	{
		using TempDatabase t = new TempDatabase();
		Assert.Empty(t.Store.GetBuildingPresets());

		t.Store.SaveBuildingPreset(new BuildingPreset { Name = "Ranch on slab", Values = { ["FoundationTypeID"] = "45", ["StoryTypeID"] = "104" } });
		t.Store.SaveBuildingPreset(new BuildingPreset { Name = "Two story", Values = { ["StoryTypeID"] = "105" } });
		t.Store.SaveBuildingPreset(new BuildingPreset { Name = "ranch on slab", Values = { ["FoundationTypeID"] = "46" } });

		List<BuildingPreset> saved = t.Store.GetBuildingPresets();
		Assert.Equal(new[] { "ranch on slab", "Two story" }, saved.Select(p => p.Name));
		Assert.Equal("46", saved[0].Values["FoundationTypeID"]);
		Assert.Single(saved[0].Values);

		// Kept as a database setting, not in a table of its own.
		Assert.NotNull(t.Store.GetSetting<List<BuildingPreset>>(SdeStore.BuildingPresetsKey));

		t.Store.DeleteBuildingPreset("TWO STORY");
		Assert.Equal(new[] { "ranch on slab" }, t.Store.GetBuildingPresets().Select(p => p.Name));
	}
}
