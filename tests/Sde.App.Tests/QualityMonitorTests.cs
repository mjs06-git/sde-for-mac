using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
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

	/// <summary>Everything a full run says about each finding, in its order.</summary>
	private static List<string> Describe(QaResult result) =>
		result.Findings.Select(f => $"{f.RuleId} {f.ObjectId} {f.Detail} {f.Message} {f.Dismissal?.ObjectID} {f.Dismissal?.Reason}").ToList();

	[AvaloniaFact]
	public async Task SettingAFindingAside_AndBringingItBack_KeepsTheResult_WithoutRunningTheChecks()
	{
		using UiSession ui = new UiSession();
		// Three records of one building, so a dismissal covers the findings of the other two as well.
		for (int i = 0; i < 3; i++)
		{
			SampleCases.RanchFlood(ui.Store);
		}
		ui.Services.RaiseDataChanged();
		ui.Main.ShowCommand.Execute(Page.Review);
		ui.Pump();
		ReviewViewModel review = ui.Main.Review;
		QualityMonitor quality = ui.Services.Quality;
		Assert.True(quality.IsCurrent);
		// Only a run of the checks makes this list, so the same one means that none ran.
		IReadOnlyList<QaNotChecked> run = quality.Latest.NotChecked;
		int open = review.OpenFindingCount;

		QaFindingViewModel finding = review.Groups.Single(g => g.Rule.Id == QaRuleIds.DuplicateAddress).Findings[1];
		Task dismissing = review.DismissFindingCommand.ExecuteAsync(finding);
		ui.Pump();
		DismissFindingSheetViewModel sheet = Assert.IsType<DismissFindingSheetViewModel>(ui.Main.Sheets.Current);
		sheet.Reason = "Three units";
		sheet.DismissCommand.Execute(null);
		await dismissing;
		Assert.Equal(open - 3, review.OpenFindingCount);
		Assert.Same(run, quality.Latest.NotChecked);
		Assert.Equal(Describe(QualityMonitor.Check(ui.Store, ui.Services.Scope)), Describe(quality.Latest));
		quality.Tick();
		Assert.True(quality.IsCurrent);

		review.ShowDismissed = true;
		QaFindingViewModel aside = review.Groups.Single(g => g.Rule.Id == QaRuleIds.DuplicateAddress).Findings[0];
		review.BringBackCommand.Execute(aside);
		Assert.Equal(open, review.OpenFindingCount);
		Assert.Same(run, quality.Latest.NotChecked);
		Assert.Equal(Describe(QualityMonitor.Check(ui.Store, ui.Services.Scope)), Describe(quality.Latest));
		quality.Tick();
		Assert.True(quality.IsCurrent);
	}

	[AvaloniaTheory]
	[InlineData("elsewhere before")]
	[InlineData("here meanwhile")]
	public async Task ADismissal_DoesNotKeepAResultThatAnotherSaveMadeStale(string save)
	{
		using UiSession ui = new UiSession();
		Guid id = SampleCases.RanchFlood(ui.Store).Assessment.AssessmentID;
		ui.Services.RaiseDataChanged();
		await ui.Main.Review.ReloadAsync();
		ui.Pump();
		QualityMonitor quality = ui.Services.Quality;
		Assert.True(quality.IsCurrent);

		if (save == "elsewhere before")
		{
			// Leaves no row version, so this copy's own save would hide it from the next look.
			ui.Services.Changes.PollNow();
			new SdeStore(SdeDatabase.Open(ui.Store.Database.FilePath)).SetSetting("Elsewhere", "1");
		}
		quality.WriteDismissal(() =>
		{
			ui.Store.DismissQaFinding(QaRuleIds.MissingPhotos, id, "", "On the county drive");
			if (save == "here meanwhile")
			{
				ui.Store.SetSetting("Here", "1");
			}
		});
		Assert.False(quality.IsCurrent);
	}
}
