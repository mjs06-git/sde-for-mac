using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.App.Tests;

public class DatabaseTransitionTests
{
	[AvaloniaTheory]
	[InlineData("open")]
	[InlineData("move")]
	[InlineData("restore")]
	public async Task UnwritableSettings_StillFinishTheSwitchAndWarnAboutRestart(string action)
	{
		using UiSession ui = new UiSession();
		string original = Path.Combine(ui.Folder, "original.sqlite");
		ui.Services.Open(original);
		await ui.Services.OpeningBackup;
		SdeStore source = ui.Store;
		ChangeWatcher watcher = ui.Services.Watcher;
		BackupInfo backup = ui.Services.Backups.BackUp("before editing");
		AssessmentFileHelper.OpenRanch(ui);
		string target = action == "restore" ? original : Path.Combine(ui.Folder, "new", "target.sqlite");
		string block = Directory.CreateDirectory(Path.Combine(ui.Folder, "app-settings.json.tmp")).FullName;
		try
		{
			Assert.True(action switch
			{
				"open" => ui.Services.Open(target),
				"move" => await ui.Services.MoveOrCopyDatabaseAsync(target, move: true),
				_ => ui.Services.RestoreBackup(backup),
			});
			await ui.Services.OpeningBackup;
			Assert.NotSame(source, ui.Store);
			Assert.Equal(target, ui.Store.Database.FilePath);
			Assert.Equal(action != "move", File.Exists(original));
			Assert.True(File.Exists(target));
			Assert.Null(ui.Main.Editor);
			Assert.Same(ui.Main.Structures, ui.Main.CurrentPage);
			Assert.NotSame(watcher, ui.Services.Watcher);
			Assert.Equal(action == "move" ? (1, 1) : (0, 0), ui.Store.Counts());
			SampleCases.RanchFlood(new SdeStore(SdeDatabase.Open(target)));
			Assert.True(ui.Services.Watcher.Poll()?.Any);
			Assert.Equal(target, ui.Services.Settings.DatabasePath);
			Assert.Equal(original, AppSettings.Load().DatabasePath);
			Assert.Contains(ui.Dialogs.Notifications, n => n.Contains(target) && n.Contains("next time"));
		}
		finally
		{
			Directory.Delete(block);
		}
	}

	[AvaloniaTheory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task MoveOrCopy_RefusesWhileAJobRuns(bool move)
	{
		using UiSession ui = new UiSession();
		SdeStore source = ui.Store;
		ChangeWatcher watcher = ui.Services.Watcher;
		string destination = Path.Combine(ui.Folder, "destination", "event.sqlite");
		using ManualResetEventSlim release = new ManualResetEventSlim();
		Task<JobOutcome<bool>> running = ui.Services.Jobs.RunAsync("Working", (_, _) => release.Wait(TimeSpan.FromSeconds(10)));

		Task<bool> switching = ui.Services.MoveOrCopyDatabaseAsync(destination, move);
		bool watcherStayed = ReferenceEquals(watcher, ui.Services.Watcher);
		release.Set();
		Assert.True((await running).Value);
		Assert.False(await switching);
		Assert.True(watcherStayed);
		Assert.Same(source, ui.Store);
		Assert.False(File.Exists(destination));
	}

	[AvaloniaTheory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task MoveOrCopy_RejectsAnotherJobUntilTheNewDatabaseIsOpen(bool move)
	{
		using UiSession ui = new UiSession();
		string destination = Path.Combine(ui.Folder, "destination", "event.sqlite");
		Task<JobOutcome<string>> competing = null;
		ui.Services.Jobs.Finished.CollectionChanged += (_, _) =>
		{
			if (competing == null && ui.Services.Jobs.Finished[0].Title.EndsWith("the database", StringComparison.Ordinal))
			{
				competing = ui.Services.Jobs.RunAsync("Reading", (_, _) => ui.Store.Database.FilePath);
			}
		};

		Assert.True(await ui.Services.MoveOrCopyDatabaseAsync(destination, move));
		await ui.Services.OpeningBackup;
		Assert.NotNull(competing);
		Assert.Equal(JobOutcomeKind.Stopped, (await competing).Kind);
		Assert.Equal(destination, ui.Store.Database.FilePath);
		Assert.Equal(destination, (await ui.Services.Jobs.RunAsync("Reading again", (_, _) => ui.Store.Database.FilePath)).Value);
	}

	[AvaloniaFact]
	public async Task MoveDatabase_SavesTheEditorBeforeMoving()
	{
		using UiSession ui = new UiSession();
		AssessmentFileHelper.OpenRanch(ui);
		AssessmentEditorViewModel editor = ui.Main.Editor;
		editor.Elements.Single(e => e.Name == "HVAC").UserDamage = 0;
		Assert.True(editor.IsDirty);
		string destination = Path.Combine(ui.Folder, "moved", "event.sqlite");
		ui.Dialogs.Answers.Enqueue(destination);
		ui.Dialogs.Answers.Enqueue(true);

		await ui.Main.Settings.MoveDatabaseCommand.ExecuteAsync(null);
		await ui.Services.OpeningBackup;

		Assert.Equal(destination, ui.Store.Database.FilePath);
		Assert.Null(ui.Main.Editor);
		Assert.Equal(0, ui.Store.LoadAssessment(editor.Assessment.AssessmentID)
			.ElementPercentages.Single(e => e.ElementName == "HVAC").UserDamage);
	}

	[AvaloniaFact]
	public async Task MoveDatabase_LeavesTheEditorOpenWhenItCannotSave()
	{
		using UiSession ui = new UiSession();
		AssessmentFileHelper.OpenRanch(ui);
		AssessmentEditorViewModel editor = ui.Main.Editor;
		SdeStore source = ui.Store;
		editor.Elements.Single(e => e.Name == "HVAC").UserDamage = 0;
		ui.Store.SetStatus(editor.Assessment.AssessmentID, AssessmentStatus.Final);
		string destination = Path.Combine(ui.Folder, "destination", "event.sqlite");

		Assert.False(await ui.Services.MoveOrCopyDatabaseAsync(destination, move: true));
		Assert.Same(source, ui.Store);
		Assert.Same(editor, ui.Main.Editor);
		Assert.True(editor.IsDirty);
		Assert.False(File.Exists(destination));
		Assert.NotNull(ui.Services.Watcher);
	}

	[AvaloniaFact]
	public async Task DropDatabase_RefusesBeforeAskingWhenAJobIsRunning()
	{
		using UiSession ui = new UiSession();
		using TempDatabase target = new TempDatabase();
		using ManualResetEventSlim release = new ManualResetEventSlim();
		Task<JobOutcome<bool>> running = ui.Services.Jobs.RunAsync("Working", (_, _) => release.Wait(TimeSpan.FromSeconds(10)));
		try
		{
			await ui.Main.OpenExternalAsync(target.Database.FilePath);
			Assert.Empty(ui.Dialogs.Confirmations);
			Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("A Task Is Still Running", StringComparison.Ordinal));
		}
		finally
		{
			release.Set();
			await running;
		}
	}

	[AvaloniaTheory]
	[InlineData("Open Recent")]
	[InlineData("New Database")]
	[InlineData("Open Work Package")]
	[InlineData("Open Sample")]
	[InlineData("Drop Database")]
	public async Task Switching_RefusesWhenAJobStartedDuringTheDialog(string action)
	{
		using UiSession ui = new UiSession();
		using TempDatabase target = new TempDatabase();
		SdeStore source = ui.Store;
		TaskCompletionSource<string> save = new TaskCompletionSource<string>();
		TaskCompletionSource<IReadOnlyList<string>> pick = new TaskCompletionSource<IReadOnlyList<string>>();
		TaskCompletionSource<bool> confirm = new TaskCompletionSource<bool>();
		ui.Services.SampleFolder = Path.Combine(ui.Folder, SampleDatabase.FolderName);
		string destination = target.Database.FilePath;
		using MacHeartbeat other = new MacHeartbeat(destination, "Pat", "4.0", "TEST-REMOTE-MAC", "Other Mac");
		other.Beat();
		ui.Dialogs.Answers.Enqueue(action switch
		{
			"New Database" => save.Task,
			"Open Work Package" => pick.Task,
			_ => confirm.Task,
		});

		Task switching = action switch
		{
			"Open Recent" => ui.Main.Settings.OpenRecentCommand.ExecuteAsync(destination),
			"New Database" => ui.Main.Settings.NewDatabaseCommand.ExecuteAsync(null),
			"Open Work Package" => ui.Main.OpenWorkPackageCommand.ExecuteAsync(null),
			"Open Sample" => ui.Main.OpenSampleDatabase(),
			"Drop Database" => ui.Main.OpenExternalAsync(destination),
			_ => throw new ArgumentException(nameof(action)),
		};
		Assert.False(switching.IsCompleted);
		using ManualResetEventSlim release = new ManualResetEventSlim();
		Task<JobOutcome<bool>> running = ui.Services.Jobs.RunAsync("Working", (_, _) => release.Wait(TimeSpan.FromSeconds(10)));
		string newPath = Path.Combine(ui.Folder, "new.sqlite");
		save.SetResult(newPath);
		pick.SetResult(new[] { Path.Combine(ui.Folder, "not-unpacked.sdework") });
		confirm.SetResult(true);
		try
		{
			await switching;
			Assert.Same(source, ui.Store);
			Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("A Task Is Still Running", StringComparison.Ordinal));
			Assert.False(File.Exists(newPath));
			Assert.False(Directory.Exists(ui.Services.SampleFolder));
			Assert.Empty(ui.Services.Errors.Shown);
		}
		finally
		{
			release.Set();
			await running;
			await ui.Services.OpeningBackup;
		}
	}

}
