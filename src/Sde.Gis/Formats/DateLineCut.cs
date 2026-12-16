using NetTopologySuite.Geometries;

namespace Sde.Gis.Formats;

/// <summary>
/// The paths of a shape before the map split it into WGS 84 parts. A real multipart feature can have
/// exactly the same endpoints as a cut one. Retain the original parts, rings and vertex order explicitly.
/// Each path stores alternating longitude and latitude, including a ring's closing point.
/// </summary>
public sealed record DateLineCut(bool Multipart, double[][][] Parts)
{
	public static DateLineCut From(Geometry source)
	{
		static double[] Path(LineString line)
		{
			double[] xy = new double[2 * line.NumPoints];
			for (int i = 0; i < line.NumPoints; i++)
			{
				xy[2 * i] = line.CoordinateSequence.GetX(i);
				xy[2 * i + 1] = line.CoordinateSequence.GetY(i);
			}
			return xy;
		}

		return new DateLineCut(source is GeometryCollection,
			Enumerable.Range(0, source.NumGeometries).Select(i => source.GetGeometryN(i) switch
			{
				Polygon p => p.InteriorRings.Prepend(p.ExteriorRing).Select(Path).ToArray(),
				LineString l => new[] { Path(l) },
				_ => throw new ArgumentException("Only lines and polygons can be split.")
			}).ToArray());
	}

	/// <summary>Rebuilds the source for verification against the current feature before use.</summary>
	public Geometry Source(Geometry stored)
	{
		if (Parts == null || Parts.Length == 0 || Parts.Length >= stored.NumGeometries || (!Multipart && Parts.Length != 1))
		{
			throw new ArgumentException("Invalid date line parts.");
		}
		GeometryFactory factory = stored.Factory;
		static Coordinate[] Path(double[] xy)
		{
			if (xy == null || xy.Length % 2 != 0)
			{
				throw new ArgumentException("Invalid date line coordinates.");
			}
			Coordinate[] points = new Coordinate[xy.Length / 2];
			for (int i = 0; i < points.Length; i++)
			{
				points[i] = new Coordinate(xy[2 * i], xy[2 * i + 1]);
			}
			return points;
		}

		if (stored is MultiPolygon && Parts.All(p => p is { Length: > 0 }))
		{
			Polygon[] polygons = Parts.Select(p => factory.CreatePolygon(factory.CreateLinearRing(Path(p[0])),
				p.Skip(1).Select(h => factory.CreateLinearRing(Path(h))).ToArray())).ToArray();
			return Multipart ? factory.CreateMultiPolygon(polygons) : polygons[0];
		}
		if (stored is MultiLineString && Parts.All(p => p is { Length: 1 }))
		{
			LineString[] lines = Parts.Select(p => factory.CreateLineString(Path(p[0]))).ToArray();
			return Multipart ? factory.CreateMultiLineString(lines) : lines[0];
		}
		throw new ArgumentException("Invalid date line geometry.");
	}
}
