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

public partial class MapView
{
	// ───────────── JS → C# Message Handling ─────────────

	internal void OnWebMessage(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			JsonElement root = doc.RootElement;
			string type = root.TryGetProperty("type", out JsonElement t) ? t.GetString() : null;
			// The native page can already have posted input when the window disables itself for a move.
			// Keep lifecycle notifications flowing, but do not mutate the outgoing session after its flush.
			if (_vm?.Shell.Jobs.IsExclusive == true && type is not ("ready" or "failed" or "jsError" or "snapshot"))
			{
				return;
			}
			if ((type?.StartsWith("edit", StringComparison.Ordinal) == true || type == "sketchChanged" && _vm?.IsEdit == true
				|| root.TryGetProperty("editSession", out _)) && !CurrentEditMessage(type, root))
			{
				QueueWebPush();
				return;
			}
			switch (type)
			{
				case "ready":
					_webJsReady = true;
					_snapshotInFlight = false;
					PushStateToWebMap();
					if (_restoreWebViewport)
					{
						_restoreWebViewport = false;
						SyncWebMapViewportFromSurface();
					}
					else if (_vm != null && _vm.Visible.Any(p => p.HasLocation))
					{
						WebFitToMarkers();
					}
					break;

				case "viewChanged":
					if (_vm != null)
					{
						double cLat = root.GetProperty("centerLat").GetDouble();
						double cLon = root.GetProperty("centerLon").GetDouble();
						double zoom = root.GetProperty("zoom").GetDouble();
						double minLon = root.GetProperty("minLon").GetDouble();
						double minLat = root.GetProperty("minLat").GetDouble();
						double maxLon = root.GetProperty("maxLon").GetDouble();
						double maxLat = root.GetProperty("maxLat").GetDouble();
						// Bounds may straddle the date line, but must remain a finite, continuous rectangle.
						if (!ValidLatLon(cLat, cLon) || !double.IsFinite(zoom) || zoom < 0 || zoom > 24
							|| !double.IsFinite(minLon) || !double.IsFinite(maxLon) || minLon >= maxLon
							|| minLon < cLon - 360 || maxLon > cLon + 360 || cLon < minLon || cLon > maxLon
							|| !ValidLatLon(minLat, cLon) || !ValidLatLon(maxLat, cLon) || minLat >= maxLat || cLat < minLat || cLat > maxLat)
						{
							break;
						}
						// Keep hidden MapCanvas synced so Print Map… (200-DPI MapPrinter) and Edit mode match exactly.
						Surface.SetView(cLat, cLon, zoom + MapLibreZoomOffset);
						_vm.ViewExtent = new MapExtent(minLon, minLat, maxLon, maxLat);
						_analysis.ViewChanged(_vm.ViewExtent);
						RequestSnapshot();
					}
					break;

				case "markerClicked":
					if (_vm != null && Guid.TryParse(root.GetProperty("id").GetString(), out Guid mid))
					{
						bool add = root.TryGetProperty("add", out JsonElement a) && a.GetBoolean();
						_vm.ClickStructure(mid, add);
					}
					break;

				case "featureClicked":
					if (_vm != null)
					{
						string layerKey = root.GetProperty("layerKey").GetString();
						long fid = root.GetProperty("featureId").GetInt64();
						bool add = root.TryGetProperty("add", out JsonElement a) && a.GetBoolean();
						Feature feat = FindFeature(layerKey, fid);
						if (feat != null)
						{
							_vm.ClickFeature(layerKey, feat, add);
						}
					}
					break;

				case "mapClicked":
					if (_vm != null && TryLatLon(root, out LatLon clicked))
					{
						_vm.ClickMap(clicked.Latitude, clicked.Longitude);
					}
					break;

				case "areaSelected":
					if (_vm != null)
					{
						List<Guid> ids = new();
						foreach (JsonElement el in root.GetProperty("ids").EnumerateArray())
						{
							if (Guid.TryParse(el.GetString(), out Guid id))
							{
								ids.Add(id);
							}
						}
						bool add = root.TryGetProperty("add", out JsonElement a) && a.GetBoolean();
						_vm.SelectArea(ids, add);
						if (root.TryGetProperty("corners", out JsonElement corners))
						{
							if (TryLatLons(corners, out List<LatLon> area, continuous: true))
							{
								_vm.NoteArea(area);
							}
							else
							{
								_vm.Message = "This box can't be saved as a zone. Draw a smaller area on the map.";
							}
						}
					}
					break;

				case "featuresSelected":
					if (_vm != null)
					{
						string layerKey = root.GetProperty("layerKey").GetString();
						HashSet<long> fids = new();
						foreach (JsonElement el in root.GetProperty("featureIds").EnumerateArray())
						{
							fids.Add(el.GetInt64());
						}
						bool add = root.TryGetProperty("add", out JsonElement a) && a.GetBoolean();
						List<Feature> matches = FindFeatures(layerKey, fids);
						_vm.SelectFeatures(layerKey, matches, add);
					}
					break;

				case "markerDragged":
					if (_vm != null && Guid.TryParse(root.GetProperty("id").GetString(), out Guid dragId))
					{
						if (TryLatLon(root, out LatLon to))
						{
							_ = _vm.DragStructureAsync(dragId, to);
						}
						else
						{
							QueueWebPush();   // puts the dot back where it was
						}
					}
					break;

				case "sketchChanged":
					if (_vm != null)
					{
						bool finished = root.TryGetProperty("finished", out JsonElement f) && f.GetBoolean();
						bool selecting = _vm.IsSelect && _vm.IsPolygonSelect;
						if (TryLatLons(root.GetProperty("points"), out List<LatLon> pts, continuous: selecting))
						{
							_vm.SketchChanged(_vm.IsEdit && finished ? SnapSketch(pts) : pts, finished);
							QueueWebPush();
						}
						else if (finished && selecting)
						{
							_vm.Message = "Draw a smaller area on the map.";
							OnClearSketchRequested();
							QueueWebPush();
						}
						else if (finished)
						{
							_vm.Message = "This drawing must stay within one side of the date line.";
							QueueWebPush();
						}
					}
					break;

				case "setMode":
					if (_vm != null && Enum.TryParse(root.GetProperty("mode").GetString(), out MapMode mode) && Enum.IsDefined(mode))
					{
						_vm.SetModeCommand.Execute(mode);
					}
					break;

				case "togglePolygonSelect":
					if (_vm != null)
					{
						_vm.IsPolygonSelect = !_vm.IsPolygonSelect;
					}
					break;

				case "setSelectTarget":
					if (_vm != null)
					{
						string key = root.TryGetProperty("key", out JsonElement k) ? k.GetString() : null;
						_vm.SelectTarget = string.IsNullOrEmpty(key)
							? _vm.StructuresLayer
							: _vm.SelectableLayers.FirstOrDefault(l => l.Key == key) ?? _vm.StructuresLayer;
					}
					break;

				case "selectByAttribute":
					_vm?.SelectByAttributeCommand.Execute(null);
					break;

				case "selectByLocation":
					_vm?.SelectByLocationCommand.Execute(null);
					break;

				case "setPlaceTarget":
					if (_vm != null && Guid.TryParse(root.GetProperty("id").GetString(), out Guid placeId))
					{
						_vm.PlaceTarget = _vm.PlaceChoices.FirstOrDefault(p => p.Id == placeId);
					}
					break;

				case "setFieldOnSelection":
					_vm?.SetFieldOnSelectionCommand.Execute(null);
					break;

				case "assignSelection":
					_vm?.AssignSelectionCommand.Execute(null);
					break;

				case "copyValues":
					_vm?.CopyValuesCommand.Execute(null);
					break;

				case "setMeasureArea":
					if (_vm != null)
					{
						_vm.MeasureArea = root.GetProperty("area").GetBoolean();
					}
					break;

				case "clearMeasurement":
					_vm?.ClearMeasurementCommand.Execute(null);
					break;

				case "highlightNext":
					_vm?.HighlightNext(root.TryGetProperty("back", out JsonElement back) && back.GetBoolean());
					break;

				case "openHighlighted":
					_vm?.OpenSelectedCommand.Execute(null);
					break;

				case "menuAction":
					if (_vm != null && TryLatLon(root, out LatLon menuAt))
					{
						Guid? target = root.TryGetProperty("id", out JsonElement idEl) && Guid.TryParse(idEl.GetString(), out Guid tid) ? tid : null;
						_ = _vm.MenuAction(root.GetProperty("action").GetString(), target, menuAt.Latitude, menuAt.Longitude);
					}
					break;

				case "toggleLegend":
					_vm?.ToggleLegendCommand.Execute(null);
					break;

				case "setDisplay":
					if (_vm != null && Enum.TryParse(root.GetProperty("display").GetString(), out StructureDisplay display) && Enum.IsDefined(display))
					{
						_vm.Display = display;
					}
					break;

				case "printSelection":
					// The reports the Classic bar's Reports menu lists.
					string kind = root.GetProperty("kind").GetString();
					if (_vm != null && kind is "Summary" or "Summary-NoPhotos" or "Detail" or "Detail-NoPhotos" or "PercentDamaged" or "Community")
					{
						_vm.PrintSelectionCommand.Execute(kind);
					}
					break;

				case "webMapOfSelection":
					_vm?.WebMapOfSelectionCommand.Execute(null);
					break;

				case "saveZone":
					_vm?.SaveZoneCommand.Execute(null);
					break;

				case "showChecked":
					_vm?.ShowCheckedCommand.Execute(null);
					break;

				case "clearChecked":
					_vm?.ClearCheckedCommand.Execute(null);
					break;

				case "showSelectionInTable":
					_vm?.ShowSelectionInTableCommand.Execute(null);
					break;

				case "clearLayerSelection":
					_vm?.ClearSelectionCommand.Execute(null);
					break;

				case "fitAll":
					_vm?.FitToStructuresCommand.Execute(null);
					break;

				case "shortcut":
					HandleForwardedShortcut(root);
					break;

				case "snapshot":
					_snapshotInFlight = false;
					ApplyBackdropSnapshot(root.TryGetProperty("dataUrl", out JsonElement u) ? u.GetString() : null);
					break;

				case "failed":
					FallBackToClassic(root.TryGetProperty("reason", out JsonElement why) ? why.GetString() : "of a problem in its page");
					break;

				case "jsError":
					string where = root.TryGetProperty("source", out JsonElement src) ? $"{src.GetString()}:{(root.TryGetProperty("line", out JsonElement ln) ? ln.GetInt32() : 0)}" : "";
					Services.AppLog.Write($"Map page script error {where}: {(root.TryGetProperty("message", out JsonElement msg) ? msg.GetString() : "")}");
					// Before "ready" a script error means the map never starts, so don't wait out the timeout.
					if (!_webJsReady)
					{
						FallBackToClassic("of a script error in its page");
					}
					break;

				default:
					HandleWebEditMessage(type ?? "", root);
					break;
			}
		}
		catch (Exception ex)
		{
			Services.AppLog.Write("MapWebView message handling failed", ex);
		}
	}

	/// <summary>A position the page sent: finite, latitude within 90 and longitude within 180.</summary>
	internal static bool ValidLatLon(double lat, double lon) =>
		double.IsFinite(lat) && double.IsFinite(lon) && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;

	/// <summary>The element's position (its "lat" and "lon", or the names given), when it is a valid one.</summary>
	private static bool TryLatLon(JsonElement el, out LatLon at, string lat = "lat", string lon = "lon", bool continuous = false)
	{
		at = new LatLon(el.GetProperty(lat).GetDouble(), el.GetProperty(lon).GetDouble());
		return double.IsFinite(at.Latitude) && Math.Abs(at.Latitude) <= 90 && double.IsFinite(at.Longitude)
			&& (continuous || Math.Abs(at.Longitude) <= 180);
	}

	/// <summary>Every position in the array, or false when any of them isn't valid.</summary>
	private static bool TryLatLons(JsonElement array, out List<LatLon> points, bool continuous = false)
	{
		points = new List<LatLon>();
		foreach (JsonElement el in array.EnumerateArray())
		{
			if (!TryLatLon(el, out LatLon at, continuous: continuous))
			{
				return false;
			}
			points.Add(at);
		}
		if (!continuous || points.Count == 0)
		{
			return true;
		}
		double west = points.Min(p => p.Longitude);
		double width = points.Max(p => p.Longitude) - west;
		if (width >= 360)
		{
			return false;
		}
		double middle = west + width / 2;
		double canonical = MapDateLine.Wrap(middle);
		points = points.Select(p => p with { Longitude = canonical + (p.Longitude - middle) }).ToList();
		return true;
	}

	/// <summary>
	/// A Command shortcut the window's menus define, pressed while the page has the focus (the page doesn't pass key
	/// presses on to the app, so it sends the ones the menus use). The digits are the sidebar's pages in its order.
	/// </summary>
	internal void HandleForwardedShortcut(JsonElement root)
	{
		MainViewModel main = _hostMain ?? TopLevel.GetTopLevel(this)?.DataContext as MainViewModel;
		if (main == null)
		{
			return;
		}
		string key = root.TryGetProperty("key", out JsonElement k) ? k.GetString() : null;
		bool shift = root.TryGetProperty("shift", out JsonElement s) && s.GetBoolean();
		bool alt = root.TryGetProperty("alt", out JsonElement a) && a.GetBoolean();
		bool ctrl = root.TryGetProperty("ctrl", out JsonElement c) && c.GetBoolean();
		System.Windows.Input.ICommand command = key switch
		{
			"k" => main.Palette.OpenCommand,
			"s" => ctrl ? main.ToggleSidebarCommand : main.SaveCommand,
			"i" => alt ? main.Structures.ToggleInspectorCommand : shift ? main.OpenSourceImportCommand : main.ImportExport.ChooseSdeFolderCommand,
			"e" => main.ImportExport.ExportAllCommand,
			"o" => main.Settings.OpenDatabaseCommand,
			"f" => main.FindCommand,
			"z" => shift ? main.RedoCommand : main.UndoCommand,
			"[" => alt ? main.PreviousStepCommand : main.GoBackCommand,
			"]" => alt ? main.NextStepCommand : main.GoForwardCommand,
			"escape" => main.EscapeCommand,
			_ => null,
		};
		if (key == "n")
		{
			main.Structures.NewStructureCommand.Execute(shift ? "2" : "1");
		}
		else if (key?.Length == 1 && char.IsAsciiDigit(key[0]) && main.SidebarItems.FirstOrDefault(i => i.Number == key[0] - '0') is Sde.App.ViewModels.Shell.NavItemViewModel item)
		{
			main.ShowCommand.Execute(item.Page);
		}
		else
		{
			command?.Execute(null);
		}
	}
}
