using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Inspection zones: saved, renamed, given a team, deleted, and read back from a reopened database.</summary>
public class MapZoneStoreTests
{
	private const string Ring = "[[-84.515,39.1],[-84.515,39.106],[-84.508,39.106],[-84.508,39.1]]";

	[Fact]
	public void AZone_RoundTrips_KeepsItsTeam_AndGoesWhenDeleted()
	{
		using TempDatabase t = new TempDatabase();
		TeamRecord team = t.Store.SaveTeam(new TeamRecord { Name = "North crew" });
		MapZoneRecord a = t.Store.SaveMapZone(new MapZoneRecord { Name = "  North bank ", Ring = Ring });
		MapZoneRecord b = t.Store.SaveMapZone(new MapZoneRecord { Name = "South bank", Ring = Ring });
		Assert.Equal("North bank", a.Name);
		Assert.Equal(new[] { a.ZoneID, b.ZoneID }, t.Store.GetMapZones().Select(z => z.ZoneID));

		a.Name = "North side";
		a.TeamID = team.TeamID;
		t.Store.SaveMapZone(a);
		SdeStore reopened = new SdeStore(SdeDatabase.Open(t.Database.FilePath));
		MapZoneRecord read = reopened.GetMapZones().First();
		Assert.Equal(("North side", team.TeamID, Ring), (read.Name, read.TeamID, read.Ring));

		reopened.DeleteMapZone(a.ZoneID);
		Assert.Equal(b.ZoneID, Assert.Single(reopened.GetMapZones()).ZoneID);
	}

	[Fact]
	public void AZone_NeedsANameAndThreeCorners()
	{
		using TempDatabase t = new TempDatabase();
		Assert.Throws<ArgumentException>(() => t.Store.SaveMapZone(new MapZoneRecord { Name = " ", Ring = Ring }));
		Assert.Throws<ArgumentException>(() => t.Store.SaveMapZone(new MapZoneRecord { Name = "Line", Ring = "[[-84.5,39.1],[-84.4,39.1]]" }));
	}
}
