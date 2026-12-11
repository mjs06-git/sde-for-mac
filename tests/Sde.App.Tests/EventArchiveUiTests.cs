using Avalonia.Headless.XUnit;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Event, Archive Event: the sheet, the move option (off by default) and the notice after the job.</summary>
public class EventArchiveUiTests
{
	private static (UiSession Ui, Guid River, Guid Mill, EventRecord Event) Session()
	{
		UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		Guid river = ui.Main.Structures.Rows.First(r => r.Address.StartsWith("123", StringComparison.Ordinal)).AssessmentID!.Value;
		Guid mill = ui.Main.Structures.Rows.First(r => r.Address.StartsWith("48", StringComparison.Ordinal)).AssessmentID!.Value;
		EventRecord e = ui.Store.SaveEvent(new EventRecord { Name = "September flood", DRNumber = "DR-0000" });
		ui.Store.SetEvent(new[] { river, mill }, e.EventID);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		return (ui, river, mill, e);
	}

	[AvaloniaFact]
	public async Task ArchiveEvent_SavesACopy_AndLeavesThisDatabaseAloneUnlessAsked()
	{
		(UiSession ui, Guid river, Guid mill, EventRecord e) = Session();
		using (ui)
		{
			Task archiving = ui.Main.ArchiveEventCommand.ExecuteAsync(null);
			ui.Pump();
			ArchiveEventSheetViewModel sheet = Assert.IsType<ArchiveEventSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Equal(e.EventID, sheet.Selected.Id);
			Assert.Contains("2 assessments", sheet.Selected.Label);
			Assert.False(sheet.MoveAfter);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
			string path = Path.Combine(ui.Folder, "archives", "September flood.sqlite");
			ui.Dialogs.Answers.Enqueue(path);
			sheet.ChooseCommand.Execute(null);
			await archiving;

			Assert.True(File.Exists(path));
			Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Event archived: ", StringComparison.Ordinal) && n.Contains("2 assessments", StringComparison.Ordinal));
			Assert.Empty(ui.Store.GetDeletedItems());
			Assert.NotNull(ui.Store.LoadAssessment(river));
		}
	}

	[AvaloniaFact]
	public async Task ArchiveEvent_WithTheBoxChecked_MovesTheAssessmentsAfterTheArchiveIsWritten()
	{
		(UiSession ui, Guid river, Guid mill, EventRecord e) = Session();
		using (ui)
		{
			Task archiving = ui.Main.ArchiveEventCommand.ExecuteAsync(null);
			ui.Pump();
			ArchiveEventSheetViewModel sheet = Assert.IsType<ArchiveEventSheetViewModel>(ui.Main.Sheets.Current);
			sheet.MoveAfter = true;
			string path = Path.Combine(ui.Folder, "archives", "September flood.sqlite");
			ui.Dialogs.Answers.Enqueue(path);
			sheet.ChooseCommand.Execute(null);
			await archiving;

			Assert.True(File.Exists(path));
			Assert.Equal(new[] { river, mill }.OrderBy(x => x), ui.Store.GetDeletedItems().Select(i => i.AssessmentID!.Value).OrderBy(x => x));
			Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("2 assessments moved to Recently Deleted", StringComparison.Ordinal));
		}
	}

	[AvaloniaFact]
	public async Task ArchiveEvent_CancelledAtTheFileDialog_DoesNothing()
	{
		(UiSession ui, _, _, _) = Session();
		using (ui)
		{
			Task archiving = ui.Main.ArchiveEventCommand.ExecuteAsync(null);
			ui.Pump();
			ArchiveEventSheetViewModel sheet = Assert.IsType<ArchiveEventSheetViewModel>(ui.Main.Sheets.Current);
			sheet.MoveAfter = true;
			sheet.ChooseCommand.Execute(null);   // no answer queued: the person cancels the save dialog
			await archiving;

			Assert.Empty(ui.Store.GetDeletedItems());
			Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.StartsWith("Event archived", StringComparison.Ordinal));
		}
	}
}
