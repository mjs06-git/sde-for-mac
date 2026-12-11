using CommunityToolkit.Mvvm.ComponentModel;

namespace Sde.App.ViewModels;

/// <summary>The groups of settings, in the order of the list on the left of the Settings page.</summary>
public enum SettingsCategory
{
	General,
	Appearance,
	Defaults,
	ReportsAndLetters,
	OnlineServices,
	PhoneForm,
	AiAssistants,
	MapAndGis,
	DepthTables,
	CostData,
	Methods,
	Backups,
	About,
}

/// <summary>One entry in the Settings page's list: its name, icon (an icon kind from Styles/Icons.axaml) and what it covers.</summary>
/// <param name="Keywords">Other words someone might search Settings for (lower case), beside the title and subtitle.</param>
public sealed record SettingsCategoryItem(SettingsCategory Category, string Title, string Icon, string Subtitle, string Keywords = "")
{
	/// <summary>True when every word appears in the title, subtitle or keywords.</summary>
	public bool Matches(IReadOnlyList<string> words)
	{
		string text = (Title + " " + Subtitle + " " + Keywords).ToLowerInvariant();
		return words.All(text.Contains);
	}
}

/// <summary>The Settings page's categories, in the style of the Mac's System Settings: a list on the left, one group shown.</summary>
public sealed partial class SettingsViewModel
{
	public IReadOnlyList<SettingsCategoryItem> Categories { get; } = new[]
	{
		new SettingsCategoryItem(SettingsCategory.General, "General", "Settings", "Your name, location checks, your own fields and note snippets.", "user name inspector custom fields snippets notes"),
		new SettingsCategoryItem(SettingsCategory.Appearance, "Appearance", "Appearance", "Light or dark, the accent color, and how roomy the controls are.", "theme dark light mode accent colour color contrast density compact text size font larger"),
		new SettingsCategoryItem(SettingsCategory.Defaults, "Defaults", "Edit", "Values filled into new structures and assessments, so you type them once per event.", "default values new structure assessment"),
		new SettingsCategoryItem(SettingsCategory.ReportsAndLetters, "Reports & letters", "Report", "Substantial improvement, owner letter templates and cumulative damage.", "report letter template docx cumulative improvement si logo letterhead"),
		new SettingsCategoryItem(SettingsCategory.OnlineServices, "Online services", "Globe", "The public services SDE asks when you look up a structure online.", "geocode census nfhl fema flood zone usgs high water marks stn internet"),
		new SettingsCategoryItem(SettingsCategory.PhoneForm, "Phone form", "Phone", "Let inspectors work in a phone's web browser over this Mac's Wi-Fi network.", "phone qr code pin pairing wifi wi-fi field inspectors network"),
		new SettingsCategoryItem(SettingsCategory.AiAssistants, "AI assistants", "Assistant", "Whether AI assistants may change this database, and what they changed.", "ai mcp claude assistant edits"),
		new SettingsCategoryItem(SettingsCategory.MapAndGis, "Map & GIS", "Map", "The map's background and layers, and files for GIS.", "map basemap background tiles offline cache gis geopackage shapefile layers"),
		new SettingsCategoryItem(SettingsCategory.DepthTables, "Depth tables", "Flood", "Your community's depth-damage tables, for suggested damage values.", "depth damage table flood"),
		new SettingsCategoryItem(SettingsCategory.CostData, "Cost data", "Report", "Base costs per sq ft your community brings, to apply to many assessments at once.", "cost data base cost per square foot geographic factor region csv import"),
		new SettingsCategoryItem(SettingsCategory.Methods, "Methods", "Sliders", "Limits for the quality checks and flood estimates.", "near threshold duplicate distance value per square foot high-water marks radius nearest marks qa review limits"),
		new SettingsCategoryItem(SettingsCategory.Backups, "Backups", "Database", "Where this database is, its backups, what it takes up, and other databases.", "backup restore database move copy folder file keep recently deleted trash days storage size space disk photos shrink unused orphan"),
		new SettingsCategoryItem(SettingsCategory.About, "About", "Info", "The version, what's new, and where to find help.", "version update help manual"),
	};

	/// <summary>The category showing. General when the page opens.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsGeneral), nameof(IsAppearance), nameof(IsAbout), nameof(IsDefaults), nameof(IsReportsAndLetters), nameof(IsOnlineServices), nameof(IsPhoneForm),
		nameof(IsAiAssistants), nameof(IsMapAndGis), nameof(IsDepthTables), nameof(IsCostData), nameof(IsMethods), nameof(IsBackups), nameof(ShownCategory))]
	public partial SettingsCategoryItem SelectedCategory { get; set; }

	/// <summary>What's typed in the search field above the categories; the list shows only the categories it matches.</summary>
	[ObservableProperty]
	public partial string CategorySearch { get; set; }

	/// <summary>
	/// The categories the list shows: all of them, or those matching <see cref="CategorySearch"/>. Changed in place
	/// (never replaced), so the list keeps its selection while the chosen category still matches.
	/// </summary>
	public System.Collections.ObjectModel.ObservableCollection<SettingsCategoryItem> VisibleCategories =>
		_visible ??= new System.Collections.ObjectModel.ObservableCollection<SettingsCategoryItem>(Categories);

	private System.Collections.ObjectModel.ObservableCollection<SettingsCategoryItem> _visible;

	public bool HasNoCategoryMatches => VisibleCategories.Count == 0;

	// Removes what no longer matches and puts back what does, in the list's order. If the category showing was removed,
	// the first match shows; with no match the list is empty and the last category stays on screen (see ShownCategory).
	partial void OnCategorySearchChanged(string value)
	{
		string[] words = (value ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
		List<SettingsCategoryItem> wanted = Categories.Where(c => c.Matches(words)).ToList();
		for (int i = VisibleCategories.Count - 1; i >= 0; i--)
		{
			if (!wanted.Contains(VisibleCategories[i]))
			{
				VisibleCategories.RemoveAt(i);
			}
		}
		for (int i = 0; i < wanted.Count; i++)
		{
			if (i >= VisibleCategories.Count || VisibleCategories[i] != wanted[i])
			{
				VisibleCategories.Insert(i, wanted[i]);
			}
		}
		OnPropertyChanged(nameof(HasNoCategoryMatches));
		if (VisibleCategories.Count > 0 && (SelectedCategory == null || !VisibleCategories.Contains(SelectedCategory)))
		{
			SelectedCategory = VisibleCategories[0];
		}
	}

	private SettingsCategoryItem _shown;

	/// <summary>
	/// The category on screen: the one chosen in the list, or, while a search matches nothing (so the list has no
	/// selection), the last one shown.
	/// </summary>
	public SettingsCategoryItem ShownCategory => SelectedCategory ?? _shown ?? Categories[0];

	/// <summary>Shows a category (for the command palette and for tests).</summary>
	public void Show(SettingsCategory category) => SelectedCategory = Categories.First(c => c.Category == category);

	private bool Showing(SettingsCategory category) => ShownCategory.Category == category;

	public bool IsGeneral => Showing(SettingsCategory.General);

	public bool IsAppearance => Showing(SettingsCategory.Appearance);

	public bool IsAbout => Showing(SettingsCategory.About);

	public bool IsDefaults => Showing(SettingsCategory.Defaults);

	public bool IsReportsAndLetters => Showing(SettingsCategory.ReportsAndLetters);

	public bool IsOnlineServices => Showing(SettingsCategory.OnlineServices);

	public bool IsPhoneForm => Showing(SettingsCategory.PhoneForm);

	public bool IsAiAssistants => Showing(SettingsCategory.AiAssistants);

	public bool IsMapAndGis => Showing(SettingsCategory.MapAndGis);

	public bool IsDepthTables => Showing(SettingsCategory.DepthTables);

	public bool IsCostData => Showing(SettingsCategory.CostData);

	public bool IsMethods => Showing(SettingsCategory.Methods);

	public bool IsBackups => Showing(SettingsCategory.Backups);

	/// <summary>A list can't be left with nothing chosen: clicking the chosen category again keeps it.</summary>
	partial void OnSelectedCategoryChanged(SettingsCategoryItem value)
	{
		if (value == null)
		{
			// The list lost its selection: the first match takes it, or with no match the last category stays shown.
			if (VisibleCategories.Count > 0)
			{
				SelectedCategory = VisibleCategories[0];
			}
			return;
		}
		_shown = value;
		if (value.Category == SettingsCategory.AiAssistants)
		{
			AiAssistants.Refresh(); // an assistant may have changed something since the panel was last shown
		}
		else if (value.Category == SettingsCategory.MapAndGis)
		{
			_ = MapGis.Refresh(); // the Map page may have changed the background, or saved more pieces
		}
		else if (value.Category == SettingsCategory.Backups)
		{
			_ = RefreshStorageAsync(); // photos may have been added or removed since the sizes were last measured
		}
		else if (value.Category == SettingsCategory.CostData)
		{
			CostData.Refresh(); // the list may have changed since the panel was last shown
		}
	}
}
