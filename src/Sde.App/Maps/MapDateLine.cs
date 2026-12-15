using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;
using Sde.Gis;
using Sde.Gis.Editing;
using Sde.Gis.Formats;

namespace Sde.App.Maps;

/// <summary>Converts between the continuous longitude of a map gesture and geometry stored in WGS 84.</summary>
internal static class MapDateLine
{
	public static double Wrap(double lon)
	{
		double wrapped = lon % 360;
		return wrapped > 180 ? wrapped - 360 : wrapped < -180 ? wrapped + 360 : wrapped;
	}

	public static double Near(double lon, double reference) => lon + 360 * Math.Round((reference - lon) / 360);

	/// <summary>The shortest interval containing the longitudes. A crossing interval continues east past 180.</summary>
	public static (double West, double East) LongitudeRange(IEnumerable<double> longitudes)
	{
		double[] sorted = longitudes.Order().ToArray();
		double west = sorted[0], east = sorted[^1];
		double gap = west + 360 - east;
		for (int i = 1; i < sorted.Length; i++)
		{
			// Start just after the largest empty arc, preferring ordinary bounds on ties.
			if (sorted[i] - sorted[i - 1] > gap)
			{
				gap = sorted[i] - sorted[i - 1];
				west = sorted[i];
				east = sorted[i - 1] + 360;
			}
		}
		return (west, east);
	}

	/// <summary>Clips a continuous area to the date line for drawing and spatial selection.</summary>
	public static Geometry SelectionArea(IReadOnlyList<LatLon> corners)
	{
		Coordinate[] ring = corners.Select(c => new Coordinate(c.Longitude, c.Latitude)).ToArray();
		Polygon polygon = GisSetup.Factory.CreatePolygon(ring.Append(ring[0]).ToArray());
		Geometry area = polygon.IsValid ? polygon : polygon.Buffer(0);
		// Older Classic zones could intentionally span the whole visible world.
		return area.EnvelopeInternal.Width == 360 && area.EnvelopeInternal.MinX == -180 ? area : Canonical(area);
	}

	/// <summary>Also matches features on the date line when stored at its equivalent longitude.</summary>
	public static IEnumerable<Geometry> SelectionIntersections(Geometry area)
	{
		yield return area;
		foreach (double seam in new[] { -180.0, 180.0 })
		{
			if (area.EnvelopeInternal.MinX <= seam && area.EnvelopeInternal.MaxX >= seam)
			{
				Geometry edge = Clip(area, seam, seam);
				if (!edge.IsEmpty)
				{
					yield return GeometryEdit.Translate(edge, -2 * seam, 0);
				}
			}
		}
	}

	/// <summary>Restores the actual paths of our own cuts. External edits invalidate the optional metadata.</summary>
	public static Geometry Continuous(Geometry shape)
	{
		if (shape.UserData is DateLineCut cut)
		{
			try
			{
				Geometry source = cut.Source(shape);
				if (source.IsValid && Canonical(source, remember: false).EqualsExact(shape))
				{
					return source;
				}
			}
			catch (Exception ex) when (ex is ArgumentException or TopologyException)
			{
				// The source no longer describes this feature. Use its stored geometry as drawn.
			}
		}
		return shape;
	}

	/// <summary>For a split polygon, clips just the original rings as lines. No closing edges are added.</summary>
	public static Geometry CutOutline(Geometry shape)
	{
		if (shape is MultiPolygon && Continuous(shape) is Geometry source && !ReferenceEquals(source, shape))
		{
			LineString[] paths = Parts(source).OfType<Polygon>().SelectMany(p => p.InteriorRings.Prepend(p.ExteriorRing))
				.Where(r => !r.IsEmpty).Select(r => r.Factory.CreateLineString(r.CoordinateSequence.Copy())).ToArray();
			return Canonical(shape.Factory.CreateMultiLineString(paths), remember: false);
		}
		return null;
	}

	/// <summary>Moves a shape by a continuous longitude and a Web Mercator northing offset, then cuts it for storage.</summary>
	public static Geometry Move(Geometry shape, double dLon, double dY)
	{
		// Stored edges are straight in the displayed world. Even a 358-degree edge may be intentional.
		Geometry local = Continuous(shape).Copy();
		local.UserData = null;
		local.Apply(new MoveFilter(dLon, dY));
		if (!double.IsFinite(dLon) || !double.IsFinite(dY) || !local.IsValid)
		{
			throw new ArgumentException("The moved shape is invalid.");
		}
		Envelope bounds = local.EnvelopeInternal;
		// Keep even empty slots and one-part multi geometries on ordinary moves.
		return bounds.MinX >= -180 && bounds.MaxX <= 180 ? local : Canonical(local);
	}

	// Each part moves in its own world. Never infer connectivity from coincident endpoints or
	// dissolve adjacent parts. Keep empty slots even when another part crosses.
	private static Geometry Canonical(Geometry geometry, bool remember = true)
	{
		List<Geometry> parts = new();
		List<Geometry> source = new();
		bool checkedOrdinates = false;
		for (int i = 0; i < geometry.NumGeometries; i++)
		{
			Geometry part = geometry.GetGeometryN(i);
			if (part.IsEmpty)
			{
				source.Add(part);
				parts.Add(part);
				continue;
			}
			Envelope bounds = part.EnvelopeInternal;
			if (bounds.Width >= 360 || !double.IsFinite(bounds.Width))
			{
				throw new ArgumentException("A part spans the entire world.");
			}
			double center = bounds.Centre.X;
			double shift = center is >= -180 and <= 180 ? 0 : -360 * Math.Round(center / 360);
			Geometry local = shift == 0 ? part : GeometryEdit.Translate(part, shift, 0);
			source.Add(local);
			bounds = local.EnvelopeInternal;
			if (bounds.MinX >= -180 && bounds.MaxX <= 180)
			{
				parts.Add(local);
				continue;
			}
			if (!checkedOrdinates && geometry.Coordinates.Any(c => !double.IsNaN(c.Z) || !double.IsNaN(c.M)))
			{
				throw new ArgumentException("Splitting a shape with elevations or measures is unsupported.");
			}
			checkedOrdinates = true;
			double seam = bounds.MaxX > 180 ? 180 : -180;
			int start = parts.Count;
			// Longitude is already linear in the preview. Use Mercator for the other axis too.
			Geometry projected = local.Copy();
			Dictionary<double, double> latitudes = new Dictionary<double, double>();
			projected.Apply(new ProjectLatitude(false, latitudes));
			if (projected is LineString line)
			{
				CutLine(line, seam, parts);
			}
			else
			{
				Geometry left = Clip(projected, bounds.MinX, seam);
				Geometry right = Clip(projected, seam, bounds.MaxX);
				foreach (Geometry piece in Parts(left).OfType<Polygon>())
				{
					parts.Add(seam == -180 ? GeometryEdit.Translate(piece, 360, 0) : piece);
				}
				foreach (Geometry piece in Parts(right).OfType<Polygon>())
				{
					parts.Add(seam == 180 ? GeometryEdit.Translate(piece, -360, 0) : piece);
				}
			}
			if (parts.Count - start < 2)
			{
				throw new ArgumentException("This shape can't be split at the date line.");
			}
			for (int j = start; j < parts.Count; j++)
			{
				parts[j].Apply(new ProjectLatitude(true, latitudes));
			}
		}
		Geometry result = Build(parts);
		if (!result.IsValid)
		{
			throw new ArgumentException("Parts of the shape overlap across the date line.");
		}
		if (remember && parts.Count > source.Count)
		{
			result.UserData = DateLineCut.From(Build(source));
		}
		return result;

		Geometry Build(List<Geometry> list) => geometry switch
		{
			MultiPolygon => geometry.Factory.CreateMultiPolygon(list.Cast<Polygon>().ToArray()),
			MultiLineString => geometry.Factory.CreateMultiLineString(list.Cast<LineString>().ToArray()),
			MultiPoint => geometry.Factory.CreateMultiPoint(list.Cast<Point>().ToArray()),
			_ => geometry.Factory.BuildGeometry(list)
		};
	}

	/// <summary>Mercator northing scaled to the same units as longitude, so the world is 360 by 360.</summary>
	private sealed class ProjectLatitude(bool inverse, Dictionary<double, double> latitudes) : ICoordinateSequenceFilter
	{
		public bool Done => false;
		public bool GeometryChanged => true;

		public void Filter(CoordinateSequence sequence, int i)
		{
			double y = sequence.GetY(i);
			if (inverse)
			{
				// Keep original vertices exact, including horizontal edges used in boundary tests.
				sequence.SetY(i, latitudes.TryGetValue(y, out double lat) ? lat : WebMercator.Latitude(0.5 - y / 360));
				return;
			}
			if (Math.Abs(y) > WebMercator.MaxLatitude)
			{
				throw new ArgumentException("The shape is outside the map projection.");
			}
			double projected = (0.5 - WebMercator.V(y)) * 360;
			latitudes[projected] = y;
			sequence.SetY(i, projected);
		}
	}

	// Keep the traversal of a line, including retraced segments. Overlay would node or dissolve that linework.
	private static void CutLine(LineString line, double seam, List<Geometry> parts)
	{
		Coordinate[] points = line.Coordinates;
		List<Coordinate> piece = new();
		int side = 0;
		for (int i = 1; i < points.Length; i++)
		{
			Coordinate a = points[i - 1];
			Coordinate b = points[i];
			int start = Math.Sign(a.X - seam);
			int end = Math.Sign(b.X - seam);
			int current = start != 0 ? start : end != 0 ? end : side == 0 ? -1 : side;
			if (current != side)
			{
				Finish();
				side = current;
			}
			if (piece.Count == 0)
			{
				piece.Add(a);
			}
			if (start * end < 0)
			{
				double t = (seam - a.X) / (b.X - a.X);
				Coordinate cut = new Coordinate(seam, a.Y + t * (b.Y - a.Y));
				piece.Add(cut);
				Finish();
				side = end;
				piece.Add(cut);
			}
			piece.Add(b);
		}
		Finish();

		void Finish()
		{
			if (piece.Count < 2 || piece.All(p => p.Equals2D(piece[0])))
			{
				piece.Clear();
				return;
			}
			double turn = seam == side * 180 ? -side * 360 : 0;
			parts.Add(line.Factory.CreateLineString(piece.Select(p => new Coordinate(p.X + turn, p.Y)).ToArray()));
			piece.Clear();
		}
	}

	private static Geometry Clip(Geometry geometry, double west, double east) =>
		OverlayNGRobust.Overlay(geometry, geometry.Factory.ToGeometry(new Envelope(west, east, -181, 181)), SpatialFunction.Intersection);

	private static IEnumerable<Geometry> Parts(Geometry geometry)
	{
		if (geometry is GeometryCollection)
		{
			for (int i = 0; i < geometry.NumGeometries; i++)
			{
				foreach (Geometry part in Parts(geometry.GetGeometryN(i)))
				{
					yield return part;
				}
			}
		}
		else if (!geometry.IsEmpty)
		{
			yield return geometry;
		}
	}

	private sealed class MoveFilter(double dLon, double dY) : ICoordinateSequenceFilter
	{
		public bool Done => false;
		public bool GeometryChanged => true;
		public void Filter(CoordinateSequence sequence, int i)
		{
			sequence.SetX(i, sequence.GetX(i) + dLon);
			if (dY != 0)
			{
				double lat = sequence.GetY(i);
				if (Math.Abs(lat) > WebMercator.MaxLatitude)
				{
					throw new ArgumentException("The shape is outside the map projection.");
				}
				double y = WebMercator.ToMetres(0, lat).Y + dY;
				if (Math.Abs(y) > WebMercator.HalfWorld)
				{
					throw new ArgumentException("The moved shape is outside the map projection.");
				}
				sequence.SetY(i, WebMercator.FromMetres(0, y).Latitude);
			}
		}
	}
}
