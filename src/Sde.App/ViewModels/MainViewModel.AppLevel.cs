using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>
/// App-level additions: What's New (once after an update, and from Help and Settings, About), Help, then Check for
/// Updates (only when chosen), and files dropped anywhere on the window (<see cref="DropRouter"/>).
/// </summary>
public sealed partial class MainViewModel
{
	private DropRouter _drops;

	/// <summary>Sends files dropped on the window to the flow for their kind.</summary>
	public DropRouter Drops => _drops ??= new DropRouter(_app, this);

	/// <summary>Settings is made again for each database, so its About card's What's New button is connected each time.</summary>
	partial void OnSettingsChanged(SettingsViewModel value)
	{
		if (value != null)
		{
			value.ShowWhatsNew = () => _ = ShowWhatsNew();
		}
	}

	/// <summary>
	/// File, then Check Database: SQLite's integrity check on the open database, as a job. Says no problems were found, or
	/// lists the first few and offers the newest backup that passes its own check. Nothing is restored unless it is chosen.
	/// </summary>
	[RelayCommand]
	private async Task CheckDatabase()
	{
		Editor?.Save();
		SdeStore source = _app.Store;
		BackupService backups = _app.Backups;
		BackupService checker = backups ?? new BackupService(source.Database);
		JobOutcome<(List<string> Problems, BackupInfo Good)> result = await _app.Jobs.RunAsync("Checking the database", (progress, ct) =>
		{
			List<string> problems = checker.FindProblems();
			BackupInfo good = problems.Count == 0 ? null
				: backups?.List().FirstOrDefault(backups.CanRestore);
			return (problems, good);
		}, "Couldn't check the database", guideSection: "Checking the database");
		if (!result.Completed || !_app.CanSwitchDatabase("check the database again", source))
		{
			return;
		}
		if (result.Value.Problems.Count == 0)
		{
			_app.Dialogs.Notify("No problems found", "The database passed SQLite's integrity check.");
			return;
		}
		string found = string.Join("\n", result.Value.Problems.Select(p => "• " + p));
		BackupInfo backup = result.Value.Good;
		if (backup == null)
		{
			_app.Dialogs.Notify("Problems found", $"SQLite found:\n{found}\n\nNo backup passes the check, so nothing can be restored. Export Diagnostics from the Help menu and send it with your report.", isError: true);
			return;
		}
		string when = backup.TakenOn.ToString("dddd, MMM d, yyyy 'at' h:mm tt");
		if (!await _app.Dialogs.ConfirmAsync("Problems found", $"SQLite found:\n{found}\n\nThe newest backup that passes the check is from {when}. Restoring puts everything back to then. What's there now is backed up first.", "Restore", destructive: true))
		{
			return;
		}
		try
		{
			if (!_app.RestoreBackup(backup, source))
			{
				return;
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't restore the backup", ex);
			return;
		}
		_app.Dialogs.Notify("Backup restored", $"The database is as it was on {when}.");
	}

	/// <summary>
	/// On launch: when the last session never reached a clean quit, one sheet offers Export Diagnostics and Reopen, which
	/// shows the page and structure that were open. Otherwise those are shown at once. Also says, once, when the settings
	/// file couldn't be read. Returns after the sheet closes.
	/// </summary>
	public async Task RecoverFromCrashAsync(bool crashed, Func<bool> allowRestore = null)
	{
		if (_app.Settings.FallbackNotice is string notice)
		{
			_app.Dialogs.Notify("Settings couldn't be read", notice, isError: true);
		}
		if (!crashed)
		{
			if (allowRestore?.Invoke() != false)
			{
				RestorePlace();
			}
			return;
		}
		if (await Sheets.ShowAsync(new CrashRecoverySheetViewModel(() => ExportDiagnosticsCommand.ExecuteAsync(null))) is true && allowRestore?.Invoke() != false)
		{
			RestorePlace();
		}
	}

	/// <summary>Help, then What's New in SDE (and Settings, About's What's New).</summary>
	[RelayCommand]
	public async Task ShowWhatsNew()
	{
		if (await Sheets.ShowAsync(new WhatsNewSheetViewModel()) is WhatsNewTarget target)
		{
			await OpenWhatsNewTarget(target);
		}
	}

	/// <summary>A What's New "Show me": the page, Settings at the category, or the action.</summary>
	public async Task OpenWhatsNewTarget(WhatsNewTarget target)
	{
		if (target.Page is Page page)
		{
			await ShowPageAsync(page);
		}
		else if (target.Settings is SettingsCategory category)
		{
			if (await ShowPageAsync(Page.Settings))
			{
				Settings.Show(category);
			}
		}
		else if (target.Run != null)
		{
			await target.Run(this);
		}
	}

	/// <summary>
	/// Help, then Check for Updates…: asks GitHub for the latest release now, because it was chosen. Nothing else in SDE
	/// asks, and nothing is downloaded or installed.
	/// </summary>
	[RelayCommand]
	public Task CheckForUpdates() => CheckForUpdatesAsync(AppVersion.Running);

	/// <summary><see cref="CheckForUpdates"/> for a given running version (tests use made-up ones).</summary>
	public async Task CheckForUpdatesAsync(string runningVersion)
	{
		UpdateSheetViewModel sheet = new UpdateSheetViewModel(_app, runningVersion);
		Task<object> closed = Sheets.ShowAsync(sheet);
		await sheet.CheckAsync();
		await closed;
	}

	/// <summary>
	/// On launch: What's New, once, when this version differs from the one last seen. Not on a brand-new install, where
	/// the setup checklist shows instead (the version is only recorded), and never when SDE_DATABASE chose the database
	/// (tests and training sessions), like the checklist. Call before <see cref="ShowSetupChecklistIfEmpty"/>.
	/// </summary>
	public Task ShowWhatsNewIfUpdated() =>
		string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SDE_DATABASE"))
			? ShowWhatsNewIfUpdated(AppVersion.Running, isFirstRun: !_app.Settings.SeenWalkthrough)
			: Task.CompletedTask;

	/// <summary>
	/// <see cref="ShowWhatsNewIfUpdated()"/> for a given running version. Records <paramref name="runningVersion"/> as seen,
	/// and shows What's New only when one had been seen before and it was different, or (an update from a version before
	/// What's New existed) none had been seen and this is not a first run.
	/// </summary>
	public Task ShowWhatsNewIfUpdated(string runningVersion, bool isFirstRun)
	{
		string lastSeen = _app.Settings.LastSeenVersion;
		if (string.Equals(lastSeen, runningVersion, StringComparison.Ordinal))
		{
			return Task.CompletedTask;
		}
		_app.Settings.LastSeenVersion = runningVersion;
		try
		{
			_app.Settings.Save();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't remember which version's What's New was shown", ex);
		}
		return isFirstRun && lastSeen == null ? Task.CompletedTask : ShowWhatsNew();
	}
}
