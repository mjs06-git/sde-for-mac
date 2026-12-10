using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Shell;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>The quality checks run in the background (v4): the sidebar counts open findings, and Review reuses the run.</summary>
public class QualityMonitorTests
{
	private static NavItemViewModel ReviewItem(UiSession ui) => ui.Main.SidebarItems.Single(i => i.Page == Page.Review);

	[AvaloniaFact]
	public async Task ABackgroundRun_CountsTheOpenFindingsInTheSidebar_AndAChangeMakesItStale()
	{
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		// No damage date: a warning.
		ui.Store.Apply(f.Assessment.AssessmentID, x => x.Assessment.DateDamageOccurred = null);
		ui.Services.RaiseDataChanged();
		ui.Pump();

		await ui.Services.Quality.RunNowAsync();
		ui.Pump();

		Assert.True(ui.Services.Quality.IsCurrent);
		Assert.Contains(ui.Services.Quality.Latest.Findings, x => x.RuleId == QaRuleIds.MissingDamageDate);
		int open = ui.Services.Quality.Latest.Findings.Count(x => !x.IsDismissed && x.Severity != QaSeverity.Info);
		Assert.True(open > 0);
		Assert.Equal(open, ui.Services.Quality.OpenCount);
		Assert.Equal(open, ReviewItem(ui).IssueCount);
		Assert.Contains("open quality-check finding", ReviewItem(ui).IssueToolTip);

		ui.Services.RaiseDataChanged();
		Assert.False(ui.Services.Quality.IsCurrent);
	}

	[AvaloniaFact]
	public async Task TheReviewPage_UsesACurrentRun_AndAReadOfItsOwnUpdatesTheSidebar()
	{
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Store.Apply(f.Assessment.AssessmentID, x => x.Assessment.DateDamageOccurred = null);
		ui.Services.RaiseDataChanged();
		ui.Pump();

		// Stale: Review checks for itself, and the sidebar picks its result up.
		Assert.False(ui.Services.Quality.IsCurrent);
		await ui.Main.Review.ReloadAsync();
		ui.Pump();
		Assert.True(ui.Services.Quality.IsCurrent);
		Assert.True(ReviewItem(ui).IssueCount > 0);

		// Current: Review shows the same findings without another run.
		QaResult kept = ui.Services.Quality.Latest;
		await ui.Main.Review.ReloadAsync();
		ui.Pump();
		Assert.Same(kept, ui.Services.Quality.Latest);
	}
}
