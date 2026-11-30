using Sde.App.Services;

namespace Sde.App.ViewModels;

/// <summary>
/// Reopening where you left off: the sidebar page and the structure chosen in the list, kept for each database in the
/// app settings (not the database, so moving around never writes to a file other Macs may share). Remembered when SDE
/// quits or another database opens; shown again when the database next opens. An open assessment or case file comes
/// back as Structures with its structure chosen.
/// </summary>
public sealed partial class MainViewModel
{
	/// <summary>The pages a database can reopen on (not the editor, a case file or an import in progress).</summary>
	private static readonly Page[] ReopenablePages =
	{
		Page.Structures, Page.Map, Page.Dashboard, Page.Review, Page.Compliance, Page.Agenda, Page.Assignments, Page.Trash, Page.ImportExport, Page.Settings,
	};

	/// <summary>
	/// The structure last chosen in the list. Kept apart from the list's selection, which goes when another page shows;
	/// cleared only by choosing nothing while the list is showing.
	/// </summary>
	private Guid? _chosenStructure;

	private void TrackChosenStructure()
	{
		if (Structures.Selected is StructureRowViewModel row)
		{
			_chosenStructure = row.Summary.PropertyID;
		}
		else if (ActivePage == Page.Structures)
		{
			_chosenStructure = null;
		}
	}

	/// <summary>Remembers the page and the chosen structure for the open database (not for the sample, which is practice).</summary>
	public void RememberPlace()
	{
		if (_app.Store == null || _app.IsSample)
		{
			return;
		}
		Page page = ActivePage == Page.Editor ? EditorSidebarPage : ActivePage == Page.CaseFile ? _caseFileRoot : SidebarPage(ActivePage);
		Guid? structure = ActivePage switch
		{
			Page.Editor when Editor != null && !Editor.IsDraft => Editor.Property.PropertyID,
			Page.CaseFile when CaseFilePage != null => CaseFilePage.PropertyId,
			_ => Structures.Selected?.Summary.PropertyID ?? _chosenStructure,
		};
		_app.Settings.SetPlace(_app.Store.Database.FilePath, new PlaceState
		{
			Page = ReopenablePages.Contains(page) ? page.ToString() : nameof(Page.Structures),
			PropertyId = structure,
		});
	}

	/// <summary>Shows the open database where it was left: its page, and its structure chosen in the list when still listed.</summary>
	public void RestorePlace()
	{
		if (_app.Store == null || _app.Settings.Places == null
			|| !_app.Settings.Places.TryGetValue(_app.Store.Database.FilePath, out PlaceState place) || place == null)
		{
			return;
		}
		if (Enum.TryParse(place.Page, out Page page) && ReopenablePages.Contains(page) && page != ActivePage)
		{
			Show(page);
		}
		// After the page: the list's selection would go as it hid.
		if (place.PropertyId is Guid id && Structures.Rows.FirstOrDefault(r => r.Summary.PropertyID == id) is StructureRowViewModel row)
		{
			Structures.Selected = row;
			_chosenStructure = id;
		}
	}
}
