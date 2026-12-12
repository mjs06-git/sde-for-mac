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

	private static System.Text.Json.JsonElement EditState(MapView view) =>
		System.Text.Json.JsonSerializer.SerializeToElement(view.WebEditState(), new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });

	[AvaloniaFact]
	public async Task APickedShape_IsSentWithItsCornersAndMiddleDots_AndCornersAreMovedAddedAndTakenAway()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			Assert.Equal(System.Text.Json.JsonValueKind.Null, EditState(view).GetProperty("shape").ValueKind);
			Send(view, "editPick", "\"id\":" + first.Id);
			Assert.Equal(first.Id, map.EditFeature?.Id);
			Assert.Same(map.EditFeature, view.Map.EditFeature);
			System.Text.Json.JsonElement shape = EditState(view).GetProperty("shape");
			Assert.Equal("Polygon", shape.GetProperty("kind").GetString());
			Assert.Equal(4, shape.GetProperty("vertices").GetArrayLength());
			Assert.Equal(4, shape.GetProperty("mids").GetArrayLength());

			// A corner dropped a few pixels from CF-0002's corner lands exactly on it, as a Classic drag does.
			Coordinate target = new Coordinate(-84.0492, 39.62);
			(double lat, double lon) = Near(view, target, 4, -3);
			Send(view, "editMoveVertex", "\"part\":0,\"ring\":0,\"index\":1,\"lat\":" + D(lat) + ",\"lon\":" + D(lon));
			Assert.True(GeometryEdit.VertexAt(map.EditFeature.Geometry, new VertexRef(0, 0, 1)).Equals2D(target));
			Assert.Equal("Undo move corner", map.UndoEditText);
			Assert.Equal(1, map.Session.ChangeCount);

			// A middle dot dragged adds a corner after the edge's first corner.
			Send(view, "editInsertVertex", "\"part\":0,\"ring\":0,\"index\":2,\"lat\":39.6204,\"lon\":-84.0494");
			Assert.Equal(5, GeometryEdit.Vertices(map.EditFeature.Geometry).Count);
			Assert.Equal(39.6204, GeometryEdit.VertexAt(map.EditFeature.Geometry, new VertexRef(0, 0, 3)).Y, 4);
			Assert.Equal("Undo add corner", map.UndoEditText);

			// Option-click or Delete on a corner takes it away; a triangle's corners can't go.
			Send(view, "editDeleteVertex", "\"part\":0,\"ring\":0,\"index\":3");
			Assert.Equal(4, GeometryEdit.Vertices(map.EditFeature.Geometry).Count);
			Send(view, "editDeleteVertex", "\"part\":0,\"ring\":0,\"index\":0");
			Assert.Equal(3, GeometryEdit.Vertices(map.EditFeature.Geometry).Count);
			Send(view, "editDeleteVertex", "\"part\":0,\"ring\":0,\"index\":0");
			Assert.Equal(3, GeometryEdit.Vertices(map.EditFeature.Geometry).Count);
			Assert.StartsWith("A line needs at least two corners and an area three.", map.Message);
			// A corner the shape doesn't have is ignored.
			Send(view, "editDeleteVertex", "\"part\":0,\"ring\":0,\"index\":9");
			Assert.Equal(3, GeometryEdit.Vertices(map.EditFeature.Geometry).Count);
		}
	}

	[AvaloniaFact]
	public async Task AShapeMoved_DeletedAndUndone_FromThePage()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			Send(view, "editPick", "\"id\":" + first.Id);
			Envelope before = map.EditFeature.Geometry.EnvelopeInternal;

			// Dragged 0.0002 degrees east and north: the shape moves as a whole (in metres, as Classic does).
			Send(view, "editMoveShape", "\"fromLat\":39.6201,\"fromLon\":-84.0498,\"toLat\":39.6203,\"toLon\":-84.0496");
			Envelope after = map.EditFeature.Geometry.EnvelopeInternal;
			Assert.Equal(before.MinX + 0.0002, after.MinX, 7);
			Assert.Equal(before.Width, after.Width, 9);
			Assert.Equal("Undo move shape", map.UndoEditText);

			// Delete removes the picked shape; Undo and Redo are the bar's buttons (and Cmd-Z).
			Send(view, "editDeleteShape");
			Assert.Null(map.EditFeature);
			Assert.Null(map.Session.Find(first.Id));
			Send(view, "editUndo");
			Assert.NotNull(map.Session.Find(first.Id));
			Send(view, "editUndo");
			Assert.Equal(0, map.Session.ChangeCount);
			Assert.True(map.CanRedoEdit);
			Send(view, "editRedo");
			Assert.Equal(1, map.Session.ChangeCount);
			System.Text.Json.JsonElement bar = EditState(view);
			Assert.True(bar.GetProperty("canUndo").GetBoolean());
			Assert.True(bar.GetProperty("canRedo").GetBoolean());
			Assert.Equal("Undo move shape", bar.GetProperty("undoText").GetString());

			// Clicking away lets go of the shape, and then there is nothing to move.
			Send(view, "editPick", "\"id\":null");
			Assert.Null(map.EditFeature);
			Send(view, "editMoveShape", "\"fromLat\":39.6201,\"fromLon\":-84.0498,\"toLat\":39.6203,\"toLon\":-84.0496");
			Assert.Equal(1, map.Session.ChangeCount);

			// Drawing tools don't pick shapes.
			Send(view, "editTool", "\"tool\":\"AddArea\"");
			Send(view, "editPick", "\"id\":" + first.Id);
			Assert.Null(map.EditFeature);
		}
	}
}
