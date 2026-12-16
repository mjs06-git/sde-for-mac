using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>Import &amp; Export, the community profile: one file of a community's setup, to carry to another Mac.</summary>
public sealed partial class ImportExportViewModel
{
	/// <summary>Export Community Profile…: choose the sections, then where to save the file.</summary>
	[RelayCommand]
	private async Task ExportCommunityProfile()
	{
		if (await _app.Sheets.ShowAsync(new CommunityProfileSheetViewModel(_app)) is not string path)
		{
			return;
		}
		LastResult = $"Community profile saved to {Path.GetFileName(path)}.";
		_app.Dialogs.Notify("Community profile saved", LastResult);
		_app.Dialogs.Reveal(path);
	}

	/// <summary>
	/// Import Community Profile…: reads and checks the file (nothing changes if it fails any check), shows what each
	/// section in it would replace, and applies the ones chosen after a backup.
	/// </summary>
	[RelayCommand]
	private async Task ImportCommunityProfile()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Choose a community profile", false, "SDE community profile", "*." + CommunityProfile.Extension);
		if (files.Count == 1)
		{
			await ImportCommunityProfileFrom(files[0]);
		}
	}

	/// <summary>The same import for a file already chosen (the picker above, or a double-click in Finder).</summary>
	public async Task ImportCommunityProfileFrom(string path)
	{
		SdeStore store = _app.Store;
		CommunityProfile profile = null;
		if (!await RunFileJob("Can't use that file", () => profile = CommunityProfileFile.Read(path, store.Reference)))
		{
			return;
		}
		if (!ReferenceEquals(store, _app.Store))
		{
			_app.Dialogs.Notify("The Database Changed", "Open the community profile again to use it with this database.");
			return;
		}
		await _app.Sheets.ShowAsync(new CommunityProfileSheetViewModel(_app, profile, Path.GetFileName(path), FinishImport));
	}

	private void FinishImport(ProfileImported done)
	{
		LastResult = "Imported from the community profile. " + string.Join(". ", done.Lines) + "." + (done.Note == null ? "" : " " + done.Note);
		_app.Dialogs.Notify("Community profile imported", LastResult);
		_main.RefreshSettings();
		_app.RaiseDataChanged();
	}
}
