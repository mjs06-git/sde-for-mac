using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Calculation.Models;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Photos;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels.Editor;

/// <summary>How the result panel colours the determination.</summary>
public enum ResultState
{
	Incomplete,
	Undetermined,
	NotSubstantial,
	Close,
	Substantial,
}

/// <summary>A custom field (3 slots, named in Settings) on this assessment.</summary>
public sealed partial class CustomFieldEntryViewModel(CustomFieldResultRecord row, string label, Action edited) : ObservableObject
{
	public CustomFieldResultRecord Row { get; } = row;

	public string Label { get; } = label;

	public string Text
	{
		get => Row.Result;
		set
		{
			if (Row.Result != value)
			{
				Row.Result = string.IsNullOrEmpty(value) ? null : value;
				OnPropertyChanged();
				edited();
			}
		}
	}
}

/// <summary>Another assessment of the same structure (shown in the header switcher).</summary>
public sealed record AssessmentChoice(Guid Id, string Label, IRelayCommand<AssessmentChoice> Open);

/// <summary>A validation issue in the "Needs attention" list; clicking it opens the step that has the field.</summary>
/// <summary>A line in To Check: the field as the form labels it (FEMA's rule names it differently), and where to go.</summary>
public sealed record IssueItem(ValidationIssue Issue, IRelayCommand<ValidationIssue> Go, string Label = null)
{
	public string FieldName => Label ?? Issue.FieldName;
	public string Message => Issue.Message?.Trim();
	public IssueSeverity Severity => Issue.Severity;
}

/// <summary>
/// One assessment, edited as 8 steps with a live result panel. Every edit recalculates with FEMA's engine
/// immediately, re-runs SDE's validation rules, and saves automatically shortly after typing stops — replacing
/// the original's six tabs, explicit Save, modal validation dialog and "must save before printing" rule.
/// </summary>
public sealed partial class AssessmentEditorViewModel : ViewModelBase
{
	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private readonly AssessmentCalculator _calculator;
	private readonly AssessmentValidator _validator;
	private readonly DispatcherTimer _saveTimer;
	private readonly List<FieldViewModel> _fields = new();
	private bool _applying;
	private bool _shapesChanged;
	private readonly string _source;
	private bool _dirty;
	private bool _saveErrorShown;
	private bool _inBurst;
	private string _lastSaved;

	/// <param name="isDraft">A new assessment that isn't in the database yet; it is saved on the first edit.</param>
	/// <param name="stamp">
	/// The versions <paramref name="file"/> was loaded at (see <see cref="Stamp"/>); null reads them now (for a draft:
	/// none, so its first save doesn't check).
	/// </param>
	public AssessmentEditorViewModel(AppServices app, MainViewModel main, AssessmentFile file, bool isDraft = false, VersionStamp stamp = null)
	{
		_app = app;
		_main = main;
		File = file;
		IsDraft = isDraft;
		Stamp = stamp ?? (isDraft ? null : app.Store.GetStamp(file.Assessment.AssessmentID));
		Reference = app.Store.Reference;
		// "Permits BLD-2026-00123 / 4471" (source, record and inspection) for an imported inspection.
		_source = app.Store.GetExternalLink(file.Assessment.AssessmentID) is Sde.Data.ExternalLinkRecord link
			? $"{link.Source} {link.RecordId}" + (string.IsNullOrEmpty(link.InspectionId) ? "" : " / " + link.InspectionId)
			: null;
		_calculator = new AssessmentCalculator(Reference);
		_validator = new AssessmentValidator(Reference);
		_saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
		_saveTimer.Tick += (_, _) =>
		{
			_saveTimer.Stop();
			Save();
		};

		BuildSections();
		foreach (ShapeRecord s in app.Store.GetShapes(file.Property.PropertyID))
		{
			Shapes.Add(new ShapeViewModel(s, ShapesEdited, RemoveShape));
		}
		if (Shapes.Count == 0 && file.Property.SquareFootage is > 0)
		{
			// Square footage with no calculator shapes (e.g. from an import): show it as a typed-in total.
			Shapes.Add(new ShapeViewModel(new ShapeRecord { PropertyID = file.Property.PropertyID, ShapeType = "c", TotalSqFt = file.Property.SquareFootage }, ShapesEdited, RemoveShape));
		}
		foreach (CustomFieldRecord cf in Reference.CustomFields.OrderBy(c => c.zOrder))
		{
			CustomFieldResultRecord row = File.CustomFields.FirstOrDefault(r => r.CustomFieldID == cf.CustomFieldID);
			if (row == null)
			{
				row = new CustomFieldResultRecord { CustomFieldID = cf.CustomFieldID, zOrder = cf.zOrder, ResultType = "assessment" };
				File.CustomFields.Add(row);
			}
			CustomFields.Add(new CustomFieldEntryViewModel(row, cf.CustomField, Edited));
		}
		LoadPhotos();
		LoadOtherAssessments();

		List<NoteRecord> snippets = app.Store.GetNotes();
		foreach (FieldViewModel f in _fields)
		{
			f.Load();
			f.Changed += OnFieldChanged;
			f.HelpHandler = ShowFieldHelp;
			if (f is TextFieldViewModel { IsMultiline: true } text)
			{
				text.Snippets = snippets;
			}
		}
		LoadFieldHistory();
		Recalculate();
		SelectedSection = Sections[0];
		SaveState = "Saved";
		_lastSaved = Snapshot();
		LoadStatus();
		InitFieldData();
		RefreshEvent();
		RefreshComments();
	}

	public AssessmentFile File { get; }

	/// <summary>
	/// The versions of this assessment and its structure that the editor's copy is based on. Saves expect them, so a
	/// save over someone else's newer change is refused and merged instead (see <see cref="ResolveConflict"/>).
	/// </summary>
	public VersionStamp Stamp { get; private set; }

	/// <summary>
	/// True when there is something to save: what's on screen differs from what was last loaded or saved. (A draft is
	/// dirty once it has been edited at all.) Leaving the editor saves only then, so viewing an assessment never
	/// changes it.
	/// </summary>
	public bool IsDirty => IsDraft ? _dirty : _shapesChanged || Snapshot() != _lastSaved;

	/// <summary>The assessment and the structure's shapes as they are now: one undo step.</summary>
	private string Snapshot() => UndoService.Snapshot(File, Shapes.Select(s => s.Shape));

	/// <summary>False once the window has replaced this editor with a newer copy of the assessment.</summary>
	private bool IsCurrent => _main.Editor == this;

	/// <summary>
	/// After saving onto someone else's newer copy: the values both had changed, now showing theirs, with
	/// "Keep mine" to put this editor's back.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasConflict), nameof(ConflictText))]
	public partial EditConflict Conflict { get; set; }

	public bool HasConflict => Conflict != null;

	public string ConflictText => Conflict?.Text;

	/// <summary>True until a new assessment's first edit is saved: closing it before then leaves nothing behind.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanPin))]
	public partial bool IsDraft { get; private set; }

	/// <summary>Raised to move keyboard focus to a field (after "Needs attention" is clicked); the view scrolls to it.</summary>
	public event Action<FieldViewModel> FocusFieldRequested;

	public ReferenceData Reference { get; }

	public PropertyRecord Property => File.Property;

	/// <summary>The window, for what pages share: the result panel's width is the inspector width.</summary>
	public MainViewModel Shell => _main;

	/// <summary>Whether this structure is pinned to the sidebar (More offers Pin or Unpin). A new structure can't be pinned until it is saved.</summary>
	public bool IsPinned => _main?.IsPinned(Property.PropertyID) == true;

	public bool CanPin => _main != null && !IsPinned && !IsDraft;

	/// <summary>The pins changed: More's Pin and Unpin follow.</summary>
	public void PinsChanged()
	{
		OnPropertyChanged(nameof(IsPinned));
		OnPropertyChanged(nameof(CanPin));
	}

	/// <summary>More, then Pin: the structure gets a row in the sidebar's Pinned section.</summary>
	[RelayCommand]
	private void Pin()
	{
		if (!IsDraft)
		{
			_main?.SetPinned(Property.PropertyID, true);
		}
	}

	/// <summary>More, then Unpin.</summary>
	[RelayCommand]
	private void Unpin() => _main?.SetPinned(Property.PropertyID, false);

	public AssessmentRecord Assessment => File.Assessment;

	public ObservableCollection<SectionViewModel> Sections { get; } = new();

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanGoBack), nameof(CanGoNext), nameof(NextTitle))]
	public partial SectionViewModel SelectedSection { get; set; }

	public bool CanGoBack => SelectedSection != null && Sections.IndexOf(SelectedSection) > 0;

	public bool CanGoNext => SelectedSection != null && Sections.IndexOf(SelectedSection) < Sections.Count - 1;

	public string NextTitle => CanGoNext ? Sections[Sections.IndexOf(SelectedSection) + 1].Title : null;

	public ObservableCollection<ElementRowViewModel> Elements { get; } = new();

	public ObservableCollection<CostAdjustmentRowViewModel> CostAdjustments { get; } = new();

	public ObservableCollection<AdditionalAdjustmentRowViewModel> AdditionalAdjustments { get; } = new();

	public ObservableCollection<ShapeViewModel> Shapes { get; } = new();

	public ObservableCollection<PhotoViewModel> Photos { get; } = new();

	public ObservableCollection<CustomFieldEntryViewModel> CustomFields { get; } = new();

	public ObservableCollection<IssueItem> Issues { get; } = new();

	public ObservableCollection<AssessmentChoice> OtherAssessments { get; } = new();

	[ObservableProperty]
	public partial string SaveState { get; set; }

	[ObservableProperty]
	public partial string Title { get; set; }

	[ObservableProperty]
	public partial string Subtitle { get; set; }

	// ───────────── Result panel ─────────────

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasPercent), nameof(ShowStateHint), nameof(LineText))]
	public partial ResultState State { get; set; }

	/// <summary>Whether the hint under the result is shown: only when it says what to do (incomplete or undetermined); otherwise it is the result's tooltip.</summary>
	public bool ShowStateHint => State is ResultState.Incomplete or ResultState.Undetermined;

	[ObservableProperty]
	public partial string PercentText { get; set; }

	/// <summary>The percent damaged for the result card's bar, from 0 to 100 (0 when there is no result).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasPercent), nameof(LineText))]
	public partial double PercentValue { get; set; }

	/// <summary>Whether there is a percent to show on the result card's bar.</summary>
	public bool HasPercent => State is ResultState.Substantial or ResultState.Close or ResultState.NotSubstantial;

	/// <summary>Where the result stands against the line, in words, under the staff gauge ("25 points above the 50% line").</summary>
	public string LineText => HasPercent ? ResultLine.Describe(PercentValue, Threshold) : "";

	// This database's limits (Settings, then Methods), read when the editor opens and again when anything is saved.
	private MethodsSettings _methods;

	/// <summary>The substantial damage line the result gauge draws.</summary>
	public double Threshold => (double)(_methods ??= _app.Store.GetMethods()).SubstantialPercent;

	/// <summary>Reads the limits again and redraws the result (they were changed in Settings).</summary>
	public void RefreshMethods()
	{
		_methods = _app.Store.GetMethods();
		OnPropertyChanged(nameof(Threshold));
		UpdateResultPanel();
	}

	[ObservableProperty]
	public partial string Determination { get; set; }

	[ObservableProperty]
	public partial string StateHint { get; set; }

	/// <summary>"Why this number": the calculation's steps in plain English, under the result.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<string> WhyLines { get; private set; } = Array.Empty<string>();

	/// <summary>For a Close result, what would make it substantial, one input at a time (empty otherwise).</summary>
	[ObservableProperty]
	public partial IReadOnlyList<string> MarginLines { get; private set; } = Array.Empty<string>();

	[ObservableProperty]
	public partial string ValueBasisName { get; set; }

	[ObservableProperty]
	public partial decimal? ValueBasisAmount { get; set; }

	[ObservableProperty]
	public partial string RepairBasisName { get; set; }

	[ObservableProperty]
	public partial decimal? RepairBasisAmount { get; set; }

	[ObservableProperty]
	public partial decimal? AdjustedTaxValue { get; set; }

	[ObservableProperty]
	public partial int RequiredIssueCount { get; set; }

	[ObservableProperty]
	public partial int OtherIssueCount { get; set; }

	[ObservableProperty]
	public partial int SuggestionCount { get; set; }

	public decimal? Cost => Raw?.Cost is decimal c ? AssessmentCalculator.Money(c) : null;

	/// <summary>Square footage from the calculator shapes (or typed directly).</summary>
	public decimal? SquareFootage => Property.SquareFootage;

	public bool IsResidential => Property.StructureTypeID == 1;

	public bool IsUndetermined => Assessment.PhysicalDamage;

	public DataInputOutputModel Raw { get; private set; }

	/// <summary>The same calculation as <see cref="Raw"/>, typed: what is missing for a result, and later the trace and margins.</summary>
	public CalculationResult Result { get; private set; }

	public bool IsValueAcv => Assessment.ValueOfBuildingID == LookupIds.ValueComputedAcv;
	public bool IsValueAppraisal => Assessment.ValueOfBuildingID == LookupIds.ValueMarketAppraisal;
	public bool IsValueTax => Assessment.ValueOfBuildingID == LookupIds.ValueAdjustedTax;
	public bool IsRepairComputed => Assessment.CostOfRepairsID == LookupIds.RepairComputedDamages;
	public bool IsRepairContractor => Assessment.CostOfRepairsID == LookupIds.RepairContractorEstimate;
	public bool IsRepairCommunity => Assessment.CostOfRepairsID == LookupIds.RepairCommunityEstimate;

	[RelayCommand]
	private void SetValueBasis(string id) => SetBasis(() => Assessment.ValueOfBuildingID = int.Parse(id));

	[RelayCommand]
	private void SetRepairBasis(string id) => SetBasis(() => Assessment.CostOfRepairsID = int.Parse(id));

	private void SetBasis(Action apply)
	{
		apply();
		Edited();
	}

	// ───────────── Building the steps ─────────────

	private void BuildSections()
	{
		ReferenceData r = Reference;
		Func<object> P = () => File.Property;
		Func<object> A = () => File.Assessment;
		Type pt = typeof(PropertyRecord);
		Type at = typeof(AssessmentRecord);

		IReadOnlyList<ChoiceOption> Lookup(int type) => r.OfType(type).Select(l => new ChoiceOption(l.LookupID, l.LookupFieldName)).ToList();
		IReadOnlyList<ChoiceOption> States() => r.States.OrderBy(s => s.State).Select(s => new ChoiceOption(s.StateID, s.State)).ToList();
		T Track<T>(T f)
			where T : FieldViewModel
		{
			_fields.Add(f);
			return f;
		}
		TextFieldViewModel PText(string label, string member, bool wide = false) => Track(new TextFieldViewModel(label, P, pt, member) { IsWide = wide });
		TextFieldViewModel AText(string label, string member, bool wide = false) => Track(new TextFieldViewModel(label, A, at, member) { IsWide = wide });
		ChoiceFieldViewModel PChoice(string label, string member, Func<IReadOnlyList<ChoiceOption>> options) => Track(new ChoiceFieldViewModel(label, P, pt, member, options));
		ChoiceFieldViewModel AChoice(string label, string member, Func<IReadOnlyList<ChoiceOption>> options) => Track(new ChoiceFieldViewModel(label, A, at, member, options));

		bool Flood() => Assessment.CauseofDamageID is LookupIds.CauseFlood or LookupIds.CauseFloodAndWind;

		// 1. Location & owner
		SectionViewModel location = AddSection(new SectionViewModel(this, "Location & owner", "Where is the building and who owns it?", "MapPin"));
		location.Groups.Add(new FieldGroupViewModel("Structure address", "Shared by every assessment of this building.", new FieldViewModel[]
		{
			PText("Street number", nameof(PropertyRecord.StreetNumber)),
			PText("Street name", nameof(PropertyRecord.StreetName)),
			PChoice("Street suffix", nameof(PropertyRecord.StreetSuffixID), () => Lookup(LookupTypes.StreetSuffix)),
			PText("City", nameof(PropertyRecord.City)),
			PChoice("State", nameof(PropertyRecord.StateID), States),
			PChoice("County / parish", nameof(PropertyRecord.CountyID), () => r.CountiesIn(Property.StateID).Select(c => new ChoiceOption(c.CountyID, c.County)).ToList()),
			PText("ZIP code", nameof(PropertyRecord.ZipCode)),
		}));
		location.Groups.Add(new FieldGroupViewModel("Owner", null, new FieldViewModel[]
		{
			PText("First name", nameof(PropertyRecord.OwnerFirstName)),
			PText("Last name", nameof(PropertyRecord.OwnerLastName)),
			PText("Phone", nameof(PropertyRecord.PhoneNumber)),
			PText("Cell phone", nameof(PropertyRecord.CellPhone)),
		}));
		location.Groups.Add(new FieldGroupViewModel("Mailing address", "Where letters about this determination should go.", new FieldViewModel[]
		{
			PText("First name", nameof(PropertyRecord.MailingOwnerFirstName)),
			PText("Last name", nameof(PropertyRecord.MailingOwnerLastName)),
			PText("Care of", nameof(PropertyRecord.MailingCareOf)),
			PText("Street number", nameof(PropertyRecord.MailingStreetNumber)),
			PText("Street name", nameof(PropertyRecord.MailingStreetName)),
			PChoice("Street suffix", nameof(PropertyRecord.MailingStreetSuffixID), () => Lookup(LookupTypes.StreetSuffix)),
			PText("City", nameof(PropertyRecord.MailingCity)),
			PChoice("State", nameof(PropertyRecord.MailingStateID), States),
			PChoice("County / parish", nameof(PropertyRecord.MailingCountyID), () => r.CountiesIn(Property.MailingStateID).Select(c => new ChoiceOption(c.CountyID, c.County)).ToList()),
			PText("ZIP code", nameof(PropertyRecord.MailingZipCode)),
			PText("Phone", nameof(PropertyRecord.MailingPhoneNumber)),
		}) { ActionText = "Same as structure", ActionCommand = CopyAddressToMailingCommand });
		location.Groups.Add(new FieldGroupViewModel("Parcel & coordinates", null, new FieldViewModel[]
		{
			PText("Parcel number", nameof(PropertyRecord.ParcelNumber)),
			PText("Lot number", nameof(PropertyRecord.LotNumber)),
			PText("Subdivision", nameof(PropertyRecord.Subdivision)),
			Track(new NumberFieldViewModel("Latitude", P, pt, nameof(PropertyRecord.Latitude)) { Format = "0.######", Minimum = -90, Maximum = 90, Placeholder = "39.103118" }),
			Track(new NumberFieldViewModel("Longitude", P, pt, nameof(PropertyRecord.Longitude)) { Format = "0.######", Minimum = -180, Maximum = 180, Placeholder = "-84.512020" }),
		}));

		// 2. Building
		SectionViewModel building = AddSection(new SectionViewModel(this, "Building", "What kind of building is it?", "Building"));
		bool Res() => Property.StructureTypeID == 1;
		bool NonRes() => Property.StructureTypeID == 2;
		building.Groups.Add(new FieldGroupViewModel("Type", "These choices pick FEMA's cost breakdown for the building.", new FieldViewModel[]
		{
			PChoice("Structure type", nameof(PropertyRecord.StructureTypeID), () => new[] { new ChoiceOption(1, "Residential"), new ChoiceOption(2, "Non-residential") }),
			PChoice("Number of stories", nameof(PropertyRecord.StoryTypeID), () => r.OfType(LookupTypes.Stories)
				.Where(l => (l.LookupValue1 ?? "").Contains("non", StringComparison.OrdinalIgnoreCase) == !Res())
				.Select(l => new ChoiceOption(l.LookupID, l.LookupFieldName)).ToList()),
			Track(new ChoiceFieldViewModel("Residence type", P, pt, nameof(PropertyRecord.ResidenceTypeID), () => Lookup(LookupTypes.ResidenceType)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Foundation", P, pt, nameof(PropertyRecord.FoundationTypeID), () => Lookup(LookupTypes.Foundation)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Superstructure", P, pt, nameof(PropertyRecord.SuperStructureTypeID), () => Lookup(LookupTypes.Superstructure)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Roof covering", P, pt, nameof(PropertyRecord.RoofCoveringTypeID), () => Lookup(LookupTypes.RoofCovering)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Exterior finish", P, pt, nameof(PropertyRecord.ExteriorFinishTypeID), () => Lookup(LookupTypes.ExteriorFinish)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Heating & cooling", P, pt, nameof(PropertyRecord.HVACTypeID), () => Lookup(LookupTypes.Hvac)) { VisibleWhen = Res }),
			Track(new ChoiceFieldViewModel("Structure use", P, pt, nameof(PropertyRecord.StructureUseID), () => r.OfType(LookupTypes.StructureUse)
				.Where(l => (l.LookupValue1 ?? "").Contains(Property.StoryTypeID?.ToString() ?? "—"))
				.Select(l => new ChoiceOption(l.LookupID, l.LookupFieldName)).ToList())
			{ VisibleWhen = NonRes, Help = "Pick the number of stories first." }),
			Track(new ChoiceFieldViewModel("Sprinkler system", P, pt, nameof(PropertyRecord.SprinklerSystem), () => Lookup(LookupTypes.SprinklerSystem))
			{ VisibleWhen = NonRes, EnabledWhen = () => Property.StoryTypeID is 101 or 102, Help = "For 1–4 story buildings." }),
			Track(new ChoiceFieldViewModel("Conveyance (elevators)", P, pt, nameof(PropertyRecord.Conveyance), () => Lookup(LookupTypes.YesNo))
			{ VisibleWhen = NonRes, EnabledWhen = () => Property.StoryTypeID == 102, Help = "For 2–4 story buildings." }),
		}));
		building.Groups.Add(new FieldGroupViewModel("Details", null, new FieldViewModel[]
		{
			Track(new NumberFieldViewModel("Year built", P, pt, nameof(PropertyRecord.YearOfConstruction)) { Format = "0", Minimum = 0, Maximum = 2200, Placeholder = "1962" }),
			PChoice("Construction quality", nameof(PropertyRecord.StructureQualityID), () => Lookup(LookupTypes.StructureQuality)),
			Track(new TextFieldViewModel("Notes about the structure", P, pt, nameof(PropertyRecord.StructureInformation)) { IsWide = true, IsMultiline = true }),
		}));

		// 3. Inspection & damage event
		SectionViewModel inspection = AddSection(new SectionViewModel(this, "Inspection", "Who inspected, when, and what caused the damage", "Clipboard"));
		inspection.Groups.Add(new FieldGroupViewModel("Inspection", null, new FieldViewModel[]
		{
			AText("Inspector", nameof(AssessmentRecord.InspectorName)),
			AText("Inspector phone", nameof(AssessmentRecord.InspectorPhoneNumber)),
			Track(new DateFieldViewModel("Inspection date", A, at, nameof(AssessmentRecord.DateofInspection))),
		}));
		inspection.Groups.Add(new FieldGroupViewModel("Damage event", null, new FieldViewModel[]
		{
			Track(new DateFieldViewModel("Date damage occurred", A, at, nameof(AssessmentRecord.DateDamageOccurred))),
			AChoice("Cause of damage", nameof(AssessmentRecord.CauseofDamageID), () => Lookup(LookupTypes.CauseOfDamage)),
			Track(new TextFieldViewModel("Describe the cause", A, at, nameof(AssessmentRecord.CauseOfDamageDescription)) { IsWide = true, VisibleWhen = () => Assessment.CauseofDamageID == LookupIds.CauseOther }),
			Track(new NumberFieldViewModel("Flood duration", A, at, nameof(AssessmentRecord.DurationOfFlood)) { Format = "0", Minimum = 0, VisibleWhen = Flood }),
			Track(new ChoiceFieldViewModel("Duration units", A, at, nameof(AssessmentRecord.DurationOfFloodUnitsID), () => Lookup(LookupTypes.DurationUnits)) { VisibleWhen = Flood }),
			Track(new NumberFieldViewModel("Flood elevation", A, at, nameof(AssessmentRecord.DepthOfFlood)) { Format = "0.##", Suffix = "ft", VisibleWhen = Flood }),
			Track(new NumberFieldViewModel("Depth above lowest floor", A, at, nameof(AssessmentRecord.DepthOfFloodAboveFFE)) { Format = "0.##", Suffix = "ft", VisibleWhen = Flood }),
		}));
		inspection.Groups.Add(new FieldGroupViewModel("Damage could not be assessed", "Use this when there is no inspection result (no damage, vacant lot, access refused…). The structure is reported with 0% and the reason.", new FieldViewModel[]
		{
			Track(new BoolFieldViewModel("Damage undetermined", A, at, nameof(AssessmentRecord.PhysicalDamage))),
			Track(new ChoiceFieldViewModel("Reason", A, at, nameof(AssessmentRecord.UndeterminedDamageTypeID), () => Lookup(LookupTypes.UndeterminedDamageType)) { VisibleWhen = () => Assessment.PhysicalDamage }),
		}));

		// 4. Flood zone
		SectionViewModel nfip = AddSection(new SectionViewModel(this, "Flood zone", "NFIP community and FIRM information", "Flood"));
		nfip.Groups.Add(new FieldGroupViewModel("NFIP community", null, new FieldViewModel[]
		{
			Track(new TextFieldViewModel("NFIP community ID", P, pt, nameof(PropertyRecord.NFIPCID)) { MaxLength = 6, Placeholder = "6 digits" }),
			PText("Community name", nameof(PropertyRecord.NFIPCommunityName)),
			Track(new TextFieldViewModel("Community information", P, pt, nameof(PropertyRecord.CommunityInformation)) { IsWide = true, IsMultiline = true }),
		}));
		nfip.Groups.Add(new FieldGroupViewModel("Flood Insurance Rate Map", null, new FieldViewModel[]
		{
			PText("FIRM panel number", nameof(PropertyRecord.FIRMPanelNumber)),
			Track(new TextFieldViewModel("Panel suffix", P, pt, nameof(PropertyRecord.PanelSuffix)) { MaxLength = 1 }),
			Track(new DateFieldViewModel("FIRM panel date", P, pt, nameof(PropertyRecord.FIRMPanelDate))),
			PChoice("FIRM zone", nameof(PropertyRecord.FIRMZone), () => Lookup(LookupTypes.FirmZone)),
			Track(new NumberFieldViewModel("Base flood elevation (BFE)", P, pt, nameof(PropertyRecord.BFE)) { Format = "0.##", Suffix = "ft" }),
			PChoice("Regulatory floodway", nameof(PropertyRecord.RegulatoryFloodway), () => Lookup(LookupTypes.RegulatoryFloodway)),
			Track(new NumberFieldViewModel("Elevation of lowest floor", P, pt, nameof(PropertyRecord.FirstFloorElevation)) { Format = "0.##", Suffix = "ft" }),
			PText("Datum", nameof(PropertyRecord.Datum)),
		}));

		// 5. Cost
		CostSectionViewModel cost = (CostSectionViewModel)AddSection(new CostSectionViewModel(this));
		cost.Basics = new FieldGroupViewModel("Base cost", "Use a cost estimating guide (e.g. RSMeans) for the base cost per square foot.", new FieldViewModel[]
		{
			Track(new NumberFieldViewModel("Base cost per sq ft", A, at, nameof(AssessmentRecord.BaseCost)) { Format = "N2", Prefix = "$", Minimum = 0 }),
			Track(new NumberFieldViewModel("Geographic adjustment", A, at, nameof(AssessmentRecord.GeographicAdjustment)) { Format = "0.###", Minimum = 0, Help = "Local cost multiplier, e.g. 0.93", Placeholder = "1.00" }),
			AText("Cost data source", nameof(AssessmentRecord.CostData)),
			Track(new DateFieldViewModel("Cost data date", A, at, nameof(AssessmentRecord.CostDataDate))),
		});
		cost.Depreciation = new FieldGroupViewModel("Depreciation", "Condition of the building before the damage.", new FieldViewModel[]
		{
			AChoice("Condition rating", nameof(AssessmentRecord.DepreciationRatingID), () => Lookup(LookupTypes.DepreciationRating)),
			Track(new NumberFieldViewModel("Depreciation", A, at, nameof(AssessmentRecord.DepreciationValue)) { Format = "0.0", Suffix = "%", Minimum = 0, Maximum = 100, EnabledWhen = () => Assessment.DepreciationRatingID == LookupIds.DepreciationOther, Help = "Filled in from FEMA's table; editable for “Other”." }),
			Track(new TextFieldViewModel("Why “Other”?", A, at, nameof(AssessmentRecord.DepreciationExplanation)) { IsWide = true, IsMultiline = true, VisibleWhen = () => Assessment.DepreciationRatingID == LookupIds.DepreciationOther }),
		});

		// 6. Damage
		AddSection(new DamageSectionViewModel(this));

		// 7. Result
		ResultSectionViewModel result = (ResultSectionViewModel)AddSection(new ResultSectionViewModel(this));
		result.ValueInputs = new FieldGroupViewModel(null, null, new FieldViewModel[]
		{
			Track(new NumberFieldViewModel("Professional market appraisal", A, at, nameof(AssessmentRecord.MarketAppraisal)) { Format = "N2", Prefix = "$", Minimum = 0 }),
			Track(new NumberFieldViewModel("Tax assessed value", A, at, nameof(AssessmentRecord.TaxAssessedValue)) { Format = "N2", Prefix = "$", Minimum = 0 }),
			Track(new NumberFieldViewModel("Tax factor adjustment", A, at, nameof(AssessmentRecord.FactorAdjustment)) { Format = "0.##", Minimum = 0, Help = "Multiplier that turns assessed value into market value, e.g. 1.43" }),
		});
		result.RepairInputs = new FieldGroupViewModel(null, null, new FieldViewModel[]
		{
			Track(new NumberFieldViewModel("Contractor's estimate", A, at, nameof(AssessmentRecord.ContractorEstimate)) { Format = "N2", Prefix = "$", Minimum = 0 }),
			Track(new NumberFieldViewModel("Community's estimate", A, at, nameof(AssessmentRecord.CommunityEstimate)) { Format = "N2", Prefix = "$", Minimum = 0 }),
			Track(new NumberFieldViewModel("Pre-existing improvements", A, at, nameof(AssessmentRecord.ExistingImprovementPercent)) { Format = "0.##", Suffix = "%", Minimum = 0, Help = "Recorded for the report; FEMA's calculation does not use it." }),
		});

		// 8. Photos & notes
		AddSection(new PhotosSectionViewModel(this));

		for (int i = 0; i < Sections.Count; i++)
		{
			Sections[i].Number = i + 1;
		}
	}

	private SectionViewModel AddSection(SectionViewModel s)
	{
		Sections.Add(s);
		return s;
	}

	// ───────────── Editing ─────────────

	private void OnFieldChanged(FieldViewModel field)
	{
		if (_applying)
		{
			return;
		}
		_app.LastEntered[field.HelpKey] = field.RawValue;
		field.HistoryText = "Last changed by you, just now.";
		_applying = true;
		try
		{
			FieldRules.AfterChange(File, field.Member, _calculator);
			foreach (FieldViewModel f in _fields)
			{
				if (f is ChoiceFieldViewModel c)
				{
					c.RefreshOptions();
				}
				if (!ReferenceEquals(f, field))
				{
					f.Load();
				}
			}
		}
		finally
		{
			_applying = false;
		}
		Edited();
	}

	/// <summary>Reads the assessment's history once and tells each field who last changed it, when, and what it was before.</summary>
	private void LoadFieldHistory()
	{
		if (IsDraft)
		{
			return;
		}
		Dictionary<string, EditHistoryRecord> latest = EditHistoryReading.LatestPerField(_app.Store.GetHistory(Assessment.AssessmentID));
		foreach (FieldViewModel f in _fields)
		{
			if (latest.TryGetValue(f.HelpKey, out EditHistoryRecord h))
			{
				string was = string.IsNullOrEmpty(h.OldValue) ? "blank" : h.OldValue.Length > 60 ? h.OldValue[..57] + "…" : h.OldValue;
				string by = string.IsNullOrEmpty(h.ChangedBy) ? "someone" : h.ChangedBy;
				string via = h.Via is null or SaveVia.App ? "" : $" ({h.Via})";
				f.HistoryText = $"Last changed by {by}{via} on {h.ChangedOn:MMM d, yyyy h:mm tt}. Was: {was}.";
			}
		}
	}

	/// <summary>
	/// Pastes a column of percentages into the damage rows, starting at <paramref name="first"/> and going down. Refused as a whole
	/// (with the reason) when a line isn't a percentage or there are more values than rows. The rows change in one burst, so Undo takes them all back.
	/// </summary>
	public bool PasteDamage(ElementRowViewModel first, string text)
	{
		IReadOnlyList<decimal> values = DamagePaste.Parse(text, out string error);
		int start = Elements.IndexOf(first);
		if (values != null && start >= 0 && values.Count > Elements.Count - start)
		{
			error = $"{values.Count} values won't fit: there are {Elements.Count - start} rows from {first.Name} down.";
			values = null;
		}
		if (values == null)
		{
			_app.Dialogs.Notify("Not pasted", error, isError: true);
			return false;
		}
		for (int i = 0; i < values.Count; i++)
		{
			Elements[start + i].UserDamage = values[i];
		}
		return true;
	}

	/// <summary>The Building step's drop-downs (type, stories, foundation, quality...), in the order they are applied: the type comes first because it decides what the others offer.</summary>
	private IEnumerable<ChoiceFieldViewModel> BuildingFields => Sections.First(s => s.Title == "Building").AllFields.OfType<ChoiceFieldViewModel>();

	/// <summary>The building fields now showing, as a preset called <paramref name="name"/>. Fields left blank are not part of it.</summary>
	public BuildingPreset CaptureBuildingPreset(string name) => new BuildingPreset
	{
		Name = name.Trim(),
		Values = BuildingFields.Where(f => f.IsVisible && f.RawValue != null).ToDictionary(f => f.Member, f => Convert.ToString(f.RawValue, CultureInfo.InvariantCulture)),
	};

	/// <summary>More menu, Save Building as Preset: asks for a name and keeps the Building step's choices with this database.</summary>
	[RelayCommand]
	private async Task SaveBuildingPreset()
	{
		string name = await _app.Sheets.ShowAsync<string>(new NameSheetViewModel("Save building as preset", "Name", "For example: Ranch on slab, 1960s"));
		if (string.IsNullOrWhiteSpace(name))
		{
			return;
		}
		BuildingPreset preset = CaptureBuildingPreset(name);
		_app.Store.SaveBuildingPreset(preset);
		_app.Dialogs.Notify("Preset saved", $"“{preset.Name}” holds {preset.Values.Count} building choices. Use it from this menu or New, Structure from Building Preset.");
	}

	/// <summary>More menu, Apply Building Preset: choose a preset and apply it.</summary>
	[RelayCommand]
	private async Task ApplyBuildingPresetFromList()
	{
		if (await _app.Sheets.ShowAsync<BuildingPreset>(new BuildingPresetSheetViewModel(_app.Store)) is BuildingPreset preset)
		{
			ApplyBuildingPreset(preset);
		}
	}

	/// <summary>
	/// Sets the preset's building fields through the fields' own setters, so validation, history and recalculation happen as for typing.
	/// Fields the preset doesn't hold, and fields that aren't showing or can't be edited for this building, are left alone. Returns how many were set.
	/// </summary>
	public int ApplyBuildingPreset(BuildingPreset preset)
	{
		int set = 0;
		foreach (ChoiceFieldViewModel f in BuildingFields.ToList())
		{
			if (preset.Values.TryGetValue(f.Member, out string value) && f.IsVisible && f.IsEnabled)
			{
				f.Assign(value);
				set++;
			}
		}
		return set;
	}

	/// <summary>Fills a field with the last value entered for it in this session. False when there is none.</summary>
	public bool RepeatLastValue(FieldViewModel field)
	{
		if (!field.IsEnabled || !_app.LastEntered.TryGetValue(field.HelpKey, out object last))
		{
			return false;
		}
		field.Assign(last);
		return true;
	}

	/// <summary>Called after any edit: recalculate now, save shortly.</summary>
	public void Edited()
	{
		if (!_inBurst && !IsDraft)
		{
			_app.Undo.Push(Assessment.AssessmentID, _lastSaved);
			_inBurst = true;
			RefreshUndo();
		}
		_dirty = true;
		Recalculate();
		SaveState = "Editing…";
		_saveTimer.Stop();
		_saveTimer.Start();
	}

	private void ShapesEdited()
	{
		_shapesChanged = true;
		Property.SquareFootage = Shapes.Count == 0 ? null : Shapes.Sum(s => s.Shape.TotalSqFt ?? 0m);
		OnPropertyChanged(nameof(SquareFootage));
		Edited();
	}

	/// <summary>Runs FEMA's calculation and SDE's validation on the in-memory assessment and refreshes everything shown.</summary>
	private void Recalculate()
	{
		Raw = _calculator.Recalculate(File);
		Result = _calculator.Calculate(File);
		SyncRows();
		foreach (SectionViewModel s in Sections)
		{
			s.Refresh();
		}
		UpdateResultPanel();
		UpdateCumulative();
		Validate();
		Title = Address(Property, _app.Store.Reference);
		Subtitle = ComposeSubtitle();
		OnPropertyChanged(nameof(Cost));
		OnPropertyChanged(nameof(IsResidential));
		OnPropertyChanged(nameof(IsUndetermined));
		OnPropertyChanged(nameof(IsValueAcv));
		OnPropertyChanged(nameof(IsValueAppraisal));
		OnPropertyChanged(nameof(IsValueTax));
		OnPropertyChanged(nameof(IsRepairComputed));
		OnPropertyChanged(nameof(IsRepairContractor));
		OnPropertyChanged(nameof(IsRepairCommunity));
		OnPropertyChanged(nameof(Assessment));
		OnPropertyChanged(nameof(Property));
		OnPropertyChanged(nameof(SquareFootage));
	}

	/// <summary>"123 River Street" (number, name and suffix, as the Structures list shows it), or <paramref name="empty"/>.</summary>
	public static string Address(PropertyRecord p, ReferenceData reference, string empty = "New structure (no address yet)")
	{
		string street = string.Join(" ", new[] { p.StreetNumber, p.StreetName, reference.LookupName(p.StreetSuffixID) }.Where(s => !string.IsNullOrWhiteSpace(s)));
		return string.IsNullOrWhiteSpace(street) ? empty : street;
	}

	/// <summary>Keeps the row lists in step with the records (rows change when the building type changes).</summary>
	private void SyncRows()
	{
		if (!Elements.Select(e => e.Row).SequenceEqual(File.ElementPercentages))
		{
			Elements.Clear();
			foreach (ElementPercentageRecord e in File.ElementPercentages)
			{
				Elements.Add(new ElementRowViewModel(e, Edited));
			}
		}
		if (!CostAdjustments.Select(c => c.Row).SequenceEqual(File.CostAdjustments))
		{
			CostAdjustments.Clear();
			foreach (CostAdjustmentResultRecord c in File.CostAdjustments)
			{
				CostAdjustments.Add(new CostAdjustmentRowViewModel(c, Reference.LookupName(c.CostAdjustmentLookupID), Edited));
			}
		}
		if (!AdditionalAdjustments.Select(c => c.Row).SequenceEqual(File.AdditionalAdjustments))
		{
			AdditionalAdjustments.Clear();
			foreach (AdditionalAdjustmentRecord a in File.AdditionalAdjustments)
			{
				AdditionalAdjustments.Add(new AdditionalAdjustmentRowViewModel(a, Edited));
			}
		}
		foreach (ElementRowViewModel e in Elements)
		{
			e.RefreshComputed();
		}
		foreach (CostAdjustmentRowViewModel c in CostAdjustments)
		{
			c.RefreshComputed();
		}
		foreach (AdditionalAdjustmentRowViewModel a in AdditionalAdjustments)
		{
			a.RefreshComputed();
		}
	}

	private void UpdateResultPanel()
	{
		AssessmentRecord a = Assessment;
		ValueBasisName = Reference.LookupName(a.ValueOfBuildingID) ?? "No value basis chosen";
		RepairBasisName = Reference.LookupName(a.CostOfRepairsID) ?? "No repair-cost basis chosen";
		AdjustedTaxValue = AssessmentCalculator.Money(Raw?.AdjTaxAssessedValue);
		ValueBasisAmount = a.ValueOfBuildingID switch
		{
			LookupIds.ValueComputedAcv => a.ComputedActualCashValue,
			LookupIds.ValueMarketAppraisal => a.MarketAppraisal,
			LookupIds.ValueAdjustedTax => AdjustedTaxValue,
			_ => null,
		};
		RepairBasisAmount = a.CostOfRepairsID switch
		{
			LookupIds.RepairComputedDamages => a.ComputedDamages,
			LookupIds.RepairContractorEstimate => a.ContractorEstimate,
			LookupIds.RepairCommunityEstimate => a.CommunityEstimate,
			_ => null,
		};
		decimal pct = a.PercentDamage ?? 0m;
		MethodsSettings methods = _methods ??= _app.Store.GetMethods();
		Determination = a.DamageMessage;
		WhyLines = ResultExplainer.Explain(Result, a, Reference, methods.SubstantialPercent);
		if (a.PhysicalDamage)
		{
			State = ResultState.Undetermined;
			PercentText = "–";
			PercentValue = 0;
			StateHint = "Damage undetermined. The structure is reported with this reason and 0%.";
		}
		else if (a.DamageMessage == "Data Entry Incomplete" || Raw?.PercentDamaged == null)
		{
			State = ResultState.Incomplete;
			PercentText = "–";
			PercentValue = 0;
			StateHint = Result.MissingInputs.IsEmpty
				? "Enter the building value: square footage, base cost and depreciation, or choose another value basis."
				: "Needed for a result: " + string.Join(", ", Result.MissingInputs.Select(m => m.Label)) + ".";
		}
		else
		{
			PercentText = pct.ToString("0.0") + "%";
			PercentValue = (double)Math.Clamp(pct, 0m, 100m);
			State = CaseFileViewModel.StateOf(a, methods.SubstantialPercent, methods.ClosePercent);
			string line = methods.SubstantialPercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
			Determination = ResultLine.Verdict(a.DamageMessage, State);
			StateHint = State switch
			{
				ResultState.Substantial => line + " or more: NFIP substantial damage requirements apply.",
				ResultState.Close => $"Within {(methods.SubstantialPercent - methods.ClosePercent).ToString("0.##", CultureInfo.InvariantCulture)} points of the {line} threshold. Double-check the inputs.",
				_ => $"Below the {line} threshold.",
			};
		}
		MarginLines = State == ResultState.Close ? DescribeMargin(MarginAnalysis.Analyze(File, _calculator, methods.SubstantialPercent)) : Array.Empty<string>();
	}

	/// <summary>"Repair cost of $58,000 or more (now $52,410)": amounts rounded so the rounded figure still crosses.</summary>
	private static IReadOnlyList<string> DescribeMargin(Margin m)
	{
		CultureInfo us = CultureInfo.GetCultureInfo("en-US");
		List<string> lines = new List<string>();
		if (m == null || m.IsSubstantial)
		{
			return lines;
		}
		if (m.RepairCostFrom is decimal repair)
		{
			lines.Add($"Repair cost of {Math.Ceiling(repair).ToString("C0", us)} or more (now {m.RepairCost?.ToString("C0", us) ?? "not entered"})");
		}
		if (m.BuildingValueUpTo is decimal value)
		{
			lines.Add($"Building value of {Math.Floor(value).ToString("C0", us)} or less (now {m.BuildingValue.ToString("C0", us)})");
		}
		// The elements that need the smallest change come first; a long list would push the rest of the panel away.
		const int shown = 3;
		List<ElementMargin> enough = m.Elements.Where(e => e.SubstantialFrom is decimal).OrderBy(e => e.SubstantialFrom.Value - e.PercentDamaged).ToList();
		foreach (ElementMargin e in enough.Take(shown))
		{
			lines.Add($"{e.Name} damaged {e.SubstantialFrom.Value.ToString("0.##", us)}% or more (now {e.PercentDamaged.ToString("0.##", us)}%)");
		}
		if (enough.Count > shown)
		{
			lines.Add($"{enough.Count - shown} other elements could each do it on their own.");
		}
		if (m.Elements.Length > 0 && enough.Count == 0)
		{
			lines.Add("No single element's damage is enough on its own.");
		}
		return lines;
	}

	private void Validate()
	{
		List<ValidationIssue> issues = _validator.Validate(File, _app.Store.GetPreferences().LatLong);
		// What FEMA's engine is waiting for, unless one of FEMA's rules already flags that field.
		issues.AddRange(Result.MissingInputs.Select(m => m.ToIssue()).Where(m => !issues.Any(i => i.Model == m.Model && i.ControlName == m.ControlName)));
		Dictionary<string, ValidationIssue> byField = issues
			.GroupBy(i => (i.Model == "Property" ? "P." : "A.") + i.ControlName)
			.ToDictionary(g => g.Key, g => g.OrderBy(i => i.Severity).First());
		Dictionary<string, string> labels = new();
		foreach (FieldViewModel f in _fields)
		{
			string key = (f.RecordType == typeof(PropertyRecord) ? "P." : "A.") + f.Member;
			f.Issue = f.IsVisible && byField.TryGetValue(key, out ValidationIssue issue) ? issue : null;
			labels.TryAdd(key, f.Label);
		}
		// FEMA's green "suggested" rules (owner/mailing details) are counted separately so they don't drown out real gaps.
		List<ValidationIssue> important = issues.Where(i => i.Severity != IssueSeverity.Suggested).ToList();
		List<IssueItem> items = important.OrderBy(i => i.Severity).ThenBy(i => SectionIndexFor(i))
			.Select(i => new IssueItem(i, GoToIssueCommand, labels.GetValueOrDefault((i.Model == "Property" ? "P." : "A.") + i.ControlName))).ToList();
		// Most keystrokes leave the list as it was: only rebuild the To Check panel when it changed.
		if (!Issues.SequenceEqual(items))
		{
			Issues.Clear();
			foreach (IssueItem item in items)
			{
				Issues.Add(item);
			}
		}
		RequiredIssueCount = issues.Count(i => i.Severity == IssueSeverity.Required);
		OtherIssueCount = important.Count - RequiredIssueCount;
		SuggestionCount = issues.Count - important.Count;
		foreach (SectionViewModel s in Sections)
		{
			List<ValidationIssue> mine = important.Where(i => SectionFor(i) == s).ToList();
			s.RequiredIssues = mine.Count(i => i.Severity == IssueSeverity.Required);
			s.OtherIssues = mine.Count(i => i.Severity != IssueSeverity.Required);
			s.RefreshStatus();
		}
	}

	private SectionViewModel SectionFor(ValidationIssue issue)
	{
		Type record = issue.Model == "Property" ? typeof(PropertyRecord) : typeof(AssessmentRecord);
		FieldViewModel field = _fields.FirstOrDefault(f => f.Member == issue.ControlName && f.RecordType == record);
		// A missing input with no field of its own (square footage is entered as shapes) belongs to its step.
		return field == null
			? Sections.FirstOrDefault(s => issue.RuleId == 0 && s.Number >= 1 && FieldCatalog.Steps[s.Number - 1] == issue.Tab)
			: Sections.FirstOrDefault(s => s.AllFields.Contains(field));
	}

	private int SectionIndexFor(ValidationIssue i) => SectionFor(i) is SectionViewModel s ? Sections.IndexOf(s) : 99;

	[RelayCommand]
	private void GoToIssue(ValidationIssue issue)
	{
		if (SectionFor(issue) is SectionViewModel s)
		{
			SelectedSection = s;
			Type record = issue.Model == "Property" ? typeof(PropertyRecord) : typeof(AssessmentRecord);
			if (_fields.FirstOrDefault(f => f.Member == issue.ControlName && f.RecordType == record) is FieldViewModel field)
			{
				FocusFieldRequested?.Invoke(field);
			}
		}
	}

	[RelayCommand]
	private void Next()
	{
		if (CanGoNext)
		{
			SelectedSection = Sections[Sections.IndexOf(SelectedSection) + 1];
		}
	}

	[RelayCommand]
	private void Back()
	{
		if (CanGoBack)
		{
			SelectedSection = Sections[Sections.IndexOf(SelectedSection) - 1];
		}
	}

	[RelayCommand]
	private void CopyAddressToMailing()
	{
		Property.MailingOwnerFirstName = Property.OwnerFirstName;
		Property.MailingOwnerLastName = Property.OwnerLastName;
		Property.MailingStreetNumber = Property.StreetNumber;
		Property.MailingStreetName = Property.StreetName;
		Property.MailingStreetSuffixID = Property.StreetSuffixID;
		Property.MailingCity = Property.City;
		Property.MailingStateID = Property.StateID;
		Property.MailingCountyID = Property.CountyID;
		Property.MailingZipCode = Property.ZipCode;
		Property.MailingPhoneNumber = Property.PhoneNumber;
		ReloadFields();
		Edited();
	}

	private void ReloadFields()
	{
		_applying = true;
		try
		{
			foreach (FieldViewModel f in _fields)
			{
				if (f is ChoiceFieldViewModel c)
				{
					c.RefreshOptions();
				}
				f.Load();
			}
		}
		finally
		{
			_applying = false;
		}
	}

	// ───────────── Square footage ─────────────

	[RelayCommand]
	private void AddShape(string type)
	{
		ShapeRecord s = new ShapeRecord { PropertyID = Property.PropertyID, ShapeType = type, StoriesA = type == "c" ? null : 1, StoriesB = type is "l" or "t" or "u" ? 1 : null, StoriesC = type == "u" ? 1 : null };
		Shapes.Add(new ShapeViewModel(s, ShapesEdited, RemoveShape));
		ShapesEdited();
	}

	private void RemoveShape(ShapeViewModel shape)
	{
		Shapes.Remove(shape);
		ShapesEdited();
	}

	// ───────────── Photos ─────────────

	private void LoadPhotos()
	{
		Photos.Clear();
		Dictionary<string, string> markups = _app.Store.GetPhotoMarkups(Assessment.AssessmentID);
		// The report order: the starred photo first, then the others in their stored order (see MovePhoto).
		foreach (AttachmentRecord a in File.Attachments.Where(a => a.Active).OrderByDescending(a => a.DefaultImage))
		{
			Photos.Add(NewPhotoVm(a, PhotoMarkup.Parse(markups.GetValueOrDefault(Path.GetFileName(a.FileName ?? "")))));
		}
		RefreshPhotoPositions();
	}

	private PhotoViewModel NewPhotoVm(AttachmentRecord a, PhotoMarkup markup = null) =>
		new(a, _app.Store.PhotoPath(a), Edited, MakeDefaultPhoto, RemovePhoto, OpenPhoto, markup) { Mover = MovePhoto, MarkUpAction = MarkUpPhotoAsync };

	/// <summary>
	/// A photo's Mark up…: the markup sheet for it (a new photo is saved with the assessment first, so its marks have a
	/// photo to belong to). A locked assessment's marks can be looked at but not changed.
	/// </summary>
	private async Task MarkUpPhotoAsync(PhotoViewModel photo)
	{
		if (IsDraft)
		{
			_dirty = true;
		}
		Save();
		if (IsDraft || SaveState != "Saved")
		{
			return;
		}
		if (await _app.Sheets.ShowAsync(new PhotoMarkupSheetViewModel(_app, photo.Path, IsLocked)) is PhotoMarkup saved)
		{
			photo.SetMarkup(saved);
		}
	}

	public static readonly string[] PhotoPatterns = { "*.jpg", "*.jpeg", "*.png", "*.heic", "*.gif", "*.bmp", "*.tif", "*.tiff" };

	/// <summary>
	/// A photo's Open in Preview. The stored name can come from an import or work package, so only a picture is handed
	/// to the Mac, never a script or app.
	/// </summary>
	private void OpenPhoto(PhotoViewModel p)
	{
		if (!PhotoPatterns.Contains("*" + Path.GetExtension(p.Path).ToLowerInvariant()) || !System.IO.File.Exists(p.Path))
		{
			_app.Dialogs.Notify("Couldn't open the photo", "This photo's file is missing or isn't a picture.", isError: true);
			return;
		}
		_app.Dialogs.Open(p.Path);
	}

	[RelayCommand]
	private async Task ChoosePhotos()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Add photos", true, "Images", PhotoPatterns);
		await AddPhotosAsync(files);
	}

	[ObservableProperty]
	public partial bool IsAddingPhotos { get; private set; }

	/// <summary>
	/// Copies photos into the database's attachments folder and attaches them (also used by drag and drop). Converting
	/// and copying happen off the UI thread, so a batch of large phone photos doesn't freeze the window.
	/// </summary>
	public async Task AddPhotosAsync(IEnumerable<string> paths)
	{
		int added = 0;
		List<(AttachmentRecord Attachment, string Source)> addedPhotos = new();
		List<AttachedPhoto> late = new();
		string temp = Path.Combine(Path.GetTempPath(), "sde-photos");
		Guid assessmentId = Assessment.AssessmentID;
		IsAddingPhotos = true;
		try
		{
			foreach (string path in paths.Where(p => System.IO.File.Exists(p)).ToList())
			{
				AttachmentRecord a;
				try
				{
					a = await Task.Run(() =>
					{
						string stored = PhotoConversion.Compatible(path, temp);
						AttachmentRecord imported = _app.Store.ImportPhoto(assessmentId, stored, Path.GetFileNameWithoutExtension(path));
						if (stored != path)
						{
							System.IO.File.Delete(stored);
						}
						return imported;
					});
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					_app.Dialogs.Notify("Photo not added", ex.Message, isError: true);
					continue;
				}
				if (!IsCurrent)
				{
					// While the photo was copied, the window replaced this editor with a newer copy (someone else
					// saved): attach the rest straight to the assessment.
					Sde.Interop.Photos.PhotoInfo info = ReadDetails(path);
					late.Add(new AttachedPhoto(assessmentId, a, new PhotoInfoRecord { TakenOn = info.TakenOn, Latitude = info.Latitude, Longitude = info.Longitude, OriginalName = Path.GetFileName(path) }));
					continue;
				}
				a.DefaultImage = !File.Attachments.Any(x => x.Active);
				File.Attachments.Add(a);
				Photos.Add(NewPhotoVm(a));
				addedPhotos.Add((a, path));
				added++;
			}
		}
		finally
		{
			IsAddingPhotos = false;
		}
		if (late.Count > 0)
		{
			try
			{
				BulkResult result = _app.Writes.Write(new[] { assessmentId }, () => _app.Store.AttachPhotos(late, SaveContext.App));
				foreach (AttachedPhoto p in late.Where(p => result.Locked.Contains(p.AssessmentID)))
				{
					System.IO.File.Delete(_app.Store.PhotoPath(p.Attachment));
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				_app.Errors.Show("Couldn't add the photos", ex);
			}
		}
		if (added > 0 && IsCurrent)
		{
			RefreshPhotoPositions();
			Edited();
			await AfterPhotosAddedAsync(addedPhotos);
		}
	}

	private void MakeDefaultPhoto(PhotoViewModel photo)
	{
		foreach (PhotoViewModel p in Photos)
		{
			p.Attachment.DefaultImage = ReferenceEquals(p, photo);
			p.RefreshDefault();
		}
		MoveReportPhotoFirst(photo);
		Edited();
	}

	/// <summary>Moves a photo to Recently deleted: it stays on the assessment, inactive, until restored or emptied.</summary>
	private void RemovePhoto(PhotoViewModel photo)
	{
		photo.Attachment.Active = false;
		Photos.Remove(photo);
		RefreshPhotoPositions();
		if (photo.IsDefault)
		{
			photo.Attachment.DefaultImage = false;
			if (Photos.FirstOrDefault() is PhotoViewModel first)
			{
				first.Attachment.DefaultImage = true;
				first.RefreshDefault();
			}
		}
		Edited();
	}

	// ───────────── Saving, switching, deleting ─────────────

	/// <summary>
	/// Saves immediately (also called when leaving the editor) when there is something to save: a draft nobody has
	/// edited, or an assessment only looked at, isn't saved. When someone else saved the assessment since this copy was
	/// loaded, the save is refused and this editor's changes are put onto their copy instead.
	/// </summary>
	[RelayCommand]
	public void Save()
	{
		_saveTimer.Stop();
		if (!IsDirty)
		{
			if (!IsDraft)
			{
				SaveState = "Saved";
				_inBurst = false;
			}
			return;
		}
		try
		{
			// The assessment and the square-footage shapes in one transaction (a new structure gets its ID first).
			Stamp = _app.Store.SaveAssessment(File, SaveContext.App.Expecting(Stamp), _shapesChanged ? Shapes.Select(s => s.Shape).ToList() : null);
			_shapesChanged = false;
			SaveState = "Saved";
			_saveErrorShown = false;
			_inBurst = false;
			_lastSaved = Snapshot();
			if (IsDraft)
			{
				IsDraft = false;
				JoinChosenEvent();
				LoadOtherAssessments();
				OnPropertyChanged(nameof(HasOtherAssessments));
				OnPropertyChanged(nameof(CanCompareAssessments));
				OnPropertyChanged(nameof(CompareAssessmentsTip));
				_app.RaiseDataChanged();
			}
			_app.RaiseEditorSaved(Property.PropertyID);
			// The damage date may now fall in an event.
			RefreshEvent();
		}
		catch (ConcurrencyException)
		{
			ResolveConflict();
		}
		catch (AssessmentLockedException ex)
		{
			SaveState = "Not saved: Final";
			if (!_saveErrorShown)
			{
				_saveErrorShown = true;
				_app.Dialogs.Notify("Not saved", ex.Message, isError: true);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			SaveState = "Not saved";
			// Autosave runs after every pause in typing; say so once, not after every keystroke.
			if (!_saveErrorShown)
			{
				_saveErrorShown = true;
				_app.Errors.Show("Couldn't save this assessment", ex);
			}
			else
			{
				AppLog.Write("Save failed again", ex);
			}
		}
	}

	/// <summary>
	/// Someone else saved this assessment (or its structure) since this copy was loaded. Their copy is loaded, this
	/// editor's own changes (since its last save) are put onto it, and the result is saved and shown. Values both sides
	/// changed keep theirs, and a banner offers "Keep mine". Undo steps are dropped: they hold whole copies from before
	/// the other change.
	/// </summary>
	private void ResolveConflict()
	{
		Guid id = Assessment.AssessmentID;
		AssessmentFile baseline = UndoService.Read(_lastSaved);
		string mine = UndoService.Snapshot(File);
		List<ShapeRecord> shapes = _shapesChanged ? Shapes.Select(s => s.Shape).ToList() : null;
		for (int attempt = 0; attempt < 3; attempt++)
		{
			(AssessmentFile theirs, VersionStamp stamp) = _app.Store.LoadAssessmentWithStamp(id);
			if (theirs == null || !theirs.Assessment.Active || !theirs.Property.Active)
			{
				SaveState = "Not saved";
				_app.Dialogs.Notify("Not saved", "This assessment was deleted somewhere else while it was open, so your changes couldn't be saved.", isError: true);
				_main.ReplaceEditor(null, null);
				return;
			}
			MergeResult merged = AssessmentMerge.Merge(baseline, UndoService.Read(mine), theirs, Reference, _calculator);
			try
			{
				VersionStamp saved = _app.Store.SaveAssessment(merged.Merged, SaveContext.App.Expecting(stamp), shapes);
				_app.Undo.Forget(id);
				EditConflict conflict = merged.Conflicts.Count == 0 ? null : new EditConflict(merged.Conflicts, mine);
				_main.ReplaceEditor(merged.Merged, saved, conflict);
				_app.RaiseDataChanged();
				return;
			}
			catch (ConcurrencyException)
			{
				// Saved again in the meantime: merge onto that.
			}
			catch (AssessmentLockedException ex)
			{
				_app.Undo.Forget(id);
				_app.Dialogs.Notify("Not saved", "Someone else made this assessment " + Sde.Data.AssessmentStatuses.Label(ex.Status) + " while it was open, so your changes couldn't be saved.", isError: true);
				_main.ReplaceEditor(theirs, stamp);
				return;
			}
		}
		SaveState = "Not saved";
		_app.Dialogs.Notify("Not saved", "This assessment keeps changing somewhere else. Your changes weren't saved; try again in a moment.", isError: true);
	}

	/// <summary>The banner's "Use theirs": their values stay.</summary>
	[RelayCommand]
	private void UseTheirs() => Conflict = null;

	/// <summary>The banner's "Keep mine": puts this editor's values back for the fields both sides changed, and saves.</summary>
	[RelayCommand]
	private void KeepMine()
	{
		EditConflict conflict = Conflict;
		Save();
		if (conflict == null || !IsCurrent)
		{
			return;
		}
		Guid id = Assessment.AssessmentID;
		AssessmentFile next = UndoService.Read(UndoService.Snapshot(File));
		AssessmentMerge.ApplyValues(next, UndoService.Read(conflict.MineSnapshot), conflict.Changes.Select(c => c.Key).ToList(), Reference, _calculator);
		try
		{
			VersionStamp saved = _app.Store.SaveAssessment(next, SaveContext.App.Expecting(Stamp));
			_app.Undo.Push(id, _lastSaved);
			_main.ReplaceEditor(next, saved);
			_app.RaiseDataChanged();
		}
		catch (ConcurrencyException)
		{
			_app.Dialogs.Notify("Not saved", "Someone else changed this assessment again. It now shows their change; make yours again if it's still needed.");
			_main.RefreshEditor();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't save this assessment", ex);
		}
	}

	private void LoadOtherAssessments()
	{
		OtherAssessments.Clear();
		foreach (AssessmentRecord a in _app.Store.GetAssessmentsForProperty(Property.PropertyID))
		{
			string label = (a.DateofInspection?.ToString("MMM d, yyyy") ?? "No date") + (a.PercentDamage is decimal p ? $" · {p:0.0}%" : "");
			OtherAssessments.Add(new AssessmentChoice(a.AssessmentID, label, SwitchToCommand));
		}
	}

	public bool HasOtherAssessments => OtherAssessments.Count > 1;

	[RelayCommand]
	private void SwitchTo(AssessmentChoice choice)
	{
		if (choice.Id != Assessment.AssessmentID)
		{
			Save();
			_main.OpenAssessment(choice.Id);
		}
	}

	[RelayCommand]
	private void NewAssessmentForStructure()
	{
		Save();
		if (IsDraft)
		{
			return;     // this one hasn't been started yet
		}
		_main.OpenDraft(_app.Store.NewDraft(_app.Store.GetProperty(Property.PropertyID), _app.Store.GetPreferences().UseDefaults));
	}

	[RelayCommand]
	private void DeleteAssessment()
	{
		if (IsDraft)
		{
			_saveTimer.Stop();
			_dirty = false;
			_main.ShowStructures(saveEditor: false);
			return;
		}
		int count = OtherAssessments.Count;
		Save();
		_saveTimer.Stop();
		try
		{
			if (count > 1)
			{
				_app.Store.TrashAssessment(Assessment.AssessmentID);
			}
			else
			{
				_app.Store.TrashProperty(Property.PropertyID);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't delete", ex);
			return;
		}
		string what = count > 1 ? "This assessment" : "This structure";
		_app.Dialogs.Notify("Moved to Recently Deleted", $"{what} can be restored from Recently Deleted for {_app.Store.GetTrashKeepDays()} days.");
		_app.RaiseDataChanged();
		_main.ShowStructures(saveEditor: false);
	}

	[RelayCommand]
	private void Close() => _main.ShowStructures();

	// ───────────── Status, locks and history ─────────────

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(StatusLabel), nameof(IsLocked), nameof(IsEditable), nameof(LockText))]
	public partial AssessmentStatusRecord Status { get; private set; }

	public string StatusLabel => AssessmentStatuses.Label(Status?.Value ?? AssessmentStatus.Draft);

	/// <summary>Final and Letter sent: the editor is read-only until reopened.</summary>
	public bool IsLocked => Status?.IsLocked == true;

	/// <summary>False while locked (Final, Letter sent) or checked out to a field Mac in a work package.</summary>
	public bool IsEditable => !IsLocked && !IsCheckedOut;

	public string LockText => !IsLocked ? null
		: $"{StatusLabel}" + (Status.ChangedOn is DateTime d ? $" since {d:MMM d, yyyy}" : "") + (string.IsNullOrEmpty(Status.ChangedBy) ? "" : $" ({Status.ChangedBy})")
			+ ". Reopen it to make changes.";

	/// <summary>An older version of SDE (which doesn't know about locks) changed this assessment after it was locked.</summary>
	[ObservableProperty]
	public partial bool ChangedInOlderVersion { get; private set; }

	private void LoadStatus()
	{
		if (IsDraft)
		{
			Status = new AssessmentStatusRecord { AssessmentID = Assessment.AssessmentID };
			return;
		}
		Status = _app.Store.GetStatus(Assessment.AssessmentID);
		ChangedInOlderVersion = _app.Store.ChangedSinceLocked(Assessment.AssessmentID);
		LoadCheckOut();
	}

	/// <summary>The status menu: Draft, Reviewed, Final, Letter sent, Appeal. Leaving Final or Letter sent asks why.</summary>
	[RelayCommand]
	private async Task SetStatus(string name)
	{
		AssessmentStatus next = AssessmentStatuses.Parse(name);
		Save();
		if (IsDraft)
		{
			_app.Dialogs.Notify("Not started yet", "Enter something in this assessment first, then set its status.");
			return;
		}
		string reason = null;
		if (IsLocked && !AssessmentStatuses.IsLocked(next))
		{
			reason = await _app.Sheets.ShowAsync<string>(new ReopenSheetViewModel(Title, Status.Value));
			if (reason == null)
			{
				return;
			}
		}
		try
		{
			_app.Store.SetStatus(Assessment.AssessmentID, next, reason);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't change the status", ex);
			return;
		}
		// A status change is a new version of the assessment, made here: this copy is still the current one.
		Stamp = _app.Store.GetStamp(Assessment.AssessmentID);
		LoadStatus();
		_app.RaiseDataChanged();
	}

	/// <summary>⋯, then Copy from another structure.</summary>
	[RelayCommand]
	private async Task CopyFrom()
	{
		Save();
		if (IsDraft)
		{
			_app.Dialogs.Notify("Not started yet", "Enter something in this assessment first, then copy into it.");
			return;
		}
		await _app.Sheets.ShowAsync(new CopyFromSheetViewModel(_app, Assessment.AssessmentID));
	}

	[RelayCommand]
	private void ShowHistory()
	{
		Save();
		IEnumerable<EditHistoryRecord> rows = IsDraft ? Enumerable.Empty<EditHistoryRecord>() : _app.Store.GetHistory(Assessment.AssessmentID);
		bool hasSnapshot = !IsDraft && _app.Store.GetFinalSnapshots(Assessment.AssessmentID).Count > 0;
		_ = _app.Sheets.ShowAsync(new HistorySheetViewModel(Title, rows, hasSnapshot ? SaveFinalSnapshot : null));
	}

	/// <summary>Save Snapshot As…: the latest Final snapshot (input, result with its trace, versions) as one JSON file.</summary>
	private async Task SaveFinalSnapshot()
	{
		FinalSnapshotRecord snapshot = _app.Store.GetFinalSnapshots(Assessment.AssessmentID).LastOrDefault();
		if (snapshot == null)
		{
			return;
		}
		string path = await _app.Dialogs.SaveFileAsync("Save the Final snapshot", "Final snapshot " + snapshot.CreatedOn.ToString("yyyy-MM-dd") + ".json", "JSON file", "json");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		try
		{
			await System.IO.File.WriteAllTextAsync(path, snapshot.ToAuditJson());
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_app.Errors.Show("Couldn't save the snapshot", ex);
		}
	}

	// ───────────── Undo ─────────────

	public bool CanUndo => _app.Undo.CanUndo(Assessment.AssessmentID);

	public bool CanRedo => _app.Undo.CanRedo(Assessment.AssessmentID);

	private void RefreshUndo()
	{
		OnPropertyChanged(nameof(CanUndo));
		OnPropertyChanged(nameof(CanRedo));
	}

	/// <summary>Edit, then Undo: puts the assessment back to how it was before the last burst of edits.</summary>
	[RelayCommand]
	public void Undo() => Step(back: true);

	/// <summary>Edit, then Redo.</summary>
	[RelayCommand]
	public void Redo() => Step(back: false);

	private void Step(bool back)
	{
		Save();
		if (!IsCurrent)
		{
			return;     // the save merged someone else's change and replaced this editor (and its undo steps)
		}
		Guid id = Assessment.AssessmentID;
		if (back ? !CanUndo : !CanRedo)
		{
			return;
		}
		string current = Snapshot();
		string target = back ? _app.Undo.Undo(id, current) : _app.Undo.Redo(id, current);
		try
		{
			// Saved like any other change (history shows "Undo"), then the editor reloads from the database. The save
			// expects this editor's versions: undo never puts back over someone else's later change. The shapes are
			// saved only when the step changes them.
			UndoStep step = UndoService.ReadStep(target);
			List<ShapeRecord> shapes = step.Shapes != null && !UndoService.SameShapes(step.Shapes, Shapes.Select(s => s.Shape)) ? step.Shapes : null;
			_app.Store.SaveAssessment(step.Assessment, new SaveContext { Via = SaveVia.Undo }.Expecting(Stamp), shapes);
			(AssessmentFile file, VersionStamp stamp) = _app.Store.LoadAssessmentWithStamp(id);
			_main.ReplaceEditor(file, stamp);
			_app.RaiseDataChanged();
		}
		catch (ConcurrencyException)
		{
			_app.Undo.Forget(id);
			_app.Dialogs.Notify(back ? "Couldn't undo" : "Couldn't redo", "Someone else changed this assessment since, so its earlier versions can't be put back. It now shows their change.");
			_main.RefreshEditor();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			// Put the stacks back the way they were.
			if (back)
			{
				_app.Undo.Redo(id, target);
			}
			else
			{
				_app.Undo.Undo(id, target);
			}
			_app.Errors.Show(back ? "Couldn't undo" : "Couldn't redo", ex);
		}
	}

	/// <summary>Report printing is wired up by the main view model (keeps this class independent of the reports module).</summary>
	[RelayCommand]
	private async Task Print(string kind)
	{
		Save();
		await _main.PrintAsync(kind, new[] { Assessment.AssessmentID });
	}

	/// <summary>"Single Family Residence · Exampleville · inspected Oct 21, 2026 · September flood · from Accela".</summary>
	private string ComposeSubtitle() => string.Join(" · ", new[]
	{
		Property.StructureTypeID == 1 ? Reference.LookupName(Property.ResidenceTypeID) ?? "Residential" : Reference.LookupName(Property.StructureUseID) ?? "Non-residential",
		Property.City,
		Assessment.DateofInspection is DateTime d ? "inspected " + d.ToString("MMM d, yyyy") : null,
		EventLabel,
		_source,
	}.Where(s => !string.IsNullOrEmpty(s)));
}
