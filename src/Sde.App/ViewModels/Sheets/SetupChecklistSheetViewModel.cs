using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One line of the setup checklist: what to set up, whether it is, and the Settings category that sets it (none for tax factors, set on the structure list).</summary>
public sealed record SetupStep(string Title, string Detail, SettingsCategory? Category, bool IsDone, string ButtonText)
{
	/// <summary>A check mark once done.</summary>
	public string Mark => IsDone ? "✓" : "";

	public string Status => IsDone ? "Done" : "Not yet";

	public string ButtonName => ButtonText + ": " + Title;
}

/// <summary>
/// The setup checklist: community details, logo, letter templates, depth tables, cost data, methods, tax factors and the phone form.
/// Each line is read from what the database and this Mac hold now, so it is right whenever it is opened; nothing is
/// remembered about having seen it. It opens on a database with no structures, and from Help at any time.
/// </summary>
public sealed partial class SetupChecklistSheetViewModel : SheetViewModel
{
	/// <summary>The sheet's width (see <see cref="SheetSize"/>).</summary>
	public override SheetSize Size => SheetSize.Medium;

	/// <summary>The result of the sheet when "Open the sample database" was chosen.</summary>
	public const string OpenSampleResult = "sample";

	/// <summary>The result of the sheet when the tax factors line was chosen.</summary>
	public const string TaxFactorsResult = "taxfactors";

	public SetupChecklistSheetViewModel(AppServices app)
		: base("Set up this database")
	{
		Steps = Read(app);
	}

	public IReadOnlyList<SetupStep> Steps { get; }

	public int DoneCount => Steps.Count(s => s.IsDone);

	public bool AllDone => DoneCount == Steps.Count;

	/// <summary>"3 of 8 done".</summary>
	public string ProgressText => $"{DoneCount} of {Steps.Count} done";

	/// <summary>The checklist as the database and this Mac stand now.</summary>
	public static IReadOnlyList<SetupStep> Read(AppServices app)
	{
		SdeStore store = app.Store;
		bool community = !string.IsNullOrWhiteSpace(store.GetDefaults()?.NFIPCommunityName);
		bool logo = store.GetReportLogo() != null;
		bool templates = LetterTemplateLocation.Templates(LetterTemplateLocation.Folder(app)).Count > 0;
		bool depth = app.DepthTables.Names().Count > 0;
		bool cost = store.GetCostDataSets().Count > 0;
		bool methods = store.GetSetting<MethodsSettings>(SdeStore.MethodsKey) != null;
		bool taxFactors = store.GetTaxFactors().Count > 0;
		bool phone = app.PhoneForm.Phones.Count > 0;
		return new[]
		{
			new SetupStep("Community details", "Your community's name and the values new structures start with.", SettingsCategory.Defaults, community, community ? "Review" : "Set up"),
			new SetupStep("Report logo", "A logo for the top of PDF reports.", SettingsCategory.ReportsAndLetters, logo, logo ? "Review" : "Set up"),
			new SetupStep("Letter templates", "Word templates for owner letters.", SettingsCategory.ReportsAndLetters, templates, templates ? "Review" : "Set up"),
			new SetupStep("Depth tables", "Your community's depth-damage tables.", SettingsCategory.DepthTables, depth, depth ? "Review" : "Set up"),
			new SetupStep("Cost data", "Base costs per square foot to apply to assessments.", SettingsCategory.CostData, cost, cost ? "Review" : "Set up"),
			new SetupStep("Methods", "Limits for the quality checks and flood estimates.", SettingsCategory.Methods, methods, methods ? "Review" : "Set up"),
			new SetupStep("Tax factors", "Factors by damage year for assessments valued from the adjusted tax value, set on the structure list once assessments are in.", null, taxFactors, taxFactors ? "Review" : "Set up"),
			new SetupStep("Phone form", "Let inspectors fill in assessments on a phone.", SettingsCategory.PhoneForm, phone, phone ? "Review" : "Set up"),
		};
	}

	/// <summary>True when the database has no structures yet, so the checklist is worth showing at launch.</summary>
	public static bool ShouldShowAtLaunch(AppServices app) => app.Store.Counts().Properties == 0 && Read(app).Any(s => !s.IsDone);

	/// <summary>Closes the checklist and asks for the step's Settings category to open, or the tax factors sheet.</summary>
	[RelayCommand]
	private void Open(SetupStep step) => Close(step.Category is SettingsCategory category ? category : TaxFactorsResult);

	/// <summary>Closes the checklist and asks for the sample database to be opened.</summary>
	[RelayCommand]
	private void OpenSample() => Close(OpenSampleResult);
}
