using Avalonia.Controls;
using Avalonia.Input.Platform;
using Page = Sde.App.ViewModels.Page;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>What happens when someone actually uses the editor: live results, saving, switching building type, photos.</summary>
public class EditorBehaviourTests
{
	private static AssessmentEditorViewModel OpenRanch(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	private static T Field<T>(AssessmentEditorViewModel e, string member)
		where T : FieldViewModel =>
		e.Sections.SelectMany(s => s.AllFields).OfType<T>().First(f => f.Member == member);

	[AvaloniaFact]
	public void EditingAnInput_UpdatesTheResultImmediately_AndSaves()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Assert.Equal("75.0%", e.PercentText);
		Assert.Equal(ResultState.Substantial, e.State);

		// Raise the base cost: the building is worth more, so the same damage is a smaller share... and so is the damage. Ratio unchanged.
		// Instead lower the damage: make HVAC undamaged.
		ElementRowViewModel hvac = e.Elements.Single(x => x.Name == "HVAC");
		hvac.UserDamage = 0;
		Assert.NotEqual("75.0%", e.PercentText);
		Assert.Equal("Editing…", e.SaveState);

		e.Save();
		Assert.Equal("Saved", e.SaveState);
		AssessmentFile reloaded = ui.Store.LoadAssessment(e.Assessment.AssessmentID);
		Assert.Equal(0m, reloaded.ElementPercentages.Single(x => x.ElementName == "HVAC").UserDamage);
		Assert.Equal(e.Assessment.PercentDamage, reloaded.Assessment.PercentDamage);
		Assert.Equal(e.PercentText, $"{reloaded.Assessment.PercentDamage:0.0}%");
	}

	[AvaloniaFact]
	public void ValueBasisChoice_SwitchesTheCalculation()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Field<NumberFieldViewModel>(e, "MarketAppraisal").Value = 400000m;
		e.SetValueBasisCommand.Execute("391");
		Assert.True(e.IsValueAppraisal);
		Assert.Equal(400000m, e.ValueBasisAmount);
		Assert.Equal("24.2%", e.PercentText); // 96,900.46 / 400,000
		Assert.Equal(ResultState.NotSubstantial, e.State);
	}

	[AvaloniaFact]
	public void SwitchingToNonResidential_ShowsTheNonResidentialElementsAndFields()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Assert.Equal(12, e.Elements.Count);
		ChoiceFieldViewModel type = Field<ChoiceFieldViewModel>(e, "StructureTypeID");
		type.Selected = type.Options.Single(o => o.Id == 2);
		Assert.Equal(7, e.Elements.Count);
		Assert.Contains(e.Elements, x => x.Name == "Interiors");
		Assert.False(Field<ChoiceFieldViewModel>(e, "ResidenceTypeID").IsVisible);
		ChoiceFieldViewModel use = Field<ChoiceFieldViewModel>(e, "StructureUseID");
		Assert.True(use.IsVisible);

		// Stories filter the uses (FEMA's LookupValue1 lists the story IDs each use allows).
		ChoiceFieldViewModel stories = Field<ChoiceFieldViewModel>(e, "StoryTypeID");
		Assert.All(stories.Options.Where(o => o.Id != null), o => Assert.Contains(o.Id, new int?[] { 101, 102, 103 }));
		stories.Selected = stories.Options.Single(o => o.Id == 103);
		Assert.Contains(use.Options, o => o.Name == "Hotel");
		Assert.DoesNotContain(use.Options, o => o.Name == "Restaurants");
		Assert.False(Field<ChoiceFieldViewModel>(e, "SprinklerSystem").IsEnabled); // only for 1–4 stories
	}

	[AvaloniaFact]
	public void DepreciationRating_FillsThePercentFromFemasTable()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		ChoiceFieldViewModel rating = Field<ChoiceFieldViewModel>(e, "DepreciationRatingID");
		NumberFieldViewModel pct = Field<NumberFieldViewModel>(e, "DepreciationValue");
		rating.Selected = rating.Options.Single(o => o.Name.StartsWith("1 - Very Poor"));
		Assert.Equal(e.Assessment.DepreciationValue, pct.Value);
		Assert.False(pct.IsEnabled);
		rating.Selected = rating.Options.Single(o => o.Name == "Other");
		Assert.True(pct.IsEnabled);
		Assert.True(Field<TextFieldViewModel>(e, "DepreciationExplanation").IsVisible);
	}

	[AvaloniaFact]
	public void FloodFields_OnlyForFloodCauses()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		NumberFieldViewModel duration = Field<NumberFieldViewModel>(e, "DurationOfFlood");
		Assert.True(duration.IsVisible);
		ChoiceFieldViewModel cause = Field<ChoiceFieldViewModel>(e, "CauseofDamageID");
		cause.Selected = cause.Options.Single(o => o.Name == "Wind");
		Assert.False(duration.IsVisible);
		Assert.Null(e.Assessment.DurationOfFlood); // cleared, as in the original
		cause.Selected = cause.Options.Single(o => o.Name == "Other");
		Assert.True(Field<TextFieldViewModel>(e, "CauseOfDamageDescription").IsVisible);
	}

	[AvaloniaFact]
	public void ShapesCalculator_SetsSquareFootage()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		foreach (ShapeViewModel s in e.Shapes.ToList())
		{
			s.RemoveCommand.Execute(null);
		}
		// No floor area: replacement cost is just the adjustments. (% damaged is unchanged: with FEMA's default bases
		// it is Σ element share × damage ÷ (1 − depreciation), independent of the building's size.)
		Assert.Null(e.SquareFootage);
		Assert.Equal(10300m, e.Assessment.TotalReplacementCost);
		Assert.Equal("75.0%", e.PercentText);
		e.AddShapeCommand.Execute("l");
		ShapeViewModel l = e.Shapes.Single();
		l.LengthA = 40; l.WidthA = 25;
		l.LengthB = 10; l.WidthB = 12; l.StoriesB = 2;
		Assert.Equal(1240m, e.SquareFootage);   // 40×25×1 + 10×12×2
		e.Save();
		Assert.Equal(1240m, ui.Store.GetProperty(e.Property.PropertyID).SquareFootage);
		Assert.Single(ui.Store.GetShapes(e.Property.PropertyID));
	}

	[AvaloniaFact]
	public async Task Photos_AddMakeDefaultRemove()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		string a = Path.Combine(ui.Folder, "front.png");
		string b = Path.Combine(ui.Folder, "kitchen.png");
		File.WriteAllBytes(a, TinyPng);
		File.WriteAllBytes(b, TinyPng);
		await e.AddPhotosAsync(new[] { a, b });
		Assert.Equal(2, e.Photos.Count);
		Assert.True(e.Photos[0].IsDefault);
		PhotoViewModel kitchen = e.Photos[1];
		kitchen.MakeDefaultCommand.Execute(null);
		Assert.Same(kitchen, e.Photos[0]);   // the report photo moves to the front: reports print it first
		Assert.False(e.Photos[1].IsDefault);
		e.Save();
		Assert.Equal(2, ui.Store.LoadAssessment(e.Assessment.AssessmentID).Attachments.Count);

		PhotoViewModel removed = e.Photos[0];
		removed.RemoveCommand.Execute(null);
		Assert.True(e.Photos[0].IsDefault); // the remaining photo becomes the report photo
		e.Save();
		Assert.Single(ui.Store.LoadAssessment(e.Assessment.AssessmentID).Attachments);
		// Removed photos go to Recently deleted; the file stays until it is emptied.
		Assert.True(File.Exists(removed.Path));
		Assert.Contains(ui.Store.GetDeletedItems(), d => d.Value == DeletedKind.Photo);

		// The screenshot shows the Photos & notes step with the photo that is left.
		e.SelectedSection = e.Sections.OfType<PhotosSectionViewModel>().Single();
		ui.Pump();
		Assert.Contains(ui.Window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Photos & notes");
		ui.Snapshot("17b-editor-photos-with-photo");
	}

	[AvaloniaFact]
	public async Task Photos_FromAnIphone_AreStoredAsJpeg()
	{
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "HEIC conversion uses macOS's sips.");
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		string png = Path.Combine(ui.Folder, "porch.png");
		string heic = Path.Combine(ui.Folder, "IMG_4021.HEIC");
		File.WriteAllBytes(png, TinyPng);
		System.Diagnostics.Process.Start("/usr/bin/sips", new[] { "-s", "format", "heic", png, "--out", heic })!.WaitForExit();
		Assert.True(File.Exists(heic));

		await e.AddPhotosAsync(new[] { heic });
		PhotoViewModel photo = Assert.Single(e.Photos);
		Assert.EndsWith(".jpg", photo.Path);
		Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(photo.Path)[..2]); // a JPEG
		Assert.Equal("IMG_4021", photo.Attachment.Description);
		Assert.Empty(ui.Dialogs.Notifications);
	}

	[AvaloniaFact]
	public void ResultPanel_SaysWhyThisNumber()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Assert.Contains(e.WhyLines, l => l.Contains("= 75.0%"));
		Assert.Contains(e.WhyLines, l => l.Contains("at or above the 50% threshold"));
	}

	[AvaloniaFact]
	public void CloseResult_SaysWhatWouldMakeItSubstantial()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Assert.Empty(e.MarginLines);
		foreach (ElementRowViewModel row in e.Elements)
		{
			row.UserDamage = Math.Round(row.UserDamage * 0.6m, 2);
		}
		ui.Pump();

		Assert.Equal(ResultState.Close, e.State);
		Assert.Contains(e.MarginLines, l => l.StartsWith("Repair cost of $", StringComparison.Ordinal));
		Assert.Contains(e.MarginLines, l => l.StartsWith("Building value of $", StringComparison.Ordinal));
		Assert.Contains(e.MarginLines, l => l.Contains("% or more (now "));
		Assert.True(e.MarginLines.Count(l => l.Contains("% or more (now ")) <= 3);
	}

	[AvaloniaFact]
	public void IncompleteResult_ListsWhatIsMissing_OnItsStep()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.Assessment.ValueOfBuildingID = Sde.Core.LookupIds.ValueMarketAppraisal;
		e.Assessment.MarketAppraisal = null;
		e.Edited();
		ui.Pump();

		Assert.Equal(ResultState.Incomplete, e.State);
		Assert.Equal("Needed for a result: Professional market appraisal.", e.StateHint);
		Assert.Contains(e.Issues, i => i.Issue.ControlName == nameof(Sde.Core.Records.AssessmentRecord.MarketAppraisal) && i.Severity == IssueSeverity.Required);
		SectionViewModel result = e.Sections.Single(s => s.Number == FieldCatalog.ResultStep);
		Assert.False(result.IsDone);
		Assert.True(result.RequiredIssues > 0);

		// Square footage has no field of its own: its badge goes on the Cost step.
		ui.Main.Structures.NewStructureCommand.Execute("1");
		ui.Pump();
		AssessmentEditorViewModel blank = ui.Main.Editor;
		Assert.Contains(blank.Issues, i => i.Issue.ControlName == nameof(Sde.Core.Records.PropertyRecord.SquareFootage));
		Assert.True(blank.Sections.Single(s => s.Number == FieldCatalog.CostStep).RequiredIssues > 0);
	}

	[AvaloniaFact]
	public void NewStructure_FromTheList_OpensAnEmptyAssessment()
	{
		using UiSession ui = new UiSession();
		ui.Main.Structures.NewStructureCommand.Execute("2");
		ui.Pump();
		AssessmentEditorViewModel e = ui.Main.Editor;
		Assert.NotNull(e);
		Assert.Equal(2, e.Property.StructureTypeID);
		Assert.Equal(ResultState.Incomplete, e.State);
		Assert.True(e.RequiredIssueCount > 0);
		Assert.Equal("New structure (no address yet)", e.Title);
		Assert.True(e.IsDraft);
		ui.Snapshot("18-editor-new-nonresidential");
		Field<TextFieldViewModel>(e, nameof(Sde.Core.Records.PropertyRecord.StreetName)).Text = "Commerce";
		ui.Main.ShowStructures();
		Assert.Single(ui.Main.Structures.Rows);
		Assert.Equal((1, 1), ui.Store.Counts());
		Assert.Contains(ui.Store.GetPropertyHistory(ui.Main.Structures.Rows[0].Summary.PropertyID), h => h.Label == SdeStore.CreatedEvent);
	}

	[AvaloniaFact]
	public void NewStructure_ClosedWithoutEditing_LeavesNothingBehind()
	{
		using UiSession ui = new UiSession();
		ui.Main.Structures.NewStructureCommand.Execute("1");
		ui.Pump();
		Assert.True(ui.Main.Editor.IsDraft);
		ui.Main.ShowStructures();
		Assert.Equal((0, 0), ui.Store.Counts());
		Assert.Empty(ui.Main.Structures.Rows);
	}

	[AvaloniaFact]
	public async Task ExportThenImport_ThroughTheImportPage()
	{
		using UiSession source = new UiSession();
		ScreenTourTests.AddSamples(source.Store);
		string exports = Path.Combine(source.Folder, "exports");
		Directory.CreateDirectory(exports);
		source.Dialogs.Answers.Enqueue(exports);
		await source.Main.ImportExport.ExportAsync(null);
		string folder = Directory.GetDirectories(exports).Single();

		using UiSession target = new UiSession();
		await target.Main.ImportExport.LoadPendingAsync(folder);
		Assert.True(target.Main.ImportExport.HasPending);
		Assert.Equal(3, target.Main.ImportExport.PendingRows.Count);
		target.Main.ShowCommand.Execute(Page.ImportExport);
		target.Snapshot("32-import-preview");
		await target.Main.ImportExport.RunImportCommand.ExecuteAsync(null);
		Assert.Equal(3, target.Store.ListStructures().Count);
		Assert.Contains(target.Dialogs.Notifications, n => n.StartsWith("Import complete"));
	}

	[Theory]
	[InlineData("40\n50\n60", new[] { 40, 50, 60 })]
	[InlineData("40%\r\n 12 % \r\n", new[] { 40, 12 })]
	[InlineData("0\t100", new[] { 0, 100 })]
	[InlineData("101\n-5", new[] { 100, 0 })]
	public void DamagePaste_ReadsPercentsAsTyped(string text, int[] expected)
	{
		IReadOnlyList<decimal> values = DamagePaste.Parse(text, out string error);
		Assert.Null(error);
		Assert.Equal(expected.Select(x => (decimal)x), values);
	}

	[Theory]
	[InlineData("40\nabc")]
	[InlineData("40\n\n50")]
	[InlineData("")]
	public void DamagePaste_RefusesWhatTypingWouldNot(string text)
	{
		Assert.Null(DamagePaste.Parse(text, out string error));
		Assert.NotNull(error);
	}

	[AvaloniaFact]
	public void BuildingPresets_AreSavedFromTheEditor_AndAppliedToNewStructures()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel ranch = OpenRanch(ui);
		int? foundation = ranch.Property.FoundationTypeID;
		int? quality = ranch.Property.StructureQualityID;
		string notes = ranch.Property.StructureInformation;

		// Save: asks for a name.
		ranch.SaveBuildingPresetCommand.Execute(null);
		ui.Pump();
		NameSheetViewModel ask = Assert.IsType<NameSheetViewModel>(ui.Main.Sheets.Current);
		ask.Name = "Ranch on slab";
		ask.OkCommand.Execute(null);
		ui.Pump();
		BuildingPreset saved = Assert.Single(ui.Store.GetBuildingPresets());
		Assert.Equal("Ranch on slab", saved.Name);
		Assert.Equal(foundation?.ToString(), saved.Values[nameof(PropertyRecord.FoundationTypeID)]);
		Assert.DoesNotContain(nameof(PropertyRecord.StructureInformation), saved.Values.Keys);
		Assert.DoesNotContain(nameof(PropertyRecord.YearOfConstruction), saved.Values.Keys);

		// New, Structure from Building Preset: a new structure with the building fields filled in and nothing else.
		ui.Main.Structures.NewFromPresetCommand.Execute(null);
		ui.Pump();
		BuildingPresetSheetViewModel list = Assert.IsType<BuildingPresetSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Equal("Ranch on slab", list.Selected.Name);
		list.UseCommand.Execute(null);
		ui.Pump();
		AssessmentEditorViewModel created = ui.Main.Editor;
		Assert.NotSame(ranch, created);
		Assert.Equal(foundation, created.Property.FoundationTypeID);
		Assert.Equal(quality, created.Property.StructureQualityID);
		Assert.Equal(1, created.Property.StructureTypeID);
		Assert.Null(created.Property.YearOfConstruction);
		Assert.Null(created.Property.StreetName);
		// Pump can run the autosave timer. Verify the preset dirtied the draft by reading back its saved fields.
		created.Save();
		Assert.False(created.IsDraft);
		Assert.Equal("Saved", created.SaveState);
		PropertyRecord persisted = ui.Store.LoadAssessment(created.Assessment.AssessmentID).Property;
		Assert.Equal(foundation, persisted.FoundationTypeID);
		Assert.Equal(quality, persisted.StructureQualityID);

		// Apply in the editor writes only the preset's fields.
		created.Property.YearOfConstruction = 1999;
		created.ApplyBuildingPreset(new BuildingPreset { Name = "Only quality", Values = { [nameof(PropertyRecord.StructureQualityID)] = ranch.Property.StructureQualityID.ToString() } });
		Assert.Equal(1999, created.Property.YearOfConstruction);
		Assert.Equal(foundation, created.Property.FoundationTypeID);
		Assert.Equal(notes, ranch.Property.StructureInformation);
	}

	[Fact]
	public void DamagePaste_KeepsDecimalsAsPercents() => Assert.Equal(new[] { 0.4m, 12.5m }, DamagePaste.Parse("0.4\n12.5%", out _));

	[AvaloniaFact]
	public void AFieldShowsWhoLastChangedIt_AndHistoryCanBeLimitedToSinceReviewed()
	{
		using UiSession ui = new UiSession();
		DateTime now = new DateTime(2026, 10, 1, 9, 0, 0);
		ui.Store.Clock = () => now;
		ui.Store.UserName = "Pat";
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		Guid id = f.Assessment.AssessmentID;
		now = now.AddMinutes(30);
		ui.Store.SetStatus(id, AssessmentStatus.Reviewed);
		now = now.AddMinutes(30);
		ui.Store.UserName = "Lee";
		AssessmentFile again = ui.Store.LoadAssessment(id);
		again.Assessment.InspectorName = "Lee Park";
		ui.Store.SaveAssessment(again);

		ui.Main.OpenAssessment(id);
		ui.Pump();
		AssessmentEditorViewModel e = ui.Main.Editor;
		TextFieldViewModel inspector = Field<TextFieldViewModel>(e, nameof(AssessmentRecord.InspectorName));
		Assert.Contains("Last changed by Lee on Oct 1, 2026 10:00 AM", inspector.HistoryText);
		Assert.Contains("Was: Inspector A.", inspector.HistoryText);
		Assert.Null(Field<TextFieldViewModel>(e, nameof(AssessmentRecord.InspectorPhoneNumber)).HistoryText);

		e.SelectedSection = e.Sections[2];
		ui.Pump();
		Button button = ui.Window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Last change to Inspector");
		Assert.NotNull(button.Flyout);
		Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Last change to Inspector phone");
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		// An edit made now replaces the text without reading the history again.
		inspector.Text = "Lee P.";
		Assert.Equal("Last changed by you, just now.", inspector.HistoryText);

		e.Save();
		e.ShowHistoryCommand.Execute(null);
		ui.Pump();
		HistorySheetViewModel history = Assert.IsType<HistorySheetViewModel>(ui.Main.Sheets.Current);
		Assert.True(history.HasReviewed);
		int all = history.Rows.Count;
		history.ShowChangedSinceReviewed = true;
		Assert.All(history.Rows, r => Assert.Equal("Lee", r.Row.ChangedBy));
		Assert.Contains(history.Rows, r => r.Row.Field == "Assessment.InspectorName");
		Assert.True(history.Rows.Count < all);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
	}

	[AvaloniaFact]
	public async Task PastingAColumn_FillsTheRowsFromTheFocusedOneDown_AsOneUndoStep()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.SelectedSection = e.Sections.OfType<DamageSectionViewModel>().Single();
		ui.Pump();
		decimal[] before = e.Elements.Select(x => x.UserDamage).ToArray();
		NumericUpDown box = ui.Window.GetVisualDescendants().OfType<NumericUpDown>().First(n => n.IsEffectivelyVisible && n.DataContext == e.Elements[2]);
		await ui.Window.Clipboard.SetTextAsync("5%\n15\n25.5\n");
		TextBox inner = box.GetVisualDescendants().OfType<TextBox>().First();
		inner.Focus();
		inner.Paste();   // what ⌘V and Edit, Paste both do
		await Task.Delay(100);
		ui.Pump();
		Assert.Equal(new[] { 5m, 15m, 25.5m }, e.Elements.Skip(2).Take(3).Select(x => x.UserDamage));
		Assert.Equal(before[0], e.Elements[0].UserDamage);
		Assert.Equal(before[5], e.Elements[5].UserDamage);

		e.Undo();   // the editor reloads, so look at the new one
		ui.Pump();
		Assert.Equal(before, ui.Main.Editor.Elements.Select(x => x.UserDamage));
		e = ui.Main.Editor;

		// A bad line pastes nothing and says why; so does more values than rows.
		Assert.False(e.PasteDamage(e.Elements[0], "10\nlots"));
		Assert.False(e.PasteDamage(e.Elements[^1], "10\n20"));
		Assert.Equal(before, e.Elements.Select(x => x.UserDamage));
		Assert.Equal(2, ui.Dialogs.Notifications.Count(n => n.Contains("Not pasted")));
	}

	/// <summary>A 1×1 PNG.</summary>
	private static readonly byte[] TinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
