using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Maps;
using Sde.App.Services;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>One structure on the map page (also one row of the list beside the map).</summary>
public sealed class MapPointViewModel(MapPointRow row, DeterminationClass resultClass)
{
	public MapPointRow Row { get; } = row;

	/// <summary>The structure's ID; the map uses it to say which dot was clicked.</summary>
	public Guid Id => Row.PropertyID;

	public Guid? AssessmentID => Row.AssessmentID;

	public DeterminationClass Class { get; } = resultClass;

	public string Address => string.IsNullOrWhiteSpace(Row.Address) ? "(no address)" : Row.Address;

	public string ResultText => Class switch
	{
		DeterminationClass.Incomplete => Row.AssessmentID == null ? "No assessment" : "Incomplete",
		DeterminationClass.Undetermined => "Undetermined",
		_ => $"{Determinations.Label(Class)} {Row.PercentDamage:0.#}%",
	};

	/// <summary>The line under the address in the list.</summary>
	public string Detail => string.IsNullOrWhiteSpace(Row.City) ? ResultText : $"{ResultText} · {Row.City}";

	/// <summary>What a screen reader says for the row.</summary>
	public string SpokenName => $"{Address}, {Detail}";

	public bool HasLocation => Row.Latitude is decimal lat && Row.Longitude is decimal lon
		&& !(lat == 0m && lon == 0m) && Math.Abs(lat) <= 90m && Math.Abs(lon) <= 180m;

	public double Latitude => (double)(Row.Latitude ?? 0m);

	public double Longitude => (double)(Row.Longitude ?? 0m);
}

/// <summary>A result class shown in the legend. Ticking it shows its dots, and unticking hides them.</summary>
public sealed partial class MapClassViewModel(DeterminationClass resultClass, string label, string rule, Action changed) : ObservableObject
{
	public DeterminationClass Class { get; } = resultClass;

	public string Label { get; } = label;

	/// <summary>"50% or more"; shown under the label.</summary>
	[ObservableProperty]
	public partial string Rule { get; set; } = rule;

	/// <summary>The name of the colour in the app's resources (the same colours as the Structures tiles).</summary>
	public string ColourKey => "Status" + Class + "Fg";

	[ObservableProperty]
	public partial bool IsOn { get; set; } = true;

	[ObservableProperty]
	public partial int Count { get; set; }

	public string SpokenName => $"{Label}: {Count} on the map";

	partial void OnIsOnChanged(bool value) => changed();

	partial void OnCountChanged(int value) => OnPropertyChanged(nameof(SpokenName));
}

/// <summary>What clicking and dragging on the map does.</summary>
public enum MapMode
{
	/// <summary>Click a dot to open its assessment. Command-drag draws a selection box.</summary>
	Browse,

	/// <summary>Drag a box to check the structures inside it in the Structures list.</summary>
	Select,

	/// <summary>Click the map to give a structure its latitude and longitude.</summary>
	SetLocation,

	/// <summary>Click points to measure a distance or an area.</summary>
	Measure,

	/// <summary>Draw and change the shapes of a layer added from a file or made here.</summary>
	Edit,
}

/// <summary>
/// The Map page: every structure that has coordinates as a dot coloured by its result, with the same classes as the
/// Structures tiles. Click a dot to open the assessment, draw a box to check structures in the list, or switch to
/// "Set location" and click to give a structure its coordinates.
/// </summary>
public sealed partial class MapViewModel : ViewModelBase
{
	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private List<MapPointViewModel> _all = new();

	public MapViewModel(AppServices app, MainViewModel main)
	{
		_app = app;
		_main = main;
		Classes = new ObservableCollection<MapClassViewModel>
		{
			new MapClassViewModel(DeterminationClass.Substantial, "Substantially damaged", "50% or more", Apply),
			new MapClassViewModel(DeterminationClass.Close, "Near threshold", "40% to 50%", Apply),
			new MapClassViewModel(DeterminationClass.NotSubstantial, "Not substantially damaged", "Under 40%", Apply),
			new MapClassViewModel(DeterminationClass.Undetermined, "Undetermined", "Damage could not be determined", Apply),
			new MapClassViewModel(DeterminationClass.Incomplete, "Incomplete", "No assessment or data entry incomplete", Apply),
		};
		SetRules(new MethodsSettings());
		string tileFolder = TileFolder(app);
		Tiles = new TileCache(tileFolder);
		// Once a launch, off the screen's thread: the folder can hold thousands of tiles.
		_ = Task.Run(() =>
		{
			try
			{
				TileCache.TrimFolder(tileFolder, TileCache.MaxDiskBytes);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				AppLog.Write("Couldn't trim the saved map tiles", ex);
			}
		});
		Tiles.DownloadFailed += reason => BasemapProblem = reason + " The structures are still shown.";
		app.DataChanged += () =>
		{
			if (IsActive)
			{
				Reload();
			}
		};
		app.DatabaseChanged += ResetLayers;
		app.Scope.Changed += () =>
		{
			if (IsActive)
			{
				Reload();
			}
		};
		_basemap = Maps.Basemaps.UsgsTopo;
	}

	/// <summary>The Mac's saved choice of map engine (More ▸ Interactive Map), kept across launches.</summary>
	public bool UseClassicMap
	{
		get => _app.Settings.UseClassicMap;
		set
		{
			if (_app.Settings.UseClassicMap != value)
			{
				_app.Settings.UseClassicMap = value;
				_app.Settings.Save();
			}
		}
	}

	/// <summary>Where downloaded tiles are kept: next to the app's other files (or the test database's folder).</summary>
	internal static string TileFolder(AppServices app)
	{
		string forced = Environment.GetEnvironmentVariable("SDE_DATABASE");
		string root = string.IsNullOrEmpty(forced) ? Path.GetDirectoryName(SdeDatabase.DefaultPath)! : Path.GetDirectoryName(app.Store.Database.FilePath)!;
		return Path.Combine(root, "map-tiles");
	}

	/// <summary>Set by the window while this is the page showing, so changes elsewhere only reload a map that is on screen.</summary>
	public bool IsActive { get; set; }

	public TileCache Tiles { get; }

	public ObservableCollection<MapClassViewModel> Classes { get; }

	/// <summary>The structures with coordinates that the legend ticks allow, which the map and the list show.</summary>
	public ObservableCollection<MapPointViewModel> Visible { get; } = new();

	/// <summary>Structures without coordinates, for "Set location".</summary>
	public ObservableCollection<MapPointViewModel> Unplaced { get; } = new();

	/// <summary>
	/// What the "Structure to place" list offers: the structures without coordinates, and the one picked by clicking its
	/// dot (so the list can show it; a list can't show an item it doesn't hold, and would clear the choice).
	/// </summary>
	public ObservableCollection<MapPointViewModel> PlaceChoices { get; } = new();

	public IReadOnlyList<Basemap> Basemaps => Maps.Basemaps.All;

	private Basemap _basemap;

	/// <summary>The basemap, kept for each database (in its MapLayer table).</summary>
	public Basemap Basemap
	{
		get => _basemap;
		set
		{
			if (SetProperty(ref _basemap, value ?? Maps.Basemaps.None))
			{
				BasemapProblem = null;
				OnBasemapChanged();
				SaveBasemap();
			}
		}
	}

	private void OnBasemapChanged()
	{
		OnPropertyChanged(nameof(Attribution));
		OnPropertyChanged(nameof(HasAttribution));
		OnPropertyChanged(nameof(UsesInternet));
	}

	/// <summary>True while a basemap that is downloaded is chosen (a note says so, and that "No basemap" works offline).</summary>
	public bool UsesInternet => Basemap.HasTiles;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasBasemapProblem))]
	public partial string BasemapProblem { get; set; }

	public bool HasBasemapProblem => BasemapProblem != null;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsBrowse), nameof(IsSelect), nameof(IsSetLocation), nameof(IsMeasure), nameof(IsEdit), nameof(Hint), nameof(Sketch))]
	public partial MapMode Mode { get; set; }

	public bool IsBrowse => Mode == MapMode.Browse;

	public bool IsSelect => Mode == MapMode.Select;

	public bool IsSetLocation => Mode == MapMode.SetLocation;

	public bool IsMeasure => Mode == MapMode.Measure;

	public bool IsEdit => Mode == MapMode.Edit;

	/// <summary>One line of help for the current mode.</summary>
	public string Hint => Mode switch
	{
		MapMode.Select when IsPolygonSelect => PendingLocationHint ?? "Click the corners of an area; double-click or press Return to select what is inside it.",
		MapMode.Select => SelectTarget?.IsStructures == false
			? $"Click or drag a box to select in {SelectTarget.Name}. Hold Command to add to the selection."
			: "Drag a box around the structures to check in the Structures list. Hold Command to add to what is already checked.",
		MapMode.Measure => "Click to add points; double-click or press Return to finish. Delete removes the last point.",
		MapMode.Edit => EditHint,
		MapMode.SetLocation => PlaceTarget == null
			? "Choose a structure, then click the map where it is. Or drag any dot to where the structure really is."
			: $"Click the map where {PlaceTarget.Address} is. Or drag any dot to where the structure really is.",
		_ => "Click a dot to open its assessment. Drag to move the map, scroll to zoom. Command-drag selects structures.",
	};

	[ObservableProperty]
	public partial MapPointViewModel Selected { get; set; }

	/// <summary>The structure that the next click in "Set location" gives coordinates to.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Hint), nameof(HasPlaceTarget))]
	public partial MapPointViewModel PlaceTarget { get; set; }

	public bool HasPlaceTarget => PlaceTarget != null;

	partial void OnPlaceTargetChanged(MapPointViewModel value) => UpdatePlaceChoices(prune: false);

	/// <summary>
	/// Puts the chosen structure and those without coordinates in the list. Others go only with <paramref name="prune"/>
	/// (after reading the structures again), never while the list is changing its choice.
	/// </summary>
	private void UpdatePlaceChoices(bool prune)
	{
		if (prune)
		{
			HashSet<MapPointViewModel> unplaced = new(Unplaced);
			for (int i = PlaceChoices.Count - 1; i >= 0; i--)
			{
				if (!ReferenceEquals(PlaceChoices[i], PlaceTarget) && !unplaced.Contains(PlaceChoices[i]))
				{
					PlaceChoices.RemoveAt(i);
				}
			}
		}
		if (PlaceTarget != null && !PlaceChoices.Contains(PlaceTarget))
		{
			PlaceChoices.Insert(0, PlaceTarget);
		}
		HashSet<MapPointViewModel> listed = new(PlaceChoices);
		foreach (MapPointViewModel p in Unplaced)
		{
			if (listed.Add(p))
			{
				PlaceChoices.Add(p);
			}
		}
	}

	/// <summary>What happened last ("Placed 12 Oak Street."), read out and shown under the controls.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasMessage), nameof(StatusMessage), nameof(HasStatusMessage))]
	public partial string Message { get; set; }

	public bool HasMessage => Message != null;

	[ObservableProperty]
	public partial int TotalCount { get; set; }

	[ObservableProperty]
	public partial int OnMapCount { get; set; }

	[ObservableProperty]
	public partial int ShownCount { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasUnplaced), nameof(UnplacedText))]
	public partial int UnplacedCount { get; set; }

	public bool HasUnplaced => UnplacedCount > 0;

	public string UnplacedText => UnplacedCount == 1 ? "1 structure has no coordinates" : $"{UnplacedCount} structures have no coordinates";

	public bool HasStructures => TotalCount > 0;

	public string CountText => $"{ShownCount} of {OnMapCount} on the map";

	/// <summary>The map should redraw its dots.</summary>
	public event Action MarkersChanged;

	/// <summary>The map should zoom to show every dot.</summary>
	public event Action FitRequested;

	/// <summary>The map should move to a structure.</summary>
	public event Action<MapPointViewModel> CenterRequested;

	// This database's methods as of the last Reload, so drawing the map never reads the database.
	private MethodsSettings _methods = new MethodsSettings();

	/// <summary>Says the legend's ranges with this database's lines.</summary>
	private void SetRules(MethodsSettings methods)
	{
		string substantial = methods.SubstantialPercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
		string close = methods.ClosePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
		foreach (MapClassViewModel c in Classes)
		{
			c.Rule = c.Class switch
			{
				DeterminationClass.Substantial => substantial + "% or more",
				DeterminationClass.Close => close + "% to " + substantial + "%",
				DeterminationClass.NotSubstantial => "Under " + close + "%",
				_ => c.Rule,
			};
		}
	}

	/// <summary>Reads the structures again. Keeps the legend ticks and the mode.</summary>
	public void Reload()
	{
		ReadLayers();
		FollowSettings();
		Guid? selected = Selected?.Id;
		Guid? target = PlaceTarget?.Id;
		MethodsSettings methods = _methods = _app.Store.GetMethods();
		SetRules(methods);
		// The event chosen in the sidebar limits the dots to its assessments.
		_all = (_app.Scope.IsAll ? _app.Store.ListMapPoints() : _app.Store.ListMapPoints(id => _app.Scope.Includes(id)))
			.Select(r => new MapPointViewModel(r, Determinations.Classify(r.DamageMessage, r.PercentDamage, methods.SubstantialPercent, methods.ClosePercent)))
			.ToList();
		TotalCount = _all.Count;
		OnPropertyChanged(nameof(HasStructures));
		Unplaced.Clear();
		foreach (MapPointViewModel p in _all.Where(p => !p.HasLocation))
		{
			Unplaced.Add(p);
		}
		UnplacedCount = Unplaced.Count;
		OnMapCount = _all.Count - UnplacedCount;
		foreach (MapClassViewModel c in Classes)
		{
			c.Count = _all.Count(p => p.HasLocation && p.Class == c.Class);
		}
		Apply();
		Selected = selected == null ? null : Visible.FirstOrDefault(p => p.Id == selected);
		PlaceTarget = (target == null ? null : _all.FirstOrDefault(p => p.Id == target)) ?? Unplaced.FirstOrDefault();
		UpdatePlaceChoices(prune: true);
		// Structures may have been checked or unchecked in the Structures list meanwhile.
		OnPropertyChanged(nameof(CheckedCount));
		OnPropertyChanged(nameof(HasChecked));
		OnPropertyChanged(nameof(SelectionText));
	}

	/// <summary>Asks the map to zoom to everything (when the page is opened).</summary>
	public void RequestFit() => FitRequested?.Invoke();

	private void Apply()
	{
		HashSet<DeterminationClass> on = Classes.Where(c => c.IsOn).Select(c => c.Class).ToHashSet();
		// Least severe first, so the substantially damaged dots are drawn on top.
		IEnumerable<MapPointViewModel> shown = _all.Where(p => p.HasLocation && on.Contains(p.Class)).OrderBy(p => p.Class);
		Visible.Clear();
		foreach (MapPointViewModel p in shown)
		{
			Visible.Add(p);
		}
		ShownCount = Visible.Count;
		OnPropertyChanged(nameof(CountText));
		_structureFeatures = null;
		MarkersChanged?.Invoke();
		StructuresChanged();
		LegendChanged();
	}

	partial void OnSelectedChanged(MapPointViewModel value)
	{
		if (value != null)
		{
			CenterRequested?.Invoke(value);
		}
	}

	partial void OnModeChanged(MapMode oldValue, MapMode newValue)
	{
		_pendingLocation = null;
		Message = null;
		Measurement = null;
		Identified = null;
		if (oldValue == MapMode.Edit || newValue == MapMode.Edit)
		{
			EditModeChanged(newValue == MapMode.Edit);
		}
	}

	// ───────────── Commands ─────────────

	/// <summary>Switches the mode; leaving Edit with unsaved edits first asks whether to save them.</summary>
	[RelayCommand]
	private async Task SetMode(MapMode mode)
	{
		if (Mode == MapMode.Edit && mode != MapMode.Edit && HasUnsavedEdits && !await ConfirmLeaveEditsAsync())
		{
			// Stay in Edit: the mode buttons go back to showing it.
			OnPropertyChanged(nameof(IsBrowse));
			OnPropertyChanged(nameof(IsSelect));
			OnPropertyChanged(nameof(IsSetLocation));
			OnPropertyChanged(nameof(IsMeasure));
			OnPropertyChanged(nameof(IsEdit));
			return;
		}
		Mode = mode;
	}

	[RelayCommand]
	private void ShowAll()
	{
		foreach (MapClassViewModel c in Classes)
		{
			c.IsOn = true;
		}
	}

	[RelayCommand]
	private void FitToStructures() => RequestFit();

	/// <summary>Opens the assessment of a structure (or starts its first assessment when it has none).</summary>
	public void OpenStructure(Guid propertyId)
	{
		MapPointViewModel p = _all.FirstOrDefault(x => x.Id == propertyId);
		if (p == null)
		{
			return;
		}
		if (p.AssessmentID is Guid id)
		{
			_main.OpenAssessment(id);
		}
		else if (_app.Store.GetProperty(p.Id) is PropertyRecord record)
		{
			_main.OpenDraft(_app.Store.NewDraft(record, _app.Store.GetPreferences().UseDefaults));
		}
	}

	/// <summary>
	/// ] and [ on the map: highlights the next or previous structure on the map, in address order, and says which, so the
	/// map can be worked without a pointer. Return then opens it (<see cref="OpenSelectedCommand"/>).
	/// </summary>
	public void HighlightNext(bool back)
	{
		List<MapPointViewModel> shown = Visible.Where(p => p.HasLocation).OrderBy(p => p.Address, StringComparer.CurrentCultureIgnoreCase).ToList();
		if (shown.Count == 0)
		{
			return;
		}
		int i = Selected == null ? -1 : shown.IndexOf(Selected);
		Selected = shown[back ? (i <= 0 ? shown.Count - 1 : i - 1) : (i + 1) % shown.Count];
		Message = $"{Selected.SpokenName}. Return opens it.";
	}

	[RelayCommand]
	private void OpenSelected()
	{
		if (Selected != null)
		{
			OpenStructure(Selected.Id);
		}
	}

	/// <summary>A dot was clicked: opens it, or in "Set location" picks it as the structure to move.</summary>
	public void ClickStructure(Guid propertyId, bool add = false)
	{
		if (Mode == MapMode.Select)
		{
			// Command-click adds a structure, or takes it off again.
			HashSet<Guid> current = SelectedStructures();
			if (add && current.Remove(propertyId))
			{
				SelectStructures(current, add: false);
			}
			else
			{
				SelectStructures(new[] { propertyId }, add);
			}
			int n = _main.Structures.CheckedCount;
			Message = n == 0 ? "Nothing is checked in the Structures list." : $"{n} structure{(n == 1 ? " is" : "s are")} checked in the Structures list.";
			return;
		}
		if (Mode != MapMode.SetLocation)
		{
			OpenStructure(propertyId);
			return;
		}
		PlaceTarget = _all.FirstOrDefault(p => p.Id == propertyId);
		Message = null;
	}

	/// <summary>
	/// An empty spot was clicked. In "Set location" this saves the latitude and longitude of the chosen structure
	/// (as an edit in its history, through the same path as every other change made outside the editor).
	/// </summary>
	public void ClickMap(double latitude, double longitude)
	{
		if (Mode == MapMode.Browse)
		{
			Identified = null;
		}
		if (Mode != MapMode.SetLocation || PlaceTarget == null)
		{
			return;
		}
		MapPointViewModel target = PlaceTarget;
		if (WhyCantMove(target) is string reason)
		{
			Message = reason;
			return;
		}
		if (SaveLocation(target, latitude, longitude) is not (decimal lat, decimal lon))
		{
			return;
		}
		// The write reloaded the page. Move on to the next structure that still needs a location.
		Message = $"Saved the location of {target.Address}: {lat:0.000000}, {lon:0.000000}.";
		PlaceTarget = Unplaced.FirstOrDefault();
		MapPointViewModel placed = _all.FirstOrDefault(x => x.Id == target.Id);
		if (placed != null && Visible.Contains(placed))
		{
			Selected = placed;
		}
	}

	/// <summary>
	/// A box was drawn: checks those structures in the Structures list (replacing what was checked, unless
	/// <paramref name="add"/> because Command was held).
	/// </summary>
	public void SelectArea(IReadOnlyCollection<Guid> propertyIds, bool add)
	{
		SelectStructures(propertyIds, add);
		int n = _main.Structures.CheckedCount;
		Message = n == 0 ? "No assessed structures in that box." : $"{n} structure{(n == 1 ? " is" : "s are")} checked in the Structures list.";
	}

	public int CheckedCount => _main.Structures.CheckedCount;

	public bool HasChecked => CheckedCount > 0;

	[RelayCommand]
	private void ShowChecked()
	{
		_main.Structures.ShowOnly(_main.Structures.CheckedAssessmentIds(), "Selected on the map");
		_main.ShowCommand.Execute(Page.Structures);
	}

	[RelayCommand]
	private void ClearChecked()
	{
		SelectStructures(Array.Empty<Guid>(), add: false);
		Message = "Nothing is checked in the Structures list.";
	}

	/// <summary>The link under "N structures have no coordinates": the page with the bulk coordinate tools.</summary>
	[RelayCommand]
	private void ShowCoordinateTools() => _main.ShowCommand.Execute(Page.ImportExport);
}
