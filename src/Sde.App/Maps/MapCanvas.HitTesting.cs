using System.Linq.Expressions;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Styles;
using Mapsui.Tiling.Fetcher;
using Mapsui.Tiling.Layers;
using Mapsui.UI.Avalonia;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using Sde.Gis.Features;
using Brush = Mapsui.Styles.Brush;
using MColor = Mapsui.Styles.Color;
using Pen = Mapsui.Styles.Pen;
using Geometry = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace Sde.App.Maps;

/// <summary>Finding what is under a point or inside an area: screen and map conversions, dots, clusters and feature hits.</summary>
public sealed partial class MapCanvas
{

	/// <summary>Where a latitude and longitude is on this control.</summary>
	public Point ToScreen(double latitude, double longitude)
	{
		(double x, double y) = WebMercator.ToMetres(longitude, latitude);
		(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX(x, Viewport.CenterX), y);
		return new Point(sx, sy);
	}

	/// <summary>The latitude and longitude under a point on this control.</summary>
	public (double Latitude, double Longitude) ToLatLon(Point p)
	{
		(double lat, double lon) = ContinuousLatLon(p);
		return (lat, MapDateLine.Wrap(lon));
	}

	private (double Latitude, double Longitude) ContinuousLatLon(Point p)
	{
		(double x, double y) = Viewport.ScreenToWorldXY(p.X, p.Y);
		y = Math.Clamp(y, -WebMercator.HalfWorld, WebMercator.HalfWorld);
		(double lon, double lat) = WebMercator.FromMetres(x, y);
		return (lat, lon);
	}

	/// <summary>Queries for a screen rectangle in the canonical spatial indexes, plus the offset back to the screen.</summary>
	internal static IEnumerable<(Envelope Box, double Shift)> WorldQueries(Envelope visible)
	{
		(int first, int last) = WebMercator.Worlds(visible.MinX, visible.MaxX);
		for (int world = first; world <= last; world++)
		{
			double shift = world * WebMercator.WorldWidth;
			yield return (new Envelope(visible.MinX - shift, visible.MaxX - shift, visible.MinY, visible.MaxY), shift);
		}
	}

	/// <summary>The nearest dot within reach of a point (the topmost when two are as close), or null.</summary>
	public Guid? MarkerAt(Point p)
	{
		double resolution = Viewport.Resolution;
		if (_markers.Count == 0 || _markersHidden || !(resolution > 0))
		{
			return null;
		}
		(double x, double y) = Viewport.ScreenToWorldXY(p.X, p.Y);
		double reach = HitRadius * resolution;
		double reachSq = reach * reach;
		int best = -1;
		double bestDistSq = double.MaxValue;
		foreach ((Envelope box, double shift) in WorldQueries(new Envelope(x - reach, x + reach, y - reach, y + reach)))
		{
			foreach (int i in _markerIndex.Query(box))
			{
				double dx = _markerMetres[i].X + shift - x;
				double dy = _markerMetres[i].Y - y;
				double dSq = dx * dx + dy * dy;
				if (dSq <= reachSq && (dSq < bestDistSq || dSq == bestDistSq && i > best))
				{
					best = i;
					bestDistSq = dSq;
				}
			}
		}
		return best < 0 ? null : _markers[best].Id;
	}

	/// <summary>The cluster of more than one structure under a point (the nearest when circles touch), or null.</summary>
	public MapClusterMark ClusterAt(Point p)
	{
		if (_clusters == null || _markersHidden)
		{
			return null;
		}
		double reference = Viewport.ScreenToWorldXY(p.X, p.Y).worldX;
		MapClusterMark best = null;
		double bestDistSq = double.MaxValue;
		foreach (MapClusterMark c in _clusters)
		{
			if (c.Count < 2)
			{
				continue;
			}
			(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX(c.X, reference), c.Y);
			double dx = sx - p.X;
			double dy = sy - p.Y;
			double dSq = dx * dx + dy * dy;
			double radius = MapClusterStyle.DiameterFor(c.Count) / 2 + 3;
			if (dSq <= radius * radius && dSq < bestDistSq)
			{
				best = c;
				bestDistSq = dSq;
			}
		}
		return best;
	}

	/// <summary>The dots inside a rectangle of the control.</summary>
	public IReadOnlyList<Guid> MarkersIn(Rect area)
	{
		return WorldQueries(WorldBox(area)).SelectMany(q => _markerIndex.Query(q.Box))
			.Distinct().Order().Select(i => _markers[i].Id).ToList();
	}

	/// <summary>The topmost feature of a visible layer under a point, with its layer's key, or null.</summary>
	public (string Layer, Feature Feature)? FeatureAt(Point p, string onlyLayer = null)
	{
		(double x, double y) = Viewport.ScreenToWorldXY(p.X, p.Y);
		double reach = FeatureHitRadius * Viewport.Resolution;
		foreach (object layer in _layers.Reverse())
		{
			if (layer is MapFeatureLayer spec && spec.Visible && (onlyLayer == null || spec.Key == onlyLayer)
				&& _built.TryGetValue(spec.Key, out BuiltFeatureLayer built) && built.Layer.Enabled && built.FeatureAt(x, y, reach) is Feature f)
			{
				return (spec.Key, f);
			}
		}
		return null;
	}

	/// <summary>The features of a layer that touch a rectangle of the control.</summary>
	public IReadOnlyList<Feature> FeaturesIn(string layer, Rect area)
	{
		if (layer == null || !_built.TryGetValue(layer, out BuiltFeatureLayer built))
		{
			return Array.Empty<Feature>();
		}
		List<Feature> hits = new List<Feature>();
		foreach ((Envelope box, _) in WorldQueries(WorldBox(area)))
		{
			Geometry boxShape = BuiltFeatureLayer.PlanarFactory.ToGeometry(box);
			hits.AddRange(built.FeaturesNear(box).Where(f => f.Metres.Intersects(boxShape)).Select(f => f.Feature).Reverse());
		}
		return hits.DistinctBy(f => f.Id).ToList();
	}

	private Envelope WorldBox(Rect area)
	{
		(double x0, double y0) = Viewport.ScreenToWorldXY(area.Left, area.Top);
		(double x1, double y1) = Viewport.ScreenToWorldXY(area.Right, area.Bottom);
		return new Envelope(x0, x1, y0, y1);
	}
}
