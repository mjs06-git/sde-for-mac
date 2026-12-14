using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Opening a database that another Mac has open asks first, and offers Open Anyway or Cancel.</summary>
public class OtherMacWarningTests
{
	[AvaloniaFact]
	public async Task OpeningADatabaseAnotherMacHasOpen_AsksFirst_AndCancelStops()
	{
		using UiSession ui = new UiSession();
		string path = ui.Store.Database.FilePath;
		Assert.True(await ui.Services.ConfirmOpenAsync(path));
		Assert.Empty(ui.Dialogs.Confirmations);

		using MacHeartbeat other = new MacHeartbeat(path, "Pat", "4.0", "OTHER-MAC", "Pat's Studio");
		other.Beat();
		ui.Dialogs.Answers.Enqueue(false);
		Assert.False(await ui.Services.ConfirmOpenAsync(path));
		Assert.Contains("Pat's Studio", ui.Dialogs.Confirmations.Single());
		Assert.Contains("lose or damage work", ui.Dialogs.Confirmations.Single());

		ui.Dialogs.Answers.Enqueue(true);
		Assert.True(await ui.Services.ConfirmOpenAsync(path));
	}

	[AvaloniaFact]
	public async Task OpeningAnotherDatabase_WhileATaskIsRunning_LeavesTheDatabaseAsItIs()
	{
		using UiSession ui = new UiSession();
		using TempDatabase other = new TempDatabase();
		string mine = ui.Store.Database.FilePath;
		ManualResetEventSlim release = new ManualResetEventSlim();
		TaskCompletionSource started = new TaskCompletionSource();
		Task<JobOutcome<int>> running = ui.Services.Jobs.RunAsync("Copying the database", (p, ct) =>
		{
			started.SetResult();
			release.Wait(TimeSpan.FromSeconds(10));
			return 1;
		});
		await started.Task;

		await ui.Main.Settings.OpenRecentCommand.ExecuteAsync(other.Store.Database.FilePath);
		Assert.Equal(mine, ui.Store.Database.FilePath);
		Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("Wait for \"Copying the database\" to finish, or stop it"));

		// The other ways to switch refuse the same way: the sample database, and back from it.
		ui.Services.SampleFolder = Path.Combine(ui.Folder, SampleDatabase.FolderName);
		ui.Dialogs.Answers.Enqueue(true);
		await ui.Main.OpenSampleDatabase();
		Assert.Equal(mine, ui.Store.Database.FilePath);
		ui.Dialogs.Answers.Clear();
		ui.Main.LeaveSampleDatabaseCommand.Execute(null);
		Assert.Equal(mine, ui.Store.Database.FilePath);
		Assert.Equal(3, ui.Dialogs.Notifications.Count(n => n.Contains("to finish, or stop it")));

		release.Set();
		Assert.True((await running).Completed);
		await ui.Main.Settings.OpenRecentCommand.ExecuteAsync(other.Store.Database.FilePath);
		Assert.Equal(other.Store.Database.FilePath, ui.Store.Database.FilePath);
	}

	[AvaloniaFact]
	public void Quitting_RemovesThisMacsMarker_SoAnotherMacIsNotWarned()
	{
		using UiSession ui = new UiSession();
		string path = ui.Store.Database.FilePath;
		string[] Markers() => Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".mac-*");
		Assert.Single(Markers());
		ui.Services.QuitCleanly();
		Assert.Empty(Markers());
	}
}
