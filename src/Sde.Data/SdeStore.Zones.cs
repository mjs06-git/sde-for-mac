using Dapper;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>An inspection zone (Mac-only MapZone table, never exported): a named area drawn on the map, and the team last given its structures.</summary>
[Table("MapZone")]
public sealed class MapZoneRecord
{
	[Key] public Guid ZoneID { get; set; }

	public string Name { get; set; }

	/// <summary>JSON: [[longitude, latitude], ...] in WGS 84, not closed.</summary>
	public string Ring { get; set; }

	/// <summary>The team the zone was last assigned to, or null.</summary>
	public Guid? TeamID { get; set; }

	public int SortOrder { get; set; }

	public DateTime? CreatedOn { get; set; }
}

public sealed partial class SdeStore
{
	/// <summary>The saved zones, in the order they were made.</summary>
	public List<MapZoneRecord> GetMapZones() =>
		Database.Read(c => TableMap<MapZoneRecord>.Select(c, orderBy: "SortOrder, CreatedOn").ToList());

	/// <summary>Adds (ZoneID empty) or saves a zone. Names need not be unique; the area needs three corners.</summary>
	public MapZoneRecord SaveMapZone(MapZoneRecord zone)
	{
		ArgumentNullException.ThrowIfNull(zone);
		if (string.IsNullOrWhiteSpace(zone.Name))
		{
			throw new ArgumentException("Give the zone a name.");
		}
		zone.Name = zone.Name.Trim();
		if (System.Text.Json.JsonSerializer.Deserialize<double[][]>(zone.Ring ?? "[]").Length < 3)
		{
			throw new ArgumentException("A zone needs an area of at least three corners.");
		}
		Database.InTransaction((c, tx) =>
		{
			if (zone.ZoneID == Guid.Empty)
			{
				zone.ZoneID = Guid.NewGuid();
				zone.CreatedOn = Clock();
				zone.SortOrder = (c.ExecuteScalar<int?>("SELECT MAX(SortOrder) FROM MapZone", transaction: tx) ?? 0) + 1;
			}
			TableMap<MapZoneRecord>.Upsert(c, zone, tx);
		});
		return zone;
	}

	public void DeleteMapZone(Guid zoneId) =>
		Database.InTransaction((c, tx) => c.Execute("DELETE FROM MapZone WHERE ZoneID = @zoneId", new { zoneId }, tx));
}
