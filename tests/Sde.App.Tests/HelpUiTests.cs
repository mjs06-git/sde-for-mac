using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Sde.App.Help;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Field help, the FEMA manual, the sample database and the setup checklist.</summary>
public class HelpUiTests
{
	/// <summary>A stand-in for the manual: 244 blank pages, page n being (100 + n) points wide so a page can be told apart.</summary>
	private static string MakeManual(string folder)
	{
		string path = Path.Combine(folder, "SDE-User-Manual.pdf");
		using PdfDocument doc = new PdfDocument();
		for (int n = 1; n <= 244; n++)
		{
			PdfPage page = doc.AddPage();
			page.Width = XUnitPoint(100 + n);
			page.Height = XUnitPoint(200);
		}
		doc.Save(path);
		return path;
	}

	private static PdfSharp.Drawing.XUnitPt XUnitPoint(double points) => PdfSharp.Drawing.XUnitPt.FromPoint(points);

	private static string Name(Control c) => ControlAutomationPeer.CreatePeerForElement(c).GetName();

	private static Button HelpButton(UiSession ui, string label)
	{
		ui.Pump();
		return ui.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("help") && b.IsEffectivelyVisible && Name(b) == "Help for " + label);
	}

	/// <summary>Presses a button the way its automation peer does (what VoiceOver's "press" does).</summary>
	private static void Click(Button b)
	{
		Assert.True(b.Command.CanExecute(b.CommandParameter));
		b.Command.Execute(b.CommandParameter);
	}

	private static AssessmentEditorViewModel OpenRanch(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	// ───────────── Field help ─────────────

	[Fact]
	public void EveryCatalogField_HasHelp_WithAManualPage()
	{
		foreach (FieldInfo f in FieldCatalog.All)
		{
			FieldHelpEntry e = FieldHelp.Get(f.Key);
			Assert.True(e != null, "No help for " + f.Key);
			Assert.False(string.IsNullOrWhiteSpace(e.Text), f.Key);
			Assert.InRange(e.Page, 1, 244);
			Assert.DoesNotContain('—', e.Text);
			Assert.Equal(f.Label, e.Label);
		}
		Assert.Equal(FieldCatalog.All.Count, FieldHelp.All.Count);
	}

	[Fact]
	public void HelpFile_NamesOnlyRealFields()
	{
		string json = File.ReadAllText(Path.Combine(TestPaths.Root, "src", "Sde.App", "Help", "field-help.json"));
		string[] keys = JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name).ToArray();
		Assert.All(keys, k => Assert.NotNull(FieldCatalog.Get(k)));
		Assert.Equal(keys.Length, keys.Distinct().Count());
	}

	[AvaloniaFact]
	public void QuestionMark_OpensHelpForTheField_WithoutTheManual()
	{
		using UiSession ui = new UiSession();
		Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, Path.Combine(ui.Folder, "nothing.pdf"));
		try
		{
			AssessmentEditorViewModel e = OpenRanch(ui);
			e.SelectedSection = e.Sections[0];
			Button help = HelpButton(ui, "Street name");
			Assert.Equal("Info", Assert.IsType<Sde.App.Controls.Icon>(help.Content).Kind);   // an info icon, named "Help for Street name"
			Click(help);
			ui.Pump();

			FieldHelpSheetViewModel sheet = Assert.IsType<FieldHelpSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Equal("Help: Street name", sheet.Title);
			Assert.Equal(FieldHelp.Get("Property.StreetName").Text, sheet.Text);
			Assert.Contains("page 3-28", sheet.Where);
			Assert.False(sheet.ManualAvailable);
			Assert.Contains("isn't included", sheet.MissingMessage);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
			Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Open the Manual at This Page");
			Assert.Contains(ui.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Open FEMA's SDE Page");
			ui.Snapshot("69-field-help");

			sheet.OpenFemaPageCommand.Execute(null);
			Assert.Equal(ManualService.PublishedUrl, ui.Dialogs.Opened.Last());
			sheet.OpenAtPageCommand.Execute(null);
			Assert.Equal(ManualService.PublishedUrl, ui.Dialogs.Opened.Last());   // nothing new was opened

			ui.Main.Sheets.CancelCurrentCommand.Execute(null);
			Assert.False(ui.Main.Sheets.HasSheet);
		}
		finally
		{
			Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, null);
		}
	}

	[AvaloniaFact]
	public void QuestionMark_OnEveryVisibleField_IsNamed()
	{
		using UiSession ui = new UiSession(height: 1600);
		AssessmentEditorViewModel e = OpenRanch(ui);
		int seen = 0;
		foreach (SectionViewModel section in e.Sections)
		{
			e.SelectedSection = section;
			ui.Pump();
			List<Button> buttons = ui.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("help") && !b.Classes.Contains("history") && b.IsEffectivelyVisible).ToList();
			seen += buttons.Count;
			Assert.All(buttons, b => Assert.StartsWith("Help for ", Name(b)));
		}
		Assert.True(seen > 40, $"Only {seen} help buttons were shown.");
	}

	[AvaloniaFact]
	public void OpenAtPage_WritesATwoPageExcerpt_WhenTheManualIsThere()
	{
		using UiSession ui = new UiSession();
		string manual = MakeManual(ui.Folder);
		Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, manual);
		try
		{
			AssessmentEditorViewModel e = OpenRanch(ui);
			e.SelectedSection = e.Sections[0];
			Click(HelpButton(ui, "Street name"));
			ui.Pump();
			FieldHelpSheetViewModel sheet = Assert.IsType<FieldHelpSheetViewModel>(ui.Main.Sheets.Current);
			Assert.True(sheet.ManualAvailable);
			Assert.Contains(ui.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Open the Manual at This Page");
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

			sheet.OpenAtPageCommand.Execute(null);
			string excerpt = ui.Dialogs.Opened.Last();
			Assert.NotEqual(manual, excerpt);
			using (PdfDocument doc = PdfReader.Open(excerpt, PdfDocumentOpenMode.Import))
			{
				Assert.Equal(2, doc.PageCount);
				Assert.Equal(new[] { 154, 155 }, doc.Pages.Cast<PdfPage>().Select(p => (int)Math.Round(p.Width.Point)));   // PDF pages 54 and 55
			}

			sheet.OpenManualCommand.Execute(null);
			Assert.Equal(manual, ui.Dialogs.Opened.Last());

			// The last page has no page after it.
			using (PdfDocument last = PdfReader.Open(ui.Services.Manual.WriteExcerpt(244), PdfDocumentOpenMode.Import))
			{
				Assert.Equal(1, last.PageCount);
			}
			Assert.Throws<ArgumentOutOfRangeException>(() => ui.Services.Manual.WriteExcerpt(245));
		}
		finally
		{
			Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, null);
		}
	}

	[AvaloniaFact]
	public void HelpMenu_Manual_OpensTheWholeManual_OrSaysItIsMissing()
	{
		using UiSession ui = new UiSession();
		Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, Path.Combine(ui.Folder, "nothing.pdf"));
		try
		{
			ui.Main.OpenManualCommand.Execute(null);
			ManualMissingSheetViewModel missing = Assert.IsType<ManualMissingSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
			missing.OpenFemaPageCommand.Execute(null);
			Assert.Equal(ManualService.PublishedUrl, ui.Dialogs.Opened.Last());
			missing.Cancel();

			string manual = MakeManual(ui.Folder);
			Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, manual);
			ui.Main.OpenManualCommand.Execute(null);
			Assert.False(ui.Main.Sheets.HasSheet);
			Assert.Equal(manual, ui.Dialogs.Opened.Last());
		}
		finally
		{
			Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, null);
		}
	}

	[AvaloniaFact]
	public void HelpIndex_ListsEveryField_AndSearches()
	{
		using UiSession ui = new UiSession();
		Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, Path.Combine(ui.Folder, "nothing.pdf"));
		try
		{
			ui.Main.ShowHelpCommand.Execute(null);
			ui.Pump();
			HelpIndexSheetViewModel index = Assert.IsType<HelpIndexSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Equal(FieldCatalog.All.Count, index.Entries.Count);
			Assert.NotNull(index.Selected);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

			index.Search = "foundation";
			Assert.Contains(index.Entries, x => x.Key == "Property.FoundationTypeID");
			Assert.True(index.Entries.Count < FieldCatalog.All.Count);
			Assert.Contains(index.Entries, x => x == index.Selected);

			index.Search = "zzzzqqq";
			Assert.Empty(index.Entries);
			Assert.Null(index.Selected);
			Assert.Equal("No fields match.", index.CountText);

			index.Search = "latitude";
			Assert.Contains(index.Entries, x => x.Key == "Property.Latitude");
			Assert.Contains(index.Entries, x => x == index.Selected);
			ui.Pump();
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		}
		finally
		{
			Environment.SetEnvironmentVariable(ManualService.EnvironmentVariable, null);
		}
	}

	[Fact]
	public void UserGuide_Parse_SplitsOnHeadings_AndDropsMarks()
	{
		IReadOnlyList<GuideSection> s = UserGuide.Parse(
			"intro ignored\n# One\nSome **bold** text,\ncontinued [link](x.md) ![alt](a.png)\n\n- item **b**\n| A | B |\n|---|---|\n| 1 | 2 |\n## Two\n```\ncode\n```\n");
		Assert.Equal(new[] { "One", "Two" }, s.Select(x => x.Title));
		Assert.Equal(new[] { "Some bold text, continued link alt", "• item b", "A  |  B", "1  |  2" }, s[0].Blocks);
		Assert.Equal(new[] { "code" }, s[1].Blocks);
	}

	[AvaloniaFact]
	public void UserGuideSheet_ListsSections_AndSearches()
	{
		using UiSession ui = new UiSession();
		ui.Main.ShowUserGuideCommand.Execute(null);
		ui.Pump();
		UserGuideSheetViewModel guide = Assert.IsType<UserGuideSheetViewModel>(ui.Main.Sheets.Current);
		Assert.True(guide.Sections.Count > 50);
		Assert.Contains(guide.Sections, x => x.Title.Contains("Troubleshooting"));
		Assert.NotNull(guide.Selected);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		int all = guide.Sections.Count;
		guide.Search = "recently deleted";
		Assert.InRange(guide.Sections.Count, 1, all - 1);
		Assert.Contains(guide.Sections, x => x == guide.Selected);

		guide.Search = "zzzzqqq";
		Assert.Empty(guide.Sections);
		Assert.Null(guide.Selected);
		Assert.Equal("No sections match.", guide.CountText);
	}

	// ───────────── Sample database ─────────────

	[Fact]
	public void SampleDatabase_IsMarked_AndMadeOfMadeUpStructures()
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-sample-" + Guid.NewGuid().ToString("N"));
		try
		{
			string path = SampleDatabase.CreateFresh(Path.Combine(folder, SampleDatabase.FolderName));
			SdeStore store = new SdeStore(SdeDatabase.Open(path));
			Assert.True(store.GetSetting<bool>(SampleDatabase.SettingKey));

			List<StructureSummary> rows = store.ListStructures();
			Assert.Equal(5, rows.Count);
			Assert.All(rows, r => Assert.Equal(SampleDatabase.Town, r.City));
			Assert.All(rows.Where(r => r.InspectorName != null), r => Assert.Equal(SampleDatabase.Inspector, r.InspectorName));
			StructureSummary ranch = rows.Single(r => r.Address.StartsWith("123 "));
			Assert.Equal(75.0m, Math.Round(ranch.PercentDamage ?? 0, 1));
			Assert.Contains("Substantial", ranch.DamageMessage);
			Assert.Contains(rows, r => r.PercentDamage is < 50);

			// Nothing real: a made-up town and inspector.
			string everything = string.Join("|", store.LoadAllAssessments().SelectMany(a => new[]
			{
				a.Assessment.InspectorName, a.Property.OwnerFirstName, a.Property.OwnerLastName, a.Property.City, a.Property.NFIPCommunityName,
			}));
			Assert.All(store.LoadAllAssessments(), a => Assert.Equal("Exampleville", a.Property.City));
			Assert.Contains("Inspector A", everything);
			Assert.Contains("Pat", everything);

			// Making it again replaces it, and only a folder called Sample may be replaced.
			string again = SampleDatabase.CreateFresh(Path.Combine(folder, SampleDatabase.FolderName));
			Assert.Equal(5, new SdeStore(SdeDatabase.Open(again)).ListStructures().Count);
			Assert.Throws<ArgumentException>(() => SampleDatabase.CreateFresh(folder));
			Assert.Throws<IOException>(() => SampleDatabase.Create(again));
		}
		finally
		{
			if (Directory.Exists(folder))
			{
				Directory.Delete(folder, recursive: true);
			}
		}
	}

	[AvaloniaFact]
	public async Task OpenSampleDatabase_ShowsTheBanner_WarnsBeforeExporting_AndLeavesCleanly()
	{
		using UiSession ui = new UiSession(width: 1440, height: 900);
		ui.Services.SampleFolder = Path.Combine(ui.Folder, SampleDatabase.FolderName);
		string mine = ui.Store.Database.FilePath;
		string rememberedBefore = ui.Services.Settings.DatabasePath;
		Assert.False(ui.Main.IsSampleDatabase);

		// Declining the question leaves everything alone.
		ui.Dialogs.Answers.Enqueue(false);
		await ui.Main.OpenSampleDatabase();
		Assert.False(ui.Main.IsSampleDatabase);
		Assert.Equal(mine, ui.Store.Database.FilePath);

		await ui.Main.OpenSampleDatabase();
		ui.Pump();
		Assert.True(ui.Main.IsSampleDatabase);
		Assert.True(ui.Services.IsSample);
		Assert.StartsWith(ui.Services.SampleFolder, ui.Store.Database.FilePath);
		Assert.Equal(5, ui.Main.Structures.Rows.Count);
		Assert.Equal(rememberedBefore, ui.Services.Settings.DatabasePath);              // not what SDE opens next time
		Assert.DoesNotContain(ui.Store.Database.FilePath, ui.Services.Settings.RecentDatabases);
		Assert.Null(ui.Services.Backups);

		TextBlock banner = ui.Window.GetVisualDescendants().OfType<TextBlock>()
			.Single(t => t.IsEffectivelyVisible && t.Text == "Sample database. Changes here are practice only.");
		Assert.NotNull(banner);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("71-sample-banner");
		foreach (ViewModels.Page page in new[] { ViewModels.Page.ImportExport, ViewModels.Page.Settings, ViewModels.Page.Map, ViewModels.Page.Structures })
		{
			ui.Main.ShowCommand.Execute(page);
			ui.Pump();
			Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text.StartsWith("Sample database."));
		}

		// Exporting to FEMA SDE asks first. "No" writes nothing; "Yes" writes the folder.
		string outFolder = Path.Combine(ui.Folder, "out");
		Directory.CreateDirectory(outFolder);
		ui.Dialogs.Answers.Enqueue(false);
		ui.Dialogs.Answers.Enqueue(outFolder);
		await ui.Main.ImportExport.ExportAsync(null);
		Assert.Empty(Directory.GetFileSystemEntries(outFolder));
		Assert.Single(ui.Dialogs.Answers);                 // the folder was never asked for
		ui.Dialogs.Answers.Clear();
		ui.Dialogs.Answers.Enqueue(true);
		ui.Dialogs.Answers.Enqueue(outFolder);
		await ui.Main.ImportExport.ExportAsync(null);
		Assert.NotEmpty(Directory.GetFileSystemEntries(outFolder));

		// So does writing a submission folder.
		string subFolder = Path.Combine(ui.Folder, "submit");
		Directory.CreateDirectory(subFolder);
		ui.Main.Structures.OpenSubmissionCommand.Execute(null);
		Assert.True(ui.Main.Structures.Submission.CanWrite);
		ui.Dialogs.Answers.Enqueue(false);
		ui.Dialogs.Answers.Enqueue(subFolder);
		await ui.Main.Structures.Submission.WriteCommand.ExecuteAsync(null);
		Assert.Empty(Directory.GetFileSystemEntries(subFolder));
		Assert.Single(ui.Dialogs.Answers);
		ui.Dialogs.Answers.Clear();
		ui.Main.Structures.Submission.CancelCommand.Execute(null);

		// Back to my database.
		ui.Main.LeaveSampleDatabaseCommand.Execute(null);
		ui.Pump();
		Assert.False(ui.Main.IsSampleDatabase);
		Assert.Equal(mine, ui.Store.Database.FilePath);
		Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text != null && t.Text.StartsWith("Sample database."));
	}

	[AvaloniaFact]
	public async Task OpenSampleDatabase_LogsNoError()
	{
		using UiSession ui = new UiSession();
		ui.Services.SampleFolder = Path.Combine(ui.Folder, SampleDatabase.FolderName);
		await ui.Main.OpenSampleDatabase();
		await ui.Services.OpeningBackup;
		Assert.True(ui.Services.IsSample);
		string log = File.Exists(AppLog.TodayFile) ? File.ReadAllText(AppLog.TodayFile) : "";
		// The whole log in the message, so a failure says what was logged.
		Assert.False(log.Contains("Couldn't make the automatic backup", StringComparison.Ordinal), log);
		Assert.False(log.Contains("Exception", StringComparison.Ordinal), log);
	}

	[AvaloniaFact]
	public async Task AppLog_AWriteFromAnEndedSessionsWork_NeverLandsInTheNextSessionsLog()
	{
		using SemaphoreSlim go = new SemaphoreSlim(0);
		Task late;
		string firstFolder;
		using (UiSession first = new UiSession())
		{
			firstFolder = first.Folder;
			// Background work that outlives its test, like a list loading from a database the test then deletes.
			late = Task.Run(async () =>
			{
				await go.WaitAsync();
				AppLog.Write("Late line from the first session", new InvalidOperationException("late"));
			});
		}
		using UiSession second = new UiSession();
		go.Release();
		await late;

		string log = File.Exists(AppLog.TodayFile) ? File.ReadAllText(AppLog.TodayFile) : "";
		Assert.StartsWith(second.Folder, AppLog.TodayFile);
		Assert.DoesNotContain("Late line from the first session", log);
		Assert.False(Directory.Exists(firstFolder));   // and the ended session's folder isn't made again for it
	}

	[AvaloniaFact]
	public async Task NormalDatabases_ExportWithoutTheSampleQuestion()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		string outFolder = Path.Combine(ui.Folder, "out");
		Directory.CreateDirectory(outFolder);
		ui.Dialogs.Answers.Enqueue(outFolder);   // the only answer: a question first would use it up
		await ui.Main.ImportExport.ExportAsync(null);
		Assert.NotEmpty(Directory.GetFileSystemEntries(outFolder));
	}

	// ───────────── Setup checklist ─────────────

	[AvaloniaFact]
	public void SetupChecklist_ReadsEachLineFromState_AndOpensItsSettingsCategory()
	{
		using UiSession ui = new UiSession();
		ui.Main.ShowSetupChecklistCommand.Execute(null);
		ui.Pump();
		SetupChecklistSheetViewModel w = Assert.IsType<SetupChecklistSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Equal(8, w.Steps.Count);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("70-setup-checklist");
		SetupStep Step(string title) => w.Steps.Single(s => s.Title == title);
		Assert.All(w.Steps, s => Assert.False(s.IsDone));
		Assert.All(w.Steps, s => Assert.DoesNotContain('—', s.Detail));

		w.OpenCommand.Execute(Step("Depth tables"));
		Assert.True(w.IsClosed);
		ui.Pump();
		Assert.Same(ui.Main.Settings, ui.Main.CurrentPage);
		Assert.Equal(SettingsCategory.DepthTables, ui.Main.Settings.ShownCategory.Category);

		// Each line turns done when its state changes, with nothing remembered about the checklist itself.
		ui.Store.SaveDefaults(new Sde.Core.Records.DefaultValuesRecord { NFIPCommunityName = "Test County" });
		ui.Store.SetReportLogo(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
		ui.Services.DepthTables.Save(new DepthDamageTable { Name = "Houses", Rows = { new DepthDamageRow { DepthFt = 1, Percents = { ["Foundation"] = 5 } } } });
		ui.Store.SaveCostDataSet("2025 schedule", 2025, "County", 1.0m, new List<CostDataRowRecord> { new CostDataRowRecord { CostPerSqFt = 100m } });
		ui.Store.SetMethods(new MethodsSettings());
		Assert.False(SetupChecklistSheetViewModel.Read(ui.Services).Single(s => s.Title == "Tax factors").IsDone);
		ui.Store.SetTaxFactors(new Dictionary<int, decimal> { [2025] = 1.1m });
		Directory.CreateDirectory(LetterTemplateLocation.Folder(ui.Services));
		File.WriteAllBytes(Path.Combine(LetterTemplateLocation.Folder(ui.Services), "Notice.docx"), new byte[] { 1 });
		IReadOnlyList<SetupStep> now = SetupChecklistSheetViewModel.Read(ui.Services);
		Assert.Equal(new[] { "Community details", "Report logo", "Letter templates", "Depth tables", "Cost data", "Methods", "Tax factors" }, now.Where(s => s.IsDone).Select(s => s.Title));
		Assert.False(now.Single(s => s.Title == "Phone form").IsDone);
	}

	[AvaloniaFact]
	public async Task SetupChecklist_TaxFactors_OpensSetTaxFactorsOnTheStructureList()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		Task show = ui.Main.ShowSetupChecklist();
		ui.Pump();
		SetupChecklistSheetViewModel w = Assert.IsType<SetupChecklistSheetViewModel>(ui.Main.Sheets.Current);
		w.OpenCommand.Execute(w.Steps.Single(s => s.Title == "Tax factors"));
		ui.Pump();
		Assert.Equal(Sde.App.ViewModels.Page.Structures, ui.Main.ActivePage);
		Assert.IsType<TaxFactorsSheetViewModel>(ui.Main.Sheets.Current);
		ui.Main.Sheets.CancelCurrentCommand.Execute(null);
		await show;
	}

	[AvaloniaFact]
	public async Task SetupChecklist_OpenSample_OpensTheSampleDatabase()
	{
		using UiSession ui = new UiSession();
		ui.Services.SampleFolder = Path.Combine(ui.Folder, SampleDatabase.FolderName);
		Task show = ui.Main.ShowSetupChecklist();
		ui.Pump();
		SetupChecklistSheetViewModel w = Assert.IsType<SetupChecklistSheetViewModel>(ui.Main.Sheets.Current);
		w.OpenSampleCommand.Execute(null);
		await show;
		ui.Pump();
		Assert.True(ui.Main.IsSampleDatabase);
	}

	[AvaloniaFact]
	public void SetupChecklist_ShowsAtLaunchOnlyOnAnEmptyDatabase_AndNeverWhenTheDatabaseIsForced()
	{
		using UiSession ui = new UiSession();
		Assert.False(ui.Services.IsLaunchChecklistAllowed);          // SDE_DATABASE is set, as in every test
		Task none = ui.Main.ShowSetupChecklistIfEmpty();
		Assert.True(none.IsCompleted);
		Assert.False(ui.Main.Sheets.HasSheet);

		Assert.True(SetupChecklistSheetViewModel.ShouldShowAtLaunch(ui.Services));   // no structures, nothing set up
		SampleCases.RanchFlood(ui.Store);
		Assert.False(SetupChecklistSheetViewModel.ShouldShowAtLaunch(ui.Services));  // has a structure
	}
}
