using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>Reopening a database where it was left: its page and the structure chosen in the list.</summary>
public class ReopenPlaceUiTests
{
	private static StructureRowViewModel Row(UiSession ui, string addressStart) =>
		ui.Main.Structures.Rows.First(r => r.Address.StartsWith(addressStart, StringComparison.Ordinal));

	[AvaloniaFact]
	public void ADatabase_ReopensOnItsPage_WithItsStructureChosen_AndAnotherHasItsOwn()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		string first = ui.Store.Database.FilePath;
		StructureRowViewModel office = Row(ui, "48");
		ui.Main.Structures.Selected = office;
		ui.Main.ShowCommand.Execute(Page.Review);
		ui.Pump();

		// Opening another database remembers this one's place; the new one has none, so it starts on Structures.
		ui.Services.Open(Path.Combine(ui.Folder, "other.sqlite"));
		ui.Pump();
		Assert.Equal(Page.Structures, ui.Main.ActivePage);
		ui.Main.ShowCommand.Execute(Page.Agenda);

		Assert.Equal(office.Summary.PropertyID, ui.Services.Settings.Places[first].PropertyId);
		ui.Services.Open(first);
		ui.Pump();
		Assert.Equal(Page.Review, ui.Main.ActivePage);
		Assert.Equal(office.Summary.PropertyID, ui.Main.Structures.Selected?.Summary.PropertyID);

		ui.Services.Open(Path.Combine(ui.Folder, "other.sqlite"));
		ui.Pump();
		Assert.Equal(Page.Agenda, ui.Main.ActivePage);
	}

	[AvaloniaFact]
	public void AnOpenAssessment_ComesBackAsItsPage_WithItsStructureChosen()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructureRowViewModel ranch = Row(ui, "123");
		ui.Main.Structures.Selected = Row(ui, "48");
		ui.Main.OpenAssessment(ranch.AssessmentID!.Value);
		ui.Pump();
		Assert.Equal(Page.Editor, ui.Main.ActivePage);

		ui.Main.RememberPlace();
		ui.Main.GoToParentCommand.Execute(null);
		ui.Main.ShowCommand.Execute(Page.Map);
		ui.Main.Structures.Selected = null;
		ui.Main.RestorePlace();
		ui.Pump();
		Assert.Equal(Page.Structures, ui.Main.ActivePage);
		Assert.Equal(ranch.Summary.PropertyID, ui.Main.Structures.Selected?.Summary.PropertyID);
		Assert.Equal(Page.Structures.ToString(), ui.Services.Settings.Places[ui.Store.Database.FilePath].Page);
	}
}
