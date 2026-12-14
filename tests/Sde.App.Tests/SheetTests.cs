using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Controls;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Xunit;

namespace Sde.App.Tests;

/// <summary>
/// The sheets as a family: every sheet has a view, every view ends in the one shared footer, the footer's Return and Esc
/// work as they always have, a destructive action is red, and the dimmed window behind a sheet takes no clicks.
/// </summary>
public class SheetTests
{
	/// <summary>Every sheet view model in the app that can be shown (not the abstract bases).</summary>
	private static IEnumerable<Type> SheetTypes() =>
		typeof(SheetViewModel).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(SheetViewModel)) && !t.IsAbstract);

	[AvaloniaFact]
	public void EverySheet_HasAView_WithExactlyOneFooter()
	{
		using UiSession ui = new UiSession();
		List<string> problems = new();
		List<Type> types = SheetTypes().ToList();
		Assert.True(types.Count >= 40, $"only {types.Count} sheets found");
		foreach (Type type in types)
		{
			// The view is chosen by type, so a sheet that was never constructed is enough to find and build it.
			object sheet = RuntimeHelpers.GetUninitializedObject(type);
			IDataTemplate template = ui.Window.DataTemplates.FirstOrDefault(t => t.Match(sheet));
			if (template == null)
			{
				problems.Add(type.Name + ": no view");
				continue;
			}
			Control view = template.Build(sheet);
			int footers = view.GetLogicalDescendants().OfType<SheetFooter>().Count();
			if (footers != 1)
			{
				problems.Add($"{type.Name}: {view.GetType().Name} has {footers} footers");
			}
		}
		Assert.Empty(problems);
	}

	[AvaloniaFact]
	public void TheWindowHoldsOnlyTheShell_NotSheetTemplates()
	{
		// The sheets' views live in Views/*SheetView.axaml; the window maps each one with a single line.
		string xaml = File.ReadAllText(Path.Combine(TestPaths.Root, "src", "Sde.App", "Views", "MainWindow.axaml"));
		Assert.DoesNotContain("<c:SheetFooter", xaml);
		Assert.DoesNotContain("CancelCommand", xaml);
	}

	[AvaloniaFact]
	public async Task Return_RunsTheDefaultAction_AndEscCancels()
	{
		using UiSession ui = new UiSession();
		NameSheetViewModel named = new NameSheetViewModel("New view", "Name", "My view") { Name = "Flooded blocks" };
		Task<string> asking = ui.Main.Sheets.ShowAsync<string>(named);
		ui.Pump();
		SheetFooter footer = Footer(ui);
		Assert.Contains("primary", footer.PrimaryButton.Classes);
		Assert.True(footer.PrimaryButton.IsDefault);
		Assert.Equal("Save", footer.PrimaryButton.Content);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("90-sheet-name");
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal("Flooded blocks", await asking);
		Assert.False(ui.Main.Sheets.HasSheet);

		asking = ui.Main.Sheets.ShowAsync<string>(new NameSheetViewModel("New view", "Name", "My view") { Name = "Kept" });
		ui.Pump();
		ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
		ui.Pump();
		Assert.Null(await asking);
		Assert.False(ui.Main.Sheets.HasSheet);
	}

	[AvaloniaFact]
	public async Task CancelButton_IsTheSheetsOwnCancel()
	{
		using UiSession ui = new UiSession();
		Task<string> asking = ui.Main.Sheets.ShowAsync<string>(new NameSheetViewModel("New view", "Name", "My view") { Name = "Kept" });
		ui.Pump();
		Button cancel = ui.Window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Cancel");
		cancel.Command.Execute(null);
		Assert.Null(await asking);
	}

	[AvaloniaFact]
	public async Task ALeadingDestructiveAction_IsRed_AndTheDefaultStaysOnTheRight()
	{
		using UiSession ui = new UiSession();
		SaveEditsSheetViewModel sheet = new SaveEditsSheetViewModel("Parcels", 3);
		Task<object> asking = ui.Main.Sheets.ShowAsync(sheet);
		ui.Pump();
		SheetFooter footer = Footer(ui);
		Assert.Equal("Don't Save", footer.LeadingButton.Content);
		Assert.Contains("destructive", footer.LeadingButton.Classes);
		Assert.False(footer.LeadingButton.IsDefault);
		Assert.Equal("Save", footer.PrimaryButton.Content);
		Assert.True(footer.PrimaryButton.IsDefault);
		// Leading at the far left, then Cancel, then the default action at the far right.
		Point leading = footer.LeadingButton.TranslatePoint(new Point(0, 0), ui.Window)!.Value;
		Button cancel = footer.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Cancel");
		Point cancelAt = cancel.TranslatePoint(new Point(0, 0), ui.Window)!.Value;
		Point primary = footer.PrimaryButton.TranslatePoint(new Point(0, 0), ui.Window)!.Value;
		Assert.True(leading.X < cancelAt.X && cancelAt.X < primary.X);
		ui.Snapshot("91-sheet-save-edits");
		footer.LeadingButton.Command.Execute(null);
		Assert.Equal(SaveEditsChoice.Discard, await asking);
	}

	[AvaloniaFact]
	public async Task ADestructiveDefault_IsSolidRed_AndReturnDoesNotPressIt()
	{
		using UiSession ui = new UiSession(ThemeVariant.Dark);
		Task<bool> asking = ((IDialogs)ui.Window).ConfirmAsync("Delete for good?", "123 River Street\n\nThis can't be undone.", "Delete", destructive: true);
		ui.Pump();
		SheetFooter footer = Footer(ui);
		Assert.Contains("destructive", footer.PrimaryButton.Classes);
		Assert.DoesNotContain("primary", footer.PrimaryButton.Classes);
		Assert.False(footer.PrimaryButton.IsDefault);
		ui.Snapshot("86c-confirm-sheet-dark");
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.True(ui.Main.Sheets.HasSheet);
		footer.PrimaryButton.Command.Execute(null);
		Assert.True(await asking);
	}

	[AvaloniaFact]
	public void Done_IsOneDefaultButton_ThatClosesTheSheet()
	{
		using UiSession ui = new UiSession();
		ui.Main.ShowShortcutsCommand.Execute(null);
		ui.Pump();
		SheetFooter footer = Footer(ui);
		Assert.True(footer.IsDone);
		Assert.False(footer.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Cancel").IsVisible);
		Assert.Equal("Done", footer.PrimaryButton.Content);
		Assert.True(footer.PrimaryButton.IsDefault);
		ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
		ui.Pump();
		Assert.False(ui.Main.Sheets.HasSheet);
	}

	[AvaloniaFact]
	public void WhileBusy_TheButtonsAreOff_AndStopTakesCancelsPlace()
	{
		RelayCommand stop = new RelayCommand(() => { });
		RelayCommand cancel = new RelayCommand(() => { });
		SheetFooter footer = new SheetFooter { PrimaryText = "Keep Offline", CancelCommand = cancel, StopCommand = stop, LeadingText = "Clear" };
		Assert.Equal("Cancel", footer.EffectiveCancelText);
		Assert.Same(cancel, footer.EffectiveCancelCommand);
		Assert.True(footer.PrimaryIsOn && footer.LeadingIsOn);

		footer.IsBusy = true;
		footer.BusyText = "Downloading 3 of 40";
		Assert.Equal("Stop", footer.EffectiveCancelText);
		Assert.Same(stop, footer.EffectiveCancelCommand);
		Assert.True(footer.CancelIsOn);
		Assert.False(footer.PrimaryIsOn);
		Assert.False(footer.LeadingIsOn);
		Assert.True(footer.IsProgressIndeterminate);
		footer.Progress = 40;
		Assert.False(footer.IsProgressIndeterminate);

		footer.StopCommand = null;
		Assert.Equal("Cancel", footer.EffectiveCancelText);
		Assert.False(footer.CancelIsOn);
	}

	[AvaloniaFact]
	public void TheScrim_DimsTheWindow_AndTakesItsClicks()
	{
		using UiSession ui = new UiSession();
		Sde.App.ViewModels.Page before = ui.Main.ActivePage;
		ui.Main.ShowShortcutsCommand.Execute(null);
		ui.Pump();
		Border scrim = ui.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SheetLayer");
		Assert.True(scrim.IsVisible);
		Assert.NotNull(scrim.Background);
		// With motion off (as in every test) the scrim and the sheet are there at once, not part-way through a fade.
		Assert.Equal(1, scrim.Opacity);

		// The Settings row in the sidebar is under the scrim: the scrim is what the pointer finds, and a click there
		// neither opens Settings nor closes the sheet.
		Button settings = ui.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SettingsRow");
		Point centre = settings.TranslatePoint(new Point(settings.Bounds.Width / 2, settings.Bounds.Height / 2), ui.Window)!.Value;
		IInputElement hit = ui.Window.InputHitTest(centre);
		Assert.True(hit is Visual v && (v == scrim || v.GetVisualAncestors().Contains(scrim)), $"the pointer found {hit}");
		ui.Window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
		ui.Window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(before, ui.Main.ActivePage);
		Assert.IsType<ShortcutsSheetViewModel>(ui.Main.Sheets.Current);
	}

	[AvaloniaFact]
	public async Task ADatabaseOrLinkFromFinder_WhileASheetIsUp_SaysToCloseTheSheet()
	{
		using UiSession ui = new UiSession();
		using TempDatabase other = new TempDatabase();
		string mine = ui.Store.Database.FilePath;
		_ = ui.Main.Sheets.ShowAsync(new MoveOrCopySheetViewModel("sde.sqlite"));
		ui.Pump();
		await ui.Main.OpenExternalAsync(other.Store.Database.FilePath);
		await ui.Main.OpenExternalAsync("sde://structure/11111111-2222-3333-4444-555555555555");
		Assert.Equal(mine, ui.Store.Database.FilePath);
		Assert.Equal(2, ui.Dialogs.Notifications.Count(n => n.Contains("Close the sheet that is open")));
		Assert.IsType<MoveOrCopySheetViewModel>(ui.Main.Sheets.Current);
		ui.Main.Sheets.CancelCurrentCommand.Execute(null);
	}

	[AvaloniaFact]
	public void MoveOrCopy_InDark_KeepsItsChoicesInAGroup()
	{
		using UiSession ui = new UiSession(ThemeVariant.Dark);
		Task<object> asking = ui.Main.Sheets.ShowAsync(new MoveOrCopySheetViewModel("sde.sqlite"));
		ui.Pump();
		Assert.Equal(3, ui.Window.GetVisualDescendants().OfType<RadioButton>().Count(r => r.IsEffectivelyVisible));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("92-sheet-move-or-copy-dark");
		ui.Main.Sheets.CancelCurrentCommand.Execute(null);
	}

	/// <summary>
	/// Sheets that open without a database record, a map or a file: each is shown, must hold keyboard focus inside the
	/// sheet card, and Return and Esc must map to the footer's default and cancel. The sheets that need a record, a map
	/// layer, a photo or a file on disk (Appeal, Depth, Documents, Improvements, the map and import sheets and so on) are
	/// covered by their own UI tests and by the static guard in StyleGuardTests.
	/// </summary>
	private static IEnumerable<(string Name, Func<UiSession, SheetViewModel> Make)> OpenableSheets() => new (string, Func<UiSession, SheetViewModel>)[]
	{
		("Name", _ => new NameSheetViewModel("New view", "Name", "My view")),
		("Confirm", _ => new ConfirmSheetViewModel("Delete it?", "This cannot be undone.", "Delete", true)),
		("SaveEdits", _ => new SaveEditsSheetViewModel("Parcels", 3)),
		("Shortcuts", _ => new ShortcutsSheetViewModel()),
		("MoveOrCopy", _ => new MoveOrCopySheetViewModel("sde.sqlite")),
		("NewLayer", _ => new NewLayerSheetViewModel(new List<string> { "Parcels" })),
		("PrintCaseFile", _ => new PrintCaseFileSheetViewModel(2)),
		("QaBeforeExport", _ => new QaBeforeExportSheetViewModel(2, 5, new List<string> { "12 Main St" })),
		("WhatsNew", _ => new WhatsNewSheetViewModel()),
		("UserGuide", _ => new UserGuideSheetViewModel()),
		("SetupChecklist", ui => new SetupChecklistSheetViewModel(ui.Services)),
		("ManageEvents", ui => new ManageEventsSheetViewModel(ui.Services)),
		("ManageTags", ui => new ManageTagsSheetViewModel(ui.Services)),
		("Activity", ui => new ActivitySheetViewModel(ui.Services)),
		("HelpIndex", ui => new HelpIndexSheetViewModel(ui.Services)),
		("SearchReplace", ui => new SearchReplaceSheetViewModel(ui.Services)),
		("Event", ui => new EventSheetViewModel(ui.Services)),
		("ArchiveEvent", ui => new ArchiveEventSheetViewModel(ui.Services)),
		("Team", ui => new TeamSheetViewModel(ui.Services, null)),
		("RestoreBackup", ui => new RestoreBackupSheetViewModel(ui.Services)),
		("Update", ui => new UpdateSheetViewModel(ui.Services, "3.5.0")),
	};

	[AvaloniaFact]
	public void OpenSheets_HoldFocus_AndReturnAndEscMapToDefaultAndCancel()
	{
		List<string> problems = new();
		foreach ((string name, Func<UiSession, SheetViewModel> make) in OpenableSheets())
		{
			using UiSession ui = new UiSession();
			try
			{
				_ = ui.Main.Sheets.ShowAsync(make(ui));
				ui.Pump();
			}
			catch (Exception ex)
			{
				problems.Add($"{name}: could not open ({ex.GetType().Name}: {ex.Message})");
				continue;
			}
			Control card = ui.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SheetCard");
			IInputElement focus = ui.Window.FocusManager.GetFocusedElement();
			if (focus is not Visual focused || (focused != card && !focused.GetVisualAncestors().Contains(card)))
			{
				problems.Add($"{name}: focus is outside the sheet ({focus})");
			}
			SheetFooter footer = Footer(ui);
			// Return: the footer's default action is the one button with IsDefault (a destructive one never is).
			if (footer.ShowsPrimary && footer.PrimaryButton.IsDefault != footer.PrimaryIsDefault)
			{
				problems.Add($"{name}: Return does not follow the footer's default");
			}
			if (footer.ShowsPrimary && footer.IsPrimaryDefault && !footer.IsPrimaryDestructive && !footer.PrimaryButton.IsDefault)
			{
				problems.Add($"{name}: the default action has no Return key");
			}
			if (footer.GetVisualDescendants().OfType<Button>().Count(b => b.IsDefault) > 1)
			{
				problems.Add($"{name}: more than one default button");
			}
			// Esc: cancels the sheet, as the window's Esc key does.
			ui.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
			ui.Pump();
			if (ui.Main.Sheets.HasSheet)
			{
				problems.Add($"{name}: Esc did not close the sheet");
			}
		}
		Assert.Empty(problems);
	}

	private static SheetFooter Footer(UiSession ui) => ui.Window.GetVisualDescendants().OfType<SheetFooter>().Single();
}
