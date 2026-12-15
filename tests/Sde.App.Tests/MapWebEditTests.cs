using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.App.Views;
using Sde.Gis.Editing;
using Sde.Gis.Features;
using Sde.Gis.Formats;
using NetTopologySuite.IO;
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

	private static void Send(MapView view, string type, string fields = "") => view.OnWebMessage(Message(view, type, fields));

	private static string Message(MapView view, string type, string fields = "")
	{
		string stamp = "";
		if (type.StartsWith("edit", StringComparison.Ordinal) || type == "sketchChanged")
		{
			System.Text.Json.JsonElement state = EditState(view);
			System.Text.Json.JsonElement shape = state.GetProperty("shape");
			string fid = shape.ValueKind == System.Text.Json.JsonValueKind.Null ? "null" : shape.GetProperty("id").GetRawText();
			stamp = $$""","editSession":{{state.GetProperty("session").GetRawText()}},"editLayer":{{state.GetProperty("layerKey").GetRawText()}},"editFeature":{{fid}},"editRevision":{{state.GetProperty("revision")}}""";
		}
		return "{\"type\":\"" + type + "\"" + stamp + (fields.Length == 0 ? "" : "," + fields) + "}";
	}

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

	[Fact]
	public void HitLookup_UsesCurrentDrawnFeaturesAndExcludesHiddenOriginals()
	{
		FeatureLayer data = new FeatureLayer("synthetic", GeometryKind.Point);
		Feature original = data.AddFeature(new NetTopologySuite.Geometries.Point(1, 1), 1);
		Feature deleted = data.AddFeature(new NetTopologySuite.Geometries.Point(2, 2), 2);
		Feature unchanged = data.AddFeature(new NetTopologySuite.Geometries.Point(3, 3), 3);
		FeatureLayer changed = new FeatureLayer("changed", GeometryKind.Point);
		Feature edited = changed.AddFeature(new NetTopologySuite.Geometries.Point(4, 4), 1);
		Feature added = changed.AddFeature(new NetTopologySuite.Geometries.Point(5, 5), -1);
		MapFeatureLayer layer = new MapFeatureLayer { Data = data, Edits = new MapLayerEdits { Hidden = new long[] { 1, 2 }, Drawn = new[] { edited, added } } };
		List<Feature> found = MapView.VisibleFeatures(layer, new HashSet<long> { 1, 2, 3, -1 });
		Assert.Equal(new[] { edited, added, unchanged }, found);
		Assert.DoesNotContain(original, found);
		Assert.DoesNotContain(deleted, found);
		Assert.Same(edited, Assert.Single(MapView.VisibleFeatures(layer, new HashSet<long> { 1 })));
	}

	[AvaloniaTheory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ClickAndBoxMessages_UseTheNewAndEditedFeatures_AndSkipDeletedOnes(bool save)
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature original = Parcel(parcels, "CF-0001");
			Feature deleted = Parcel(parcels, "CF-0002");
			Send(view, "editSnap", "\"on\":false");
			Send(view, "editPick", $"\"id\":{original.Id}");
			Send(view, "editMoveShape", "\"fromLat\":39.62,\"fromLon\":-84.050,\"toLat\":39.621,\"toLon\":-84.050");
			Feature edited = map.Session.Find(original.Id);
			Assert.False(original.Geometry.EqualsExact(edited.Geometry));
			Send(view, "editPick", $"\"id\":{deleted.Id}");
			Send(view, "editDeleteShape");
			Send(view, "editTool", "\"tool\":\"AddArea\"");
			SketchArea(view, new[] { (39.62, -84.05), (39.62, -84.049), (39.621, -84.05) });
			Feature drawn = Assert.Single(map.Session.Working.Features, f => f.Id < 0);
			Assert.Equal(3, map.Session.ChangeCount);

			MapLayerEdits overlay = save ? null : parcels.Edits;
			if (save)
			{
				Send(view, "editSave");
				Assert.True(drawn.Id > 0);
			}
			else
			{
				map.DiscardEditsNow();
			}
			Assert.False(map.HasUnsavedEdits);
			Send(view, "setMode", "\"mode\":\"Browse\"");
			Assert.True(map.IsBrowse);
			// Browse and Select normally require saving or discarding. Supply the captured render overlay
			// in the unsaved case so the message handlers also see temporary IDs and hidden originals.
			parcels.Edits = overlay;

			void Click(Feature feature) => Send(view, "featureClicked", $"\"layerKey\":\"{parcels.Key}\",\"featureId\":{feature.Id}");
			Click(edited);
			Assert.Same(edited, map.Identified?.Feature);
			Click(deleted);
			Assert.Same(edited, map.Identified?.Feature);
			Click(drawn);
			Assert.Same(drawn, map.Identified?.Feature);

			Send(view, "setMode", "\"mode\":\"Select\"");
			Assert.True(map.IsSelect);
			Send(view, "setSelectTarget", $"\"key\":\"{parcels.Key}\"");
			Assert.Same(parcels, map.SelectTarget);
			Click(drawn);
			Assert.Equal(drawn.Id, Assert.Single(parcels.Selected));
			Assert.Equal("1 selected in parcels.", map.Message);
			Click(edited);
			Assert.Equal(edited.Id, Assert.Single(parcels.Selected));
			Send(view, "clearLayerSelection");
			Assert.Empty(parcels.Selected);
			// The selection redraw can refresh the layer controls. Supply the same render state for the box hit.
			parcels.Edits = overlay;
			Send(view, "featuresSelected", $"\"layerKey\":\"{parcels.Key}\",\"featureIds\":[{edited.Id},{drawn.Id},{deleted.Id}],\"add\":false");
			Assert.Equal(new[] { edited.Id, drawn.Id }.Order(), parcels.Selected.Order());
			Assert.Equal("2 selected in parcels.", map.Message);
		}
	}

	[AvaloniaTheory]
	[InlineData("MULTIPOLYGON (EMPTY, ((0 0, 2 0, 2 2, 0 2, 0 0)), ((10 0, 12 0, 12 2, 10 2, 10 0)))")]
	[InlineData("MULTILINESTRING (EMPTY, (0 0, 2 0, 2 2), (10 0, 12 0, 12 2))")]
	public async Task EmptyPartsKeepTheirSlotsForEveryWebHandle(string wkt)
	{
		(UiSession ui, MapView view, _) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Geometry original = new WKTReader().Read(wkt);
			map.PickEditFeature(map.Session.Add(original));
			Send(view, "editSnap", """ "on":false """);
			foreach (string action in new[] { "editDeleteVertex", "editInsertVertex", "editMoveVertex" })
			{
				string handles = action == "editInsertVertex" ? "mids" : "vertices";
				System.Text.Json.JsonElement handle = EditState(view).GetProperty("shape").GetProperty(handles)
					.EnumerateArray().First(v => v.GetProperty("lon").GetDouble() > 9);
				int part = handle.GetProperty("part").GetInt32();
				Assert.Equal(2, part);
				Send(view, action, $"\"part\":{part},\"ring\":0,\"index\":0,\"lat\":-1,\"lon\":11");
				Geometry changed = map.EditFeature.Geometry;
				Assert.True(changed.GetGeometryN(0).IsEmpty);
				Assert.True(original.GetGeometryN(1).EqualsExact(changed.GetGeometryN(1)));
				Assert.False(original.GetGeometryN(2).EqualsExact(changed.GetGeometryN(2)));
				Send(view, "editUndo");
			}
			Send(view, "editMoveShape", """ "fromLon":0,"fromLat":0,"toLon":1,"toLat":0 """);
			Assert.True(GeometryEdit.Translate(original, 1, 0).EqualsExact(map.EditFeature.Geometry));
		}
	}

	[AvaloniaTheory]
	[InlineData("LINESTRING (-100 0, 100 0)")]
	[InlineData("LINESTRING (-179 0, 179 0)")]
	[InlineData("POLYGON ((-100 0, 100 0, 100 10, -100 10, -100 0), (-2 2, -2 3, 2 3, 2 2, -2 2))")]
	public async Task WideShapesKeepTheirStoredFootprintAndHoles(string wkt)
	{
		(UiSession ui, MapView view, _) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Geometry original = new WKTReader().Read(wkt);
			Task create = map.AddEmptyLayerAsync("Wide shapes", FeatureLayer.KindOf(original));
			ui.Pump();
			await create;
			Send(view, "editTool", """ "tool":"Change" """);
			Feature feature = map.Session.Add(original);
			map.PickEditFeature(feature);
			System.Text.Json.JsonElement shape = EditState(view).GetProperty("shape");
			Assert.Equal(original.EnvelopeInternal.MaxX, shape.GetProperty("vertices")[1].GetProperty("lon").GetDouble());
			Assert.Equal(0, shape.GetProperty("mids")[0].GetProperty("lon").GetDouble(), 8);
			Send(view, "editMoveShape", """ "fromLon":0,"fromLat":0,"toLon":1,"toLat":0 """);
			Geometry expected = GeometryEdit.Translate(original, 1, 0);
			Assert.True(expected.EqualsExact(map.EditFeature.Geometry));
			Assert.True(map.SaveEditsNow());
			LayersStore store = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId);
			Geometry saved = Assert.Single(store.ReadTable(map.EditLayer.Record.TableName).Features).Geometry;
			Assert.True(expected.EqualsExact(saved));
			Assert.Equal(original.EnvelopeInternal.Width, saved.EnvelopeInternal.Width);
			Assert.Equal(original.Area, saved.Area);
		}
	}

	[AvaloniaFact]
	public async Task CrossingCornerAndSketchAreRefused()
	{
		(UiSession ui, MapView view, _) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Geometry original = new WKTReader().Read("POLYGON ((179 0, 179.5 0, 179.5 1, 179 1, 179 0))");
			map.PickEditFeature(map.Session.Add(original));
			Send(view, "editMoveVertex", """ "part":0,"ring":0,"index":0,"lat":0,"lon":-179 """);
			Assert.True(original.EqualsExact(map.EditFeature.Geometry));
			Send(view, "editTool", """ "tool":"AddArea" """);
			SketchArea(view, new[] { (10.0, 179.0), (10.0, -179.0), (11.0, 179.0) });
			Assert.Equal(1, map.Session.ChangeCount);
			Assert.Contains("date line", map.Message);
		}
	}

	[AvaloniaFact]
	public async Task ShapeDragAcrossDateLine_UsesTheShortContinuousDistance()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			Send(view, "editPick", "\"id\":" + first.Id);
			double before = map.EditFeature.Geometry.EnvelopeInternal.MinX;
			Send(view, "editMoveShape", "\"fromLat\":39.62,\"fromLon\":179.9,\"toLat\":39.62,\"toLon\":180.1");
			Assert.Equal(before + 0.2, map.EditFeature.Geometry.EnvelopeInternal.MinX, 7);
		}
	}

	[AvaloniaFact]
	public async Task StaleCornerAndSaveMessagesCannotChangeTheCurrentShapeOrSession()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			map.PickEditFeature(first);
			Send(view, "editInsertVertex", """ "part":0,"ring":0,"index":2,"lat":39.6204,"lon":-84.0494 """);
			string late = Message(view, "editDeleteVertex", """ "part":0,"ring":0,"index":3 """);
			map.UndoEditCommand.Execute(null);
			view.OnWebMessage(late);
			Assert.True(first.Geometry.EqualsExact(map.EditFeature.Geometry));

			string delete = Message(view, "editDeleteShape");
			string save = Message(view, "editSave");
			map.PickEditFeature(Parcel(parcels, "CF-0002"));
			view.OnWebMessage(delete);
			Assert.False(map.HasUnsavedEdits);
			map.DiscardEditsNow();
			map.PickEditFeature(first);
			view.OnWebMessage(delete);
			Assert.False(map.HasUnsavedEdits);
			Send(view, "editDeleteShape");
			view.OnWebMessage(save);
			Assert.True(map.HasUnsavedEdits);
		}
	}

	[AvaloniaFact]
	public async Task MessagesDeliveredAfterTheMoveFlushCannotDeleteOrSave()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			await ui.Services.OpeningBackup;
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			map.PickEditFeature(first);
			string destination = Path.Combine(ui.Folder, "moved", "event.sqlite");
			bool delivered = false;
			bool dirty = false;
			bool saved = false;
			ui.Services.DatabaseClosing += _ =>
			{
				delivered = ui.Main.Jobs.IsExclusive;
				Send(view, "editDeleteShape");
				dirty = map.HasUnsavedEdits;
				// A separate pending change makes the Save probe observable even if Delete was fenced.
				map.Session.Delete(Parcel(parcels, "CF-0002").Id);
				Send(view, "editSave");
				saved = !map.HasUnsavedEdits;
			};
			Assert.True(await ui.Services.MoveOrCopyDatabaseAsync(destination, move: true));
			await ui.Services.OpeningBackup;
			Assert.True(delivered);
			Assert.False(dirty);
			Assert.False(saved);
			FeatureLayer stored = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId).ReadTable(parcels.Record.TableName);
			Assert.Equal(parcels.Data.Features.Count, stored.Features.Count);
			Assert.Contains(stored.Features, f => f.Id == first.Id);
		}
	}

	[AvaloniaFact]
	public async Task ClassicAndWebUseOriginalCornersOnBothSidesAndNeverSnapToACut()
	{
		(UiSession ui, MapView view, _) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Geometry original = new WKTReader().Read("POLYGON ((179.996 10, 179.998 10, 179.998 10.002, 179.996 10.002, 179.996 10))");
			map.PickEditFeature(map.Session.Add(original));
			view.Map.SetView(10.001, 179.999, 16);
			Point middle = view.Map.ToScreen(10.001, 179.997);
			Point seam = view.Map.ToScreen(10.001, 180);
			Assert.True(view.Map.DragOnMap(middle, seam));
			Assert.IsType<MultiPolygon>(map.EditFeature.Geometry);
			System.Text.Json.JsonElement shape = EditState(view).GetProperty("shape");
			Assert.Equal(4, shape.GetProperty("vertices").GetArrayLength());
			Assert.Equal(4, shape.GetProperty("mids").GetArrayLength());
			Assert.False(view.Map.SnapLatLon(10.001, 179.99999).Snapped);
			VertexRef east = new VertexRef(0, 0, 1);
			Point corner = view.Map.ToScreen(10, -179.999);
			Assert.Equal(east, view.Map.CornerAt(corner));
			Assert.True(view.Map.DragOnMap(corner, view.Map.ToScreen(10, 179.9995)));
			Assert.Contains("date line", map.Message);
			Send(view, "editMoveVertex", """ "part":0,"ring":0,"index":1,"lat":10,"lon":-179.9985 """);
			Assert.IsType<MultiPolygon>(map.EditFeature.Geometry);
			Assert.Equal(180.0015, MapDateLine.Near(view.Map.EditPaths.Coordinates[1].X, 180), 8);
			Assert.True(view.Map.DragOnMap(seam, middle));
			Polygon joined = Assert.IsType<Polygon>(map.EditFeature.Geometry);
			Assert.Equal(179.9985, joined.Coordinates[1].X, 8);
			Assert.Equal(5, joined.NumPoints);
		}
	}

	[AvaloniaFact]
	public async Task MovingDatabaseSavesAnUnsavedDateLineSplitParcel()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			Feature first = Parcel(parcels, "CF-0001");
			Send(view, "editPick", "\"id\":" + first.Id);
			double delta = 180 - first.Geometry.EnvelopeInternal.Centre.X;
			Send(view, "editMoveShape", $"\"fromLat\":39.62,\"fromLon\":360,\"toLat\":39.62,\"toLon\":{D(360 + delta)}");
			MultiPolygon split = Assert.IsType<MultiPolygon>(ui.Main.Map.EditFeature.Geometry);
			string oldLayers = ui.Store.Database.LayersPath;
			string destination = Path.Combine(ui.Folder, "moved", "event.sqlite");

			Assert.True(await ui.Services.MoveOrCopyDatabaseAsync(destination, move: true));
			await ui.Services.OpeningBackup;
			Assert.False(File.Exists(oldLayers));
			Feature saved = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId)
				.ReadTable(parcels.Record.TableName).Features.Single(f => f.Id == first.Id);
			Assert.True(split.EqualsExact(saved.Geometry));
			Assert.Equal(first["parcel_id"], saved["parcel_id"]);
		}
	}

	[AvaloniaFact]
	public async Task MovesCutAndSaveACrossingParcel_ThenRejoinItOnTheNextDrag()
	{
		(UiSession ui, MapView view, MapLayerViewModel parcels) = await MapEditTests.EditParcels();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Feature first = Parcel(parcels, "CF-0001");
			Send(view, "editPick", "\"id\":" + first.Id);
			double delta = 180 - first.Geometry.EnvelopeInternal.Centre.X;
			Send(view, "editMoveShape", $"\"fromLat\":39.62,\"fromLon\":360,\"toLat\":39.62,\"toLon\":{D(360 + delta)}");
			Assert.Equal(1, map.Session.ChangeCount);
			MultiPolygon split = Assert.IsType<MultiPolygon>(map.EditFeature.Geometry);
			Assert.Equal(2, split.NumGeometries);
			Assert.Equal(first.Geometry.Area, split.Area, 12);
			AssertLocalParts(split, 0.001);
			map.UndoEditCommand.Execute(null);
			Assert.True(first.Geometry.EqualsExact(map.Session.Find(first.Id).Geometry));
			map.RedoEditCommand.Execute(null);
			Assert.True(map.SaveEditsNow());
			LayersStore store = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId);
			Feature reopened = store.ReadTable(parcels.Record.TableName).Features.Single(f => f.Id == first.Id);
			Assert.True(split.EqualsExact(reopened.Geometry));
			Assert.IsType<Polygon>(MapDateLine.Move(reopened.Geometry, -delta, 0));
			Assert.Equal(first["parcel_id"], reopened["parcel_id"]);

			Send(view, "editPick", "\"id\":" + first.Id);
			Send(view, "editMoveShape", """ "fromLat":39.62,"fromLon":539.9999,"toLat":39.62,"toLon":540.0019 """);
			Polygon joined = Assert.IsType<Polygon>(map.EditFeature.Geometry);
			Assert.Equal(first.Geometry.Area, joined.Area, 12);
			Assert.Equal(-179.998 - first.Geometry.EnvelopeInternal.Width / 2, joined.EnvelopeInternal.MinX, 8);
		}
	}

	[Theory]
	[InlineData(0.5, 179.5, 181.5)]
	[InlineData(-0.5, 178.5, 180.5)]
	public void AStraddlingPolygonMovesAsOneShapeIncludingItsHoles(double shift, double west, double east)
	{
		Geometry original = new WKTReader().Read("POLYGON ((179 10, 181 10, 181 12, 179 12, 179 10), (179.25 10.5, 180.75 10.5, 180.75 11.5, 179.25 11.5, 179.25 10.5))");
		Geometry moved = MapDateLine.Move(original, shift, 0);
		AssertLocalParts(moved, 2);
		Assert.Equal(2.5, moved.Area, 10);
		Geometry joined = MapDateLine.Move(moved, -3, 0);
		Polygon local = Assert.IsType<Polygon>(joined);
		Assert.Single(local.InteriorRings);
		Assert.Equal(west - 3, local.EnvelopeInternal.MinX, 10);
		Assert.Equal(east - 3, local.EnvelopeInternal.MaxX, 10);
		Assert.Equal(2.5, local.Area, 10);
	}

	[Fact]
	public void RepeatedLineSegmentsKeepTheirLengthWhenCutAtTheDateLine()
	{
		Geometry original = new WKTReader().Read("LINESTRING (179 10, 181 12, 179 10, 179 11)");
		MultiLineString moved = Assert.IsType<MultiLineString>(MapDateLine.Move(original, 0.25, 0));
		AssertLocalParts(moved, 2);
		Assert.Equal(BuiltFeatureLayer.ToMetres(original).Length, BuiltFeatureLayer.ToMetres(moved).Length, 6);
		Assert.True(GeometryEdit.Translate(original, -3, 0).EqualsExact(MapDateLine.Move(moved, -3.25, 0)));
	}

	[AvaloniaTheory]
	[InlineData("LINESTRING (178 60, 179 70)")]
	[InlineData("LINESTRING (178 60, 179 70, 178 60, 178.5 62, 179 64)")]
	[InlineData("MULTILINESTRING (EMPTY, (178 60, 179 70), (179 70, 178 60), (10 2, 11 3))")]
	[InlineData("POLYGON ((178 60, 179 70, 179 76, 178 76, 178 60), (178.2 70, 178.8 71, 178.8 74, 178.2 74, 178.2 70))")]
	public void ProjectedCutsRestoreTheExactOriginalPathsAfterReopening(string wkt)
	{
		using UiSession ui = new UiSession();
		Geometry original = new WKTReader().Read(wkt);
		Geometry cut = MapDateLine.Move(original, 1.5, 0);
		Assert.True(cut.IsValid);
		static double Middle(double lat1, double lat2) =>
			WebMercator.Latitude((WebMercator.V(lat1) + WebMercator.V(lat2)) / 2);
		foreach (double seam in new double[] { -180, 180 })
		{
			Assert.Contains(cut.Coordinates, c => c.X == seam && Math.Abs(c.Y - Middle(60, 70)) < 1e-10);
			if (original is Polygon)
			{
				Assert.Contains(cut.Coordinates, c => c.X == seam && Math.Abs(c.Y - Middle(70, 71)) < 1e-10);
			}
		}

		LayersStore store = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId);
		FeatureLayer layer = new FeatureLayer("Paths", FeatureLayer.KindOf(original));
		layer.AddFeature(original, 1);
		store.WriteTable("paths", layer);
		EditSession session = new EditSession(store.ReadTable("paths"));
		session.SetGeometry(1, cut, "Move shape");
		store.ApplyEdits("paths", session.ToEdits(), allowLineAndPolygonParts: true);
		LayersStore reopened = LayersStore.Open(ui.Store.Database.LayersPath, ui.Store.Database.DatabaseId);
		Geometry saved = reopened.ReadFeature("paths", 1).Geometry;
		Assert.True(cut.EqualsExact(saved));

		store.WriteTable("copy", reopened.ReadTable("paths"));
		Assert.True(original.EqualsExact(MapDateLine.Move(store.ReadFeature("copy", 1).Geometry, -1.5, 0)));
		Geometry joined = MapDateLine.Move(saved, -1.5, 0);
		Assert.True(original.EqualsExact(joined), joined.AsText());
		if (joined is LineString)
		{
			Geometry edited = GeometryEdit.MoveVertex(joined, new VertexRef(0, 0, 1), new Coordinate(179, 71));
			Assert.Equal(71, edited.Coordinates[1].Y);
			Assert.Equal(original.NumPoints, edited.NumPoints);
		}
		if (joined is Polygon polygon)
		{
			Assert.Single(polygon.InteriorRings);
			Assert.Equal(original.Area, polygon.Area);
		}
		// If an external editor has changed the visible geometry without updating SDE metadata, use the edit.
		Geometry changed = GeometryEdit.Translate(saved, 0, 1);
		Assert.Same(changed, MapDateLine.Continuous(changed));
	}

	[Fact]
	public void ARealCutOfAWidePolygonPreservesItsWidthHoleAndExactHorizontalEdges()
	{
		Geometry original = new WKTReader().Read(
			"POLYGON ((-100 10, 100 10, 100 20, -100 20, -100 10), (-3 12, 3 12, 3 15, -3 15, -3 12))");
		MultiPolygon cut = Assert.IsType<MultiPolygon>(MapDateLine.Move(original, 179, 0));
		Assert.Equal(200, cut.Geometries.Sum(p => p.EnvelopeInternal.Width));
		Assert.Equal(1982, cut.Area);
		Assert.True(cut.Covers(cut.Factory.CreatePoint(new Coordinate(180, 10))));
		Assert.False(cut.Covers(cut.Factory.CreatePoint(new Coordinate(180, 13))));
		Assert.False(cut.Covers(cut.Factory.CreatePoint(new Coordinate(-180, 13))));
		Assert.True(original.EqualsExact(MapDateLine.Move(cut, -179, 0)));
	}

	[Fact]
	public void CoincidentLineEndsInARealMultipartFeatureStayIndependent()
	{
		Geometry original = new WKTReader().Read("MULTILINESTRING ((179 60, 180 65), (-180 65, -179 70))");
		MultiLineString moved = Assert.IsType<MultiLineString>(MapDateLine.Move(original, 2, 0));
		Assert.Equal(2, moved.NumGeometries);
		Assert.Equal(moved.GetGeometryN(0).Coordinates[^1], moved.GetGeometryN(1).Coordinates[0]);
	}

	[Theory]
	[InlineData("LINESTRING Z (178 60 10, 179 70 12)")]
	[InlineData("LINESTRING M (178 60 10, 179 70 12)")]
	public void SplittingWouldLoseElevationsOrMeasures(string wkt)
	{
		Geometry original = new WKTReader().Read(wkt);
		Assert.Throws<ArgumentException>(() => MapDateLine.Move(original, 1.5, 0));
		Assert.Equal(178, original.Coordinates[0].X);
	}

	private static void AssertLocalParts(Geometry geometry, double maxWidth)
	{
		Assert.True(geometry.IsValid);
		for (int i = 0; i < geometry.NumGeometries; i++)
		{
			Envelope part = geometry.GetGeometryN(i).EnvelopeInternal;
			Assert.InRange(part.Width, 0, maxWidth);
			Assert.InRange(part.MinX, -180, 180);
			Assert.InRange(part.MaxX, -180, 180);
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
