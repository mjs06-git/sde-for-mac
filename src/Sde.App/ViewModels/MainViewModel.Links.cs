using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>What Finder hands the app: a database or community profile double-clicked, and sde:// links.</summary>
public sealed partial class MainViewModel
{
	/// <summary>
	/// Opens a file path or an sde:// link given to the app (at launch, or while it runs). A database goes through the
	/// same ask-then-open as a drop, a community profile to its import, and a link to the structure's case file.
	/// </summary>
	public async Task OpenExternalAsync(string target)
	{
		if (string.IsNullOrWhiteSpace(target))
		{
			return;
		}
		if (Sheets.HasSheet)
		{
			string what = target.StartsWith(SdeLink.Scheme + ":", StringComparison.OrdinalIgnoreCase) ? "the link" : Path.GetFileName(target);
			_app.Dialogs.Notify("Close the sheet that is open", $"SDE can't open {what} while a sheet is open. Close the sheet, then open {what} again.");
			return;
		}
		string extension = Path.GetExtension(target);
		if (target.StartsWith(SdeLink.Scheme + ":", StringComparison.OrdinalIgnoreCase))
		{
			await OpenLinkAsync(target);
		}
		else if (string.Equals(extension, "." + CommunityProfile.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
		{
			if (await ShowPageAsync(Page.ImportExport))
			{
				await ImportExport.ImportCommunityProfileFrom(target);
			}
		}
		else if (string.Equals(extension, ".sqlite", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
		{
			await Drops.OpenDatabaseAsync(target);
		}
		else
		{
			_app.Dialogs.Notify("Can't open that", Path.GetFileName(target) + " isn't a database, community profile or SDE link.", isError: true);
		}
	}

	private async Task OpenLinkAsync(string link)
	{
		if (!SdeLink.TryParse(link, out Guid structureId, out Guid? databaseId, out string problem))
		{
			_app.Dialogs.Notify("Can't open that link", problem, isError: true);
		}
		else if (databaseId is Guid db && db != _app.Store.Database.DatabaseId)
		{
			_app.Dialogs.Notify("That link is for another database",
				$"It points to a structure in a different database than {Path.GetFileName(_app.Store.Database.FilePath)}. Open that database (File, then Open Recent), then open the link again.", isError: true);
		}
		else
		{
			await NavigateAsync(() => ShowCaseFile(structureId));
		}
	}

	/// <summary>Copy Link: puts an sde:// link to the structure on the clipboard (the same rows as Case File).</summary>
	[RelayCommand]
	private async Task CopyStructureLink(object structure)
	{
		Guid? id = structure switch
		{
			Guid g => g,
			StructureRowViewModel row => row.Summary.PropertyID,
			StructureSummary summary => summary.PropertyID,
			_ => CurrentStructureId,
		};
		if (id is not Guid propertyId || propertyId == Guid.Empty)
		{
			_app.Dialogs.Notify("No structure", "Choose a structure first.");
			return;
		}
		await _app.Dialogs.CopyTextAsync(SdeLink.Format(propertyId, _app.Store.Database.DatabaseId));
		_app.Dialogs.Notify("Link copied", "Opening it in SDE shows this structure's case file.");
	}
}
