using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Fields;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>One line of Settings, Backups, Storage.</summary>
public sealed record StorageLine(string Name, string Detail);

/// <summary>Settings, Backups, Storage: what the database's files take up, unused files, and smaller photos.</summary>
public sealed partial class SettingsViewModel
{
	/// <summary>Database, photos, documents, map layers and backups, each with its file count and size.</summary>
	public ObservableCollection<StorageLine> StorageLines { get; } = new();

	[ObservableProperty]
	public partial bool IsMeasuringStorage { get; private set; }

	/// <summary>Moves a file to the Trash. Tests set their own, so they never touch the real Trash.</summary>
	public Action<string> MoveToTrash { get; set; } = MacNative.MoveToTrash;

	/// <summary>Measures the files in the background and fills <see cref="StorageLines"/>.</summary>
	public async Task RefreshStorageAsync()
	{
		IsMeasuringStorage = true;
		try
		{
			SdeDatabase database = _app.Store.Database;
			string backups = _app.Backups?.BackupsFolder;
			List<StorageRow> rows = await Task.Run(() => StorageService.Measure(database, backups));
			StorageLines.Clear();
			foreach (StorageRow r in rows)
			{
				StorageLines.Add(new StorageLine(r.Name, $"{r.Files:N0} {(r.Files == 1 ? "file" : "files")}, {MapGisSettingsViewModel.Size(r.Bytes)}"));
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			StorageLines.Clear();
			StorageLines.Add(new StorageLine("Sizes", "Couldn't be read: " + ex.Message));
		}
		finally
		{
			IsMeasuringStorage = false;
		}
	}

	/// <summary>Photo and document files nothing refers to, listed for the person to confirm before they go to the Trash.</summary>
	[RelayCommand]
	private async Task FindUnusedFiles()
	{
		List<UnusedFile> unused = await Task.Run(() => StorageService.FindUnused(_app.Store));
		if (unused.Count == 0)
		{
			_app.Dialogs.Notify("No files to move", "SDE couldn't identify any photos or documents it can safely move to the Trash.");
			return;
		}
		string list = string.Join("\n", unused.Take(12).Select(f => $"{Path.GetFileName(f.Path)} ({MapGisSettingsViewModel.Size(f.Bytes)})"));
		string more = unused.Count > 12 ? $"\nand {unused.Count - 12:N0} more" : "";
		if (!await _app.Dialogs.ConfirmAsync($"Move {unused.Count:N0} unused {(unused.Count == 1 ? "file" : "files")} to the Trash?",
			$"{MapGisSettingsViewModel.Size(unused.Sum(f => f.Bytes))} in all. No database in this folder uses them. You can put them back from the Trash.\n\n{list}{more}", "Move to Trash"))
		{
			return;
		}
		try
		{
			List<UnusedFile> moved = await Task.Run(() => StorageService.RemoveUnused(_app.Store, unused, MoveToTrash));
			_app.Dialogs.Notify("Moved to the Trash", $"{moved.Count:N0} {(moved.Count == 1 ? "file" : "files")}, {MapGisSettingsViewModel.Size(moved.Sum(f => f.Bytes))}.");
		}
		catch (IOException ex)
		{
			_app.Errors.Show("Couldn't move the files to the Trash", ex);
		}
		await RefreshStorageAsync();
	}

	/// <summary>The long edges offered for shrinking stored photos.</summary>
	public IReadOnlyList<ChoiceOption> PhotoSizeChoices { get; } = PhotoDownsizer.Edges.Select(e => new ChoiceOption(e, $"{e:N0} px")).ToList();

	/// <summary>The long edge chosen in the list; the first (largest) until changed.</summary>
	public ChoiceOption PhotoSize
	{
		get => _photoSize ??= PhotoSizeChoices[0];
		set => SetProperty(ref _photoSize, value);
	}

	private ChoiceOption _photoSize;

	/// <summary>
	/// Shrinks stored JPEG photos over the chosen long edge. Backs up first (the backup keeps the full-size files),
	/// then runs as a job: a photo is replaced only after its smaller copy is complete, so Stop leaves each one
	/// untouched or fully replaced.
	/// </summary>
	[RelayCommand]
	private async Task ShrinkPhotos()
	{
		if (_app.Backups == null)
		{
			_app.Dialogs.Notify("Can't shrink photos here", "Photos are only shrunk in a database that is backed up first.", isError: true);
			return;
		}
		int edge = (int)PhotoSize.Id;
		string folder = _app.Store.AttachmentsFolder;
		List<DownsizeCandidate> found = await Task.Run(() => PhotoDownsizer.Find(Directory.Exists(folder) ? Directory.GetFiles(folder) : Array.Empty<string>(), edge));
		if (found.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to shrink", $"No JPEG photo is longer than {edge:N0} px. HEIC photos are already stored as JPEG; PNG and other formats are left alone.");
			return;
		}
		long estimate = found.Sum(c => PhotoDownsizer.EstimatedSaving(c, edge));
		if (!await _app.Dialogs.ConfirmAsync($"Shrink {found.Count:N0} {(found.Count == 1 ? "photo" : "photos")}?",
			$"Photos longer than {edge:N0} px are saved again at a smaller size, about {MapGisSettingsViewModel.Size(estimate)} less in all. Dates, locations and markup stay. " +
			"SDE backs up first, and that backup keeps the full-size photos until it is removed. Reports and exports use the smaller photos from then on.", "Back Up and Shrink"))
		{
			return;
		}
		BackupService backups = _app.Backups;
		int done = 0;
		long saved = 0;
		JobOutcome<bool> outcome = await _app.Jobs.RunAsync("Shrinking photos", (progress, ct) =>
		{
			progress.Report(new JobProgress(0, found.Count, "Backing up"));
			backups.BackUp("before shrinking photos");
			PhotoDownsizer.ShrinkAll(found, edge, (n, bytes) =>
			{
				done = n;
				saved = bytes;
				progress.Report(new JobProgress(n, found.Count, "Shrinking photos"));
			}, ct);
			return true;
		}, "Couldn't shrink the photos");
		if (outcome.Completed || outcome.Kind == JobOutcomeKind.Stopped)
		{
			_app.Dialogs.Notify(outcome.Completed ? "Photos shrunk" : "Stopped",
				$"{done:N0} of {found.Count:N0} photos checked, {MapGisSettingsViewModel.Size(saved)} saved. Photos that wouldn't get smaller were left as they were.");
		}
		await RefreshStorageAsync();
	}
}
