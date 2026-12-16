using System.Text.Json;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.Gis;
using Sde.Gis.Editing;
using Sde.Gis.Features;

namespace Sde.App.Views;

/// <summary>
/// Edit mode on the interactive map. The page only draws and reports what the person did (a click, a drag, a key);
/// every change goes through the view model the way <see cref="MapCanvas"/>'s editing does, and the page is sent the
/// result in the next state push. New positions are snapped here, with the same snapping Classic uses.
/// </summary>
public partial class MapView
{
	/// <summary>The "edit" part of the state pushed to the page: null outside Edit mode.</summary>
	internal object WebEditState()
	{
		if (_vm == null || !_vm.IsEdit)
		{
			return null;
		}
		return new
		{
			layers = _vm.EditableLayers.Select(l => new { key = l.Key, name = l.Name }).ToArray(),
			layerKey = _vm.EditLayer?.Key,
			session = _vm.EditSessionId,
			revision = _vm.Session?.Revision ?? 0,
			tools = _vm.EditLayer == null ? [] : _vm.EditTools.Select(t => new { tool = t.Tool.ToString(), label = t.Label }).ToArray(),
			tool = _vm.EditTool.ToString(),
			snap = _vm.SnapToShapes,
			status = _vm.EditStatus,
			hasUnsaved = _vm.HasUnsavedEdits,
			canUndo = _vm.CanUndoEdit,
			canRedo = _vm.CanRedoEdit,
			undoText = _vm.UndoEditText,
			redoText = _vm.RedoEditText,
			shape = _vm.EditTool == MapEditTool.Change ? WebEditShape(_vm.EditFeature) : null,
		};
	}

	/// <summary>The picked shape for the page: its corners, and the middle of each edge (found in metres, as Classic does).</summary>
	private object WebEditShape(Feature picked)
	{
		Geometry g = picked == null ? null : Surface.EditPaths;
		GeometryKind kind = FeatureLayer.KindOf(g);
		if (g == null || g.IsEmpty || kind == GeometryKind.Unknown)
		{
			return null;
		}
		return new
		{
			id = picked.Id,
			kind = kind.ToString(),
			vertices = GeometryEdit.Vertices(g).Select(v => new { part = v.Ref.Part, ring = v.Ref.Ring, index = v.Ref.Index, lat = v.At.Y, lon = v.At.X }).ToArray(),
			mids = GeometryEdit.Edges(BuiltFeatureLayer.ToMetres(g)).Select(e =>
			{
				(double lon, double lat) = WebMercator.FromMetres((e.A.X + e.B.X) / 2, (e.A.Y + e.B.Y) / 2);
				return new { part = e.From.Part, ring = e.From.Ring, index = e.From.Index, lat, lon };
			}).ToArray(),
		};
	}

	/// <summary>A late gesture must still refer to the session, layer and exact shape it began on.</summary>
	private bool CurrentEditMessage(string type, JsonElement root)
	{
		if (_vm?.IsEdit != true || !root.TryGetProperty("editSession", out JsonElement session)
			|| !session.TryGetGuid(out Guid id) || id != _vm.EditSessionId
			|| !root.TryGetProperty("editLayer", out JsonElement layer) || layer.GetString() != _vm.EditLayer?.Key)
		{
			return false;
		}
		if (type is "editMoveVertex" or "editInsertVertex" or "editDeleteVertex" or "editMoveShape" or "editDeleteShape")
		{
			return PickedShape() != null && root.TryGetProperty("editFeature", out JsonElement feature)
				&& feature.ValueKind == JsonValueKind.Number && feature.TryGetInt64(out long fid) && fid == _vm.EditFeature.Id
				&& root.TryGetProperty("editRevision", out JsonElement revision) && revision.TryGetInt32(out int r) && r == _vm.Session?.Revision;
		}
		return true;
	}

	/// <summary>One of the page's edit messages; false when <paramref name="type"/> isn't one of them.</summary>
	private bool HandleWebEditMessage(string type, JsonElement root)
	{
		if (_vm == null || !type.StartsWith("edit", StringComparison.Ordinal) || !_vm.IsEdit)
		{
			return false;
		}
		switch (type)
		{
			case "editLayer":
				string key = root.GetProperty("key").GetString();
				_vm.EditLayer = _vm.EditableLayers.FirstOrDefault(l => l.Key == key);
				break;
			case "editTool":
				string tool = root.GetProperty("tool").GetString();
				_vm.SelectedEditTool = _vm.EditTools.FirstOrDefault(t => t.Tool.ToString() == tool);
				break;
			case "editSnap":
				_vm.SnapToShapes = root.GetProperty("on").GetBoolean();
				break;
			case "editPoint":
				if (_vm.EditLayer != null && _vm.EditTool == MapEditTool.AddPoint && SnapForEdit(root) is (double lat, double lon, _))
				{
					_vm.AddEditPoint(GisSetup.Factory.CreatePoint(new Coordinate(lon, lat)));
				}
				break;
			case "editProbe":
				if (root.TryGetProperty("probe", out JsonElement probe) && probe.TryGetInt64(out long request))
				{
					WebSnapRing(SnapForEdit(root) is (double pLat, double pLon, true) ? (pLat, pLon) : null, request);
				}
				break;
			case "editPick":
				if (_vm.EditTool == MapEditTool.Change)
				{
					_vm.PickEditFeature(root.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.Number ? _vm.Session?.Find(id.GetInt64()) : null);
				}
				break;
			case "editMoveVertex" or "editInsertVertex" or "editDeleteVertex":
				ChangeCorner(type, root);
				break;
			case "editMoveShape":
				MoveShape(root);
				break;
			case "editDeleteShape":
				_vm.DeleteEditFeatureCommand.Execute(null);
				break;
			case "editUndo":
				_vm.UndoEditCommand.Execute(null);
				break;
			case "editRedo":
				_vm.RedoEditCommand.Execute(null);
				break;
			case "editSave":
				_vm.SaveEditsCommand.Execute(null);
				break;
			case "editDiscard":
				_vm.DiscardEditsCommand.Execute(null);
				break;
			default:
				return false;
		}
		return true;
	}

	private void MoveShape(JsonElement root)
	{
		if (PickedShape() is not Geometry { IsEmpty: false } shape)
		{
			return;
		}
		if (FeatureLayer.KindOf(shape) == GeometryKind.Unknown)
		{
			_vm.Message = "This type of shape can't be moved on the map.";
			return;
		}
		if (!TryLatLon(root, out LatLon from, "fromLat", "fromLon", continuous: true)
			|| !TryLatLon(root, out LatLon to, "toLat", "toLon", continuous: true)
			|| Math.Abs(to.Longitude - from.Longitude) > 360)
		{
			_vm.Message = "The drop is outside the supported map area.";
			return;
		}
		try
		{
			double y1 = WebMercator.ToMetres(0, from.Latitude).Y;
			double y2 = WebMercator.ToMetres(0, to.Latitude).Y;
			Geometry moved = MapDateLine.Move(shape, to.Longitude - from.Longitude, y2 - y1);
			_vm.ChangeEditShape(moved, "Move shape");
		}
		catch (Exception ex) when (ex is ArgumentException or TopologyException)
		{
			_vm.Message = "Couldn't move this shape. " + ex.Message;
		}
		QueueWebPush();
	}

	/// <summary>The shape picked to change, or null (not while a drawing tool is chosen).</summary>
	private Geometry PickedShape() => _vm.EditTool == MapEditTool.Change ? _vm.EditFeature?.Geometry : null;

	/// <summary>A corner of the picked shape moved, added on an edge (after the corner named) or taken away.</summary>
	private void ChangeCorner(string type, JsonElement root)
	{
		if (PickedShape() == null || Surface.EditPaths is not Geometry shape)
		{
			return;
		}
		VertexRef at = new VertexRef(root.GetProperty("part").GetInt32(), root.GetProperty("ring").GetInt32(), root.GetProperty("index").GetInt32());
		if (GeometryEdit.VertexAt(shape, at) == null)
		{
			return;
		}
		if (type == "editDeleteVertex")
		{
			Surface.DeleteCorner(at);
			return;
		}
		if (!TryLatLon(root, out LatLon dropped))
		{
			return;
		}
		bool moving = type == "editMoveVertex";
		(double lat, double lon, _) = Surface.SnapLatLon(dropped.Latitude, dropped.Longitude, onPicked: true, moving ? at : null);
		Surface.ChangeCorner(at, new Coordinate(lon, lat), moving);
		QueueWebPush();
	}

	/// <summary>The message's "lat" and "lon" snapped as a click on the Classic map would be, or null when they aren't a valid position.</summary>
	private (double Latitude, double Longitude, bool Snapped)? SnapForEdit(JsonElement root) =>
		TryLatLon(root, out LatLon at) ? Surface.SnapLatLon(at.Latitude, at.Longitude) : null;

	/// <summary>Tells the page where the snapping ring goes (null: nowhere).</summary>
	private void WebSnapRing((double Latitude, double Longitude)? at, long request)
	{
		if (IsWebMapActive && _webJsReady)
		{
			WebMap.ExecuteScript(at is (double lat, double lon)
				? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"window.sdeMap && window.sdeMap.showSnap({lat:R},{lon:R},{request});")
				: FormattableString.Invariant($"window.sdeMap && window.sdeMap.showSnap(null,null,{request});"));
		}
	}

	/// <summary>The corners of a finished line or area, each snapped (a corner that snapped already stays put).</summary>
	private List<LatLon> SnapSketch(List<LatLon> points) =>
		points.Select(p => Surface.SnapLatLon(p.Latitude, p.Longitude)).Select(s => new LatLon(s.Latitude, s.Longitude)).ToList();
}
