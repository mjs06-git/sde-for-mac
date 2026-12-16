using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Sde.App.Controls;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.Core.Assessments;
using Sde.Gis.Features;

namespace Sde.App.Views;

/// <summary>
/// Option B hybrid map bridge: hosts MapLibre GL JS inside a native macOS <c>WKWebView</c> (<see cref="MacWebView"/>)
/// backed by a loopback-only <see cref="MapWebServer"/>, while keeping <see cref="MapCanvas"/> available for Classic
/// mode, headless tests, vertex editing, and off-screen 200-DPI PDF printing.
/// </summary>
public partial class MapView
{
	private static readonly JsonSerializerOptions WebJson = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
	};

	private MapWebServer _webServer;
	private Task _webServerTask;
	private int _webGeneration;
	private bool _webSupported;
	private bool _preferWebMap = true;
	private bool _webJsReady;
	private bool _restoreWebViewport;
	private bool _webPushQueued;
	private int _rasterRevision;
	private List<(string Key, byte[] Png)> _lastRasterRefs = new();
	private int _openFlyouts;
	private MainWindow _hostWindow;
	private MainViewModel _hostMain;
	private Bitmap _backdropBitmap;
	private bool _snapshotInFlight;

	/// <summary>
	/// True when the native MapLibre WKWebView should be active on screen (real macOS window, user hasn't switched
	/// back to Classic Mapsui). Edit mode runs on it too; the hidden MapCanvas does the snapping.
	/// </summary>
	private bool IsWebMapActive => _webSupported && _preferWebMap;

	private void InitWebMapHooks()
	{
		WebMap.EnableScriptMessages = true;
		WebMap.MessageReceived += OnWebMessage;
		WebMap.LoadFailed += why => FallBackToClassic(why);
		AttachedToVisualTree += OnMapAttachedToVisualTree;
		if (BookmarksButton.Flyout is FlyoutBase bf)
		{
			bf.Opened += OnToolbarFlyoutOpened;
			bf.Closed += OnToolbarFlyoutClosed;
		}
		if (ZonesButton.Flyout is FlyoutBase zf)
		{
			zf.Opened += OnToolbarFlyoutOpened;
			zf.Closed += OnToolbarFlyoutClosed;
		}
		if (MoreButton.Flyout is FlyoutBase mf)
		{
			mf.Opened += OnToolbarFlyoutOpened;
			mf.Closed += OnToolbarFlyoutClosed;
		}
	}

	private void OnMapAttachedToVisualTree(object sender, VisualTreeAttachmentEventArgs e)
	{
		TopLevel top = TopLevel.GetTopLevel(this);
		_webSupported = MacWebView.IsSupportedFor(top);
		MapEngineItem.IsVisible = _webSupported;
		if (!_webSupported)
		{
			return;
		}

		// Each visit starts from the saved choice, so a map that fell back after a failure gets another try.
		_preferWebMap = !(_vm?.UseClassicMap ?? false);
		AttachAirspaceWatchers(top as MainWindow);
		UpdateWebMapModeVisuals();
		if (IsWebMapActive)
		{
			_ = EnsureWebServerAndLoadAsync();
		}
	}

	private void OnToggleMapEngine(object sender, RoutedEventArgs e)
	{
		if (!_webSupported)
		{
			return;
		}
		_preferWebMap = !_preferWebMap;
		if (_vm != null)
		{
			_vm.UseClassicMap = !_preferWebMap;
		}
		UpdateWebMapModeVisuals();
		if (IsWebMapActive)
		{
			_restoreWebViewport = true;
			_ = EnsureWebServerAndLoadAsync();
			QueueWebPush();
		}
		else if (!_preferWebMap)
		{
			// Classic chosen: free the web page, its GPU memory and the loopback server rather than keep them idle.
			StopWebServer();
			OnViewChanged();
		}
	}

	/// <summary>
	/// The interactive map can't be shown (<paramref name="why"/> finishes "The interactive map stopped because…"):
	/// switch to the Classic map for this visit and say so. The saved choice is kept, so the next visit tries again.
	/// </summary>
	private void FallBackToClassic(string why, Exception ex = null)
	{
		if (!_preferWebMap)
		{
			return;
		}
		Services.AppLog.Write($"Interactive map stopped because {why}; showing the Classic map", ex);
		_preferWebMap = false;
		StopWebServer();
		UpdateWebMapModeVisuals();
		OnViewChanged();
		_hostWindow?.Notify(
			"Showing the Classic Map",
			$"The interactive map stopped because {why}. To try it again, choose More ▸ Interactive Map.",
			isError: true);
	}

	private void UpdateWebMapModeVisuals()
	{
		bool active = IsWebMapActive;
		MapEngineItem.Icon = _preferWebMap ? new Icon { Kind = "Check", Size = 12 } : null;
		WebMap.IsVisible = active;
		ClassicMapFloats.IsVisible = !active;
		ClassicAttributionHost.IsVisible = !active;
		if (!active)
		{
			WebMapBackdrop.IsVisible = false;
			WebMap.SetNativeHidden(true);
		}
		else
		{
			UpdateAirspaceOcclusion();
			QueueWebPush();
		}
	}

	private Task EnsureWebServerAndLoadAsync()
	{
		if (_webServer != null)
		{
			_webServer.Tiles = _vm?.Tiles;
			return Task.CompletedTask;
		}
		_webServerTask ??= StartWebServerCoreAsync();
		return _webServerTask;
	}

	private async Task StartWebServerCoreAsync()
	{
		int generation = _webGeneration;
		try
		{
			MapWebServer server = await MapWebServer.StartAsync();
			// Stopped (engine switched off, page closed) while the server was starting: this one is no longer wanted.
			if (generation != _webGeneration || (_vm == null && !IsLoaded))
			{
				await server.DisposeAsync();
				return;
			}
			_webServer = server;
			_webServer.Tiles = _vm?.Tiles;
			WebMap.AllowedUrl = new Uri(_webServer.EntryUrl);
			// No load timeout: WebKit pauses drawing in a window behind others, so a slow "ready" isn't a broken map.
			WebMap.Navigate(_webServer.EntryUrl);
		}
		catch (Exception ex)
		{
			FallBackToClassic("its local server couldn't start", ex);
		}
		finally
		{
			if (_webServer == null && generation == _webGeneration)
			{
				_webServerTask = null;
			}
		}
	}

	private void ShutdownWebMap()
	{
		DetachAirspaceWatchers();
		StopWebServer();
	}

	/// <summary>Unloads the page and disposes the loopback server; <see cref="EnsureWebServerAndLoadAsync"/> starts both afresh.</summary>
	private void StopWebServer()
	{
		_webGeneration++;
		_webJsReady = false;
		_snapshotInFlight = false;
		_webServerTask = null;
		_lastRasterRefs.Clear();
		WebMapBackdrop.Source = null;
		_backdropBitmap?.Dispose();
		_backdropBitmap = null;
		WebMap.AllowedUrl = null;
		WebMap.Navigate("about:blank");
		MapWebServer server = _webServer;
		_webServer = null;
		if (server != null)
		{
			_ = server.DisposeAsync();
		}
	}

	// ───────────── Airspace handling (hiding WKWebView cleanly behind Avalonia modals/flyouts) ─────────────

	private void AttachAirspaceWatchers(MainWindow window)
	{
		DetachAirspaceWatchers();
		_hostWindow = window;
		if (_hostWindow == null)
		{
			return;
		}
		_hostMain = _hostWindow.DataContext as MainViewModel;
		if (_hostMain != null)
		{
			_hostMain.Sheets.PropertyChanged += OnOverlayStateChanged;
			_hostMain.Palette.PropertyChanged += OnOverlayStateChanged;
			_hostMain.Jobs.PropertyChanged += OnOverlayStateChanged;
		}
		_hostWindow.Toasts.Items.CollectionChanged += OnToastsChanged;
		_hostWindow.DropOverlayView.PropertyChanged += OnDropOverlayPropertyChanged;
		Services.HighContrast.Changed += QueueWebPush;
		if (_hostWindow.FindControl<DropDownButton>("NewButton")?.Flyout is FlyoutBase nf)
		{
			nf.Opened += OnToolbarFlyoutOpened;
			nf.Closed += OnToolbarFlyoutClosed;
		}
	}

	private void DetachAirspaceWatchers()
	{
		Services.HighContrast.Changed -= QueueWebPush;
		if (_hostMain != null)
		{
			_hostMain.Sheets.PropertyChanged -= OnOverlayStateChanged;
			_hostMain.Palette.PropertyChanged -= OnOverlayStateChanged;
			_hostMain.Jobs.PropertyChanged -= OnOverlayStateChanged;
			_hostMain = null;
		}
		if (_hostWindow != null)
		{
			_hostWindow.Toasts.Items.CollectionChanged -= OnToastsChanged;
			_hostWindow.DropOverlayView.PropertyChanged -= OnDropOverlayPropertyChanged;
			if (_hostWindow.FindControl<DropDownButton>("NewButton")?.Flyout is FlyoutBase nf)
			{
				nf.Opened -= OnToolbarFlyoutOpened;
				nf.Closed -= OnToolbarFlyoutClosed;
			}
			_hostWindow = null;
		}
		_openFlyouts = 0;
	}

	private void OnOverlayStateChanged(object sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(Services.SheetHost.HasSheet) or nameof(ViewModels.Shell.CommandPaletteViewModel.IsOpen) or nameof(Services.JobRunner.IsBusy))
		{
			UpdateAirspaceOcclusion();
		}
	}

	private void OnToastsChanged(object sender, NotifyCollectionChangedEventArgs e) => UpdateAirspaceOcclusion();

	private void OnDropOverlayPropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property == IsVisibleProperty)
		{
			UpdateAirspaceOcclusion();
		}
	}

	private void OnToolbarFlyoutOpened(object sender, EventArgs e)
	{
		_openFlyouts++;
		UpdateAirspaceOcclusion();
	}

	private void OnToolbarFlyoutClosed(object sender, EventArgs e)
	{
		_openFlyouts = Math.Max(0, _openFlyouts - 1);
		UpdateAirspaceOcclusion();
	}

	private void UpdateAirspaceOcclusion()
	{
		if (!IsWebMapActive)
		{
			return;
		}
		bool occluded = _openFlyouts > 0
			|| (_hostMain?.Sheets.HasSheet ?? false)
			|| (_hostMain?.Palette.IsOpen ?? false)
			|| (_hostMain?.Jobs.IsBusy ?? false)
			|| (_hostWindow?.Toasts.Items.Count ?? 0) > 0
			|| (_hostWindow?.DropOverlayView.IsVisible ?? false);

		WebMap.SetNativeHidden(occluded);
		WebMapBackdrop.IsVisible = occluded && _backdropBitmap != null;
	}

	private void RequestSnapshot()
	{
		if (!IsWebMapActive || !_webJsReady || _snapshotInFlight)
		{
			return;
		}
		_snapshotInFlight = true;
		WebMap.ExecuteScript("window.sdeMap && window.sdeMap.captureSnapshot();");
	}

	// ───────────── C# → JS State Sync ─────────────

	/// <summary>How many times a push to the interactive map was asked for, web map or not (for tests).</summary>
	internal int WebPushRequests { get; private set; }

	private void QueueWebPush()
	{
		WebPushRequests++;
		if (!IsWebMapActive || !_webJsReady || _vm == null || _webPushQueued)
		{
			return;
		}
		_webPushQueued = true;
		Dispatcher.UIThread.Post(PushStateToWebMap, DispatcherPriority.Render);
	}

	private void PushStateToWebMap()
	{
		_webPushQueued = false;
		if (!IsWebMapActive || !_webJsReady || _vm == null || _webServer == null)
		{
			return;
		}

		_webServer.Tiles = _vm.Tiles;
		_webServer.RegisterTileSource(_vm.Basemap);

		IReadOnlyList<object> mapLayers = _vm.MapLayers();
		List<MapTileLayer> tileLayers = mapLayers.OfType<MapTileLayer>().ToList();
		List<MapFeatureLayer> featureLayers = mapLayers.OfType<MapFeatureLayer>().ToList();
		foreach (MapTileLayer tl in tileLayers)
		{
			_webServer.RegisterTileSource(tl.Source);
		}
		_webServer.SetFeatureLayers(featureLayers);

		// Expose non-heatmap rasters (e.g. water surface) as image overlays; heatmap itself runs natively in MapLibre WebGL.
		List<MapRasterOverlay> rasters = Surface.Rasters
			.Where(r => r.Key != MapAnalysis.HeatKey && r.Png is { Length: > 0 })
			.ToList();
		if (RastersChanged(rasters))
		{
			_webServer.SetRasters(rasters);
			_rasterRevision++;
		}

		(List<MapMarker> builtMarkers, _) = BuildMarkers(ActualThemeVariant);
		Dictionary<Guid, MapPointViewModel> pointById = new(_vm.Visible.Count);
		foreach (MapPointViewModel p in _vm.Visible)
		{
			pointById[p.Id] = p;
		}
		List<object> markersPayload = new(builtMarkers.Count);
		foreach (MapMarker m in builtMarkers)
		{
			pointById.TryGetValue(m.Id, out MapPointViewModel pt);
			markersPayload.Add(new
			{
				id = m.Id.ToString(),
				lat = m.Latitude,
				lon = m.Longitude,
				color = CssColor(m.Fill),
				shape = ShapeName(m.Shape),
				label = m.Label ?? "",
				address = pt?.Address ?? "",
				detail = pt?.Detail ?? "",
				severity = pt == null ? 0 : SeverityOf(pt.Class),
				percentDamage = pt?.Row.PercentDamage ?? 0m,
			});
		}

		List<object> legendRows = new();
		if (_vm.ShowsResultLegend)
		{
			foreach (MapLegendLine line in _vm.ResultLegend)
			{
				legendRows.Add(new
				{
					label = line.Label,
					color = CssColor(ThemeBrushFor(line.ColourKey, ActualThemeVariant)),
					count = line.Count,
				});
			}
		}
		else if (_vm.IsMarkers && _vm.HasStructureLegend)
		{
			foreach (LegendLineViewModel line in _vm.StructureLegend)
			{
				legendRows.Add(new
				{
					label = line.Label,
					color = CssColor(line.Fill),
					count = (string)null,
				});
			}
		}

		List<object> surfaceRows = new();
		if (_vm.ShowsSurface && _vm.HasSurfaceLegend)
		{
			foreach (MapLegendLine line in _vm.SurfaceLegend)
			{
				surfaceRows.Add(new
				{
					label = line.Label,
					color = CssColor(ThemeBrushFor(line.ColourKey, ActualThemeVariant)),
				});
			}
		}

		object payload = new
		{
			theme = ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light",
			layerLegends = LayerLegends(),
			highContrast = Services.HighContrast.IsOn,
			reduceMotion = !Services.Motion.Enabled,
			accent = CssColor(ThemeBrushFor("AccentBg", ActualThemeVariant)),
			// The structures' labels show only within their scale range, as in Classic (0 is no limit).
			markerLabelMinScale = _vm.StructuresLayer.Labels?.MinScale ?? 0,
			markerLabelMaxScale = _vm.StructuresLayer.Labels?.MaxScale ?? 0,
			basemap = new
			{
				id = _vm.Basemap.Id,
				maxZoom = _vm.Basemap.MaxZoom,
				hasTiles = _vm.Basemap.HasTiles,
				retina = _vm.Basemap.HasRetinaTiles,
				attribution = _vm.Basemap.Attribution ?? "",
			},
			display = _vm.Display.ToString(),
			heatByDamage = _vm.HeatByDamage,
			mode = _vm.Mode.ToString(),
			sketch = _vm.Sketch.ToString(),
			selectLayer = _vm.IsSelect ? _vm.SelectLayerKey : null,
			selectableLayers = _vm.SelectableLayers.Select(l => new { key = l.IsStructures ? null : l.Key, name = l.Name }).ToArray(),
			placeChoices = _vm.PlaceChoices.Select(p => new { id = p.Id.ToString(), address = p.Address }).ToArray(),
			placeTargetId = _vm.PlaceTarget?.Id.ToString(),
			measureArea = _vm.MeasureArea,
			measurementLine = _vm.MeasurementLine ?? "",
			hint = _vm.Hint ?? "",
			edit = WebEditState(),
			legendTitle = _vm.LegendTitle ?? "Structures",
			countText = _vm.CountText ?? "",
			legendOpen = _vm.IsLegendOpen,
			legendRows,
			heatLegendNote = _vm.HeatLegendNote ?? "",
			surfaceLegendTitle = _vm.SurfaceLegendTitle ?? "",
			surfaceLegendRows = surfaceRows,
			hasChecked = _vm.HasChecked,
			hasLastArea = _vm.HasLastArea,
			selectionText = _vm.SelectionText ?? "",
			hasLayerSelection = _vm.HasLayerSelection,
			layerSelectionText = _vm.LayerSelectionText ?? "",
			statusMessage = _vm.StatusMessage ?? "",
			attribution = _vm.Attribution ?? "",
			onMapCount = _vm.OnMapCount,
			markers = markersPayload,
			selectedIds = _vm.SelectedStructures().Select(id => id.ToString()).ToArray(),
			highlightedId = _vm.Selected?.Id.ToString(),
			tileOverlays = tileLayers.Select(tl => new
			{
				key = tl.Key,
				sourceId = tl.Source.Id,
				maxZoom = tl.Source.MaxZoom,
				retina = tl.Source.HasRetinaTiles,
				visible = tl.Visible,
				opacity = tl.Display?.Opacity ?? 0.75,
				minScale = tl.Display?.MinScale ?? 0,
				maxScale = tl.Display?.MaxScale ?? 0,
			}).ToArray(),
			featureLayers = featureLayers.Select(fl => new
			{
				key = fl.Key,
				visible = fl.Visible,
				opacity = fl.Display?.Opacity ?? 1.0,
				minScale = fl.Display?.MinScale ?? 0,
				maxScale = fl.Display?.MaxScale ?? 0,
				labelMinScale = fl.Labels?.MinScale ?? 0,
				labelMaxScale = fl.Labels?.MaxScale ?? 0,
				revision = fl.Revision + (fl.Edits?.Revision ?? 0) * 100003,
				selectionRevision = fl.SelectionRevision,
			}).ToArray(),
			rasters = rasters.Select(r =>
			{
				(double minLon, double minLat) = WebMercator.FromMetres(r.MinX, r.MinY);
				(double maxLon, double maxLat) = WebMercator.FromMetres(r.MaxX, r.MaxY);
				// MapLibre assigns the entire image to a tile based on its midpoint. Keep that tile in the
				// canonical world while letting the image extend across the seam.
				double middle = (minLon + maxLon) / 2;
				double shift = MapDateLine.Wrap(middle) - middle;
				if (middle + shift == 180)
				{
					shift -= 360;
				}
				return new
				{
					key = r.Key,
					minLon = minLon + shift,
					minLat,
					maxLon = maxLon + shift,
					maxLat,
					opacity = r.Opacity,
					rev = _rasterRevision,
				};
			}).ToArray(),
		};

		string json = JsonSerializer.Serialize(payload, WebJson);
		WebMap.ExecuteScript($"window.sdeMap && window.sdeMap.applyState({json});");
		RequestSnapshot();
	}

	private bool RastersChanged(List<MapRasterOverlay> rasters)
	{
		if (rasters.Count == _lastRasterRefs.Count)
		{
			bool same = true;
			for (int i = 0; i < rasters.Count; i++)
			{
				if (rasters[i].Key != _lastRasterRefs[i].Key || !ReferenceEquals(rasters[i].Png, _lastRasterRefs[i].Png))
				{
					same = false;
					break;
				}
			}
			if (same)
			{
				return false;
			}
		}
		_lastRasterRefs = rasters.Select(r => (r.Key, r.Png)).ToList();
		return true;
	}

	private void WebFitToMarkers()
	{
		if (!IsWebMapActive || !_webJsReady || _vm == null)
		{
			return;
		}
		List<MapPointViewModel> pts = _vm.Visible.Where(p => p.HasLocation).ToList();
		if (pts.Count == 0)
		{
			return;
		}
		double minLon = pts.Min(p => p.Longitude);
		double maxLon = pts.Max(p => p.Longitude);
		double minLat = pts.Min(p => p.Latitude);
		double maxLat = pts.Max(p => p.Latitude);
		WebFitExtent(new MapExtent(minLon, minLat, maxLon, maxLat), 17, 56);
	}

	private void WebFitExtent(MapExtent extent, double maxZoom = 18, int padding = 48)
	{
		if (!IsWebMapActive || !_webJsReady || extent.IsEmpty && extent.MinLatitude == 0 && extent.MinLongitude == 0)
		{
			return;
		}
		string script = string.Create(
			System.Globalization.CultureInfo.InvariantCulture,
			$"window.sdeMap && window.sdeMap.fitBounds({extent.MinLongitude:R},{extent.MinLatitude:R},{extent.MaxLongitude:R},{extent.MaxLatitude:R},{maxZoom:R},{padding});");
		WebMap.ExecuteScript(script);
	}

	private void WebCenterOn(double lat, double lon)
	{
		if (!IsWebMapActive || !_webJsReady)
		{
			return;
		}
		string script = string.Create(
			System.Globalization.CultureInfo.InvariantCulture,
			$"window.sdeMap && window.sdeMap.centerOn({lat:R},{lon:R});");
		WebMap.ExecuteScript(script);
	}

	/// <summary>
	/// MapLibre's zoom 0 is a world 512 pixels wide and Classic's is 256, so the same place at the same size has a zoom
	/// one higher in Classic. Without this the hidden Classic canvas (which Print Map draws from) showed twice the area.
	/// </summary>
	private const double MapLibreZoomOffset = 1;

	private void SyncWebMapViewportFromSurface()
	{
		if (!IsWebMapActive || !_webJsReady)
		{
			return;
		}
		string script = string.Create(
			System.Globalization.CultureInfo.InvariantCulture,
			$"window.sdeMap && window.sdeMap.setViewImmediate({Surface.CenterLatitude:R},{Surface.CenterLongitude:R},{Surface.Zoom - MapLibreZoomOffset:R});");
		WebMap.ExecuteScript(script);
	}

	private void WebClearSketch()
	{
		if (IsWebMapActive && _webJsReady)
		{
			WebMap.ExecuteScript("window.sdeMap && window.sdeMap.clearSketch();");
		}
	}

	private void WebRetryTiles()
	{
		if (IsWebMapActive && _webJsReady)
		{
			WebMap.ExecuteScript("window.sdeMap && window.sdeMap.retryTiles();");
		}
	}

	private void ApplyBackdropSnapshot(string dataUrl)
	{
		const string prefix = "data:image/png;base64,";
		if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith(prefix, StringComparison.Ordinal))
		{
			return;
		}
		try
		{
			byte[] bytes = Convert.FromBase64String(dataUrl[prefix.Length..]);
			using MemoryStream ms = new(bytes);
			Bitmap next = new(ms);
			Bitmap old = _backdropBitmap;
			_backdropBitmap = next;
			WebMapBackdrop.Source = next;
			old?.Dispose();
		}
		catch
		{
			// Best effort backdrop cache.
		}
	}

	private Feature FindFeature(string layerKey, long id) => FindFeatures(layerKey, new HashSet<long> { id }).FirstOrDefault();

	private List<Feature> FindFeatures(string layerKey, HashSet<long> ids)
	{
		MapFeatureLayer layer = _vm?.MapLayers().OfType<MapFeatureLayer>().FirstOrDefault(l => l.Key == layerKey);
		return VisibleFeatures(layer, ids);
	}

	/// <summary>Resolves page hit IDs against the features currently drawn, including unsaved edits.</summary>
	internal static List<Feature> VisibleFeatures(MapFeatureLayer layer, HashSet<long> ids)
	{
		if (layer?.Data == null || ids.Count == 0)
		{
			return new List<Feature>();
		}
		List<Feature> drawn = layer.Edits?.Drawn?.Where(f => ids.Contains(f.Id)).ToList() ?? new List<Feature>();
		HashSet<long> replaced = drawn.Select(f => f.Id).ToHashSet();
		HashSet<long> hidden = layer.Edits?.Hidden?.ToHashSet() ?? new HashSet<long>();
		drawn.AddRange(layer.Data.Features.Where(f => ids.Contains(f.Id) && !hidden.Contains(f.Id) && !replaced.Contains(f.Id)));
		return drawn;
	}

	private static int SeverityOf(DeterminationClass c) => c switch
	{
		DeterminationClass.Substantial => 4,
		DeterminationClass.Close => 3,
		DeterminationClass.NotSubstantial => 2,
		DeterminationClass.Undetermined => 1,
		_ => 0,
	};

	/// <summary>Most rows a layer shows in the legend card; the rest are counted in one line (the side panel lists them all).</summary>
	internal const int MaxLegendRowsPerLayer = 8;

	/// <summary>
	/// The legend card's layer sections, top layer first: each visible layer's symbols as the side panel and the printed
	/// legend show them (a category or class each, or the one symbol), with the shape its geometry draws.
	/// </summary>
	internal List<object> LayerLegends()
	{
		List<object> legends = new();
		foreach (MapLayerViewModel layer in _vm.Layers.Where(l => !l.IsStructures && l.IsVisible))
		{
			if (layer.IsTiles)
			{
				legends.Add(new
				{
					title = layer.Name,
					rows = new[] { new { label = "Flood hazard zones", fill = CssRgba(ThemeBrushFor("MapFloodZoneFill", ActualThemeVariant)), stroke = CssColor(ThemeBrushFor("MapFloodZoneStroke", ActualThemeVariant)), shape = "area" } },
					more = 0,
				});
			}
			else if (layer.Data != null && layer.Legend.Count > 0)
			{
				string shape = layer.GeometryKind switch
				{
					Sde.Gis.Features.GeometryKind.Point => "dot",
					Sde.Gis.Features.GeometryKind.Line => "line",
					_ => "area",
				};
				legends.Add(new
				{
					// One symbol: its row already reads as the layer's name, so no heading above it.
					title = layer.Legend.Count == 1 ? null : layer.Name,
					rows = layer.Legend.Take(MaxLegendRowsPerLayer).Select(l => new { label = l.Label, fill = CssRgba(l.Fill), stroke = CssColor(l.Stroke), shape }).ToArray(),
					more = Math.Max(0, layer.Legend.Count - MaxLegendRowsPerLayer),
				});
			}
		}
		return legends;
	}

	/// <summary>"rgba(r, g, b, a)" for a solid brush, keeping its transparency (area fills are often see-through).</summary>
	private static string CssRgba(IBrush brush)
	{
		Color c = brush is ISolidColorBrush s ? s.Color : MapColors.Missing;
		double a = c.A / 255.0 * (brush?.Opacity ?? 1);
		return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"rgba({c.R}, {c.G}, {c.B}, {a:0.###})");
	}

	/// <summary>The dot shape's name for map.js ("circle", "square", "triangle", "diamond", "triangledown"); only non-circles while Differentiate Without Color is on.</summary>
	internal static string ShapeName(Services.MarkerShape shape) => shape.ToString().ToLowerInvariant();

	private static string CssColor(IBrush brush)
	{
		Color c = brush is ISolidColorBrush s ? s.Color : MapColors.Missing;
		return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
	}
}
