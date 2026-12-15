using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Sde.Core.Depth;
using Sde.Core.Records;
using Sde.Data;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>What the interactive map's page asks of the app that Classic's bars and window did themselves.</summary>
public class MapWebParityTests
{
	private static void Send(MapView view, string json) => view.OnWebMessage(json);

	[AvaloniaFact]
	public async Task TheSelectionBar_PrintsReportsPutsTheSelectionOnAWebMap_AndSavesTheDrawnAreaAsAZone()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;
		map.SetModeCommand.Execute(MapMode.Select);
		map.IsPolygonSelect = true;
		ui.Pump();
		string corners = string.Join(",", new[] { (39.100, -84.515), (39.106, -84.515), (39.106, -84.508), (39.100, -84.508) }.Select(c => "{\"lat\":" + c.Item1 + ",\"lon\":" + c.Item2 + "}"));
		Send(view, "{\"type\":\"sketchChanged\",\"points\":[" + corners + "],\"finished\":true}");
		Assert.True(map.HasChecked);
		Assert.True(map.HasLastArea);

		// Save as Zone asks for a name.
		Send(view, """{"type":"saveZone"}""");
		ui.Pump();
		NameSheetViewModel name = Assert.IsType<NameSheetViewModel>(ui.Main.Sheets.Current);
		name.Cancel();
		ui.Pump();

		// Add to Web Map opens its sheet for the selected structures.
		Send(view, """{"type":"webMapOfSelection"}""");
		ui.Pump();
		WebMapSheetViewModel sheet = Assert.IsType<WebMapSheetViewModel>(ui.Main.Sheets.Current);
		sheet.Cancel();
		ui.Pump();

		// A report kind the Classic menu doesn't have is ignored; one it has prints the selected structures.
		Send(view, """{"type":"printSelection","kind":"Nonsense"}""");
		Assert.Empty(ui.Dialogs.Opened);
		string pdf = Path.Combine(ui.Folder, "selected.pdf");
		ui.Dialogs.Answers.Enqueue(pdf);
		Send(view, """{"type":"printSelection","kind":"PercentDamaged"}""");
		System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		while (!ui.Dialogs.Opened.Contains(pdf) && clock.ElapsedMilliseconds < 20000)
		{
			ui.Pump();
			await Task.Delay(50);
		}
		Assert.Contains(pdf, ui.Dialogs.Opened);
	}

	[AvaloniaFact]
	public void PositionsOutsideTheWorld_AndModesTheAppDoesntHave_AreIgnored()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;

		// A number that parses as a MapMode but names none of them.
		map.SetModeCommand.Execute(MapMode.Select);
		Send(view, """{"type":"setMode","mode":"99"}""");
		Assert.Equal(MapMode.Select, map.Mode);

		// A drawn area with a corner past the pole selects nothing and isn't kept for Save as Zone.
		map.IsPolygonSelect = true;
		ui.Pump();
		string corners = string.Join(",", new[] { (39.100, -84.515), (139.106, -84.515), (39.106, -84.508), (39.100, -84.508) }.Select(c => "{\"lat\":" + c.Item1 + ",\"lon\":" + c.Item2 + "}"));
		Send(view, "{\"type\":\"sketchChanged\",\"points\":[" + corners + "],\"finished\":true}");
		Assert.False(map.HasChecked);
		Send(view, "{\"type\":\"areaSelected\",\"ids\":[],\"corners\":[" + corners + "]}");
		Assert.False(map.HasLastArea);

		// A dot dragged to a longitude past 180 isn't offered as a move.
		map.SetModeCommand.Execute(MapMode.SetLocation);
		Guid river = map.Visible.First(p => p.HasLocation).Id;
		Send(view, "{\"type\":\"markerDragged\",\"id\":\"" + river + "\",\"lat\":39.1,\"lon\":-284.5}");
		ui.Pump();
		Assert.Null(ui.Main.Sheets.Current);
	}

	[AvaloniaFact]
	public void ThePrintedAreaMatchesTheInteractiveMapsZoom_WhichCountsFrom512PixelTiles()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		Send(view, """{"type":"viewChanged","centerLat":39.1,"centerLon":-84.51,"zoom":15,"minLon":-84.52,"minLat":39.09,"maxLon":-84.50,"maxLat":39.11}""");
		MapPrintScene scene = ui.Main.Map.PrintScene();
		// Metres per pixel of MapLibre zoom 15 (a 512 pixel world), not of Classic's 256 pixel zoom 15 (twice as much).
		Assert.Equal(2 * 20037508.342789244 / (512 * Math.Pow(2, 15)), scene.Resolution, 6);
		Assert.Equal(15, view.Map.Zoom - 1, 6);
	}

	[AvaloniaFact]
	public void ViewChanges_PreserveContinuousBoundsAndRejectInvalidValues()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":-179,"zoom":5,"minLon":-181,"minLat":9,"maxLon":-177,"maxLat":11}""");
		MapExtent extent = ui.Main.Map.ViewExtent;
		Assert.Equal(-181, extent.MinLongitude);
		Assert.Equal(-177, extent.MaxLongitude);
		Assert.Equal(-179, view.Map.CenterLongitude, 6);
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":181,"zoom":5,"minLon":179,"minLat":9,"maxLon":183,"maxLat":11}""");
		Assert.Equal(extent, ui.Main.Map.ViewExtent);
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":-179,"zoom":1e999,"minLon":-181,"minLat":9,"maxLon":-177,"maxLat":11}""");
		Assert.Equal(extent, ui.Main.Map.ViewExtent);
	}

	internal static void SetUpDateLinePlaces(UiSession ui, Basemap basemap = null)
	{
		MapTestSupport.SetUpPlaces(ui, basemap);
		foreach (PropertyRecord p in ui.Store.GetProperties())
		{
			p.Latitude = 10;
			p.Longitude = p.StreetName switch
			{
				"River" => 179.9985m,
				"Mill Creek" => -179.9985m,
				_ => 0
			};
			ui.Store.SaveProperty(p);
		}
		ui.Services.RaiseDataChanged();
	}

	[AvaloniaFact]
	public async Task CrossingBoxAndPolygonSelectBothSidesAndSaveALocalZone()
	{
		using UiSession ui = new UiSession();
		SetUpDateLinePlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;
		map.SetModeCommand.Execute(MapMode.Select);
		string ids = string.Join(",", map.Visible.Where(p => Math.Abs(p.Longitude) > 179).Select(p => $"\"{p.Id}\""));
		const string corners = """
			[{"lat":9.99,"lon":179.99},{"lat":10.01,"lon":179.99},{"lat":10.01,"lon":180.01},{"lat":9.99,"lon":180.01}]
			""";
		Send(view, $$"""{"type":"areaSelected","ids":[{{ids}}],"corners":{{corners}}}""");
		Assert.Equal(2, map.CheckedCount);
		Assert.NotNull(map.LastArea);
		Assert.Equal(0.02, map.LastArea.Max(c => c.Longitude) - map.LastArea.Min(c => c.Longitude), 8);

		Task saving = map.SaveZoneCommand.ExecuteAsync(null);
		ui.Pump();
		NameSheetViewModel name = Assert.IsType<NameSheetViewModel>(ui.Main.Sheets.Current);
		name.Name = "Both banks";
		name.OkCommand.Execute(null);
		await saving;
		MapZoneViewModel zone = Assert.Single(map.Zones);
		Assert.Equal(2, map.StructuresInZone(zone).Count);
		MapFeatureLayer layer = map.MapLayers().OfType<MapFeatureLayer>().Single(l => l.Key == "zones");
		MultiPolygon drawn = Assert.IsType<MultiPolygon>(Assert.Single(layer.Data.Features).Geometry);
		Assert.Equal(2, drawn.NumGeometries);
		Assert.Equal(0.0004, drawn.Area, 10);
		Assert.All(Enumerable.Range(0, 2), i => Assert.InRange(drawn.GetGeometryN(i).EnvelopeInternal.Width, 0, 0.011));

		map.ClearCheckedCommand.Execute(null);
		map.IsPolygonSelect = true;
		Send(view, $$"""{"type":"sketchChanged","points":{{corners}},"finished":true}""");
		Assert.Equal(new[] { -179.9985, 179.9985 }, map.Visible.Where(p => map.SelectedStructures().Contains(p.Id)).Select(p => p.Longitude).Order());
	}

	[AvaloniaFact]
	public void DateLineViewSavesAndRestoresBookmarkAndSurvivesModeChanges()
	{
		using UiSession ui = new UiSession();
		SetUpDateLinePlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":179.99,"zoom":13,"minLon":179.96,"minLat":9.98,"maxLon":180.02,"maxLat":10.02}""");
		map.AddBookmarkCommand.Execute(null);
		MapBookmarkRecord stored = Assert.Single(ui.Store.GetMapBookmarks());
		Assert.Equal(179.96, stored.MinX);
		Assert.Equal(180.02, stored.MaxX);
		Send(view, """{"type":"setMode","mode":"Edit"}""");
		Assert.True(map.IsEdit);
		Assert.Equal(179.99, view.Map.CenterLongitude, 8);
		Assert.Equal(14, view.Map.Zoom, 8);
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":-179.99,"zoom":14,"minLon":-180.02,"minLat":9.99,"maxLon":-179.97,"maxLat":10.01}""");
		Send(view, """{"type":"setMode","mode":"Browse"}""");
		Assert.Equal(MapMode.Browse, map.Mode);
		Assert.Equal(-179.99, view.Map.CenterLongitude, 8);
		Assert.Equal(15, view.Map.Zoom, 8);
		Assert.Single(map.Bookmarks).GoCommand.Execute(null);
		Assert.Equal(179.99, view.Map.CenterLongitude, 8);
		Assert.InRange(view.Map.Extent.MaxLongitude - view.Map.Extent.MinLongitude, 0.06 - 1e-8, 0.15);
	}

	[AvaloniaFact]
	public void WaterSurfaceUsesTheReportedExtentAndMarksAcrossTheDateLine()
	{
		using UiSession ui = new UiSession();
		MapView view = MapTestSupport.ShowMap(ui);
		ui.Services.HighWaterMarks.Set(new[]
		{
			new HighWaterMark { Id = "west", Latitude = 10, Longitude = 179.998, ElevationFt = 10, DatumName = "NAVD88" },
			new HighWaterMark { Id = "east", Latitude = 10, Longitude = -179.998, ElevationFt = 20, DatumName = "NAVD88" }
		}, "seam.csv");
		ui.Main.Map.ShowWaterSurface = true;
		Send(view, """{"type":"viewChanged","centerLat":10,"centerLon":-179.999,"zoom":15,"minLon":-180.004,"minLat":9.996,"maxLon":-179.985,"maxLat":10.004}""");
		bool settled = SpinWait.SpinUntil(() =>
		{
			ui.Pump();
			return !view.Analysis.IsBusy;
		}, TimeSpan.FromSeconds(10));
		Assert.True(settled);
		MapSurfaceResult surface = view.Analysis.Surface;
		Assert.NotNull(surface?.Overlay);
		Assert.Equal(-180.004, WebMercator.FromMetres(surface.Overlay.MinX, surface.Overlay.MinY).Longitude, 9);
		Assert.Equal(-179.985, WebMercator.FromMetres(surface.Overlay.MaxX, surface.Overlay.MaxY).Longitude, 9);
		Assert.InRange(surface.Edges[0], 10, 10.5);
		Assert.InRange(surface.Edges[^1], 19.5, 20);
	}

	[AvaloniaFact]
	public void CommandShortcutsFromThePage_RunTheMenusCommands()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		Send(view, """{"type":"shortcut","key":"k"}""");
		Assert.True(ui.Main.Palette.IsOpen);
		ui.Main.Palette.Close();

		// The digits are the sidebar's pages, as the View menu has them. Each shortcut leaves the map, so it is shown again.
		int structures = ui.Main.SidebarItems.Single(i => i.Page == Page.Structures).Number;
		Send(view, "{\"type\":\"shortcut\",\"key\":\"" + structures + "\"}");
		Assert.True(ui.Main.IsListPage);
		view = MapTestSupport.ShowMap(ui);
		Assert.True(ui.Main.IsMapPage);

		// Find goes to the Structures search.
		Send(view, """{"type":"shortcut","key":"f"}""");
		Assert.True(ui.Main.IsListPage);
	}

	[AvaloniaFact]
	public void CommandBracketsFromThePage_GoBackAndForward_AndWithOptionStep()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);

		// ⌥⌘[ is Previous Step, which does nothing outside the editor: the map stays.
		Send(view, """{"type":"shortcut","key":"[","alt":true}""");
		Assert.True(ui.Main.IsMapPage);

		// ⌘[ is Back, to Structures.
		Send(view, """{"type":"shortcut","key":"["}""");
		Assert.True(ui.Main.IsListPage);

		// ⌘] is Forward: from the map, with Structures ahead of it.
		ui.Main.ShowCommand.Execute(Page.Map);
		ui.Main.ShowCommand.Execute(Page.Structures);
		ui.Main.GoBackCommand.Execute(null);
		ui.Pump();
		view = ui.Window.GetVisualDescendants().OfType<MapView>().Single();
		Send(view, """{"type":"shortcut","key":"]","alt":true}""");
		Assert.True(ui.Main.IsMapPage);
		Send(view, """{"type":"shortcut","key":"]"}""");
		Assert.True(ui.Main.IsListPage);
	}
}
