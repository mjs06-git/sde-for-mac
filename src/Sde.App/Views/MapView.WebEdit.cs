using System.Text.Json;
using NetTopologySuite.Geometries;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.Gis;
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
	private object WebEditState()
	{
		if (_vm == null || !_vm.IsEdit)
		{
			return null;
		}
		return new
		{
			layers = _vm.EditableLayers.Select(l => new { key = l.Key, name = l.Name }).ToArray(),
			layerKey = _vm.EditLayer?.Key,
			tools = _vm.EditLayer == null ? [] : _vm.EditTools.Select(t => new { tool = t.Tool.ToString(), label = t.Label }).ToArray(),
			tool = _vm.EditTool.ToString(),
			snap = _vm.SnapToShapes,
			status = _vm.EditStatus,
			hasUnsaved = _vm.HasUnsavedEdits,
		};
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
				if (_vm.EditLayer != null && _vm.EditTool == MapEditTool.AddPoint)
				{
					(double lat, double lon, _) = SnapForEdit(root);
					_vm.AddEditPoint(GisSetup.Factory.CreatePoint(new Coordinate(lon, lat)));
				}
				break;
			case "editProbe":
				(double pLat, double pLon, bool snapped) = SnapForEdit(root);
				WebSnapRing(snapped ? (pLat, pLon) : null);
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

	/// <summary>The message's "lat" and "lon" snapped as a click on the Classic map would be.</summary>
	private (double Latitude, double Longitude, bool Snapped) SnapForEdit(JsonElement root) =>
		Surface.SnapLatLon(root.GetProperty("lat").GetDouble(), root.GetProperty("lon").GetDouble());

	/// <summary>Tells the page where the snapping ring goes (null: nowhere).</summary>
	private void WebSnapRing((double Latitude, double Longitude)? at)
	{
		if (IsWebMapActive && _webJsReady)
		{
			WebMap.ExecuteScript(at is (double lat, double lon)
				? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"window.sdeMap && window.sdeMap.showSnap({lat:R},{lon:R});")
				: "window.sdeMap && window.sdeMap.showSnap(null);");
		}
	}

	/// <summary>The corners of a finished line or area, each snapped (a corner that snapped already stays put).</summary>
	private List<LatLon> SnapSketch(List<LatLon> points) =>
		points.Select(p => Surface.SnapLatLon(p.Latitude, p.Longitude)).Select(s => new LatLon(s.Latitude, s.Longitude)).ToList();
}
