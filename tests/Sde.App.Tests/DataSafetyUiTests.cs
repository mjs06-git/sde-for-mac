using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Recently deleted, undo, statuses with locks and history, and restoring a backup, through the app.</summary>
public class DataSafetyUiTests
{
	private static AssessmentEditorViewModel OpenRanch(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	private static TextFieldViewModel Text(AssessmentEditorViewModel e, string member) =>
		e.Sections.SelectMany(s => s.AllFields).OfType<TextFieldViewModel>().First(f => f.Member == member);

	[AvaloniaFact]
	public void Delete_MovesToRecentlyDeleted_AndRestoreBringsItBack()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		e.DeleteAssessmentCommand.Execute(null);
		ui.Pump();
		Assert.Empty(ui.Main.Structures.Rows);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Moved to Recently Deleted"));

		ui.Main.ShowCommand.Execute(ViewModels.Page.Trash);
		ui.Pump();
		DeletedItemViewModel item = Assert.Single(ui.Main.Trash.Items);
		Assert.Equal("Structure", item.Kind);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("52-recently-deleted");

		ui.Main.Trash.RestoreCommand.Execute(item);
		Assert.Empty(ui.Main.Trash.Items);
		ui.Main.ShowCommand.Execute(ViewModels.Page.Structures);
		Assert.Single(ui.Main.Structures.Rows);
	}

	/// <summary>Settings, Backups chooses how many backups this Mac keeps and how long this database keeps deleted items.</summary>
	[AvaloniaFact]
	public void SettingsBackups_ChoosesBackupsToKeep_AndHowLongDeletedItemsStay()
	{
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Store.TrashProperty(f.Property.PropertyID);
		ui.Main.ShowCommand.Execute(ViewModels.Page.Settings);
		ui.Main.Settings.Show(SettingsCategory.Backups);
		ui.Pump();
		ComboBox backups = ui.Window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "BackupsToKeepChoice");
		ComboBox trash = ui.Window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "TrashDaysChoice");
		Assert.True(backups.IsEffectivelyVisible);
		Assert.Equal("14 backups", backups.SelectedItem?.ToString());
		Assert.Equal("30 days", trash.SelectedItem?.ToString());
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		try
		{
			backups.SelectedItem = ui.Main.Settings.BackupCountChoices.Single(c => c.Id == 30);
			ui.Pump();
			Assert.Equal(30, AppSettings.Load().BackupsToKeep);

			trash.SelectedItem = ui.Main.Settings.TrashDaysChoices.Single(c => c.Id == 90);
			ui.Pump();
			Assert.Equal(90, ui.Store.GetTrashKeepDays());
			ui.Main.ShowCommand.Execute(ViewModels.Page.Trash);
			ui.Pump();
			Assert.Contains("90 days", ui.Main.Trash.Intro);
			Assert.Equal("Removed for good in 90 days", Assert.Single(ui.Main.Trash.Items).DaysLeft);
		}
		finally
		{
			ui.Services.SetBackupsToKeep(Sde.Data.BackupService.DefaultKeep);
		}
	}

	[AvaloniaFact]
	public void Undo_PutsBackTheLastBurstOfEdits_AndRedoReappliesIt()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Guid id = e.Assessment.AssessmentID;
		Text(e, nameof(AssessmentRecord.InspectorName)).Text = "Lee";
		Text(e, nameof(AssessmentRecord.InspectorPhoneNumber)).Text = "555-0100";
		e.Save();
		Assert.True(e.CanUndo);

		ui.Main.UndoCommand.Execute(null);
		ui.Pump();
		AssessmentFile stored = ui.Store.LoadAssessment(id);
		Assert.Equal("Inspector A", stored.Assessment.InspectorName);
		Assert.Null(stored.Assessment.InspectorPhoneNumber);
		Assert.Equal("Inspector A", ui.Main.Editor.Assessment.InspectorName);
		Assert.True(ui.Main.Editor.CanRedo);
		Assert.Contains(ui.Store.GetHistory(id), h => h.Via == SaveVia.Undo);

		ui.Main.RedoCommand.Execute(null);
		ui.Pump();
		Assert.Equal("Lee", ui.Store.LoadAssessment(id).Assessment.InspectorName);
		Assert.Equal("Lee", ui.Main.Editor.Assessment.InspectorName);
	}

	[AvaloniaFact]
	public void Undo_PutsBackTheSquareFootageShapes_AndRedoReappliesThem()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Guid id = e.Assessment.AssessmentID;
		Guid property = e.Property.PropertyID;
		decimal? before = e.SquareFootage;
		Assert.NotNull(before);

		foreach (ShapeViewModel s in e.Shapes.ToList())
		{
			s.RemoveCommand.Execute(null);
		}
		e.AddShapeCommand.Execute("c");
		e.Shapes.Single().Total = 900;
		e.Save();
		Assert.Equal(900m, ui.Store.GetProperty(property).SquareFootage);

		ui.Main.UndoCommand.Execute(null);
		ui.Pump();
		Assert.Equal(before, ui.Store.GetProperty(property).SquareFootage);
		Assert.Equal(before, ui.Store.GetShapes(property).Sum(s => s.TotalSqFt));   // the typed-in total the editor showed
		Assert.Equal(before, ui.Main.Editor.SquareFootage);
		Assert.Contains(ui.Store.GetHistory(id), h => h.Via == SaveVia.Undo);

		ui.Main.RedoCommand.Execute(null);
		ui.Pump();
		Assert.Equal(900m, ui.Store.GetProperty(property).SquareFootage);
		Assert.Equal(900m, Assert.Single(ui.Store.GetShapes(property)).TotalSqFt);
		Assert.Equal(900m, ui.Main.Editor.SquareFootage);
	}

	[AvaloniaFact]
	public void Undo_OfAnotherEdit_LeavesTheShapesAlone()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		Guid property = e.Property.PropertyID;
		Text(e, nameof(AssessmentRecord.InspectorName)).Text = "Lee";
		e.Save();
		List<int?> ids = ui.Store.GetShapes(property).Select(s => s.ShapeID).ToList();

		ui.Main.UndoCommand.Execute(null);
		ui.Pump();
		Assert.Equal("Inspector A", ui.Store.LoadAssessment(e.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.Equal(ids, ui.Store.GetShapes(property).Select(s => s.ShapeID).ToList());   // not rewritten
	}

	[AvaloniaFact]
	public async Task Final_LocksTheEditor_ReopeningNeedsAReason_AndHistoryShowsIt()
	{
		using UiSession ui = new UiSession();
		ui.Services.SetYourName("Reviewer B");
		AssessmentEditorViewModel e = OpenRanch(ui);
		await e.SetStatusCommand.ExecuteAsync("Final");
		ui.Pump();
		Assert.True(e.IsLocked);
		Assert.Equal("Final", e.StatusLabel);
		Assert.Contains("Reopen it", e.LockText);
		ContentControl step = ui.Window.GetVisualDescendants().OfType<ContentControl>().First(c => c is not ListBoxItem && c.Content is SectionViewModel);
		Assert.False(step.IsEnabled);
		ui.Snapshot("53-editor-final");

		Task reopen = e.SetStatusCommand.ExecuteAsync("Reviewed");
		ui.Pump();
		ReopenSheetViewModel sheet = Assert.IsType<ReopenSheetViewModel>(ui.Main.Sheets.Current);
		Assert.False(sheet.ReopenCommand.CanExecute(null));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		sheet.Reason = "Owner sent a contractor's estimate";
		sheet.ReopenCommand.Execute(null);
		await reopen;
		Assert.False(e.IsLocked);
		Assert.Equal("Reviewed", e.StatusLabel);

		e.ShowHistoryCommand.Execute(null);
		ui.Pump();
		HistorySheetViewModel history = Assert.IsType<HistorySheetViewModel>(ui.Main.Sheets.Current);
		Assert.Contains(history.Rows, r => r.What == "Reopened: Owner sent a contractor's estimate" && r.Who == "Reviewer B");
		Assert.Contains(history.Rows, r => r.What == "Status: Final");
		Assert.Contains(history.Rows, r => r.What == SdeStore.CreatedEvent);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("54-editor-history");
	}

	[AvaloniaFact]
	public async Task RemovedPhoto_CanBeRestored()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel e = OpenRanch(ui);
		string png = Path.Combine(ui.Folder, "front.png");
		File.WriteAllBytes(png, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
		await e.AddPhotosAsync(new[] { png });
		e.Save();
		PhotoViewModel photo = Assert.Single(e.Photos);
		photo.RemoveCommand.Execute(null);
		e.Save();
		Assert.True(File.Exists(photo.Path));
		Assert.Empty(ui.Store.LoadAssessment(e.Assessment.AssessmentID).Attachments);

		ui.Main.ShowCommand.Execute(ViewModels.Page.Trash);
		DeletedItemViewModel item = Assert.Single(ui.Main.Trash.Items);
		Assert.Equal("Photo", item.Kind);
		ui.Main.Trash.RestoreCommand.Execute(item);
		Assert.Single(ui.Store.LoadAssessment(e.Assessment.AssessmentID).Attachments);
	}

	[AvaloniaFact]
	public async Task RestoreBackup_FromTheFileMenu()
	{
		using UiSession ui = new UiSession();
		string path = Path.Combine(ui.Folder, "event.sqlite");
		ui.Services.Open(path);            // a database opened normally gets automatic backups
		await ui.Services.OpeningBackup;
		SampleCases.RanchFlood(ui.Store);
		ui.Services.RaiseDataChanged();

		ui.Main.RestoreBackupCommand.Execute(null);
		ui.Pump();
		RestoreBackupSheetViewModel sheet = Assert.IsType<RestoreBackupSheetViewModel>(ui.Main.Sheets.Current);
		BackupRowViewModel row = Assert.Single(sheet.Backups);
		Assert.Contains("0 structures", row.Detail);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("55-restore-backup");

		await sheet.RestoreCommand.ExecuteAsync(null);
		ui.Pump();
		Assert.Equal((0, 0), ui.Store.Counts());
		Assert.Empty(ui.Main.Structures.Rows);
		Assert.Contains(ui.Services.Backups.List(withCounts: true), b => b.Reason == "before restore" && b.Structures == 1);
	}

	[AvaloniaFact]
	public async Task RestoreBackup_WhileATaskIsRunning_LeavesTheDatabaseAsItIs()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		Sde.Data.BackupInfo empty = ui.Services.Backups.BackUp("empty");
		SampleCases.RanchFlood(ui.Store);
		ManualResetEventSlim release = new ManualResetEventSlim();
		TaskCompletionSource started = new TaskCompletionSource();
		Task<JobOutcome<int>> running = ui.Services.Jobs.RunAsync("Importing structures", (p, ct) =>
		{
			started.SetResult();
			release.Wait(TimeSpan.FromSeconds(10));
			return 1;
		});
		await started.Task;

		Assert.False(ui.Services.RestoreBackup(empty));
		Assert.Equal(1, ui.Store.Counts().Item1);
		Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("Wait for \"Importing structures\" to finish, or stop it"));
		Assert.DoesNotContain(ui.Services.Backups.List(), b => b.Reason == "before restore");

		release.Set();
		Assert.True((await running).Completed);
		Assert.True(ui.Services.RestoreBackup(empty));
		Assert.Equal(0, ui.Store.Counts().Item1);
	}

	[AvaloniaFact]
	public async Task RestoringABackup_KeepsTheAiEditsSwitchAsItIs()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		Sde.Mcp.AiAssistantSettings.SetAllowEdits(ui.Store, true);
		Sde.Data.BackupInfo before = ui.Services.Backups.BackUp("before AI edits");
		// Turned off after the backup was made: restoring it doesn't turn AI edits back on.
		Sde.Mcp.AiAssistantSettings.SetAllowEdits(ui.Store, false);

		ui.Services.RestoreBackup(before);

		Assert.False(Sde.Mcp.AiAssistantSettings.AllowEdits(ui.Store));
	}

	[AvaloniaFact]
	public async Task MoveTheDatabase_TakesItsPhotos_AndOpensItThere()
	{
		if (OperatingSystem.IsWindows())
		{
			return;
		}
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		SampleCases.RanchFlood(ui.Store);
		string old = ui.Store.Database.FilePath;
		string target = Path.Combine(ui.Folder, "shared drive", "event.sqlite");
		ui.Dialogs.Answers.Enqueue(target);
		ui.Dialogs.Answers.Enqueue(true);

		await ui.Main.Settings.MoveDatabaseCommand.ExecuteAsync(null);
		ui.Pump();

		Assert.Equal(target, ui.Store.Database.FilePath);
		Assert.False(File.Exists(old));
		Assert.Equal((1, 1), ui.Store.Counts());
		Assert.Equal(target, ui.Services.Settings.DatabasePath);
		Assert.DoesNotContain(old, ui.Services.RecentDatabases());
	}

	/// <summary>Settings, Backups: choosing and removing a second folder, its status line, and the Restore sheet listing both folders.</summary>
	[AvaloniaFact]
	public async Task SecondBackupFolder_IsChosenInSettings_ShowsHowCopyingIsGoing_AndBothFoldersAreListedForRestore()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		SampleCases.RanchFlood(ui.Store);
		string second = Path.Combine(ui.Folder, "External disk");
		Directory.CreateDirectory(second);
		ui.Main.ShowCommand.Execute(ViewModels.Page.Settings);
		ui.Main.Settings.Show(SettingsCategory.Backups);
		ui.Pump();
		Assert.False(ui.Main.Settings.HasSecondBackupFolder);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		try
		{
			ui.Dialogs.Answers.Enqueue(second);
			await ui.Main.Settings.ChooseSecondBackupFolderCommand.ExecuteAsync(null);
			Assert.Equal(second, AppSettings.Load().SecondBackupFolder);
			Assert.Equal("Nothing copied yet", ui.Main.Settings.SecondBackupStatus);

			ui.Services.Backups.BackUp("test");
			Assert.StartsWith("Last copied ", ui.Main.Settings.SecondBackupStatus);

			ui.Main.RestoreBackupCommand.Execute(null);
			ui.Pump();
			RestoreBackupSheetViewModel sheet = Assert.IsType<RestoreBackupSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Contains(sheet.Backups, r => r.Detail.Contains("in the second folder"));
			Assert.Contains(sheet.Backups, r => r.Detail.Contains("in the backups folder"));

			Directory.Delete(second, recursive: true);
			ui.Services.Backups.BackUp("test");
			Assert.StartsWith("Not available since ", ui.Main.Settings.SecondBackupStatus);

			ui.Main.Settings.RemoveSecondBackupFolderCommand.Execute(null);
			Assert.False(ui.Main.Settings.HasSecondBackupFolder);
			Assert.Null(AppSettings.Load().SecondBackupFolder);
		}
		finally
		{
			ui.Services.SetSecondBackupFolder(null);
		}
	}

	[AvaloniaTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void SecondCopy_RejectsOldFolderAndOutOfOrderCompletions(bool oldSuccess)
	{
		using UiSession ui = new UiSession();
		AppServices app = ui.Services;
		app.Open(Path.Combine(ui.Folder, "source.sqlite"));
		app.OpeningBackup.GetAwaiter().GetResult();
		string first = Directory.CreateDirectory(Path.Combine(ui.Folder, "First")).FullName;
		string next = Directory.CreateDirectory(Path.Combine(ui.Folder, "Next")).FullName;
		app.SetSecondBackupFolder(first);
		BackupService old = app.Backups;
		string id = ui.Store.Database.DatabaseId.ToString();
		old.SecondCopied(true);
		Assert.NotNull(app.Settings.SecondBackups[id].LastCopied);
		Post(old);
		app.SetSecondBackupFolder(next);
		Assert.Equal("Nothing copied yet", ui.Main.Settings.SecondBackupStatus);
		Post(app.Backups);
		app.Backups.SecondCopied(!oldSuccess);
		ui.Pump();
		AssertCurrent();

		// The old registration stays invalid even after choosing its folder again.
		app.SetSecondBackupFolder(first);
		old.SecondCopied(oldSuccess);
		Assert.Empty(app.Settings.SecondBackups);
		app.Backups.SecondCopied(!oldSuccess);
		AssertCurrent();

		BackupService source = app.Backups;
		string copy = Path.Combine(ui.Folder, "copy", "new-name.sqlite");
		DatabaseFiles.Copy(ui.Store.Database, copy);
		app.Open(copy);
		app.OpeningBackup.GetAwaiter().GetResult();
		ui.Pump();
		Assert.Equal(id, ui.Store.Database.DatabaseId.ToString());
		app.Settings.SecondBackups.Clear();
		app.Backups.SecondCopied(!oldSuccess);
		Post(source);
		ui.Pump();
		AssertCurrent();

		void Post(BackupService service)
		{
			Thread worker = new Thread(() => service.SecondCopied(oldSuccess));
			worker.Start();
			worker.Join();
		}

		void AssertCurrent()
		{
			SecondBackupState state = app.Settings.SecondBackups[id];
			Assert.Equal(app.Backups.Second.BackupsFolder, state.Destination);
			Assert.Equal(!oldSuccess, state.LastCopied.HasValue);
			Assert.Equal(oldSuccess, state.UnavailableSince.HasValue);
		}
	}

	[AvaloniaFact]
	public void BackupRecheck_WarnsAboutDamageEvenWhenTheSettingsWriteFailsOnTheDispatcher()
	{
		using UiSession ui = new UiSession();
		AppServices app = ui.Services;
		app.Open(Path.Combine(ui.Folder, "check.sqlite"));
		app.OpeningBackup.GetAwaiter().GetResult();
		BackupInfo backup = Assert.Single(app.Backups.List());
		File.WriteAllText(Path.Combine(backup.Folder, "sde.sqlite"), "damaged");
		File.WriteAllLines(Path.Combine(backup.Folder, "checked.txt"), new[] { "2001-01-01T00:00:00", "ok" });
		string block = Directory.CreateDirectory(Path.Combine(ui.Folder, "app-settings.json.tmp")).FullName;
		try
		{
			Thread worker = new Thread(() => app.RunRecheck(app.Backups));
			worker.Start();
			worker.Join();
			ui.Pump();
			Assert.Contains("1 backup failed", app.Settings.LastBackupCheckResult);
			Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("A Backup Is Damaged"));
			Assert.Contains("Couldn't save app settings", File.ReadAllText(AppLog.TodayFile));
		}
		finally
		{
			Directory.Delete(block);
		}
	}

	[AvaloniaFact]
	public void BackupRecheck_BackgroundResultIsAppliedOnUiThread_AndIgnoredAfterSwitch()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "recheck.sqlite"));
		ui.Services.OpeningBackup.GetAwaiter().GetResult();
		Sde.Data.BackupService old = ui.Services.Backups;
		ui.Services.Settings.LastBackupCheck = null;
		Thread first = new Thread(() => ui.Services.RunRecheck(old));
		first.Start();
		first.Join();
		Assert.Null(ui.Services.Settings.LastBackupCheck);
		ui.Services.Open(Path.Combine(ui.Folder, "recheck-other.sqlite"));
		ui.Pump();
		Assert.Null(ui.Services.Settings.LastBackupCheck);
		Thread second = new Thread(() => ui.Services.RunRecheck(ui.Services.Backups));
		second.Start();
		second.Join();
		Assert.Null(ui.Services.Settings.LastBackupCheck);
		ui.Pump();
		Assert.NotNull(ui.Services.Settings.LastBackupCheck);
	}

	[AvaloniaFact]
	public async Task BackupRecheck_RemembersWhatItFound_ForSettings()
	{
		using UiSession ui = new UiSession();
		ui.Services.Open(Path.Combine(ui.Folder, "event.sqlite"));
		await ui.Services.OpeningBackup;
		ui.Services.RunRecheck(ui.Services.Backups);
		Assert.EndsWith("All backups checked out.", ui.Main.Settings.BackupCheckText);
		Assert.NotNull(AppSettings.Load().LastBackupCheck);
	}
}
