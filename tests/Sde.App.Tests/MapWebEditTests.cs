using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.App.Views;
using Sde.Gis.Editing;
using Sde.Gis.Features;
using Point = Avalonia.Point;

namespace Sde.App.Tests;

/// <summary>
/// Edit mode on the interactive map, without a real WKWebView: the page's messages are sent to the view as the page
/// would send them, and the view model's layer, session and undo state are what is checked.
/// </summary>
public class MapWebEditTests
{
	private static string D(double v) => v.ToString("R", CultureInfo.InvariantCulture);

	private static Feature Parcel(MapLayerViewModel parcels, string id) => parcels.Data.Features.Single(f => (string)f["parcel_id"] == id);

	/// <summary>A position a few pixels from a coordinate, so snapping has something to do.</summary>
	private static (double Lat, double Lon) Near(MapView view, Coordinate c, double dx = 2, double dy = -2) =>
		view.Map.ToLatLon(view.Map.ToScreen(c.Y, c.X) + new Point(dx, dy));

	private static void Send(MapView view, string type, string fields = "") =>
		view.OnWebMessage("{\"type\":\"" + type + "\"" + (fields.Length == 0 ? "" : "," + fields) + "}");

	private static void SketchArea(MapView view, IEnumerable<(double Lat, double Lon)> corners, bool finish = true)
	{
		List<string> points = new();
		foreach ((double lat, double lon) in corners)
		{
			points.Add("{\"lat\":" + D(lat) + ",\"lon\":" + D(lon) + "}");
			Send(view, "sketchChanged", "\"points\":[" + string.Join(",", points) + "],\"finished\":false");
		}
		if (finish)
		{
			Send(view, "sketchChanged", "\"points\":[" + string.Join(",", points) + "],\"finished\":true");
		}
	}

	[AvaloniaFact]
	public async Task TheEditBar_ChoosesTheLayerTheToolAndSnapping_ThroughMessages()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Send(view, "editTool", "\"tool\":\"AddArea\"");
			Assert.Equal(MapEditTool.AddArea, map.EditTool);
			Send(view, "editTool", "\"tool\":\"AddPoint\"");
			Assert.Equal(MapEditTool.AddArea, map.EditTool);
			Send(view, "editSnap", "\"on\":false");
			Assert.False(map.SnapToShapes);
			Assert.False(view.Map.Snap);
			Send(view, "editSnap", "\"on\":true");
			Send(view, "editLayer", "\"key\":\"" + parcels.Key + "\"");
			Assert.Same(parcels, map.EditLayer);
			Send(view, "editLayer", "\"key\":\"nothing\"");
			Assert.Null(map.EditLayer);
		}
	}

	[AvaloniaFact]
	public async Task AnAreaDrawnOnThePage_IsSnappedWhenFinished_AndAddedToTheSession()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Send(view, "editTool", "\"tool\":\"AddArea\"");
			Feature first = Parcel(parcels, "CF-0001");

			// Corners a few pixels off CF-0001's own corners come out exactly on them.
			SketchArea(view, GeometryEdit.Vertices(first.Geometry).Select(v => Near(view, v.At)));
			Assert.Equal(1, map.Session.ChangeCount);
			Feature drawn = map.Session.Working.Features[^1];
			Assert.True(drawn.Id < 0);
			Assert.True(drawn.Geometry.EqualsTopologically(first.Geometry));
			Assert.Equal("Undo add", map.UndoEditText.Substring(0, 8));

			// Two corners aren't an area; nothing is added.
			SketchArea(view, new[] { (39.6205, -84.0490), (39.6205, -84.0488) });
			Assert.Equal("An area needs at least three corners.", map.Message);
			Assert.Equal(1, map.Session.ChangeCount);

			// With snapping off the corners stay where they were put.
			Send(view, "editSnap", "\"on\":false");
			(double lat, double lon) = Near(view, GeometryEdit.Vertices(first.Geometry)[0].At);
			SketchArea(view, new[] { (lat, lon), (39.6205, -84.0490), (39.6205, -84.0488) });
			Assert.Equal(2, map.Session.ChangeCount);
			Assert.Equal(lon, map.Session.Working.Features[^1].Geometry.Coordinates[0].X, 9);
		}
	}

	[AvaloniaFact]
	public async Task APointClickedOnThePage_IsAddedOnlyWithTheAddPointsTool_AndSnapsToAnOutline()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Task made = map.AddEmptyLayerAsync("Debris piles", GeometryKind.Point);
			ui.Pump();
			await made;
			Assert.Equal(MapEditTool.AddPoint, map.EditTool);
			Coordinate corner = GeometryEdit.Vertices(Parcel(parcels, "CF-0001").Geometry)[2].At;
			(double lat, double lon) = Near(view, corner);
			Send(view, "editPoint", "\"lat\":" + D(lat) + ",\"lon\":" + D(lon));
			Assert.Equal(1, map.Session.ChangeCount);
			Assert.True(map.Session.Working.Features[^1].Geometry.EqualsExact(new GeometryFactory().CreatePoint(corner)));
			Assert.NotNull(map.EditFeature);

			// Not while another tool is chosen, and a probe changes nothing.
			Send(view, "editTool", "\"tool\":\"Change\"");
			Send(view, "editPoint", "\"lat\":39.6205,\"lon\":-84.049");
			Send(view, "editProbe", "\"lat\":39.6205,\"lon\":-84.049");
			Assert.Equal(1, map.Session.ChangeCount);

			// Save and Discard are the bar's, the same as Classic's buttons.
			Send(view, "editSave");
			Assert.False(map.HasUnsavedEdits);
			Assert.Equal("Saved 1 change to Debris piles.", map.Message);
		}
	}
}
