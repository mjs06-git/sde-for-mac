using Avalonia.Input;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using Sde.Gis;
using Sde.Gis.Editing;
using Sde.Gis.Features;
using Brush = Mapsui.Styles.Brush;
using MColor = Mapsui.Styles.Color;
using Pen = Mapsui.Styles.Pen;
using Geometry = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace Sde.App.Maps;

/// <summary>
/// Editing on the map: the shape being changed is drawn with a square on each corner and a dot in the middle of each
/// edge. Dragging a corner moves it, dragging a middle dot adds a corner there, Option-click takes a corner away,
/// dragging the shape moves it, and Delete removes the corner picked (or the shape). New corners snap to the corners
/// and edges of the visible layers and to structure dots. In Set location, a structure's dot can be dragged. The
/// canvas only reports what the person did (<see cref="EditShapeChanged"/> and the others); the page keeps the edits.
/// </summary>
public sealed partial class MapCanvas
{
	/// <summary>How close (in pixels) a press has to be to a corner or a middle dot to grab it.</summary>
	private const double HandleHitRadius = 9;

	/// <summary>How close (in pixels) a corner has to come to another shape's corner or edge to snap to it.</summary>
	public const double SnapRadius = 10;

	private MemoryLayer _handles;
	private string _editLayer;
	private MapEditTool _editTool;
	private Feature _editFeature;
	private Geometry _editMetres;

	/// <summary>The same paths and handle indices on both maps, before any cuts made for storage.</summary>
	internal Geometry EditPaths { get; private set; }
	private VertexRef? _selectedVertex;
	private EditDrag _drag;

	/// <summary>A dot dragged to a new place whose move hasn't been answered yet (metres: from, to), drawn until then.</summary>
	private (double FromX, double FromY, double ToX, double ToY)? _pendingMove;

	/// <summary>The key of the layer being edited, or null when nothing is.</summary>
	public string EditLayer
	{
		get => _editLayer;
		set
		{
			if (_editLayer == value)
			{
				return;
			}
			_editLayer = value;
			_drag = null;
			_selectedVertex = null;
			ShowHandles();
		}
	}

	/// <summary>What clicks and drags do to the layer being edited.</summary>
	public MapEditTool EditTool
	{
		get => _editTool;
		set
		{
			_editTool = value;
			_drag = null;
			ShowHandles();
		}
	}

	/// <summary>The shape being changed (as it is now, in longitude and latitude), drawn with its corners; null for none.</summary>
	public Feature EditFeature
	{
		get => _editFeature;
		set
		{
			if (value == null || _editFeature?.Id != value.Id || !ReferenceEquals(_editFeature.Geometry, value.Geometry))
			{
				_selectedVertex = null;
			}
			if (_drag != null && _drag.Kind != DragKind.Marker && !ReferenceEquals(_editFeature, value))
			{
				_drag = null;
			}
			_editFeature = value;
			EditPaths = value?.Geometry == null || value.Geometry.IsEmpty ? null : MapDateLine.Continuous(value.Geometry);
			_editMetres = EditPaths == null ? null : BuiltFeatureLayer.ToMetres(EditPaths);
			ShowHandles();
		}
	}

	/// <summary>The corner picked on <see cref="EditFeature"/> (Delete takes it away), if any.</summary>
	public VertexRef? SelectedVertex => _selectedVertex;

	/// <summary>True: corners snap to nearby corners and edges of the visible layers and to structure dots.</summary>
	public bool Snap { get; set; } = true;

	/// <summary>True: structure dots can be dragged to a new place (Set location).</summary>
	public bool MarkersDraggable { get; set; }

	/// <summary>A shape of the layer being edited was clicked (null: a click away from every shape).</summary>
	public event Action<Feature> EditFeaturePicked;

	/// <summary>The shape being changed has a new shape (longitude and latitude), and what was done ("Move corner").</summary>
	public event Action<Geometry, string> EditShapeChanged;

	/// <summary>A point was clicked with Add points (longitude and latitude).</summary>
	public event Action<Geometry> EditPointAdded;

	/// <summary>Delete was pressed with a shape picked and no corner picked.</summary>
	public event Action EditDeleteRequested;

	/// <summary>A change the person tried can't be made; the reason in plain English.</summary>
	public event Action<string> EditRefused;

	/// <summary>A structure's dot was dragged to a new place.</summary>
	public event Action<Guid, LatLon> MarkerDragged;

	/// <summary>The engine layer for the corners, middle dots, snapping ring and dragged shapes, on top of everything.</summary>
	private MemoryLayer Handles
	{
		get
		{
			if (_handles == null)
			{
				_handles = new WrappedMemoryLayer("Editing") { Style = null };
				_handles.Attribution.Enabled = false;
			}
			return _handles;
		}
	}

	// ───────────── Clicks and keys ─────────────

	/// <summary>A click while editing: adds a point, or picks the shape under it (or none).</summary>
	private void EditClick(Point at)
	{
		if (_editTool == MapEditTool.AddPoint)
		{
			(double lat, double lon) = SnappedLatLon(at);
			EditPointAdded?.Invoke(GisSetup.Factory.CreatePoint(new Coordinate(lon, lat)));
			return;
		}
		if (_editTool != MapEditTool.Change)
		{
			return;
		}
		EditFeaturePicked?.Invoke(FeatureAt(at, _editLayer)?.Feature);
	}

	/// <summary>Delete takes away the picked corner (or the shape); Escape lets go of the shape. True when the key was used.</summary>
	private bool EditKey(Key key)
	{
		if (_editLayer == null || _sketchKind != MapSketch.None || _editTool != MapEditTool.Change || _editFeature == null)
		{
			return false;
		}
		switch (key)
		{
			case Key.Back or Key.Delete:
				if (_selectedVertex is VertexRef v)
				{
					DeleteCorner(v);
				}
				else
				{
					EditDeleteRequested?.Invoke();
				}
				return true;
			case Key.Escape:
				_selectedVertex = null;
				EditFeaturePicked?.Invoke(null);
				return true;
			default:
				return false;
		}
	}

	/// <summary>Takes a corner off the picked shape (the interactive map's Option-click and Delete use this too).</summary>
	internal void DeleteCorner(VertexRef v)
	{
		Geometry fewer = GeometryEdit.DeleteVertex(EditPaths, v);
		if (fewer == null)
		{
			EditRefused?.Invoke(FeatureLayer.KindOf(_editFeature.Geometry) == GeometryKind.Point
				? "A point has no corners to take away. Press Delete with no corner picked to remove it."
				: "A line needs at least two corners and an area three. To remove the whole shape, click away from the corners and press Delete.");
			return;
		}
		_selectedVertex = null;
		CommitCorners(fewer, "Delete corner");
	}

	/// <summary>Moves or inserts a corner using the position of the handle on the original path.</summary>
	internal void ChangeCorner(VertexRef at, Coordinate to, bool moving)
	{
		if (GeometryEdit.VertexAt(EditPaths, at) is not Coordinate corner)
		{
			return;
		}
		double start = corner.X;
		if (!moving)
		{
			(VertexRef _, Coordinate a, Coordinate b) = GeometryEdit.Edges(EditPaths).FirstOrDefault(e => e.From == at);
			if (a == null)
			{
				return;
			}
			start = (a.X + b.X) / 2;
		}
		// An existing wide edge is intentional. Only the handle's own gesture can cross the seam.
		if (Math.Abs(MapDateLine.Wrap(start) - to.X) > 180)
		{
			EditRefused?.Invoke("This corner would cross the date line. Move the whole shape to cross it.");
			return;
		}
		Coordinate local = new Coordinate(MapDateLine.Near(to.X, start), to.Y);
		Geometry changed = moving ? GeometryEdit.MoveVertex(EditPaths, at, local) : GeometryEdit.InsertVertex(EditPaths, at, local);
		CommitCorners(changed, moving ? "Move corner" : "Add corner");
	}

	private void CommitCorners(Geometry changed, string label)
	{
		if (!ReferenceEquals(EditPaths, _editFeature.Geometry))
		{
			try
			{
				changed = MapDateLine.Move(changed, 0, 0);
			}
			catch (Exception ex) when (ex is ArgumentException or TopologyException)
			{
				EditRefused?.Invoke("Couldn't change this corner. " + ex.Message);
				return;
			}
		}
		EditShapeChanged?.Invoke(changed, label);
	}

	// ───────────── Dragging ─────────────

	private enum DragKind
	{
		Corner,
		NewCorner,
		Shape,
		Marker,
	}

	/// <summary>A drag under way: what is dragged, where it started and the shape as it would be now (metres).</summary>
	private sealed class EditDrag
	{
		public DragKind Kind { get; init; }

		public VertexRef Vertex { get; init; }

		public Point Start { get; init; }

		public double StartX { get; init; }

		public double StartY { get; init; }

		/// <summary>The shape the drag changes (metres); for a new corner, with the corner already added.</summary>
		public Geometry Base { get; init; }

		/// <summary>The other corners of the shape, which a dragged corner may snap to (metres, and the same in longitude and latitude).</summary>
		public Geometry OwnCorners { get; init; }

		public Geometry OwnCornersLonLat { get; init; }

		/// <summary>Where the dragged corner is now in longitude and latitude (exactly the corner it snapped to, if any).</summary>
		public Coordinate LonLat { get; set; }

		public Guid Marker { get; init; }

		public bool Moved { get; set; }

		public Geometry Preview { get; set; }

		public double X { get; set; }

		public double Y { get; set; }

		public bool Snapped { get; set; }
	}

	/// <summary>Starts dragging a corner, a middle dot, the picked shape or (in Set location) a structure's dot. True when a drag started.</summary>
	private bool BeginEditDrag(Point at, KeyModifiers modifiers)
	{
		_drag = null;
		(double x, double y) = Viewport.ScreenToWorldXY(at.X, at.Y);
		if (MarkersDraggable && _editLayer == null && _sketchKind == MapSketch.None && MarkerAt(at) is Guid marker && _markerIndexById.TryGetValue(marker, out int i))
		{
			_drag = new EditDrag { Kind = DragKind.Marker, Marker = marker, Start = at, StartX = WebMercator.NearestX(_markerMetres[i].X, x), StartY = _markerMetres[i].Y };
			return true;
		}
		if (_editLayer == null || _editTool != MapEditTool.Change || _editMetres == null || _sketchKind != MapSketch.None)
		{
			return false;
		}
		// A corner: Option takes it away, otherwise it is dragged (or picked, if it isn't moved).
		if (CornerAt(at) is VertexRef corner)
		{
			if (modifiers.HasFlag(KeyModifiers.Alt))
			{
				DeleteCorner(corner);
				return true;
			}
			_drag = new EditDrag
			{
				Kind = DragKind.Corner,
				Vertex = corner,
				Start = at,
				StartX = x,
				StartY = y,
				Base = _editMetres,
				OwnCorners = OtherCorners(_editMetres, corner),
				OwnCornersLonLat = OtherCorners(EditPaths, corner),
			};
			return true;
		}
		// A middle dot: a new corner there, dragged.
		if (MiddleAt(at) is (VertexRef edge, Coordinate middle))
		{
			Geometry withCorner = GeometryEdit.InsertVertex(_editMetres, edge, middle);
			VertexRef added = new VertexRef(edge.Part, edge.Ring, edge.Index + 1);
			_drag = new EditDrag
			{
				Kind = DragKind.NewCorner,
				Vertex = added,
				Start = at,
				StartX = middle.X,
				StartY = middle.Y,
				Base = withCorner,
				OwnCorners = OtherCorners(withCorner, added),
				OwnCornersLonLat = OtherCorners(GeometryEdit.InsertVertex(EditPaths, edge, ToLonLat(middle.X, middle.Y)), added),
				Preview = withCorner,
				X = middle.X,
				Y = middle.Y,
				LonLat = ToLonLat(middle.X, middle.Y),
			};
			return true;
		}
		// The shape itself: moved as a whole.
		double reach = FeatureHitRadius * Viewport.Resolution;
		Envelope bounds = _editMetres.EnvelopeInternal;
		(int first, int last) = WebMercator.Worlds(x - reach, x + reach, bounds.MinX, bounds.MaxX);
		for (int world = first; world <= last; world++)
		{
			NetTopologySuite.Geometries.Point local = new NetTopologySuite.Geometries.Point(x - world * WebMercator.WorldWidth, y);
			if (NetTopologySuite.Operation.Distance.DistanceOp.Distance(_editMetres, local) <= reach)
			{
				_drag = new EditDrag { Kind = DragKind.Shape, Start = at, StartX = x, StartY = y, Base = _editMetres };
				return true;
			}
		}
		return false;
	}

	private void UpdateEditDrag(Point now)
	{
		EditDrag d = _drag;
		if (!d.Moved && Math.Abs(now.X - d.Start.X) < DragThreshold && Math.Abs(now.Y - d.Start.Y) < DragThreshold)
		{
			return;
		}
		d.Moved = true;
		(double x, double y) = Viewport.ScreenToWorldXY(now.X, now.Y);
		switch (d.Kind)
		{
			case DragKind.Corner or DragKind.NewCorner:
				(double sx, double sy, bool snapped, Coordinate lonLat) = SnapWorld(x, y, _editFeature.Id, d.OwnCorners, d.OwnCornersLonLat);
				d.X = sx;
				d.Y = sy;
				d.Snapped = snapped;
				d.LonLat = lonLat;
				double start = GeometryEdit.VertexAt(d.Base, d.Vertex).X;
				d.Preview = GeometryEdit.MoveVertex(d.Base, d.Vertex, new Coordinate(WebMercator.NearestX(sx, start), sy));
				break;
			case DragKind.Shape:
				d.Preview = GeometryEdit.Translate(d.Base, x - d.StartX, y - d.StartY);
				break;
			case DragKind.Marker:
				d.X = x;
				d.Y = y;
				break;
		}
		ShowHandles(redrawNow: false);
	}

	private void EndEditDrag(Point end)
	{
		EditDrag d = _drag;
		_drag = null;
		if (!d.Moved)
		{
			switch (d.Kind)
			{
				case DragKind.Corner:
					// A corner pressed and let go: it is picked, for Delete.
					_selectedVertex = d.Vertex;
					ShowHandles();
					return;
				case DragKind.NewCorner:
					// A middle dot clicked: a corner there.
					ChangeCorner(d.Vertex with { Index = d.Vertex.Index - 1 }, d.LonLat, moving: false);
					return;
				default:
					// A click on the shape or on a dot.
					ShowHandles();
					Click(end);
					return;
			}
		}
		switch (d.Kind)
		{
			case DragKind.Corner or DragKind.NewCorner:
				bool moving = d.Kind == DragKind.Corner;
				ChangeCorner(moving ? d.Vertex : d.Vertex with { Index = d.Vertex.Index - 1 }, d.LonLat, moving);
				// A successful drag still picks the moved/inserted corner for Delete. Re-check the
				// resulting handle so a refusal or a topology change cannot select a different one.
				if (GeometryEdit.VertexAt(EditPaths, d.Vertex) is Coordinate at
					&& Math.Abs(MapDateLine.Near(at.X, d.LonLat.X) - d.LonLat.X) < 1e-10 && at.Y == d.LonLat.Y)
				{
					_selectedVertex = d.Vertex;
				}
				break;
			case DragKind.Shape:
				(double x, double y) = Viewport.ScreenToWorldXY(end.X, end.Y);
				Geometry moved;
				try
				{
					moved = MapDateLine.Move(_editFeature.Geometry, (x - d.StartX) * 360 / WebMercator.WorldWidth, y - d.StartY);
				}
				catch (Exception ex) when (ex is ArgumentException or TopologyException)
				{
					EditRefused?.Invoke("Couldn't move this shape. " + ex.Message);
					break;
				}
				EditShapeChanged?.Invoke(moved, "Move shape");
				break;
			case DragKind.Marker:
				// The dot's new place stays drawn while the move is asked about.
				_pendingMove = (d.StartX, d.StartY, d.X, d.Y);
				ShowHandles();
				(double lon, double lat) = WebMercator.FromMetres(d.X, d.Y);
				MarkerDragged?.Invoke(d.Marker, new LatLon(lat, MapDateLine.Wrap(lon)));
				return;
		}
		ShowHandles();
	}

	/// <summary>Stops drawing a dot's new place (the move was answered).</summary>
	public void ClearPendingMove()
	{
		if (_pendingMove != null)
		{
			_pendingMove = null;
			ShowHandles();
		}
	}

	/// <summary>Drags something on the map from one point of the control to another (for tests: the same path as the mouse).</summary>
	public bool DragOnMap(Point from, Point to, KeyModifiers modifiers = KeyModifiers.None)
	{
		if (!BeginEditDrag(from, modifiers))
		{
			return false;
		}
		if (_drag == null)
		{
			// Option-click took a corner away.
			return true;
		}
		UpdateEditDrag(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2));
		UpdateEditDrag(to);
		EndEditDrag(to);
		return true;
	}

	// ───────────── Finding corners and middle dots ─────────────

	/// <summary>The corner of the picked shape within reach of a point of the control (the nearest), or null.</summary>
	public VertexRef? CornerAt(Point at)
	{
		if (_editMetres == null)
		{
			return null;
		}
		VertexRef? best = null;
		double bestDistSq = HandleHitRadius * HandleHitRadius;
		foreach ((VertexRef v, Coordinate c) in GeometryEdit.Vertices(_editMetres))
		{
			(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX(c.X, Viewport.CenterX), c.Y);
			double dx = sx - at.X;
			double dy = sy - at.Y;
			double dSq = dx * dx + dy * dy;
			if (dSq <= bestDistSq)
			{
				best = v;
				bestDistSq = dSq;
			}
		}
		return best;
	}

	/// <summary>The middle dot of an edge of the picked shape within reach of a point (the edge and the middle, in metres), or null.</summary>
	private (VertexRef Edge, Coordinate Middle)? MiddleAt(Point at)
	{
		if (_editMetres == null)
		{
			return null;
		}
		double maxDistSq = HandleHitRadius * HandleHitRadius;
		foreach ((VertexRef from, Coordinate a, Coordinate b) in GeometryEdit.Edges(_editMetres))
		{
			double mx = (a.X + b.X) / 2;
			double my = (a.Y + b.Y) / 2;
			(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX(mx, Viewport.CenterX), my);
			double dx = sx - at.X;
			double dy = sy - at.Y;
			if (dx * dx + dy * dy <= maxDistSq)
			{
				return (from, new Coordinate(mx, my));
			}
		}
		return null;
	}

	/// <summary>Where a corner of the picked shape (or a point of the control) is on the screen, for tests.</summary>
	public Point CornerOnScreen(VertexRef v)
	{
		Coordinate c = GeometryEdit.VertexAt(_editMetres, v);
		(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX(c.X, Viewport.CenterX), c.Y);
		return new Point(sx, sy);
	}

	/// <summary>Where the middle dot of the edge starting at a corner is on the screen, for tests.</summary>
	public Point MiddleOnScreen(VertexRef from)
	{
		(VertexRef _, Coordinate a, Coordinate b) = GeometryEdit.Edges(_editMetres).First(e => e.From == from);
		(double sx, double sy) = Viewport.WorldToScreenXY(WebMercator.NearestX((a.X + b.X) / 2, Viewport.CenterX), (a.Y + b.Y) / 2);
		return new Point(sx, sy);
	}

	/// <summary>A shape's corners but one, as points in the same order (in whatever units the shape is in).</summary>
	private static Geometry OtherCorners(Geometry shape, VertexRef except)
	{
		Coordinate[] others = GeometryEdit.Vertices(shape).Where(v => v.Ref != except).Select(v => v.At).ToArray();
		return others.Length == 0 ? null : BuiltFeatureLayer.PlanarFactory.CreateMultiPointFromCoords(others);
	}

	// ───────────── Snapping ─────────────

	/// <summary>The latitude and longitude under a point of the control, snapped when snapping is on.</summary>
	public (double Latitude, double Longitude) SnappedLatLon(Point at)
	{
		(double x, double y) = Viewport.ScreenToWorldXY(at.X, at.Y);
		(double _, double _, bool _, Coordinate lonLat) = SnapWorld(x, y, null, null, null);
		return (lonLat.Y, lonLat.X);
	}

	/// <summary>
	/// A position in longitude and latitude snapped the way a click is (for the interactive map, which sends positions
	/// rather than screen points). <paramref name="onPicked"/> leaves the picked shape's own outline out as a target but
	/// keeps its corners other than <paramref name="corner"/> (the one being moved; none: all of them stay targets).
	/// </summary>
	public (double Latitude, double Longitude, bool Snapped) SnapLatLon(double latitude, double longitude, bool onPicked = false, VertexRef? corner = null)
	{
		(double x, double y) = WebMercator.ToMetres(longitude, latitude);
		long? skip = null;
		Geometry own = null;
		Geometry ownLonLat = null;
		if (onPicked && _editFeature != null && _editMetres != null)
		{
			VertexRef except = corner ?? new VertexRef(-1, -1, -1);
			skip = _editFeature.Id;
			own = OtherCorners(_editMetres, except);
			ownLonLat = OtherCorners(EditPaths, except);
		}
		(double _, double _, bool snapped, Coordinate lonLat) = SnapWorld(x, y, skip, own, ownLonLat);
		return (lonLat.Y, lonLat.X, snapped);
	}

	/// <summary>
	/// A map position (metres) snapped to the nearest corner, else edge, of the visible layers' shapes and the structure
	/// dots within <see cref="SnapRadius"/> pixels; <paramref name="skip"/> leaves out the shape being changed (its
	/// other corners come in <paramref name="own"/>, and the same in longitude and latitude in <paramref name="ownLonLat"/>).
	/// The position comes back in metres (to draw) and in longitude and latitude: exactly the corner's own coordinate when
	/// it snapped to a corner, so shapes that share a corner really share it.
	/// </summary>
	private (double X, double Y, bool Snapped, Coordinate LonLat) SnapWorld(double x, double y, long? skip, Geometry own, Geometry ownLonLat)
	{
		if (!Snap)
		{
			return (x, y, false, ToLonLat(x, y));
		}
		double tolerance = SnapRadius * Viewport.Resolution;
		Envelope around = new Envelope(x - tolerance, x + tolerance, y - tolerance, y + tolerance);
		List<Geometry> candidates = new List<Geometry>();
		List<Geometry> lonLats = new List<Geometry>();
		// Query both banks, then compare all candidates in the gesture's world. Use actual
		// paths for split shapes so artificial closing edges and cut points never attract a snap.
		HashSet<Feature> seen = new HashSet<Feature>(ReferenceEqualityComparer.Instance);
		foreach ((Envelope box, double shift) in WorldQueries(around))
		{
			foreach (object layer in _layers)
			{
				if (layer is MapFeatureLayer spec && spec.Visible && _built.TryGetValue(spec.Key, out BuiltFeatureLayer built) && built.Layer.Enabled)
				{
					foreach ((Feature f, Geometry metres) in built.FeaturesNear(box))
					{
						if (!(spec.Key == _editLayer && skip == f.Id) && seen.Add(f))
						{
							Geometry source = MapDateLine.Continuous(f.Geometry);
							AddCopies(ReferenceEquals(source, f.Geometry) ? metres : BuiltFeatureLayer.ToMetres(source), source);
						}
					}
				}
			}
			foreach (int i in _markerIndex.Query(box))
			{
				candidates.Add(BuiltFeatureLayer.PlanarFactory.CreatePoint(new Coordinate(_markerMetres[i].X + shift, _markerMetres[i].Y)));
				lonLats.Add(GisSetup.Factory.CreatePoint(new Coordinate(_markers[i].Longitude, _markers[i].Latitude)));
			}
		}
		if (own != null)
		{
			AddCopies(own, ownLonLat);
		}

		void AddCopies(Geometry metres, Geometry original)
		{
			Envelope bounds = metres.EnvelopeInternal;
			(int first, int last) = WebMercator.Worlds(around.MinX, around.MaxX, bounds.MinX, bounds.MaxX);
			for (int world = first; world <= last; world++)
			{
				candidates.Add(world == 0 ? metres : GeometryEdit.Translate(metres, world * WebMercator.WorldWidth, 0));
				lonLats.Add(original);
			}
		}

		SnapResult r = Snapping.Snap(new Coordinate(x, y), candidates, tolerance);
		Coordinate lonLat = r.Kind == SnapKind.Vertex && r.VertexAt(lonLats[r.Candidate]) is Coordinate exact
			? new Coordinate(MapDateLine.Wrap(exact.X), exact.Y)
			: ToLonLat(r.At.X, r.At.Y);
		return (r.At.X, r.At.Y, r.Snapped, lonLat);
	}

	private static Coordinate ToLonLat(double x, double y)
	{
		(double lon, double lat) = WebMercator.FromMetres(x, y);
		return new Coordinate(MapDateLine.Wrap(lon), lat);
	}

	// ───────────── Drawing the handles ─────────────

	/// <summary>
	/// Draws the picked shape's outline, corners and middle dots, a shape or dot being dragged, and the snapping ring.
	/// <paramref name="redrawNow"/> redraws the map at once as well. A drag passes false: marking the handles changed
	/// already makes the engine redraw within a few milliseconds, and redrawing at once too drew the map two or three
	/// times for every move of the mouse.
	/// </summary>
	private MColor _handleAccent;
	private MColor _handleCard;
	private VectorStyle _movePathStyle;
	private SymbolStyle _moveDotStyle;
	private SymbolStyle _pointOutlineStyle;
	private VectorStyle _polyOutlineStyle;
	private VectorStyle _lineOutlineStyle;
	private SymbolStyle _middleHandleStyle;
	private SymbolStyle _plainCornerStyle;
	private SymbolStyle _pickedCornerStyle;
	private SymbolStyle _snapRingStyle;

	private void EnsureHandleStyles()
	{
		MColor accent = _theme.Accent;
		MColor card = _theme.DotOutline;
		if (_movePathStyle != null && Equals(_handleAccent, accent) && Equals(_handleCard, card))
		{
			return;
		}
		_handleAccent = accent;
		_handleCard = card;
		_movePathStyle = new VectorStyle { Line = new Pen(accent, 2) { PenStyle = PenStyle.Dash } };
		_moveDotStyle = new SymbolStyle
		{
			SymbolType = SymbolType.Ellipse,
			SymbolScale = (DotDiameter + 4) / SymbolStyle.DefaultWidth,
			Fill = new Brush(accent),
			Outline = new Pen(card, 2),
		};
		_pointOutlineStyle = new SymbolStyle { SymbolType = SymbolType.Ellipse, SymbolScale = 20 / SymbolStyle.DefaultWidth, Fill = null, Outline = new Pen(accent, 2.5) };
		_polyOutlineStyle = new VectorStyle
		{
			Fill = new Brush(new MColor(accent.R, accent.G, accent.B, 40)),
			Outline = new Pen(accent, 2),
			Line = new Pen(accent, 2.5),
		};
		_lineOutlineStyle = new VectorStyle
		{
			Fill = null,
			Outline = new Pen(accent, 2),
			Line = new Pen(accent, 2.5),
		};
		_middleHandleStyle = new SymbolStyle
		{
			SymbolType = SymbolType.Ellipse,
			SymbolScale = 7 / SymbolStyle.DefaultWidth,
			Fill = new Brush(new MColor(accent.R, accent.G, accent.B, 170)),
			Outline = new Pen(card, 1.5),
		};
		_plainCornerStyle = new SymbolStyle
		{
			SymbolType = SymbolType.Rectangle,
			SymbolScale = 9 / SymbolStyle.DefaultWidth,
			Fill = new Brush(card),
			Outline = new Pen(accent, 2),
		};
		_pickedCornerStyle = new SymbolStyle
		{
			SymbolType = SymbolType.Rectangle,
			SymbolScale = 11 / SymbolStyle.DefaultWidth,
			Fill = new Brush(accent),
			Outline = new Pen(card, 2),
		};
		_snapRingStyle = new SymbolStyle { SymbolType = SymbolType.Ellipse, SymbolScale = 18 / SymbolStyle.DefaultWidth, Fill = null, Outline = new Pen(accent, 2.5) };
	}

	private void ShowHandles(bool redrawNow = true)
	{
		if (_control == null)
		{
			return;
		}
		EnsureHandleStyles();
		List<Mapsui.IFeature> features = new List<Mapsui.IFeature>();
		(double FromX, double FromY, double ToX, double ToY)? move = _drag is { Kind: DragKind.Marker, Moved: true } marker
			? (marker.StartX, marker.StartY, marker.X, marker.Y)
			: _pendingMove;
		if (move is (double fromX, double fromY, double toX, double toY))
		{
			// The dot's way from where it was to where it is going.
			GeometryFeature path = new GeometryFeature(BuiltFeatureLayer.PlanarFactory.CreateLineString(new[] { new Coordinate(fromX, fromY), new Coordinate(toX, toY) }));
			path.Styles.Add(_movePathStyle);
			features.Add(path);
			PointFeature dot = new PointFeature(toX, toY);
			dot.Styles.Add(_moveDotStyle);
			features.Add(dot);
		}
		Geometry shape = _drag?.Preview ?? _editMetres;
		if (_editLayer != null && shape != null && _editTool == MapEditTool.Change)
		{
			GeometryKind kind = FeatureLayer.KindOf(shape);
			GeometryFeature outline = new GeometryFeature(shape);
			outline.Styles.Add(kind == GeometryKind.Point
				? _pointOutlineStyle
				: kind == GeometryKind.Polygon ? _polyOutlineStyle : _lineOutlineStyle);
			features.Add(outline);
			if (kind != GeometryKind.Point)
			{
				if (_drag == null)
				{
					foreach ((VertexRef _, Coordinate a, Coordinate b) in GeometryEdit.Edges(shape))
					{
						PointFeature middle = new PointFeature((a.X + b.X) / 2, (a.Y + b.Y) / 2);
						middle.Styles.Add(_middleHandleStyle);
						features.Add(middle);
					}
				}
				foreach ((VertexRef v, Coordinate c) in GeometryEdit.Vertices(shape))
				{
					bool picked = _selectedVertex == v || _drag != null && _drag.Kind is DragKind.Corner or DragKind.NewCorner && _drag.Vertex == v;
					PointFeature corner = new PointFeature(c.X, c.Y);
					corner.Styles.Add(picked ? _pickedCornerStyle : _plainCornerStyle);
					features.Add(corner);
				}
			}
		}
		if (_drag is { Snapped: true, Moved: true } snapping)
		{
			PointFeature ring = new PointFeature(snapping.X, snapping.Y);
			ring.Styles.Add(_snapRingStyle);
			features.Add(ring);
		}
		Handles.Features = features;
		Handles.DataHasChanged();
		if (redrawNow)
		{
			Refresh();
		}
	}
}
