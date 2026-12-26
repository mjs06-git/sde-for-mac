using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Maps;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;
using Sde.Gis.Features;
using Sde.Gis.Styles;

namespace Sde.App.ViewModels;

/// <summary>A saved inspection zone's row in the Zones list.</summary>
public sealed partial class MapZoneViewModel(MapZoneRecord record, string team, MapViewModel map) : ObservableObject
{
	public MapZoneRecord Record { get; } = record;

	public Guid Id => Record.ZoneID;

	/// <summary>The name; editing it in the list renames the zone.</summary>
	public string Name
	{
		get => Record.Name;
		set
		{
			if (!string.IsNullOrWhiteSpace(value) && value.Trim() != Record.Name)
			{
				map.RenameZone(this, value.Trim());
				OnPropertyChanged();
				OnPropertyChanged(nameof(ShowName));
				OnPropertyChanged(nameof(SelectName));
				OnPropertyChanged(nameof(AssignName));
				OnPropertyChanged(nameof(DeleteName));
			}
		}
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(TeamText))]
	public partial string Team { get; set; } = team;

	/// <summary>"North crew", or "No team yet".</summary>
	public string TeamText => Team ?? "No team yet";

	/// <summary>The zone is outlined on the map.</summary>
	[ObservableProperty]
	public partial bool IsShown { get; set; }

	partial void OnIsShownChanged(bool value) => map.ZoneShownChanged();

	/// <summary>The corners as longitude and latitude.</summary>
	public IReadOnlyList<LatLon> Corners => JsonSerializer.Deserialize<double[][]>(Record.Ring).Select(p => new LatLon(p[1], p[0])).ToList();

	public string ShowName => "Show " + Name + " on the map";

	public string SelectName => "Select the structures inside " + Name;

	public string AssignName => "Assign the structures inside " + Name + " to a team";

	public string DeleteName => "Delete the zone " + Name;

	[RelayCommand]
	private void Select() => map.SelectZone(this);

	[RelayCommand]
	private Task Assign() => map.AssignZone(this);

	[RelayCommand]
	private void Delete() => map.DeleteZone(this);
}

/// <summary>The Map page's inspection zones: areas drawn once, kept by name, and used to select or assign what is inside.</summary>
public sealed partial class MapViewModel
{
	/// <summary>The saved zones of this database, oldest first.</summary>
	public ObservableCollection<MapZoneViewModel> Zones { get; } = new();

	public bool HasZones => Zones.Count > 0;

	private int _zoneRevision;
	private MapFeatureLayer _zoneLayer;

	/// <summary>The corners of the area drawn last (box, polygon or lasso) while its structures are still selected, or null.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasLastArea))]
	public partial IReadOnlyList<LatLon> LastArea { get; set; }

	public bool HasLastArea => LastArea != null;

	/// <summary>The map drew a box, polygon or lasso: it is what "Save as Zone" keeps. Call after the area selected.</summary>
	public void NoteArea(IReadOnlyList<LatLon> corners) => LastArea = corners.Count >= 3 ? corners : null;

	private void ReadZones()
	{
		Zones.Clear();
		_zoneLayer = null;
		try
		{
			Dictionary<Guid, string> teams = _app.Store.GetTeams(activeOnly: false).ToDictionary(t => t.TeamID, t => t.Name);
			foreach (MapZoneRecord row in _app.Store.GetMapZones())
			{
				Zones.Add(new MapZoneViewModel(row, row.TeamID is Guid t && teams.TryGetValue(t, out string n) ? n : null, this));
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't read the inspection zones", ex);
		}
		OnPropertyChanged(nameof(HasZones));
	}

	/// <summary>Selection bar, then Save as Zone: names the area just drawn and keeps it.</summary>
	[RelayCommand]
	private async Task SaveZone()
	{
		if (LastArea is not IReadOnlyList<LatLon> corners)
		{
			return;
		}
		string name = await _app.Sheets.ShowAsync<string>(new NameSheetViewModel("Save as zone", "Name", "For example: North bank"));
		if (name == null)
		{
			return;
		}
		try
		{
			MapZoneRecord row = _app.Store.SaveMapZone(new MapZoneRecord { Name = name, Ring = JsonSerializer.Serialize(corners.Select(c => new[] { c.Longitude, c.Latitude })) });
			Zones.Add(new MapZoneViewModel(row, null, this) { IsShown = true });
			ZoneShownChanged();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't save the zone", ex);
			return;
		}
		OnPropertyChanged(nameof(HasZones));
		Message = $"Saved the zone {name}.";
	}

	/// <summary>The property ids of the structures inside a zone (the same test as drawing the area).</summary>
	public List<Guid> StructuresInZone(MapZoneViewModel zone) => StructuresIn(MapDateLine.SelectionArea(zone.Corners));

	internal void SelectZone(MapZoneViewModel zone) => SelectArea(StructuresInZone(zone), add: false);

	/// <summary>Gives the structures inside a zone to a team, through the same sheet and store call as "Assign to Team" on a selection.</summary>
	internal async Task AssignZone(MapZoneViewModel zone)
	{
		List<Guid> structures = StructuresInZone(zone);
		if (structures.Count == 0)
		{
			Message = $"No structures are inside {zone.Name}.";
			return;
		}
		AssignTeamSheetViewModel sheet = new AssignTeamSheetViewModel(_app, structures, zone.Record.TeamID);
		if (await _app.Sheets.ShowAsync(sheet) is string done)
		{
			Guid? was = zone.Record.TeamID;
			try
			{
				zone.Record.TeamID = sheet.AssignedTeam.TeamID;
				_app.Store.SaveMapZone(zone.Record);
				zone.Team = sheet.AssignedTeam.Name;
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				zone.Record.TeamID = was;
				_app.Errors.Show("Couldn't remember the zone's team", ex);
			}
			Message = done;
			_structureFeatures = null;
			RefreshTable();
		}
	}

	internal void RenameZone(MapZoneViewModel zone, string name)
	{
		string was = zone.Record.Name;
		try
		{
			zone.Record.Name = name;
			_app.Store.SaveMapZone(zone.Record);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			zone.Record.Name = was;
			_app.Errors.Show("Couldn't rename the zone", ex);
		}
		ZoneShownChanged();
	}

	internal void DeleteZone(MapZoneViewModel zone)
	{
		try
		{
			_app.Store.DeleteMapZone(zone.Id);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't delete the zone", ex);
			return;
		}
		Zones.Remove(zone);
		OnPropertyChanged(nameof(HasZones));
		ZoneShownChanged();
		Message = $"Deleted the zone {zone.Name}.";
	}

	/// <summary>A zone was shown, hidden, renamed or deleted: the outlines are built again and the map draws them.</summary>
	internal void ZoneShownChanged()
	{
		_zoneRevision++;
		_zoneLayer = null;
		RaiseLayersChanged();
	}

	/// <summary>The shown zones as one layer of outlines, drawn by both map renderers, or null when none is shown.</summary>
	private MapFeatureLayer ZoneLayer()
	{
		if (_zoneLayer != null || !Zones.Any(z => z.IsShown))
		{
			return _zoneLayer;
		}
		FeatureLayer data = new FeatureLayer("Zones", GeometryKind.Polygon);
		data.AddField("Name", FieldType.Text);
		long id = 0;
		foreach (MapZoneViewModel z in Zones.Where(z => z.IsShown))
		{
			data.AddFeature(MapDateLine.SelectionArea(z.Corners), ++id)["Name"] = z.Name;
		}
		return _zoneLayer = new MapFeatureLayer
		{
			Key = "zones",
			Name = "Zones",
			Data = data,
			Style = LayerStyle.SingleSymbol(new Symbol { Fill = MapColors.ZoneFill, Stroke = MapColors.ZoneStroke, StrokeWidth = 2 }),
			Revision = _zoneRevision,
		};
	}
}
