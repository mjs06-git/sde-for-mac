using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.App.ViewModels.Shell;
using Sde.App.Views;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.TestSupport;

namespace Sde.App.Tests;

/// <summary>
/// The keyboard: the menu's shortcuts (sent through the window's key bindings, which is how they arrive where there is no
/// macOS menu bar), damage slider presets, focus moving to a field from "Needs attention", and the window's memory.
/// </summary>
public class KeyboardTests
{
	private static AssessmentEditorViewModel OpenRanch(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	[AvaloniaFact]
	public void CmdS_SavesNow_AndOptionCmdBrackets_MoveBetweenSteps()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.Assessment.InspectorName = "Typed just now";
		e.Edited();
		Assert.Equal("Editing…", e.SaveState);
		ui.Window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Equal("Saved", e.SaveState);
		Assert.Equal("Typed just now", ui.Store.LoadAssessment(e.Assessment.AssessmentID).Assessment.InspectorName);

		ui.Window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.Meta | RawInputModifiers.Alt);
		ui.Pump();
		Assert.Same(e.Sections[1], e.SelectedSection);
		ui.Window.KeyPressQwerty(PhysicalKey.BracketLeft, RawInputModifiers.Meta | RawInputModifiers.Alt);
		ui.Pump();
		Assert.Same(e.Sections[0], e.SelectedSection);
	}

	[AvaloniaFact]
	public void CmdF_GoesToTheSearchBox()
	{
		using UiSession ui = new UiSession();
		OpenRanch(ui);
		ui.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Same(ui.Main.Structures, ui.Main.CurrentPage);
		TextBox focused = Assert.IsType<TextBox>(ui.Window.FocusManager.GetFocusedElement());
		Assert.Equal("SearchBox", focused.Name);
	}

	/// <summary>⌘1 to ⌘9 open the pages in the View menu's order, and View lists them with those keys (Settings is ⌘,).</summary>
	[AvaloniaFact]
	public void CmdNumbers_FollowTheSidebarOrder()
	{
		using UiSession ui = new UiSession();
		Assert.Equal(new[] { "Structures", "Map", "Summary", "Review", "Compliance", "Assignments", "Recently Deleted", "Import & Export", "Agenda", "Settings" },
			ui.Main.SidebarItems.Select(i => i.Title));
		Assert.Null(ui.Main.SidebarItems.Single(i => i.Page == ViewModels.Page.Settings).Shortcut);
		Assert.Equal("⌘9", ui.Main.SidebarItems.Single(i => i.Page == ViewModels.Page.Agenda).Shortcut);
		List<NavItemViewModel> sidebar = ui.Main.SidebarItems.Where(i => i.Shortcut != null).ToList();
		PhysicalKey[] digits = { PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5, PhysicalKey.Digit6, PhysicalKey.Digit7, PhysicalKey.Digit8, PhysicalKey.Digit9 };
		for (int i = digits.Length - 1; i >= 0; i--)
		{
			ui.Window.KeyPressQwerty(digits[i], RawInputModifiers.Meta);
			ui.Pump();
			Assert.Equal(sidebar[i].Page, ui.Main.ActivePage);
			Assert.True(sidebar[i].IsActive);
			Assert.Single(ui.Main.SidebarItems, n => n.IsActive);
			Assert.Equal("⌘" + (i + 1), sidebar[i].Shortcut);
		}

		NativeMenu view = NativeMenu.GetMenu(ui.Window).Items.OfType<NativeMenuItem>().Single(m => m.Header == "View").Menu;
		List<NativeMenuItem> pages = view.Items.OfType<NativeMenuItem>().Take(sidebar.Count).ToList();
		Assert.Equal(sidebar.Select(i => i.Title), pages.Select(m => m.Header));
		for (int i = 0; i < pages.Count; i++)
		{
			Assert.Equal(new KeyGesture(Key.D1 + i, KeyModifiers.Meta), pages[i].Gesture);
			Assert.Equal(sidebar[i].Page, pages[i].CommandParameter);
		}
	}

	[AvaloniaFact]
	public void NumberKeys_OnADamageSlider_SetQuarters()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.SelectedSection = e.Sections.OfType<DamageSectionViewModel>().Single();
		ui.Pump();
		Slider slider = ui.Window.GetVisualDescendants().OfType<Slider>().First(s => s.IsEffectivelyVisible);
		ElementRowViewModel row = (ElementRowViewModel)slider.DataContext;
		slider.Focus();
		ui.Window.KeyPressQwerty(PhysicalKey.Digit2, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(50m, row.Row.UserDamage);
		ui.Window.KeyPressQwerty(PhysicalKey.Digit4, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(100m, row.Row.UserDamage);
		ui.Window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(0m, row.Row.UserDamage);
	}

	/// <summary>The field a control is part of, or null.</summary>
	private static FieldViewModel FieldOf(IInputElement focused) =>
		(focused as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<FieldViewModel>().FirstOrDefault();

	/// <summary>The input of a field on the step now showing.</summary>
	private static Control InputOf(UiSession ui, string member) =>
		ui.Window.GetVisualDescendants().OfType<Control>().First(c => c.IsEffectivelyVisible && c.DataContext is FieldViewModel { Member: var m } && m == member)
			.GetVisualDescendants().OfType<Control>().First(c => c.Focusable && c is TextBox or ComboBox or NumericUpDown);

	[AvaloniaFact]
	public void Return_MovesToTheNextField_ExceptInNotes()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.SelectedSection = e.Sections[2];   // Inspection: inspector, then inspector phone
		ui.Pump();
		InputOf(ui, nameof(AssessmentRecord.InspectorName)).Focus();
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(nameof(AssessmentRecord.InspectorPhoneNumber), FieldOf(ui.Window.FocusManager.GetFocusedElement())?.Member);

		e.SelectedSection = e.Sections[1];   // Building: a drop-down closed, then the multi-line notes
		ui.Pump();
		ComboBox combo = Assert.IsType<ComboBox>(InputOf(ui, nameof(PropertyRecord.StructureQualityID)));
		combo.Focus();
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(nameof(PropertyRecord.StructureInformation), FieldOf(ui.Window.FocusManager.GetFocusedElement())?.Member);
		TextBox notes = Assert.IsType<TextBox>(ui.Window.FocusManager.GetFocusedElement());
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.Same(notes, ui.Window.FocusManager.GetFocusedElement());
	}

	[AvaloniaFact]
	public void CmdD_FillsTheFieldWithTheLastValueEnteredForIt()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Field<TextFieldViewModel>(e, nameof(AssessmentRecord.InspectorName)).Text = "Rivera";
		Field<ChoiceFieldViewModel>(e, nameof(PropertyRecord.StructureQualityID)).Selected = Field<ChoiceFieldViewModel>(e, nameof(PropertyRecord.StructureQualityID)).Options[2];
		int? quality = e.Property.StructureQualityID;

		// Another structure: ⌘D in the inspector box brings back "Rivera" without typing it.
		AssessmentFile other = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(other.Assessment.AssessmentID);
		ui.Pump();
		AssessmentEditorViewModel e2 = ui.Main.Editor;
		Assert.NotSame(e, e2);
		e2.Assessment.InspectorName = null;
		Field<TextFieldViewModel>(e2, nameof(AssessmentRecord.InspectorName)).Load();
		e2.SelectedSection = e2.Sections[2];
		ui.Pump();
		InputOf(ui, nameof(AssessmentRecord.InspectorName)).Focus();
		ui.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Equal("Rivera", e2.Assessment.InspectorName);
		Assert.Equal("Rivera", Field<TextFieldViewModel>(e2, nameof(AssessmentRecord.InspectorName)).Text);

		// A field nothing was entered for does nothing.
		InputOf(ui, nameof(AssessmentRecord.InspectorPhoneNumber)).Focus();
		ui.Window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Null(e2.Assessment.InspectorPhoneNumber);
		Assert.NotNull(quality);
	}

	[AvaloniaFact]
	public void CmdD_LeavesADropDownAlone_WhenTheRememberedValueIsNotOneOfItsChoices()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		ChoiceFieldViewModel county = Field<ChoiceFieldViewModel>(e, nameof(PropertyRecord.CountyID));
		county.Selected = county.Options[1];
		Assert.NotNull(e.Property.CountyID);

		// A structure in another state: the remembered county is not one of its counties, so ⌘D keeps the one it has.
		AssessmentFile other = SampleCases.RanchFlood(ui.Store);
		int otherState = ui.Store.Reference.States.First(s => s.StateID != 36 && ui.Store.Reference.CountiesIn(s.StateID).Count > 0).StateID;
		other.Property.StateID = otherState;
		other.Property.CountyID = ui.Store.Reference.CountiesIn(otherState)[0].CountyID;
		ui.Store.SaveProperty(other.Property);
		ui.Main.OpenAssessment(other.Assessment.AssessmentID);
		ui.Pump();
		AssessmentEditorViewModel e2 = ui.Main.Editor;
		int? stored = e2.Property.CountyID;
		Assert.NotNull(stored);
		Assert.False(e2.RepeatLastValue(Field<ChoiceFieldViewModel>(e2, nameof(PropertyRecord.CountyID))));
		Assert.Equal(stored, e2.Property.CountyID);

		// What was entered belongs to the database it was entered in.
		Assert.NotEmpty(ui.Services.LastEntered);
		ui.Services.Open(Path.Combine(ui.Folder, "other.sqlite"));
		Assert.Empty(ui.Services.LastEntered);
	}

	private static T Field<T>(AssessmentEditorViewModel e, string member)
		where T : FieldViewModel => e.Sections.SelectMany(s => s.AllFields).OfType<T>().First(f => f.Member == member);

	[AvaloniaFact]
	public void ChoosingAnIssue_PutsTheCursorInThatField()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.Assessment.InspectorName = null;
		e.Assessment.BaseCost = null;
		e.Edited();
		ui.Pump();
		IssueItem issue = e.Issues.First(i => i.Issue.ControlName == nameof(AssessmentRecord.BaseCost));
		issue.Go.Execute(issue.Issue);
		ui.Pump();
		Assert.IsType<CostSectionViewModel>(e.SelectedSection);
		Control focused = Assert.IsAssignableFrom<Control>(ui.Window.FocusManager.GetFocusedElement());
		Control field = focused.GetVisualAncestors().OfType<Control>().First(c => c.DataContext is FieldViewModel);
		Assert.Equal(nameof(AssessmentRecord.BaseCost), ((FieldViewModel)field.DataContext).Member);
	}

	[AvaloniaFact]
	public void CheckAll_IsThreeState()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		StructuresViewModel s = ui.Main.Structures;
		Assert.False(s.AllChecked);
		s.Rows[0].IsChecked = true;
		Assert.Null(s.AllChecked);
		s.AllChecked = true;
		Assert.All(s.Rows, r => Assert.True(r.IsChecked));
		Assert.True(s.AllChecked);
		s.AllChecked = false;
		Assert.Equal(0, s.CheckedCount);
	}

	[AvaloniaFact]
	public void ShortcutsSheet_ListsTheShortcuts_AndEscCloses()
	{
		using UiSession ui = new UiSession();
		ui.Main.ShowShortcutsCommand.Execute(null);
		ui.Pump();
		ShortcutsSheetViewModel sheet = Assert.IsType<ShortcutsSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Contains(sheet.Shortcuts, x => x.Keys == "⌘S");
		Assert.DoesNotContain(sheet.Shortcuts, x => x.Action.Contains('—'));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("51-keyboard-shortcuts");
		ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
		ui.Pump();
		Assert.False(ui.Main.Sheets.HasSheet);
	}

	[AvaloniaFact]
	public void Window_RemembersItsSize()
	{
		using UiSession ui = new UiSession();
		MainWindow w = new MainWindow();
		w.Restore(new WindowPlacement { Width = 1250, Height = 800, X = -50000, Y = -50000 });
		Assert.Equal(1250, w.Width);
		Assert.Equal(800, w.Height);
		Assert.NotEqual(WindowStartupLocation.Manual, w.WindowStartupLocation);   // off every screen: centred instead
		w.Restore(new WindowPlacement { Width = 200, Height = 100 });
		Assert.Equal(1250, w.Width);                                               // too small to be real: ignored
	}

	[AvaloniaFact]
	public void OpeningADatabase_AddsItToOpenRecent()
	{
		using UiSession ui = new UiSession();
		string other = Path.Combine(ui.Folder, "other.sqlite");
		ui.Services.Open(other);
		Assert.Equal(other, ui.Main.RecentDatabases[0]);
		ui.Main.Settings.OpenRecentCommand.Execute(Path.Combine(ui.Folder, "gone.sqlite"));
		Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("isn't there any more"));
	}
}
