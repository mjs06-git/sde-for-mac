using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Shell;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>The sidebar: sections that fold and remember it, pinned structures and saved views in an order you choose, and pages you hide.</summary>
public class SidebarCustomizationTests
{
	private static UiSession WithSamples()
	{
		UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		return ui;
	}

	private static SourceSectionViewModel Section(UiSession ui, string title) => ui.Main.SourceSections.Single(s => s.Title == title);

	[AvaloniaFact]
	public void FoldingASection_HidesItsRows_AndIsRememberedOnThisMac()
	{
		using UiSession ui = WithSamples();
		SourceSectionViewModel workflow = Section(ui, "Workflow");
		Assert.False(workflow.IsCollapsed);
		Assert.Equal("Collapse Workflow", workflow.ToggleName);
		workflow.ToggleCommand.Execute(null);
		ui.Pump();
		Assert.True(workflow.IsCollapsed);
		Assert.Equal("Expand Workflow", workflow.ToggleName);
		Assert.Equal(new[] { "Workflow" }, ui.Services.Settings.CollapsedSidebarSections);

		// The rows are not on screen while it is folded, and the header says what it does.
		Button header = ui.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("sectionHeader") && AutomationProperties.GetName(b) == "Expand Workflow");
		Assert.NotNull(header);
		Assert.DoesNotContain(ui.Window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Agenda");
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		// A new main view model over the same settings starts folded; opening it again forgets the fold.
		MainViewModel again = new MainViewModel(ui.Services);
		Assert.True(again.SourceSections.Single(s => s.Title == "Workflow").IsCollapsed);
		Assert.False(again.SourceSections.Single(s => s.Title == "Data").IsCollapsed);
		workflow.ToggleCommand.Execute(null);
		Assert.Empty(ui.Services.Settings.CollapsedSidebarSections);
	}

	[AvaloniaFact]
	public void HidingAPage_RemovesItsRow_ButKeepsItInTheMenuAndThePalette_AndShowHiddenPagesBringsItBack()
	{
		using UiSession ui = WithSamples();
		NavItemViewModel agenda = ui.Main.SidebarItems.Single(i => i.Page == Page.Agenda);
		Assert.True(agenda.CanHide);
		Assert.False(ui.Main.SidebarItems.Single(i => i.Page == Page.Structures).CanHide);
		Assert.False(ui.Main.SettingsItem.CanHide);
		Assert.False(ui.Main.HasHiddenPages);

		agenda.HideCommand.Execute(null);
		ui.Pump();
		Assert.Equal(new[] { "Review", "Compliance", "Assignments" }, Section(ui, "Workflow").Rows.OfType<NavItemViewModel>().Select(r => r.Title));
		Assert.True(ui.Main.HasHiddenPages);
		Assert.Equal(new[] { "Agenda" }, ui.Services.Settings.HiddenPages);

		// Still reachable: the View menu's page list is the same items, and ⌘K finds it.
		Assert.Contains(ui.Main.SidebarItems, i => i.Page == Page.Agenda && i.Number > 0);
		ui.Main.Palette.Query = "agenda";
		Assert.Contains(ui.Main.Palette.Results, r => r.Title == "Agenda");

		// Hiding every page of a section hides the section; Show Hidden Pages restores them in order.
		ui.Main.SidebarItems.Single(i => i.Page == Page.ImportExport).HideCommand.Execute(null);
		ui.Main.SidebarItems.Single(i => i.Page == Page.Trash).HideCommand.Execute(null);
		Assert.Empty(Section(ui, "Data").Rows);
		ui.Main.ShowHiddenPagesCommand.Execute(null);
		Assert.False(ui.Main.HasHiddenPages);
		Assert.Empty(ui.Services.Settings.HiddenPages);
		Assert.Equal(new[] { "Review", "Compliance", "Agenda", "Assignments" }, Section(ui, "Workflow").Rows.OfType<NavItemViewModel>().Select(r => r.Title));
		Assert.Equal(new[] { "Import & Export", "Recently Deleted" }, Section(ui, "Data").Rows.OfType<NavItemViewModel>().Select(r => r.Title));
	}

	[AvaloniaFact]
	public void PinnedStructures_AreReordered_ByDroppingOrByMoveUpAndDown_AndTheOrderIsKept()
	{
		using UiSession ui = WithSamples();
		List<StructureRowViewModel> rows = ui.Main.Structures.Rows.Take(3).ToList();
		foreach (StructureRowViewModel r in rows)
		{
			ui.Main.SetPinned(r.Summary.PropertyID, true);
		}
		ui.Pump();
		List<Guid> ids = rows.Select(r => r.Summary.PropertyID).ToList();
		List<Guid> Shown() => Section(ui, "Pinned").Rows.OfType<PinnedRowViewModel>().Select(p => p.PropertyId).ToList();
		Assert.Equal(ids, Shown());

		// Dragging the first onto the third puts it third.
		ui.Main.MoveSidebarRow(Section(ui, "Pinned").Rows[0], Section(ui, "Pinned").Rows[2]);
		List<Guid> expected = new() { ids[1], ids[2], ids[0] };
		Assert.Equal(expected, Shown());
		Assert.Equal(expected, ui.Store.GetSetting<List<Guid>>(MainViewModel.PinnedSettingKey));

		// Move Down on the last row does nothing; Move Up swaps it with the one above.
		PinnedRowViewModel last = Section(ui, "Pinned").Rows.OfType<PinnedRowViewModel>().Last();
		last.MoveDownCommand.Execute(null);
		Assert.Equal(expected, Shown());
		last.MoveUpCommand.Execute(null);
		Assert.Equal(new List<Guid> { ids[1], ids[0], ids[2] }, Shown());

		// Rows of different kinds never swap.
		ui.Main.MoveSidebarRow(Section(ui, "Pinned").Rows[0], new object());
		Assert.Equal(new List<Guid> { ids[1], ids[0], ids[2] }, Shown());
	}

	[AvaloniaFact]
	public void SavedViews_AreReordered_AndTheOrderIsKeptForTheDatabase()
	{
		using UiSession ui = WithSamples();
		foreach (string name in new[] { "Alpha", "Bravo", "Charlie" })
		{
			ui.Store.SaveView(name, "{\"Search\":\"" + name + "\"}");
		}
		ui.Main.Structures.DatabaseChanged();
		ui.Pump();
		SavedViewRowViewModel Row(string name) => Section(ui, "Saved Views").Rows.OfType<SavedViewRowViewModel>().Single(r => r.Title == name);
		List<string> Titles() => Section(ui, "Saved Views").Rows.OfType<SavedViewRowViewModel>().Select(r => r.Title).ToList();
		Assert.Equal(new[] { "Alpha", "Bravo", "Charlie" }, Titles());

		ui.Main.MoveSidebarRow(Row("Charlie"), Row("Alpha"));
		Assert.Equal(new[] { "Charlie", "Alpha", "Bravo" }, Titles());
		Assert.Equal(new[] { "Charlie", "Alpha", "Bravo" }, ui.Store.GetSetting<List<string>>(MainViewModel.SavedViewOrderKey));

		Row("Alpha").MoveDownCommand.Execute(null);
		Assert.Equal(new[] { "Charlie", "Bravo", "Alpha" }, Titles());

		// A view saved later goes after the ones in the saved order.
		ui.Store.SaveView("Delta", "{\"Search\":\"Delta\"}");
		ui.Main.Structures.DatabaseChanged();
		ui.Pump();
		Assert.Equal(new[] { "Charlie", "Bravo", "Alpha", "Delta" }, Titles());

		// A renamed view keeps its place.
		ui.Main.Structures.RenameSavedView("Charlie", "Echo");
		ui.Pump();
		Assert.Equal(new[] { "Echo", "Bravo", "Alpha", "Delta" }, Titles());

		// A deleted view leaves the order, so a new view of the same name goes after the ordered ones, not back in its old place.
		ui.Main.Structures.DeleteViewCommand.Execute("Bravo");
		ui.Pump();
		Assert.DoesNotContain("Bravo", ui.Store.GetSetting<List<string>>(MainViewModel.SavedViewOrderKey));
		ui.Store.SaveView("Bravo", "{\"Search\":\"Bravo\"}");
		ui.Main.Structures.DatabaseChanged();
		ui.Pump();
		Assert.Equal(new[] { "Echo", "Alpha", "Bravo", "Delta" }, Titles());
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SidebarRowDrag_CancelsOnReleaseOrCaptureLoss(bool loseCapture)
	{
		using UiSession ui = WithSamples();
		ui.Store.SaveView("Alpha", "{}");
		ui.Store.SaveView("Bravo", "{}");
		ui.Main.Structures.DatabaseChanged();
		ui.Pump();

		ItemsControl sidebar = ui.Window.FindControl<ItemsControl>("SourceList");
		Button FindRow(string title) => sidebar.GetVisualDescendants().OfType<Button>()
			.Single(b => b.DataContext is SavedViewRowViewModel row && row.Title == title);
		Point Center(Button row) => row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), ui.Window).Value;
		Button source = FindRow("Alpha");
		Point start = Center(source);
		Point end = Center(FindRow("Bravo"));
		List<DragDropEffects> offers = new();
		sidebar.AddHandler(DragDrop.DragOverEvent, (_, e) => offers.Add(e.DragEffects), RoutingStrategies.Bubble, handledEventsToo: true);
		using Pointer pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
		void Press() => source.RaiseEvent(new PointerPressedEventArgs(source, pointer, ui.Window, start, 0,
			new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
		void Move(Point at) => source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, ui.Window, at, 1,
			new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
		void ProbeDrag()
		{
			// An active drag first enters the destination, then reports its drop effect on DragOver.
			ui.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
			ui.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
		}

		try
		{
			Press();
			pointer.Capture(source);
			if (loseCapture)
			{
				pointer.Capture(null);
			}
			else
			{
				source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, ui.Window, end, 1,
					new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
			}
			// A subsequent move with the button flag set cannot revive the canceled press.
			Move(end);
			ProbeDrag();
			Assert.Empty(offers);

			Press();
			Move(start + new Vector(4, 0));
			ProbeDrag();
			Assert.Empty(offers);

			Move(end);
			ProbeDrag();
			Assert.Contains(DragDropEffects.Move, offers);
			ui.Window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
			Assert.Equal(new[] { "Bravo", "Alpha" }, Section(ui, "Saved Views").Rows.OfType<SavedViewRowViewModel>().Select(row => row.Title));
			Assert.Equal(new[] { "Bravo", "Alpha" }, ui.Store.GetSetting<List<string>>(MainViewModel.SavedViewOrderKey));
		}
		finally
		{
			ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
		}
	}
}
