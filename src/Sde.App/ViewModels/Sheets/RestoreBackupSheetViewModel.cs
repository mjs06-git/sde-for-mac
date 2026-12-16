using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One backup in the list.</summary>
public sealed class BackupRowViewModel(BackupInfo backup, string where = null)
{
	public BackupInfo Backup { get; } = backup;

	public string When => Backup.TakenOn.ToString("dddd, MMM d, yyyy 'at' h:mm tt");

	public string Detail => $"{Backup.Structures} structure{(Backup.Structures == 1 ? "" : "s")} · {Backup.Assessments} assessment{(Backup.Assessments == 1 ? "" : "s")}"
		+ (where == null ? "" : " · in the " + where)
		+ (string.IsNullOrEmpty(Backup.Reason) ? "" : " · " + Backup.Reason switch
		{
			"opened" => "made when the database was opened",
			"quit" => "made on quitting",
			"before restore" => "made before a restore",
			BackupService.BeforeUpgradeReason => "made before a new version of SDE updated the database",
			_ => Backup.Reason,
		});
}

/// <summary>File, then Restore from Backup: pick an automatic backup and put the database back to how it was then.</summary>
public sealed partial class RestoreBackupSheetViewModel : SheetViewModel
{
	/// <summary>The sheet's width (see <see cref="SheetSize"/>).</summary>
	public override SheetSize Size => SheetSize.Medium;

	private readonly AppServices _app;
	private readonly SdeStore _source;

	public RestoreBackupSheetViewModel(AppServices app)
		: base("Restore from a backup")
	{
		_app = app;
		_source = app.Store;
		BackupService second = app.Backups?.Second;
		foreach (BackupInfo b in (app.Backups?.List(withCounts: true) ?? new List<BackupInfo>()).Concat(second?.List(withCounts: true) ?? new List<BackupInfo>()).OrderByDescending(b => b.TakenOn))
		{
			Backups.Add(new BackupRowViewModel(b, second == null ? null : app.Backups.IsInSecond(b) ? "second folder" : "backups folder"));
		}
		Selected = Backups.FirstOrDefault();
	}

	public ObservableCollection<BackupRowViewModel> Backups { get; } = new();

	public bool HasBackups => Backups.Count > 0;

	public string Intro => _app.Backups == null
		? "Automatic backups are off for this database (it was opened with SDE_DATABASE)."
		: $"SDE backs up this database when you first open it each day and when you quit, and keeps the newest {_app.Backups.Keep}. Restoring replaces everything with the backup; what's there now is backed up first, so you can go back.";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
	public partial BackupRowViewModel Selected { get; set; }

	[RelayCommand(CanExecute = nameof(CanRestore))]
	private async Task Restore()
	{
		BackupRowViewModel chosen = Selected;
		if (!_app.CanSwitchDatabase("restore the backup", _source) || !await _app.Dialogs.ConfirmAsync("Restore this backup?", $"Everything in the database will be put back to {chosen.When}. What's there now is backed up first.", "Restore", destructive: true))
		{
			return;
		}
		try
		{
			if (!_app.RestoreBackup(chosen.Backup, _source))
			{
				return;
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't restore the backup", ex);
			return;
		}
		Close(chosen.Backup);
		_app.Dialogs.Notify("Backup restored", $"The database is as it was on {chosen.When}.");
	}

	private bool CanRestore() => Selected != null;

	[RelayCommand]
	private void ShowFolder()
	{
		if (_app.Backups != null)
		{
			Directory.CreateDirectory(_app.Backups.BackupsFolder);
			_app.Dialogs.Reveal(_app.Backups.BackupsFolder);
		}
	}
}
