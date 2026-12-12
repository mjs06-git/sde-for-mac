using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Sde.App.ViewModels;

namespace Sde.App.Tests;

/// <summary>Back and Forward through pages and structures (⌘[ and ⌘]).</summary>
public class HistoryTests
{
	private static UiSession WithSamples()
	{
		UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		return ui;
	}

	[AvaloniaFact]
	public void BackAndForward_WalkThePages_AndStopAtTheEnds()
	{
		using UiSession ui = WithSamples();
		MainViewModel m = ui.Main;
		Assert.False(m.GoBackCommand.CanExecute(null));
		m.ShowCommand.Execute(Page.Map);
		ui.Window.KeyPressQwerty(PhysicalKey.BracketLeft, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Equal(Page.Structures, m.ActivePage);
		ui.Window.KeyPressQwerty(PhysicalKey.BracketRight, RawInputModifiers.Meta);
		ui.Pump();
		Assert.Equal(Page.Map, m.ActivePage);
		m.ShowCommand.Execute(Page.Dashboard);
		Assert.True(m.GoBackCommand.CanExecute(null));
		Assert.False(m.GoForwardCommand.CanExecute(null));

		m.GoBackCommand.Execute(null);
		Assert.Equal(Page.Map, m.ActivePage);
		Assert.True(m.GoForwardCommand.CanExecute(null));      // going back added nothing
		m.GoBackCommand.Execute(null);
		Assert.Equal(Page.Structures, m.ActivePage);
		Assert.False(m.GoBackCommand.CanExecute(null));

		m.GoForwardCommand.Execute(null);
		m.GoForwardCommand.Execute(null);
		Assert.Equal(Page.Dashboard, m.ActivePage);
		Assert.False(m.GoForwardCommand.CanExecute(null));

		// A new place after going back drops the places ahead.
		m.GoBackCommand.Execute(null);
		m.ShowCommand.Execute(Page.Review);
		Assert.False(m.GoForwardCommand.CanExecute(null));
		m.GoBackCommand.Execute(null);
		Assert.Equal(Page.Map, m.ActivePage);
	}

	[AvaloniaFact]
	public void BackReturnsToTheOpenStructure_SavesTheEditor_AndSkipsDeletedOnes()
	{
		using UiSession ui = WithSamples();
		MainViewModel m = ui.Main;
		List<Sde.Data.StructureSummary> rows = ui.Store.ListStructures().Where(r => r.AssessmentID != null).ToList();
		Guid first = rows[0].AssessmentID!.Value;
		Guid second = rows[1].AssessmentID!.Value;

		m.OpenAssessment(first);
		m.ShowCommand.Execute(Page.Map);
		m.OpenAssessment(second);
		m.ShowCommand.Execute(Page.Dashboard);

		m.GoBackCommand.Execute(null);
		Assert.Equal(Page.Editor, m.ActivePage);
		Assert.Equal(second, m.Editor.Assessment.AssessmentID);
		m.GoBackCommand.Execute(null);                 // the Map
		Assert.Equal(Page.Map, m.ActivePage);
		m.GoBackCommand.Execute(null);
		Assert.Equal(first, m.Editor.Assessment.AssessmentID);

		// The first structure is deleted: Back from the Map skips its place.
		m.ShowCommand.Execute(Page.Map);
		ui.Store.TrashProperty(rows[0].PropertyID);
		m.GoBackCommand.Execute(null);
		Assert.Equal(Page.Structures, m.ActivePage);
		Assert.False(m.GoBackCommand.CanExecute(null));
		Assert.True(m.GoForwardCommand.CanExecute(null));
	}
}
