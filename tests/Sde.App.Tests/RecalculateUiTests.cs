using Avalonia.Headless.XUnit;
using Dapper;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Summary, then Recalculate…, and the Final snapshot in the History sheet.</summary>
public class RecalculateUiTests
{
	[AvaloniaFact]
	public async Task Recalculate_ListsWhatWouldChange_AndApplySavesOnlyThose()
	{
		using UiSession ui = new UiSession();
		AssessmentFile ranch = SampleCases.RanchFlood(ui.Store);
		Guid id = ranch.Assessment.AssessmentID;
		ui.Store.Database.InTransaction((c, tx) => c.Execute("UPDATE Assessment SET PercentDamage = 12.3, DamageMessage = @m WHERE AssessmentID = @id",
			new { id = id.ToString("D"), m = Determinations.NotSubstantialMessage }, tx));
		RecalculateSheetViewModel sheet = new RecalculateSheetViewModel(ui.Services, new[] { id });

		await sheet.PreviewAsync();
		RecalculateRow row = Assert.Single(sheet.Rows);
		Assert.Equal("123 River Street", row.Address);
		Assert.Equal("12.3% Not substantial → 75.0% Substantial", row.Change);
		Assert.StartsWith("1 assessment of 1 would change", sheet.ResultText.Replace("1 assessments", "1 assessment"));
		Assert.Equal(12.3m, ui.Store.LoadAssessment(id).Assessment.PercentDamage);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		sheet.ApplyCommand.Execute(null);
		Assert.Equal(75.0m, ui.Store.LoadAssessment(id).Assessment.PercentDamage);
		Assert.Empty(sheet.Rows);
		Assert.StartsWith("Recalculated 1 assessment.", sheet.ResultText);
	}

	[AvaloniaFact]
	public async Task Recalculate_ClassesBeforeAndAfter_ByTheDatabasesThreshold()
	{
		using UiSession ui = new UiSession();
		AssessmentFile ranch = SampleCases.RanchFlood(ui.Store);
		Guid id = ranch.Assessment.AssessmentID;
		ui.Store.Database.InTransaction((c, tx) => c.Execute("UPDATE Assessment SET PercentDamage = 47.0, DamageMessage = @m WHERE AssessmentID = @id",
			new { id = id.ToString("D"), m = Determinations.NotSubstantialMessage }, tx));
		ui.Store.SetMethods(new MethodsSettings { SubstantialPercent = 45m, ClosePercent = 35m });
		RecalculateSheetViewModel sheet = new RecalculateSheetViewModel(ui.Services, new[] { id });

		await sheet.PreviewAsync();

		// At the NFIP's 50% this would read "47.0% Close → 75.0% Substantial".
		Assert.Equal("47.0% Substantial → 75.0% Substantial", Assert.Single(sheet.Rows).Change);
		Assert.Contains("this database's 45% threshold", sheet.ResultText);
	}

	[AvaloniaFact]
	public void History_OffersSaveSnapshotAs_OnlyAfterTheAssessmentWasMadeFinal()
	{
		using UiSession ui = new UiSession();
		AssessmentFile ranch = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(ranch.Assessment.AssessmentID);
		ui.Main.Editor.ShowHistoryCommand.Execute(null);
		ui.Pump();
		Assert.False(Assert.IsType<HistorySheetViewModel>(ui.Main.Sheets.Current).HasSnapshot);
		ui.Main.Sheets.Current.CancelCommand.Execute(null);

		ui.Store.SetStatus(ranch.Assessment.AssessmentID, AssessmentStatus.Final);
		ui.Main.Editor.ShowHistoryCommand.Execute(null);
		ui.Pump();
		HistorySheetViewModel history = Assert.IsType<HistorySheetViewModel>(ui.Main.Sheets.Current);
		Assert.True(history.HasSnapshot);
		Assert.Contains(history.Rows, r => r.What == SdeStore.FinalSnapshotEvent);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
	}
}
