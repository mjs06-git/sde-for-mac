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

/// <summary>
/// The Map page's map: tiles (a basemap and overlays such as FEMA's flood zones), layers of features, and a dot for
/// each structure on top. Drag to move, scroll or pinch to zoom, arrow keys and = / - from the keyboard. Command-drag
/// (or <see cref="Drag"/> set to Box) draws a selection box; <see cref="Sketch"/> turns clicks into the corners of a
/// line or polygon. It knows nothing about structures beyond the markers it is given, so the page decides what a
/// click means.
/// </summary>
/// <remarks>
/// This is the only class that holds the map engine's control (Mapsui's MapControl); with MapsuiLayers.cs,
/// MapLabels.cs and SdeTileSource.cs it is all the code that knows about Mapsui, so a new major version of the engine is
/// these files' problem. Clicks are handled here rather than by the engine (which waits 300 ms for a double click and
/// only hits a dot's own pixels): a click within 11 px of a dot hits it, found through an STRtree.
/// </remarks>
public sealed partial class MapCanvas : Panel, IDisposable
{
	public const double MinZoom = 2;
	public const double MaxZoom = 19;

	/// <summary>How close (in pixels) a click has to be to a dot to count as hitting it.</summary>
	private const double HitRadius = 11;

	/// <summary>How close (in pixels) a click has to be to a point or line of a layer.</summary>
	private const double FeatureHitRadius = 6;

	/// <summary>A structure dot's diameter in pixels.</summary>
	internal const double DotDiameter = 13;

	/// <summary>A press that moves less than this (pixels) is a click, not a drag.</summary>
	private const double DragThreshold = 5;

	/// <summary>How far an arrow key moves the map, in pixels.</summary>
	private const double KeyPanPixels = 80;

	private readonly Canvas _overlay = new Canvas { IsHitTestVisible = false };
	private readonly Rectangle _box = new Rectangle { StrokeThickness = 1.5, IsVisible = false };
	private readonly Polyline _sketchLine = new Polyline { StrokeThickness = 2.5, IsVisible = false };
	private readonly Avalonia.Controls.Shapes.Polygon _sketchArea = new Avalonia.Controls.Shapes.Polygon { StrokeThickness = 2.5, IsVisible = false };
	private readonly List<LatLon> _sketch = new List<LatLon>();
	private readonly Dispatcher _ui;
	private bool _sketchFinished;
	private readonly Dictionary<string, BuiltFeatureLayer> _built = new Dictionary<string, BuiltFeatureLayer>();
	private readonly Dictionary<string, (TileLayer Layer, SdeTileSource Source)> _overlays = new Dictionary<string, (TileLayer, SdeTileSource)>();
	private MapControl _control;
	private MapTheme _theme = new MapTheme();
	private TileLayer _basemapLayer;
	private SdeTileSource _basemapSource;
	private MemoryLayer _structures;
	private MemoryLayer _rings;
	private MemoryLayer _structureLabels;
	private STRtree<int> _markerIndex = new STRtree<int>();
	private (double X, double Y)[] _markerMetres = Array.Empty<(double, double)>();
	private readonly Dictionary<Guid, int> _markerIndexById = new Dictionary<Guid, int>();
	private IReadOnlyList<MapMarker> _markers = Array.Empty<MapMarker>();
	private MColor _ringAccent;
	private SymbolStyle _selectedRingStyle;
	private SymbolStyle _highlightRingStyle;
	private IReadOnlyList<object> _layers = Array.Empty<object>();
	private IReadOnlyCollection<Guid> _selectedMarkers = Array.Empty<Guid>();
	private IReadOnlyList<MapClusterMark> _clusters;
	private bool _markersHidden;
	private IReadOnlyList<MapRasterOverlay> _rasters = Array.Empty<MapRasterOverlay>();
	private readonly Dictionary<MapRasterOverlay, MemoryLayer> _rasterLayers = new Dictionary<MapRasterOverlay, MemoryLayer>(ReferenceEqualityComparer.Instance);
	private Point? _pressedAt;
	private bool _boxing;
	private bool _moved;
	private bool _disposed;

	static MapCanvas()
	{
		MapLabelRenderer.Register();
		MapClusterRenderer.Register();
		FocusableProperty.OverrideDefaultValue<MapCanvas>(true);
		ClipToBoundsProperty.OverrideDefaultValue<MapCanvas>(true);
		Mapsui.Logging.Logger.LogDelegate = (level, message, ex) =>
		{
			if (level <= Mapsui.Logging.LogLevel.Error && ex != null)
			{
				Services.AppLog.Write("Map: " + message, ex);
			}
		};
	}

	public MapCanvas()
	{
		_ui = Dispatcher.UIThread;
		_overlay.Children.Add(_sketchArea);
		_overlay.Children.Add(_sketchLine);
		_overlay.Children.Add(_box);
		CreateControl();
		AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
		AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
		AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
		ActualThemeVariantChanged += (_, _) => ApplyTheme();
	}

	// ───────────── Properties the page sets ─────────────

	/// <summary>Where tiles come from; null (or a basemap with no tiles) shows the plain background.</summary>
	public TileCache Tiles
	{
		get => _tiles;
		set
		{
			_tiles = value;
			ShowBasemap();
			ShowLayers(_layers);
		}
	}

	private TileCache _tiles;

	public Basemap Basemap
	{
		get => _basemap;
		set
		{
			_basemap = value ?? Basemaps.None;
			_tiles?.ResetFailures();
			ShowBasemap();
		}
	}

	private Basemap _basemap = Basemaps.None;

	public MapDrag Drag { get; set; } = MapDrag.Pan;

	/// <summary>What clicks draw; changing it starts a new shape.</summary>
	public MapSketch Sketch
	{
		get => _sketchKind;
		set
		{
			_sketchKind = value;
			ClearSketch();
		}
	}

	private MapSketch _sketchKind;

	/// <summary>The structure to ring (the one picked in the list beside the map), if any.</summary>
	public Guid? Highlighted
	{
		get => _highlighted;
		set
		{
			_highlighted = value;
			ShowRings();
		}
	}

	private Guid? _highlighted;

	/// <summary>The structures that are selected (ringed in the accent colour).</summary>
	public IReadOnlyCollection<Guid> SelectedMarkers
	{
		get => _selectedMarkers;
		set
		{
			_selectedMarkers = value ?? Array.Empty<Guid>();
			ShowRings();
		}
	}

	/// <summary>The structure dots, drawn in this order (the last on top).</summary>
	public IReadOnlyList<MapMarker> Markers
	{
		get => _markers;
		set
		{
			_markers = value ?? Array.Empty<MapMarker>();
			ShowMarkers(rebuildIndex: true);
		}
	}

	/// <summary>
	/// The structures as clusters (the Map page's "Show as Clusters"), or null to draw a dot for each marker. Clicking a
	/// cluster of more than one raises <see cref="ClusterClicked"/>; a cluster of one is its structure's own dot.
	/// </summary>
	public IReadOnlyList<MapClusterMark> Clusters
	{
		get => _clusters;
		set
		{
			if (value == null && _clusters == null)
			{
				return;   // still a dot each: nothing to redraw (the analysis sets this after every pan with a surface on)
			}
			_clusters = value;
			ShowMarkers(rebuildIndex: false);
		}
	}

	/// <summary>True to leave the structure dots out (under a heat map); clicks then don't hit them, boxes still select them.</summary>
	public bool MarkersHidden
	{
		get => _markersHidden;
		set
		{
			if (_markersHidden != value)
			{
				_markersHidden = value;
				ShowMarkers(rebuildIndex: false);
			}
		}
	}

	/// <summary>Pictures drawn over the page's layers and under the structures (the water surface, the heat map), bottom first.</summary>
	public IReadOnlyList<MapRasterOverlay> Rasters
	{
		get => _rasters;
		set
		{
			_rasters = value ?? Array.Empty<MapRasterOverlay>();
			foreach (MapRasterOverlay gone in _rasterLayers.Keys.Where(k => !_rasters.Contains(k)).ToList())
			{
				_rasterLayers[gone].Dispose();
				_rasterLayers.Remove(gone);
			}
			Arrange();
		}
	}

	/// <summary>How structure labels look (their text is each marker's Label); null for no labels.</summary>
	public Sde.Gis.Styles.LabelStyle MarkerLabels
	{
		get => _markerLabels;
		set
		{
			_markerLabels = value;
			ShowMarkers(rebuildIndex: false);
		}
	}

	private Sde.Gis.Styles.LabelStyle _markerLabels;

	/// <summary>
	/// The key of the layer that clicks and boxes select in (in Select mode); null selects structures. In other modes a
	/// click on a layer's feature reports it with <see cref="FeatureClicked"/>.
	/// </summary>
	public string SelectLayer { get; set; }

	/// <summary>The screen's pixel density (2 on a Retina screen), for sharper tiles.</summary>
	public double PixelDensity => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

	// ───────────── Where the map is ─────────────

	public double Zoom => WebMercator.ZoomOf(Viewport.Resolution);

	public double CenterLatitude => WebMercator.FromMetres(Viewport.CenterX, Viewport.CenterY).Latitude;

	public double CenterLongitude => WebMercator.FromMetres(Viewport.CenterX, Viewport.CenterY).Longitude;

	/// <summary>The map scale denominator at the centre (24000 for 1:24,000).</summary>
	public double Scale => WebMercator.Scale(Viewport.Resolution, CenterLatitude);

	/// <summary>The middle of the view in Web Mercator metres, and metres per pixel (for printing the same area).</summary>
	public (double X, double Y, double Resolution) ViewInMetres => (Viewport.CenterX, Viewport.CenterY, Viewport.Resolution);

	/// <summary>The area in view, in longitude and latitude.</summary>
	public MapExtent Extent
	{
		get
		{
			// Keep the longitude interval continuous across the edge of the world.
			(double x0, double y0) = Viewport.ScreenToWorldXY(0, Bounds.Height);
			(double x1, double y1) = Viewport.ScreenToWorldXY(Bounds.Width, 0);
			(double lon0, double lat0) = WebMercator.FromMetres(x0, Math.Clamp(y0, -WebMercator.HalfWorld, WebMercator.HalfWorld));
			(double lon1, double lat1) = WebMercator.FromMetres(x1, Math.Clamp(y1, -WebMercator.HalfWorld, WebMercator.HalfWorld));
			return new MapExtent(lon0, lat0, lon1, lat1);
		}
	}

	/// <summary>Where the map is: the engine's view, or the one kept while the page is closed.</summary>
	private Viewport Viewport => _control?.Map.Navigator.Viewport ?? _parked;

	private Viewport _parked = new Viewport(WebMercator.ToMetres(-96.0, 38.5).X, WebMercator.ToMetres(-96.0, 38.5).Y, WebMercator.Resolution(4), 0, 0, 0);

	/// <summary>The corners of the line or polygon being drawn.</summary>
	public IReadOnlyList<LatLon> SketchPoints => _sketch;

	// ───────────── Events ─────────────

	/// <summary>A dot was clicked. True when Command was held (adds to a selection).</summary>
	public event Action<Guid, bool> MarkerClicked;

	/// <summary>A feature of a layer was clicked: the layer's key, the feature, and whether Command was held.</summary>
	public event Action<string, Feature, bool> FeatureClicked;

	/// <summary>Empty map was clicked (not a drag): latitude and longitude of the spot.</summary>
	public event Action<double, double> MapClicked;

	/// <summary>A box was drawn: the dots inside it (maybe none). True when Command was held to draw it, which adds to the selection.</summary>
	public event Action<IReadOnlyList<Guid>, bool> AreaSelected;

	/// <summary>Right after <see cref="AreaSelected"/>: the corners of the box that was drawn (for "Save as Zone").</summary>
	public event Action<IReadOnlyList<LatLon>> AreaDrawn;

	/// <summary>A box was drawn while <see cref="SelectLayer"/> names a layer: that layer's key, the features in it, and Command.</summary>
	public event Action<string, IReadOnlyList<Feature>, bool> FeaturesSelected;

	/// <summary>A corner was added to (or taken from) the shape being drawn; true when the shape was finished.</summary>
	public event Action<IReadOnlyList<LatLon>, bool> SketchChanged;

	/// <summary>The map moved or zoomed.</summary>
	public event Action ViewChanged;

	/// <summary>A cluster of structures was clicked: the area its members cover.</summary>
	public event Action<MapExtent> ClusterClicked;

	// ───────────── View ─────────────

	public void SetView(double latitude, double longitude, double zoom)
	{
		(double x, double y) = WebMercator.ToMetres(longitude, latitude);
		Navigate(x, y, WebMercator.Resolution(Math.Clamp(zoom, MinZoom, MaxZoom)));
	}

	public void ZoomBy(double steps)
	{
		Viewport v = Viewport;
		Navigate(v.CenterX, v.CenterY, WebMercator.Resolution(Math.Clamp(Zoom + steps, MinZoom, MaxZoom)));
	}

	/// <summary>Moves the map at once (no animation). While the page is closed, the view is kept for when it opens again.</summary>
	private void Navigate(double x, double y, double resolution)
	{
		if (_control == null)
		{
			_parked = _parked with { CenterX = x, CenterY = y, Resolution = resolution };
			return;
		}
		_control.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), resolution, 0);
		// Redraw at once. A change of view already asks the engine for a full redraw (Mapsui's navigator does), so
		// Refresh's own request would only draw the map a second time.
		RedrawNow();
	}

	/// <summary>The margin, in pixels in all, that <see cref="FitToMarkers"/> leaves round the dots, clear of the page's floating controls.</summary>
	public const double FitMargin = 170;

	/// <summary>Shows every dot (or the whole country when there are none).</summary>
	public void FitToMarkers()
	{
		if (_markers.Count == 0 || Bounds.Width < 10 || Bounds.Height < 10)
		{
			SetView(38.5, -96.0, 4);
			return;
		}
		double minLon = double.PositiveInfinity, maxLon = double.NegativeInfinity;
		double minLat = double.PositiveInfinity, maxLat = double.NegativeInfinity;
		for (int i = 0; i < _markers.Count; i++)
		{
			MapMarker m = _markers[i];
			if (m.Longitude < minLon)
			{
				minLon = m.Longitude;
			}
			if (m.Longitude > maxLon)
			{
				maxLon = m.Longitude;
			}
			if (m.Latitude < minLat)
			{
				minLat = m.Latitude;
			}
			if (m.Latitude > maxLat)
			{
				maxLat = m.Latitude;
			}
		}
		// A wide margin: the page's floating controls sit in the corners and along the edges.
		FitTo(new MapExtent(minLon, minLat, maxLon, maxLat), 17, FitMargin);
	}

	/// <summary>Shows an area (with a margin of <paramref name="margin"/> pixels in all), no closer than <paramref name="maxZoom"/>.</summary>
	public void FitTo(MapExtent extent, double maxZoom = 18, double margin = 80)
	{
		if (Bounds.Width < 10 || Bounds.Height < 10)
		{
			return;
		}
		double minU = WebMercator.U(extent.MinLongitude);
		double maxU = WebMercator.U(extent.MaxLongitude);
		double minV = WebMercator.V(extent.MaxLatitude);
		double maxV = WebMercator.V(extent.MinLatitude);
		double spanU = Math.Max(maxU - minU, 1e-7);
		double spanV = Math.Max(maxV - minV, 1e-7);
		// Leave a margin so the outer dots aren't on the edge.
		double zoomU = Math.Log2(Math.Max(Bounds.Width - margin, 40) / (WebMercator.TileSize * spanU));
		double zoomV = Math.Log2(Math.Max(Bounds.Height - margin, 40) / (WebMercator.TileSize * spanV));
		double zoom = Math.Clamp(Math.Min(Math.Min(zoomU, zoomV), maxZoom), MinZoom, MaxZoom);
		SetView(WebMercator.Latitude((minV + maxV) / 2), MapDateLine.Wrap(extent.CenterLongitude), zoom);
	}

	/// <summary>Moves the map so the point is in view, without changing the zoom unless it is far out.</summary>
	public void CenterOn(double latitude, double longitude, double atLeastZoom = 15) =>
		SetView(latitude, longitude, Math.Max(Zoom, atLeastZoom));
	// ───────────── Layers ─────────────

	/// <summary>
	/// The layers to draw over the basemap, bottom first: <see cref="MapFeatureLayer"/> and <see cref="MapTileLayer"/>.
	/// Layers already drawn are kept when their revision hasn't changed.
	/// </summary>
	public void ShowLayers(IReadOnlyList<object> layers)
	{
		_layers = layers ?? Array.Empty<object>();
		if (_control == null)
		{
			return;
		}
		HashSet<string> keys = new HashSet<string>();
		foreach (object layer in _layers)
		{
			switch (layer)
			{
				case MapFeatureLayer spec:
					keys.Add(spec.Key);
					if (!_built.TryGetValue(spec.Key, out BuiltFeatureLayer built) || built.Spec.Revision != spec.Revision || !ReferenceEquals(built.Spec.Data, spec.Data))
					{
						built?.Dispose();
						built = BuiltFeatureLayer.Build(spec, _theme, (float)PixelDensity);
						_built[spec.Key] = built;
					}
					else
					{
						bool editsChanged = (spec.Edits?.Revision ?? 0) != built.EditRevision;
						if (editsChanged)
						{
							built.ShowEdits(spec.Edits);
						}
						if (editsChanged || built.Spec.SelectionRevision != spec.SelectionRevision || built.Spec.Visible != spec.Visible || !ReferenceEquals(built.Spec.Display, spec.Display))
						{
							built.ShowSelection(spec, _theme);
						}
					}
					built.Layer.Opacity = spec.Display?.ClampedOpacity ?? 1;
					break;
				case MapTileLayer tiles:
					keys.Add(tiles.Key);
					if (_tiles != null && (!_overlays.TryGetValue(tiles.Key, out (TileLayer Layer, SdeTileSource Source) o) || o.Source.Basemap != tiles.Source))
					{
						if (_overlays.TryGetValue(tiles.Key, out o))
						{
							DropTiles(o.Layer, o.Source);
						}
						SdeTileSource source = new SdeTileSource(tiles.Source, _tiles, PixelDensity > 1.5 ? 2 : 1);
						// Only the tiles of the zoom level shown: FEMA's map service draws each one on request.
						TileLayer layerOfTiles = new TileLayer(source, 50, 120, new MinimalDataFetchStrategy()) { Name = tiles.Source.Name };
						layerOfTiles.Attribution.Enabled = false;
						_overlays[tiles.Key] = (layerOfTiles, source);
					}
					if (_overlays.TryGetValue(tiles.Key, out o))
					{
						o.Layer.Opacity = tiles.Display?.ClampedOpacity ?? 1;
					}
					break;
			}
		}
		foreach (string gone in _built.Keys.Where(k => !keys.Contains(k)).ToList())
		{
			_built[gone].Dispose();
			_built.Remove(gone);
		}
		foreach (string gone in _overlays.Keys.Where(k => !keys.Contains(k)).ToList())
		{
			DropTiles(_overlays[gone].Layer, _overlays[gone].Source);
			_overlays.Remove(gone);
		}
		Arrange();
	}

	/// <summary>Puts the engine's layers in order: basemap, the page's layers, selection highlights, labels, structures.</summary>
	private void Arrange()
	{
		if (_control == null)
		{
			return;
		}
		List<ILayer> order = new List<ILayer>();
		if (_basemapLayer != null)
		{
			order.Add(_basemapLayer);
		}
		foreach (object layer in _layers)
		{
			if (layer is MapFeatureLayer spec && _built.TryGetValue(spec.Key, out BuiltFeatureLayer built))
			{
				// Mapsui's rasterizing tile schema covers only the canonical world. Use the vector
				// source at the seam, where wrapped copies of a large layer can also be visible.
				bool useSource = built.IsRasterized && AtWorldEdge;
				if (built.IsRasterized)
				{
					built.Source.Opacity = useSource ? built.Layer.Opacity : 1;
				}
				order.Add(useSource ? built.Source : built.Layer);
				order.Add(built.Edits);
			}
			else if (layer is MapTileLayer tiles && _overlays.TryGetValue(tiles.Key, out (TileLayer Layer, SdeTileSource Source) o))
			{
				order.Add(o.Layer);
			}
		}
		foreach (MapRasterOverlay raster in _rasters)
		{
			if (!_rasterLayers.TryGetValue(raster, out MemoryLayer drawn))
			{
				drawn = AnalysisLayers.Raster(raster);
				_rasterLayers[raster] = drawn;
			}
			order.Add(drawn);
		}
		foreach (object layer in _layers)
		{
			if (layer is MapFeatureLayer spec && _built.TryGetValue(spec.Key, out BuiltFeatureLayer built))
			{
				order.Add(built.Selection);
			}
		}
		foreach (object layer in _layers)
		{
			if (layer is MapFeatureLayer spec && _built.TryGetValue(spec.Key, out BuiltFeatureLayer built) && built.Labels != null)
			{
				order.Add(built.Labels);
			}
		}
		order.Add(_structures);
		order.Add(_rings);
		if (_structureLabels != null)
		{
			order.Add(_structureLabels);
		}
		order.Add(Handles);
		LayerCollection layers = _control.Map.Layers;
		if (!layers.SequenceEqual(order))
		{
			layers.ClearAllGroups();
			layers.Add(order.ToArray());
		}
		UpdateScaleVisibility();
		Refresh();
	}

	/// <summary>Turns each layer and its labels on or off for the current scale, and by their Visible setting.</summary>
	private void UpdateScaleVisibility()
	{
		if (_control == null)
		{
			return;
		}
		double scale = Scale;
		foreach (object layer in _layers)
		{
			if (layer is MapFeatureLayer spec && _built.TryGetValue(spec.Key, out BuiltFeatureLayer built))
			{
				bool on = spec.Visible && (spec.Display?.IsVisibleAt(scale) ?? true);
				built.Layer.Enabled = on;
				built.Source.Enabled = on;
				built.Selection.Enabled = on;
				built.Edits.Enabled = on;
				if (built.Labels != null)
				{
					built.Labels.Enabled = on && spec.Labels.IsVisibleAt(scale);
				}
			}
			else if (layer is MapTileLayer tiles && _overlays.TryGetValue(tiles.Key, out (TileLayer Layer, SdeTileSource Source) o))
			{
				o.Layer.Enabled = tiles.Visible && (tiles.Display?.IsVisibleAt(scale) ?? true);
			}
		}
		if (_structureLabels != null)
		{
			_structureLabels.Enabled = _markerLabels?.IsVisibleAt(scale) ?? false;
		}
	}

	private void ShowBasemap()
	{
		if (_control == null)
		{
			return;
		}
		if (_basemapLayer != null && _basemapSource?.Basemap == _basemap && _tiles != null)
		{
			return;
		}
		DropTiles(_basemapLayer, _basemapSource);
		_basemapLayer = null;
		_basemapSource = null;
		if (_tiles != null && _basemap.HasTiles)
		{
			_basemapSource = new SdeTileSource(_basemap, _tiles, PixelDensity > 1.5 ? 2 : 1);
			// The tiles of the zoom level shown and of one level up (shown while the sharp ones load), no more.
			_basemapLayer = new TileLayer(_basemapSource, 100, 200, new DataFetchStrategy(1)) { Name = _basemap.Name };
			_basemapLayer.Attribution.Enabled = false;
		}
		Arrange();
		_control.Map.RefreshData();
	}

	/// <summary>Throws away the tiles that couldn't be had and asks for them again.</summary>
	public void RetryTiles()
	{
		_basemapLayer?.ClearCache();
		foreach ((TileLayer layer, SdeTileSource _) in _overlays.Values)
		{
			layer.ClearCache();
		}
		_control?.Map.RefreshData();
		Refresh();
	}

	private void ShowMarkers(bool rebuildIndex = true)
	{
		if (_control == null)
		{
			return;
		}
		if (rebuildIndex || _markerMetres.Length != _markers.Count)
		{
			STRtree<int> index = new STRtree<int>();
			(double X, double Y)[] metres = new (double, double)[_markers.Count];
			_markerIndexById.Clear();
			for (int i = 0; i < _markers.Count; i++)
			{
				(double x, double y) = WebMercator.ToMetres(_markers[i].Longitude, _markers[i].Latitude);
				metres[i] = (x, y);
				index.Insert(new Envelope(x, x, y, y), i);
				_markerIndexById[_markers[i].Id] = i;
			}
			index.Build();
			_markerIndex = index;
			_markerMetres = metres;
		}
		// A dot each, clusters, or nothing under a heat map; labels only beside plain dots.
		List<IFeature> features = _markersHidden ? new List<IFeature>()
			: _clusters != null ? AnalysisLayers.Clusters(_clusters, _markers, _theme)
			: StructureDots.Dots(_markers, _markerMetres, _theme);
		List<IFeature> labels = _markerLabels == null || _markersHidden || _clusters != null
			? null
			: StructureDots.LabelPoints(_markers, _markerMetres);
		_structures ??= new WrappedMemoryLayer("Structures") { Style = null };
		_structures.Attribution.Enabled = false;
		_structures.Features = features;
		_structures.DataHasChanged();
		_structureLabels?.Dispose();
		_structureLabels = labels == null || labels.Count == 0 ? null : StructureDots.LabelLayer(labels, _markerLabels, _theme);
		ShowRings(refresh: false);
		Arrange();
	}

	private void ShowRings(bool refresh = true)
	{
		if (_control == null)
		{
			return;
		}
		if (_selectedRingStyle == null || !Equals(_ringAccent, _theme.Accent))
		{
			_ringAccent = _theme.Accent;
			_selectedRingStyle = new SymbolStyle
			{
				SymbolType = SymbolType.Ellipse,
				SymbolScale = (DotDiameter + 7) / SymbolStyle.DefaultWidth,
				Fill = null,
				Outline = new Pen(_ringAccent, 2.5),
			};
			_highlightRingStyle = new SymbolStyle
			{
				SymbolType = SymbolType.Ellipse,
				SymbolScale = (DotDiameter + 12) / SymbolStyle.DefaultWidth,
				Fill = null,
				Outline = new Pen(_ringAccent, 3),
			};
		}
		List<IFeature> rings = new List<IFeature>(_selectedMarkers.Count + (_highlighted != null ? 1 : 0));
		if (_highlighted is Guid hi && _markerIndexById.TryGetValue(hi, out int hiIndex))
		{
			PointFeature f = new PointFeature(_markerMetres[hiIndex].X, _markerMetres[hiIndex].Y);
			f.Styles.Add(_highlightRingStyle);
			rings.Add(f);
		}
		foreach (Guid id in _selectedMarkers)
		{
			if (_highlighted == id)
			{
				continue;
			}
			if (_markerIndexById.TryGetValue(id, out int idx))
			{
				PointFeature f = new PointFeature(_markerMetres[idx].X, _markerMetres[idx].Y);
				f.Styles.Add(_selectedRingStyle);
				rings.Add(f);
			}
		}
		_rings ??= new WrappedMemoryLayer("Selected structures") { Style = null };
		_rings.Attribution.Enabled = false;
		_rings.Features = rings;
		_rings.DataHasChanged();
		if (refresh)
		{
			Refresh();
		}
	}

	// ───────────── Theme ─────────────

	private void ApplyTheme()
	{
		MapTheme nextTheme = new MapTheme
		{
			Background = ToEngine(Background ?? Resource("SubtleBg"), new MColor(242, 244, 246)),
			DotOutline = ToEngine(Resource("CardBg"), MColor.White),
			Accent = ToEngine(Resource("Accent"), new MColor(30, 90, 168)),
			Text = ToEngine(Resource("TextPrimary"), new MColor(22, 25, 29)),
			Halo = ToEngine(Resource("CardBg"), MColor.White),
		};
		bool sameTheme = nextTheme.Equals(_theme);
		_theme = nextTheme;
		IBrush accent = Resource("Accent") ?? Brushes.DodgerBlue;
		Avalonia.Media.Color a = accent is ISolidColorBrush s ? s.Color : MapColors.MissingAccent;
		_box.Stroke = accent;
		_box.Fill = new SolidColorBrush(MapColors.WithAlpha(a, 50));
		_sketchLine.Stroke = accent;
		_sketchArea.Stroke = accent;
		_sketchArea.Fill = new SolidColorBrush(MapColors.WithAlpha(a, 45));
		if (_control == null)
		{
			return;
		}
		if (sameTheme && _structures != null)
		{
			return;
		}
		_control.Map.BackColor = _theme.Background;
		// Every style that came from the theme is made again in the new colours.
		foreach (BuiltFeatureLayer built in _built.Values)
		{
			built.ShowSelection(built.Spec, _theme);
		}
		ShowMarkers(rebuildIndex: _structures == null);
		ShowHandles();
	}

	private IBrush Resource(string key) =>
		this.TryFindResource(key, ActualThemeVariant, out object r) && r is IBrush b ? b : null;

	internal static MColor ToEngine(IBrush brush, MColor fallback) =>
		brush is ISolidColorBrush s ? new MColor(s.Color.R, s.Color.G, s.Color.B, (int)Math.Round(s.Color.A * s.Opacity)) : fallback;

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == Panel.BackgroundProperty)
		{
			ApplyTheme();
		}
	}

	// ───────────── The engine's control ─────────────

	/// <summary>Makes the engine's control (again, if the page closed and came back).</summary>
	private void CreateControl()
	{
		_control = new MapControl { Focusable = false, UseFling = false };
		RedrawLoopShared = ShareRedrawLoop(_control);
		AutomationProperties.SetAccessibilityView(_control, AccessibilityView.Raw);
		Map map = _control.Map;
		map.CRS = "EPSG:3857";
		// No debug overlays (the engine's logging and performance widgets), no per-layer attribution widgets.
		map.Widgets.Clear();
		map.Navigator.RotationLock = true;
		map.Navigator.OverrideZoomBounds = new MMinMax(WebMercator.Resolution(MaxZoom), WebMercator.Resolution(MinZoom));
		map.Navigator.OverridePanBounds = new MRect(-WebMercator.HalfWorld, -WebMercator.HalfWorld, WebMercator.HalfWorld, WebMercator.HalfWorld);
		map.Navigator.MouseWheelAnimation.UseContinuousMouseWheelZoom = true;
		map.Navigator.MouseWheelAnimation.ContinuousMouseWheelZoomStepSize = 0.35;
		map.Navigator.ViewportChanged += OnViewportChanged;
		map.Navigator.CenterOnAndZoomTo(new MPoint(_parked.CenterX, _parked.CenterY), _parked.Resolution, 0);
		Children.Insert(0, _control);
		if (!Children.Contains(_overlay))
		{
			Children.Add(_overlay);
		}
		_disposed = false;
		_basemapLayer = null;
		_basemapSource = null;
		_structures = null;
		_rings = null;
		_structureLabels = null;
		_handles = null;
		ApplyTheme();
		ShowBasemap();
		ShowLayers(_layers);
	}

	private bool AtWorldEdge => Math.Abs(Viewport.CenterX) + (Viewport.Width / 2 + 64) * Viewport.Resolution >= WebMercator.HalfWorld;

	private void OnViewportChanged(object sender, EventArgs e)
	{
		if (!_ui.CheckAccess())
		{
			// The dispatcher this control was made on: a pool thread must not ask for "the" UI dispatcher (see UnhookRedrawLoop).
			_ui.Post(() => OnViewportChanged(sender, e));
			return;
		}
		if (_control != null && _built.Values.Any(b => b.IsRasterized && _control.Map.Layers.Contains(b.Source) != AtWorldEdge))
		{
			Arrange();
		}
		UpdateScaleVisibility();
		DrawSketch();
		ViewChanged?.Invoke();
	}

	/// <summary>Redraws now (the engine also redraws by itself when tiles arrive).</summary>
	private void Refresh()
	{
		_control?.RefreshGraphics();
		RedrawNow();
	}

	/// <summary>Fetches what the current view needs (tiles, rasterized layers) and waits for it, for tests and printing.</summary>
	public async Task LoadAsync()
	{
		if (_control != null)
		{
			await _control.Map.RefreshDataAsync();
			Refresh();
		}
	}

	/// <summary>The engine's own tile counts, for tests: the basemap source (null without one).</summary>
	internal SdeTileSource BasemapSource => _basemapSource;

	/// <summary>An overlay's tile source by layer key (for tests).</summary>
	internal SdeTileSource OverlaySource(string key) => _overlays.TryGetValue(key, out (TileLayer Layer, SdeTileSource Source) o) ? o.Source : null;

	/// <summary>True when a feature layer is drawn as raster tiles (for tests).</summary>
	internal bool IsRasterized(string key) => _built.TryGetValue(key, out BuiltFeatureLayer b) && b.IsRasterized;

	/// <summary>True when a picture with this key is among the engine's layers now (for tests).</summary>
	internal bool HasRaster(string key) => _control != null && _rasters.Any(r => r.Key == key && _rasterLayers.TryGetValue(r, out MemoryLayer l) && _control.Map.Layers.Contains(l));

	/// <summary>How many cluster circles (of more than one structure) the engine draws now (for tests).</summary>
	internal int DrawnClusterCount => _structures?.Features.Count(f => f.Styles.Any(st => st is MapClusterStyle)) ?? 0;

	/// <summary>The engine's map, for the performance test.</summary>
	internal Map EngineMap => _control?.Map;

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		if (_disposed)
		{
			CreateControl();
		}
		ApplyTheme();
	}

	/// <summary>Stops the engine (its redraw loop, tile downloads and layers). The page calls this when it closes.</summary>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		if (_control != null)
		{
			_parked = _control.Map.Navigator.Viewport;
			_control.Map.Navigator.ViewportChanged -= OnViewportChanged;
			Children.Remove(_control);
			RedrawLoopUnhooked = UnhookRedrawLoop(_control);
			_control.Dispose();
			_control = null;
		}
		foreach (BuiltFeatureLayer built in _built.Values)
		{
			built.Dispose();
		}
		_built.Clear();
		foreach ((TileLayer layer, SdeTileSource source) in _overlays.Values)
		{
			DropTiles(layer, source);
		}
		_overlays.Clear();
		foreach (MemoryLayer raster in _rasterLayers.Values)
		{
			raster.Dispose();
		}
		_rasterLayers.Clear();
		DropTiles(_basemapLayer, _basemapSource);
		_basemapLayer = null;
		_basemapSource = null;
	}

	/// <summary>Stops a layer of tiles that is going away, and its downloads.</summary>
	private static void DropTiles(TileLayer layer, SdeTileSource source)
	{
		// The source first, so no new download starts for it.
		source?.Dispose();
		// ClearCache, not layer.Dispose(): a download already under way still adds its tile to the layer's MemoryCache,
		// and BruTile 6 walks that cache in Dispose without its lock ("Collection was modified"). Clear takes the lock,
		// and the layer holds nothing else to free (its HttpClient is never used, the source being local).
		layer?.ClearCache();
	}

	/// <summary>True once <see cref="Dispose"/> has run (and until the page shows the map again).</summary>
	public bool IsDisposed => _disposed;

	/// <summary>True when the engine's redraw loop asks this map for its redraws (see <see cref="ShareRedrawLoop"/>).</summary>
	internal bool RedrawLoopShared { get; private set; }

	/// <summary>
	/// Mapsui 5.1's redraw loop (its RenderController) runs on a pool thread and asks the control to redraw whenever
	/// something has changed since its last request. A change of view, a click or a finished edit also redraws at once,
	/// so the loop's request often arrives after the map has already begun drawing the change, and would only draw the
	/// same picture again: two draws for every move. This takes over the loop's callback. A request is skipped when a
	/// draw has begun since it was made (the engine stamps the start of every draw, so a new stamp means a newer draw,
	/// which shows every change up to the request); otherwise the map redraws. It also posts to the dispatcher this map
	/// was made on rather than "the" UI dispatcher (see <see cref="UnhookRedrawLoop"/>). Returns false if a later Mapsui
	/// renames the fields; the engine's own callback then stays, and MapEngineTests fails, so an upgrade can't drop this
	/// quietly.
	/// </summary>
	private static Func<object, int> _drawStartGetter;
	private static Type _drawStartGetterType;

	private bool ShareRedrawLoop(MapControl control)
	{
		FieldInfo controllerField = typeof(MapControl).GetField("_renderController", BindingFlags.Instance | BindingFlags.NonPublic);
		object controller = controllerField?.GetValue(control);
		FieldInfo callback = controller?.GetType().GetField("_invalidateCanvas", BindingFlags.Instance | BindingFlags.NonPublic);
		FieldInfo drawStarted = controller?.GetType().GetField("_timestampStartDraw", BindingFlags.Instance | BindingFlags.NonPublic);
		if (callback == null || callback.FieldType != typeof(Action) || drawStarted == null || drawStarted.FieldType != typeof(int))
		{
			_lastDrawStart = null;
			return false;
		}
		Func<object, int> readStamp = _drawStartGetter;
		if (readStamp == null || _drawStartGetterType != controller.GetType())
		{
			ParameterExpression param = Expression.Parameter(typeof(object), "c");
			readStamp = Expression.Lambda<Func<object, int>>(
				Expression.Field(Expression.Convert(param, controller.GetType()), drawStarted),
				param).Compile();
			_drawStartGetter = readStamp;
			_drawStartGetterType = controller.GetType();
		}
		_lastDrawStart = () => readStamp(controller);
		callback.SetValue(controller, (Action)(() =>
		{
			// The stamp of the last draw to begin before this request (it may still be drawing).
			int askedAfter = readStamp(controller);
			_ui.Post(() =>
			{
				if (_control != control)
				{
					return;
				}
				int now = readStamp(controller);
				// A draw has begun since the request, or one this map asked for has yet to begin (it will begin after
				// the request): either shows every change up to the request.
				if (now != askedAfter || (_redrawPending && now == _redrawAskedAfter))
				{
					return;
				}
				control.InvalidateVisual();
			});
		}));
		return true;
	}

	/// <summary>Reads the stamp of the last draw the engine began (null when <see cref="ShareRedrawLoop"/> could not hook in).</summary>
	private Func<int> _lastDrawStart;

	/// <summary>True after <see cref="RedrawNow"/> until a draw begins: the stamp of the last draw before it is <see cref="_redrawAskedAfter"/>.</summary>
	private bool _redrawPending;

	private int _redrawAskedAfter;

	/// <summary>Redraws the map on the next frame, and lets <see cref="ShareRedrawLoop"/> skip the engine's own request for it.</summary>
	private void RedrawNow()
	{
		if (_control == null)
		{
			return;
		}
		if (_lastDrawStart != null)
		{
			_redrawAskedAfter = _lastDrawStart();
			_redrawPending = true;
		}
		_control.InvalidateVisual();
	}

	/// <summary>True when the last <see cref="Dispose"/> could unhook the engine's redraw loop (see <see cref="UnhookRedrawLoop"/>).</summary>
	internal bool RedrawLoopUnhooked { get; private set; }

	/// <summary>
	/// Mapsui 5.1's redraw loop (its RenderController) asks the control for one more redraw after the control is
	/// disposed, from a pool thread, and that reaches for Avalonia's UI dispatcher after the page has gone. In the app
	/// this is harmless. In the headless tests it can land after a test has ended and claim the next test's dispatcher
	/// for the wrong thread. So the loop's redraw callback is unhooked before the control is disposed. Returns false if a
	/// later Mapsui renames the fields; MapEngineTests then fails, so an upgrade can't drop this quietly.
	/// </summary>
	internal static bool UnhookRedrawLoop(MapControl control)
	{
		FieldInfo controllerField = typeof(MapControl).GetField("_renderController", BindingFlags.Instance | BindingFlags.NonPublic);
		object controller = controllerField?.GetValue(control);
		FieldInfo callback = controller?.GetType().GetField("_invalidateCanvas", BindingFlags.Instance | BindingFlags.NonPublic);
		if (callback == null || callback.FieldType != typeof(Action))
		{
			return false;
		}
		callback.SetValue(controller, null);
		return true;
	}
}
