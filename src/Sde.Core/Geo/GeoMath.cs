namespace Sde.Core.Geo;

/// <summary>Straight-line distances on the earth, for the checks, routes and depth estimates that compare locations.</summary>
public static class GeoMath
{
	/// <summary>The earth's mean radius in metres (the sphere the haversine formula uses).</summary>
	public const double EarthRadiusMeters = 6371008.8;

	/// <summary>Metres in one degree of latitude on that sphere.</summary>
	public const double MetersPerDegreeLatitude = EarthRadiusMeters * Math.PI / 180.0;

	/// <summary>
	/// The great-circle distance in metres between two points given in decimal degrees (haversine formula). Good to
	/// about 0.5% anywhere, which is far closer than any of its uses need.
	/// </summary>
	public static double Meters(double latitude1, double longitude1, double latitude2, double longitude2)
	{
		if (latitude1 == latitude2 && (Math.Abs(latitude1) == 90 || Math.Abs(longitude2 - longitude1) == 360))
		{
			return 0;
		}
		double p1 = latitude1 * Math.PI / 180.0;
		double p2 = latitude2 * Math.PI / 180.0;
		double dp = p2 - p1;
		double dl = (longitude2 - longitude1) * Math.PI / 180.0;
		double h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
		return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
	}

	/// <summary>True when a latitude and longitude are a usable position: both present, in range, and not the 0, 0 placeholder.</summary>
	public static bool IsPosition(decimal? latitude, decimal? longitude) =>
		latitude is decimal lat && longitude is decimal lon
		&& lat >= -90m && lat <= 90m && lon >= -180m && lon <= 180m
		&& !(lat == 0m && lon == 0m);

	internal static bool HasValidCoordinates(double latitude, double longitude) =>
		latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}

/// <summary>
/// Items placed in a grid of cells around the globe, so a local search looks at only a few cells. The grid uses
/// earth-centered Cartesian coordinates to keep adjacent points close across the antimeridian and around the poles.
/// </summary>
public sealed class PointIndex<T>
{
	private readonly Dictionary<(int X, int Y, int Z), List<Entry>> _cells = new();
	private readonly double _cellMeters;

	/// <param name="items">The items with their positions.</param>
	/// <param name="cellMeters">The cell size; the radius searched is usually a good choice.</param>
	public PointIndex(IEnumerable<(T Item, double Latitude, double Longitude)> items, double cellMeters)
	{
		_cellMeters = double.IsNaN(cellMeters) ? 1 : Math.Max(cellMeters, 1);
		int order = 0;
		foreach ((T item, double latitude, double longitude) in items)
		{
			if (!GeoMath.HasValidCoordinates(latitude, longitude))
			{
				continue;
			}
			(double x, double y, double z) = Cartesian(latitude, longitude);
			(int, int, int) key = Cell(x, y, z);
			if (!_cells.TryGetValue(key, out List<Entry> cell))
			{
				cell = new List<Entry>();
				_cells[key] = cell;
			}
			cell.Add(new Entry(item, latitude, longitude, x, y, z, order++));
		}
	}

	/// <summary>Every item within <paramref name="radiusMeters"/> of the point, with its distance, nearest first (ties keep the order they were added in).</summary>
	public List<(T Item, double Meters)> Within(double latitude, double longitude, double radiusMeters)
	{
		if (_cells.Count == 0 || !GeoMath.HasValidCoordinates(latitude, longitude) || !(radiusMeters >= 0))
		{
			return new List<(T Item, double Meters)>();
		}
		List<(Entry Entry, double Meters)> found = new();
		foreach (List<Entry> cell in CellsNear(Cartesian(latitude, longitude), Reach(radiusMeters)))
		{
			foreach (Entry entry in cell)
			{
				double distance = GeoMath.Meters(latitude, longitude, entry.Latitude, entry.Longitude);
				if (distance <= radiusMeters)
				{
					found.Add((entry, distance));
				}
			}
		}
		if (found.Count > 1)
		{
			found.Sort(static (a, b) =>
			{
				int cmp = a.Meters.CompareTo(b.Meters);
				return cmp != 0 ? cmp : a.Entry.Order.CompareTo(b.Entry.Order);
			});
		}
		List<(T Item, double Meters)> result = new List<(T Item, double Meters)>(found.Count);
		for (int i = 0; i < found.Count; i++)
		{
			result.Add((found[i].Entry.Item, found[i].Meters));
		}
		return result;
	}

	/// <summary>
	/// The same items as <see cref="Within"/> in no particular order and without their distances, for sums and counts:
	/// comparing straight lines through the sphere skips the trigonometry and the sort, most of the work where structures are close together.
	/// </summary>
	public IEnumerable<T> WithinUnordered(double latitude, double longitude, double radiusMeters)
	{
		if (_cells.Count == 0 || !GeoMath.HasValidCoordinates(latitude, longitude) || !(radiusMeters >= 0))
		{
			yield break;
		}
		(double X, double Y, double Z) at = Cartesian(latitude, longitude);
		double reach = Reach(radiusMeters);
		// Within a millimeter of the edge, far more than the rounding, the exact distance decides as it does in Within.
		double inside = Math.Max(reach - 0.001, 0);
		double outside = reach + 0.001;
		foreach (List<Entry> cell in CellsNear(at, reach))
		{
			foreach (Entry entry in cell)
			{
				double dx = entry.X - at.X;
				double dy = entry.Y - at.Y;
				double dz = entry.Z - at.Z;
				double squared = dx * dx + dy * dy + dz * dz;
				if (squared < inside * inside
					|| (squared <= outside * outside && GeoMath.Meters(latitude, longitude, entry.Latitude, entry.Longitude) <= radiusMeters))
				{
					yield return entry.Item;
				}
			}
		}
	}

	/// <summary>The radius as a straight line through the sphere, padded for floating-point rounding at cell boundaries.</summary>
	private static double Reach(double radiusMeters) =>
		2 * GeoMath.EarthRadiusMeters * Math.Sin(Math.Min(radiusMeters / (2 * GeoMath.EarthRadiusMeters), Math.PI / 2)) + 1e-8;

	/// <summary>The occupied cells that touch the box <paramref name="reach"/> around the point.</summary>
	private IEnumerable<List<Entry>> CellsNear((double X, double Y, double Z) at, double reach)
	{
		(int minX, int minY, int minZ) = Cell(at.X - reach, at.Y - reach, at.Z - reach);
		(int maxX, int maxY, int maxZ) = Cell(at.X + reach, at.Y + reach, at.Z + reach);
		double cellCount = (double)(maxX - minX + 1) * (maxY - minY + 1) * (maxZ - minZ + 1);
		if (cellCount > _cells.Count)
		{
			// For large radii or sparse data, look at the occupied cells instead of visiting every empty cell in the box.
			foreach (KeyValuePair<(int X, int Y, int Z), List<Entry>> cell in _cells)
			{
				(int cx, int cy, int cz) = cell.Key;
				if (cx >= minX && cx <= maxX && cy >= minY && cy <= maxY && cz >= minZ && cz <= maxZ)
				{
					yield return cell.Value;
				}
			}
			yield break;
		}
		for (int cx = minX; cx <= maxX; cx++)
		{
			for (int cy = minY; cy <= maxY; cy++)
			{
				for (int cz = minZ; cz <= maxZ; cz++)
				{
					if (_cells.TryGetValue((cx, cy, cz), out List<Entry> cell))
					{
						yield return cell;
					}
				}
			}
		}
	}

	private (int X, int Y, int Z) Cell(double x, double y, double z) =>
		((int)Math.Floor(x / _cellMeters), (int)Math.Floor(y / _cellMeters), (int)Math.Floor(z / _cellMeters));

	private static (double X, double Y, double Z) Cartesian(double latitude, double longitude)
	{
		(double sinLat, double cosLat) = Math.SinCos(latitude * Math.PI / 180);
		(double sinLon, double cosLon) = Math.SinCos(longitude * Math.PI / 180);
		double equatorial = GeoMath.EarthRadiusMeters * cosLat;
		return (equatorial * cosLon, equatorial * sinLon, GeoMath.EarthRadiusMeters * sinLat);
	}

	private readonly record struct Entry(T Item, double Latitude, double Longitude, double X, double Y, double Z, int Order);
}
