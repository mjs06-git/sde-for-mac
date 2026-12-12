using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Sde.App.ViewModels;

namespace Sde.App.Tests;

/// <summary>File, then Print… (⌘P) prints what the page showing offers, and is off where there is nothing to print.</summary>
public class PrintPageTests
{
	[AvaloniaFact]
	public void CmdP_IsOnForPagesWithAReport_AndOffForTheOthers()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		MainViewModel m = ui.Main;
		foreach (Page page in new[] { Page.Structures, Page.Map, Page.Dashboard })
		{
			m.ShowCommand.Execute(page);
			Assert.True(m.PrintPageCommand.CanExecute(null), page.ToString());
		}
		m.OpenAssessment(ui.Store.ListStructures().First(r => r.AssessmentID != null).AssessmentID!.Value);
		Assert.True(m.PrintPageCommand.CanExecute(null));
		foreach (Page page in new[] { Page.Settings, Page.Review, Page.Compliance, Page.Assignments, Page.Trash, Page.ImportExport, Page.Agenda })
		{
			m.ShowCommand.Execute(page);
			Assert.False(m.PrintPageCommand.CanExecute(null), page.ToString());
		}
	}

	[AvaloniaFact]
	public void CmdP_OnTheStructureList_SavesThePercentDamagedList()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		string pdf = Path.Combine(ui.Folder, "list.pdf");
		ui.Dialogs.Answers.Enqueue(pdf);
		ui.Window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Meta);
		for (int i = 0; i < 100 && !File.Exists(pdf); i++)
		{
			ui.Pump();
			Thread.Sleep(100);
		}
		Assert.True(File.Exists(pdf));
	}
}
