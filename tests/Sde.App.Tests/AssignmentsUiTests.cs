using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Data;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>
/// The Assignments page (v2.5, C5): make a team, assign structures to it from Structures, order the route, mark a
/// stop done, print the route sheet and take a structure off the team. Writes the page's screenshots.
/// </summary>
public class AssignmentsUiTests
{
	[AvaloniaFact]
	public async Task SplitAmongTeams_ShowsAPreview_ThenAssignsBalancedGroups()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		ui.Store.SaveTeam(new TeamRecord { Name = "Team North" });
		ui.Store.SaveTeam(new TeamRecord { Name = "Team South" });
		ui.Main.ShowCommand.Execute(Page.Assignments);
		ui.Pump();
		AssignmentsViewModel page = ui.Main.Assignments;

		// None checked: the event's unassigned structures (all 3) are shared between the two teams.
		Task splitting = page.SplitAmongTeamsCommand.ExecuteAsync(null);
		ui.Pump();
		SplitTeamsSheetViewModel sheet = Assert.IsType<SplitTeamsSheetViewModel>(ui.Main.Sheets.Current);
		await sheet.Ready;
		Assert.Equal(new[] { "2 structures", "1 structure" }, sheet.Teams.Select(t => t.CountText));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		sheet.Teams[1].IsChecked = false;
		Assert.Equal("3 structures", sheet.Teams[0].CountText);
		Assert.Equal("Not used", sheet.Teams[1].CountText);
		sheet.Teams[1].IsChecked = true;
		sheet.AssignCommand.Execute(null);
		await splitting;
		ui.Pump();
		Assert.Equal("Split 3 structures among 2 teams.", page.Message);

		List<AssignmentRecord> all = ui.Store.GetAssignments();
		Assert.Equal(3, all.Count);
		int[] counts = all.GroupBy(a => a.TeamID).Select(g => g.Count()).ToArray();
		Assert.Equal(2, counts.Length);
		Assert.True(Math.Abs(counts[0] - counts[1]) <= 1);
		Assert.All(all, a => Assert.NotNull(a.RouteOrder));

		// Nothing is left unassigned, so a second split has nothing to do.
		await page.SplitAmongTeamsCommand.ExecuteAsync(null);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Nothing to split"));
	}

	[AvaloniaFact]
	public async Task Team_Assign_OrderRoute_Status_AndFieldKit()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		ui.Pump();
		ui.Main.ShowCommand.Execute(Page.Assignments);
		ui.Pump();
		AssignmentsViewModel page = ui.Main.Assignments;
		Assert.True(page.HasNoTeams);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		// A new team.
		Task adding = page.NewTeamCommand.ExecuteAsync(null);
		ui.Pump();
		TeamSheetViewModel sheet = Assert.IsType<TeamSheetViewModel>(ui.Main.Sheets.Current);
		Assert.False(sheet.SaveCommand.CanExecute(null));
		sheet.Name = "Team North";
		sheet.Members = "Inspector A, Inspector B";
		sheet.Colour = TeamSheetViewModel.Colours.Single(c => c.Name == "Teal");
		sheet.SaveCommand.Execute(null);
		await adding;
		ui.Pump();
		Assert.Equal("Team North", page.SelectedTeam.Name);
		Assert.True(page.HasNoStops);

		// Assigned from Structures: every structure in the list.
		ui.Main.ShowCommand.Execute(Page.Structures);
		ui.Pump();
		Task assigning = ui.Main.Structures.AssignToTeamCommand.ExecuteAsync(null);
		ui.Pump();
		AssignTeamSheetViewModel assign = Assert.IsType<AssignTeamSheetViewModel>(ui.Main.Sheets.Current);
		assign.Team = assign.Teams.Single(t => t.Name == "Team North");
		assign.AssignCommand.Execute(null);
		await assigning;
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Assigned: Assigned 3 structures to Team North."));

		ui.Main.ShowCommand.Execute(Page.Assignments);
		ui.Pump();
		Assert.Equal(3, page.Stops.Count);
		Assert.Contains("3 assigned", page.SelectedTeam.ProgressText);

		// Order the route: the two with coordinates first, the one without at the end.
		page.OrderRouteCommand.Execute(null);
		Assert.StartsWith("Route ordered", page.Message);
		Assert.Contains("1 without coordinates is at the end", page.Message);
		Assert.Equal("700 Riverside", page.Stops[2].Address);
		Assert.True(page.Stops[0].HasMapsLink);

		// Mark the first stop done; the team's progress follows.
		AssignmentRowViewModel first = page.Stops[0];
		first.StatusIndex = AssignmentStatuses.All.ToList().IndexOf(AssignmentStatuses.Done);
		Assert.Equal(AssignmentStatuses.Done, ui.Store.GetAssignment(first.Stop.Assignment.AssignmentID).Status);
		Assert.Contains("1 done", page.SelectedTeam.ProgressText);
		Assert.Equal("Team North · Inspector A, Inspector B · 3 assigned · 3 assessed · 1 done", page.StatusText);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("115-assignments");

		// The Dashboard shows the team's progress.
		ui.Main.ShowCommand.Execute(Page.Dashboard);
		ui.Pump();
		Assert.True(ui.Main.Dashboard.HasTeams);
		BarRowViewModel north = Assert.Single(ui.Main.Dashboard.ByTeam);
		Assert.Equal("Team North", north.Label);
		Assert.Equal("3 of 3 assessed, 1 done", north.Detail);
		ui.Main.ShowCommand.Execute(Page.Assignments);
		ui.Pump();

		// The route sheet as a PDF.
		string pdf = Path.Combine(ui.Folder, "route.pdf");
		ui.Dialogs.Answers.Enqueue(pdf);
		await page.RouteSheetCommand.ExecuteAsync(null);
		Assert.True(File.Exists(pdf));
		Assert.Contains(pdf, ui.Dialogs.Opened);

		// Directions open in Maps.
		page.DirectionsCommand.Execute(first);
		Assert.Contains(first.MapsLink, ui.Dialogs.Opened);

		// Take one off the team.
		Assert.False(page.HasChecked);
		page.Stops[2].IsChecked = true;
		Assert.True(page.HasChecked);
		Assert.EndsWith(" · 1 checked", page.StatusText);
		await page.UnassignCommand.ExecuteAsync(null);   // the test dialogs say yes
		Assert.Equal(2, page.Stops.Count);
		Assert.Equal("Took 1 structure off the team.", page.Message);
		Assert.False(page.HasChecked);
	}
}
