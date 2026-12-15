using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Edit, Activity: the list of batches, what a batch changed, and Revert.</summary>
public class ActivityUiTests
{
	[AvaloniaFact]
	public async Task Revert_AfterUnlockingTheRemainingAssessment_FinishesTheBatch()
	{
		using UiSession ui = new UiSession();
		Guid[] ids = { SampleCases.RanchFlood(ui.Store).Assessment.AssessmentID, SampleCases.RanchFlood(ui.Store).Assessment.AssessmentID };
		BulkResult edit = ui.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, SaveContext.Batch(SaveVia.BulkEdit));
		ui.Store.SetStatus(ids[1], AssessmentStatus.Final);
		ui.Main.ShowActivityCommand.Execute(null);
		ui.Pump();
		ActivitySheetViewModel sheet = Assert.IsType<ActivitySheetViewModel>(ui.Main.Sheets.Current);
		sheet.Selected = sheet.Batches.Single(b => b.Batch.BatchId == edit.BatchId);
		ui.Dialogs.Answers.Enqueue(true);
		await sheet.RevertCommand.ExecuteAsync(null);
		Assert.Contains("Final", sheet.ResultText);
		Assert.True(sheet.RevertCommand.CanExecute(null));

		ui.Store.SetStatus(ids[1], AssessmentStatus.Reviewed, "Finish the undo");
		ui.Dialogs.Answers.Enqueue(true);
		await sheet.RevertCommand.ExecuteAsync(null);
		Assert.Equal("Put back 1.", sheet.ResultText);
		Assert.Equal("Reverted", sheet.Selected.Status);
		Assert.False(sheet.RevertCommand.CanExecute(null));
		Assert.All(ids, id => Assert.Equal("Inspector A", ui.Store.LoadAssessment(id).Assessment.InspectorName));
	}

	[AvaloniaFact]
	public async Task Activity_ListsABulkEdit_ShowsItsChanges_AndRevertsItAfterConfirming()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		// Two of Inspector A's, picked by name: rows saved in the same second may come in either order.
		List<Guid> ids = ui.Main.Structures.Rows.Where(r => r.Summary.InspectorName == SampleDatabase.Inspector).Take(2).Select(r => r.AssessmentID!.Value).ToList();
		BulkResult edit = ui.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, SaveContext.Batch(SaveVia.BulkEdit, "Set inspector"));

		ui.Main.ShowActivityCommand.Execute(null);
		ui.Pump();
		ActivitySheetViewModel sheet = Assert.IsType<ActivitySheetViewModel>(ui.Main.Sheets.Current);
		BatchRowViewModel row = sheet.Batches.First(b => b.Batch.BatchId == edit.BatchId);
		Assert.Equal("Bulk edit", row.Kind);
		Assert.Contains("2 assessments", row.Detail);
		sheet.Selected = row;
		Assert.Equal(2, sheet.Changes.Count(c => c.Contains("Inspector A to Team B")));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		Assert.True(sheet.RevertCommand.CanExecute(null));

		ui.Dialogs.Answers.Enqueue(false);
		await sheet.RevertCommand.ExecuteAsync(null);
		Assert.Equal("Team B", ui.Store.LoadAssessment(ids[0]).Assessment.InspectorName);

		ui.Dialogs.Answers.Enqueue(true);
		await sheet.RevertCommand.ExecuteAsync(null);
		Assert.Equal("Put back 2.", sheet.ResultText);
		Assert.NotEqual("Team B", ui.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.True(sheet.Batches.First(b => b.Batch.BatchId == edit.BatchId).Batch.Reverted);
		Assert.False(sheet.RevertCommand.CanExecute(null));
		Assert.Equal("This was put back.", sheet.Note);
	}
}
