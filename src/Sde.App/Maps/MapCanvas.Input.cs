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

/// <summary>Pointer and keyboard input: press, drag, release, clicks, box selection, sketching and panning.</summary>
public sealed partial class MapCanvas
{
	// ───────────── Mouse ─────────────

	private void OnPressed(object sender, PointerPressedEventArgs e)
	{
		Focus();
		PointerPoint point = e.GetCurrentPoint(this);
		if (!point.Properties.IsLeftButtonPressed)
		{
			return;
		}
		_pressedAt = point.Position;
		_moved = false;
		if (BeginEditDrag(point.Position, e.KeyModifiers))
		{
			// A corner, a shape or a structure's dot is being dragged: the engine never sees it, so the map stays put.
			_pressedAt = null;
			e.Pointer.Capture(this);
			e.Handled = true;
			return;
		}
		if (_sketchKind != MapSketch.None && e.ClickCount >= 2)
		{
			// A double click finishes the line or polygon (its first click already added the last corner).
			_pressedAt = null;
			FinishSketch();
			e.Handled = true;
			return;
		}
		_boxing = _sketchKind == MapSketch.None && (Drag == MapDrag.Box || e.KeyModifiers.HasFlag(KeyModifiers.Meta));
		if (_boxing)
		{
			// The engine never sees a box drag, so the map doesn't move under it.
			e.Pointer.Capture(this);
			e.Handled = true;
		}
	}

	private void OnMoved(object sender, PointerEventArgs e)
	{
		if (_drag != null)
		{
			UpdateEditDrag(e.GetPosition(this));
			e.Handled = true;
			return;
		}
		if (_pressedAt is not Point start)
		{
			return;
		}
		Point now = e.GetPosition(this);
		if (!_moved && Math.Abs(now.X - start.X) < DragThreshold && Math.Abs(now.Y - start.Y) < DragThreshold)
		{
			if (_boxing)
			{
				e.Handled = true;
			}
			return;
		}
		_moved = true;
		if (!_boxing)
		{
			return;
		}
		Rect r = new Rect(Math.Min(start.X, now.X), Math.Min(start.Y, now.Y), Math.Abs(now.X - start.X), Math.Abs(now.Y - start.Y));
		Canvas.SetLeft(_box, r.X);
		Canvas.SetTop(_box, r.Y);
		_box.Width = r.Width;
		_box.Height = r.Height;
		_box.IsVisible = true;
		e.Handled = true;
	}

	private void OnReleased(object sender, PointerReleasedEventArgs e)
	{
		if (_drag != null)
		{
			e.Pointer.Capture(null);
			e.Handled = true;
			EndEditDrag(e.GetPosition(this));
			return;
		}
		if (_pressedAt is not Point start)
		{
			return;
		}
		_pressedAt = null;
		bool add = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
		Point end = e.GetPosition(this);
		if (_boxing)
		{
			_boxing = false;
			_box.IsVisible = false;
			e.Pointer.Capture(null);
			e.Handled = true;
			if (_moved)
			{
				SelectBox(new Rect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y)), add);
				return;
			}
		}
		if (!_moved)
		{
			// Our own click: immediate (no waiting for a double click) and with a generous reach around dots.
			Click(start, add);
		}
	}

	/// <summary>The structures, or the features of <see cref="SelectLayer"/>, inside a box of the control.</summary>
	public void SelectBox(Rect area, bool add)
	{
		if (SelectLayer == null)
		{
			AreaSelected?.Invoke(MarkersIn(area), add);
			(double north, double west) = ContinuousLatLon(area.TopLeft);
			(double south, double east) = ContinuousLatLon(area.BottomRight);
			if (east - west >= 360)
			{
				// A box covering several copies selects one full world and saves a valid zone.
				(west, east) = (-180, 180);
			}
			AreaDrawn?.Invoke(new[] { new LatLon(north, west), new LatLon(north, east), new LatLon(south, east), new LatLon(south, west) });
		}
		else
		{
			FeaturesSelected?.Invoke(SelectLayer, FeaturesIn(SelectLayer, area), add);
		}
	}

	/// <summary>
	/// A click at a point of the control: adds a corner to the shape being drawn; otherwise opens (or selects) the dot
	/// there, or a layer's feature, or reports the empty spot.
	/// </summary>
	public void Click(Point at, bool add = false)
	{
		if (_editLayer != null && _sketchKind == MapSketch.None)
		{
			EditClick(at);
			return;
		}
		if (_sketchKind != MapSketch.None)
		{
			if (_sketchFinished)
			{
				// The last shape was finished: this click starts a new one.
				_sketch.Clear();
				_sketchFinished = false;
			}
			// While editing, corners snap to nearby corners and edges.
			(double lat, double lon) = _editLayer != null ? SnappedLatLon(at) : Drag == MapDrag.Box ? ContinuousLatLon(at) : ToLatLon(at);
			_sketch.Add(new LatLon(lat, lon));
			DrawSketch();
			SketchChanged?.Invoke(_sketch.ToList(), false);
			return;
		}
		if (ClusterAt(at) is MapClusterMark cluster)
		{
			// A cluster opens up: the map zooms to its members.
			ClusterClicked?.Invoke(cluster.Members);
			return;
		}
		if (Drag == MapDrag.Box && SelectLayer != null && FeatureAt(at, SelectLayer) is (string target, Feature picked))
		{
			// Selecting in a layer: its features come before the dots over them.
			FeatureClicked?.Invoke(target, picked, add);
			return;
		}
		if (MarkerAt(at) is Guid id)
		{
			MarkerClicked?.Invoke(id, add);
			return;
		}
		if (FeatureAt(at) is (string layer, Feature feature))
		{
			FeatureClicked?.Invoke(layer, feature, add);
			return;
		}
		(double latitude, double longitude) = ToLatLon(at);
		MapClicked?.Invoke(latitude, longitude);
	}

	// ───────────── Drawing a line or polygon ─────────────

	/// <summary>Finishes the shape being drawn (Return or a double click).</summary>
	public void FinishSketch()
	{
		if (_sketchKind == MapSketch.None || _sketch.Count == 0)
		{
			return;
		}
		List<LatLon> points = _sketch.ToList();
		_sketchFinished = true;
		SketchChanged?.Invoke(points, true);
	}

	/// <summary>Forgets the shape being drawn.</summary>
	public void ClearSketch()
	{
		_sketch.Clear();
		_sketchFinished = false;
		DrawSketch();
	}

	/// <summary>Removes the last corner (Delete).</summary>
	public void UndoSketchPoint()
	{
		if (_sketch.Count == 0)
		{
			return;
		}
		_sketch.RemoveAt(_sketch.Count - 1);
		_sketchFinished = false;
		DrawSketch();
		SketchChanged?.Invoke(_sketch.ToList(), false);
	}

	private void DrawSketch()
	{
		if (_sketch.Count == 0 && !_sketchArea.IsVisible && !_sketchLine.IsVisible)
		{
			return;   // nothing sketched and nothing showing: this runs on every frame of a pan
		}
		Points points = new Points(_sketch.Select(p => ToScreen(p.Latitude, p.Longitude)));
		bool area = _sketchKind == MapSketch.Polygon && _sketch.Count >= 3;
		_sketchArea.Points = area ? points : new Points();
		_sketchArea.IsVisible = area;
		_sketchLine.Points = points;
		_sketchLine.IsVisible = !area && _sketch.Count >= 2;
	}

	// ───────────── Keyboard ─────────────

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (_control == null)
		{
			return;
		}
		if (EditKey(e.Key))
		{
			e.Handled = true;
			return;
		}
		Viewport v = Viewport;
		double step = KeyPanPixels * v.Resolution;
		switch (e.Key)
		{
			case Key.Left:
				Pan(-step, 0);
				break;
			case Key.Right:
				Pan(step, 0);
				break;
			case Key.Up:
				Pan(0, step);
				break;
			case Key.Down:
				Pan(0, -step);
				break;
			case Key.OemPlus or Key.Add:
				ZoomBy(1);
				break;
			case Key.OemMinus or Key.Subtract:
				ZoomBy(-1);
				break;
			case Key.D0 or Key.NumPad0:
				FitToMarkers();
				break;
			case Key.Enter when _sketchKind != MapSketch.None:
				FinishSketch();
				break;
			case Key.Back or Key.Delete when _sketchKind != MapSketch.None:
				UndoSketchPoint();
				break;
			case Key.Escape when _sketch.Count > 0 || _boxing:
				_boxing = false;
				_box.IsVisible = false;
				ClearSketch();
				SketchChanged?.Invoke(Array.Empty<LatLon>(), false);
				break;
			default:
				return;
		}
		e.Handled = true;
	}

	private void Pan(double dx, double dy)
	{
		Viewport v = Viewport;
		Navigate(v.CenterX + dx, v.CenterY + dy, v.Resolution);
	}
}
