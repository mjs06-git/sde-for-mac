using System.Globalization;
using Sde.Core.Field;
using Sde.Core.Records;
using Sde.Reports;

namespace Sde.App.ViewModels;

/// <summary>The interactive map's right-click menu: what each item does, for a structure or for a spot on the map.</summary>
public sealed partial class MapViewModel
{
	/// <summary>
	/// Runs an item from the right-click menu. With <paramref name="structureId"/> it acts on that structure; otherwise on
	/// the spot clicked (<paramref name="latitude"/>, <paramref name="longitude"/>). Unknown items are ignored.
	/// </summary>
	public async Task MenuAction(string action, Guid? structureId, double latitude, double longitude)
	{
		MapPointViewModel p = structureId is Guid id ? _all.FirstOrDefault(x => x.Id == id) : null;
		switch (action)
		{
			case "open" when p != null:
				OpenStructure(p.Id);
				break;
			case "caseFile" when p != null:
				_main.ShowCaseFile(p.Id);
				break;
			// Not from Edit: leaving it goes through SetMode, which asks about unsaved edits first.
			case "setLocation" when p != null && Mode != MapMode.Edit:
				Mode = MapMode.SetLocation;
				PlaceTarget = p;
				break;
			case "directions":
				string link = p != null && _app.Store.GetProperty(p.Id) is PropertyRecord record
					? FieldKit.MapsLink(record, _app.Store.Reference)
					: RouteOrder.MapsLink(new RouteStop(Guid.Empty, latitude, longitude));
				if (link != null)
				{
					_app.Dialogs.Open(link);
				}
				break;
			case "copyCoordinates":
				(double lat, double lon) = p?.HasLocation == true ? (p.Latitude, p.Longitude) : (latitude, longitude);
				string text = string.Create(CultureInfo.InvariantCulture, $"{lat:0.000000}, {lon:0.000000}");
				await _app.Dialogs.CopyTextAsync(text);
				Message = "Copied " + text;
				break;
		}
	}
}
