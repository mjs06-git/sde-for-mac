using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using Sde.Gis.Features;

namespace Sde.Gis.Analysis;

/// <summary>How a structure point was matched to a polygon.</summary>
public enum JoinOutcome
{
	/// <summary>The point is inside (or on the edge of) exactly one polygon.</summary>
	InOne,

	/// <summary>The point is inside more than one polygon (overlapping polygons); <see cref="PointJoinResult.Polygon"/> is the smallest.</summary>
	InSeveral,

	/// <summary>The point is in no polygon.</summary>
	None,
}

/// <summary>The polygon found for one point.</summary>
public sealed class PointJoinResult
{
	public Feature Point { get; init; }

	/// <summary>The polygon whose values are copied: the only one, or the smallest of several; null when none.</summary>
	public Feature Polygon { get; init; }

	/// <summary>Every polygon the point is in (empty for <see cref="JoinOutcome.None"/>).</summary>
	public IReadOnlyList<Feature> Matches { get; init; } = Array.Empty<Feature>();

	public JoinOutcome Outcome { get; init; }
}

/// <summary>
/// The spatial join behind "copy polygon values onto structures": for each structure point, the polygon it falls in.
/// Points in several polygons and points in none are reported, so the person can see them before anything is copied.
/// Edges count as inside.
/// </summary>
public static class SpatialJoin
{
	public static List<PointJoinResult> PointsInPolygons(IEnumerable<Feature> points, IEnumerable<Feature> polygons)
	{
		ArgumentNullException.ThrowIfNull(points);
		ArgumentNullException.ThrowIfNull(polygons);
		List<Feature> pointList = points.ToList();
		List<Feature> polygonList = polygons.Where(p => p.Geometry != null && !p.Geometry.IsEmpty && p.Geometry.Dimension == Dimension.Surface).ToList();

		STRtree<int> index = new STRtree<int>();
		IPreparedGeometry[] prepared = new IPreparedGeometry[polygonList.Count];
		double[] areas = new double[polygonList.Count];
		Array.Fill(areas, double.NaN);
		for (int i = 0; i < polygonList.Count; i++)
		{
			index.Insert(polygonList[i].Geometry.EnvelopeInternal, i);
		}
		index.Build();

		List<PointJoinResult> results = new List<PointJoinResult>(pointList.Count);
		List<int> inside = new List<int>();
		foreach (Feature point in pointList)
		{
			if (point.Geometry == null || point.Geometry.IsEmpty)
			{
				results.Add(new PointJoinResult { Point = point, Outcome = JoinOutcome.None });
				continue;
			}
			Geometry g = point.Geometry is MultiPoint mp && mp.NumGeometries > 0 ? mp.GetGeometryN(0) : point.Geometry;
			inside.Clear();
			foreach (int i in index.Query(g.EnvelopeInternal))
			{
				IPreparedGeometry prep = prepared[i] ??= PreparedGeometryFactory.Prepare(polygonList[i].Geometry);
				if (prep.Covers(g))
				{
					inside.Add(i);
				}
			}
			if (inside.Count == 1)
			{
				Feature match = polygonList[inside[0]];
				results.Add(new PointJoinResult
				{
					Point = point,
					Polygon = match,
					Matches = new[] { match },
					Outcome = JoinOutcome.InOne,
				});
				continue;
			}
			if (inside.Count > 1)
			{
				for (int k = 0; k < inside.Count; k++)
				{
					int idx = inside[k];
					if (double.IsNaN(areas[idx]))
					{
						areas[idx] = polygonList[idx].Geometry.Area;
					}
				}
				inside.Sort((a, b) =>
				{
					int cmp = areas[a].CompareTo(areas[b]);
					return cmp != 0 ? cmp : a.CompareTo(b);
				});
				Feature[] matches = new Feature[inside.Count];
				for (int k = 0; k < inside.Count; k++)
				{
					matches[k] = polygonList[inside[k]];
				}
				results.Add(new PointJoinResult
				{
					Point = point,
					Polygon = matches[0],
					Matches = matches,
					Outcome = JoinOutcome.InSeveral,
				});
				continue;
			}
			results.Add(new PointJoinResult { Point = point, Outcome = JoinOutcome.None });
		}
		return results;
	}
}
