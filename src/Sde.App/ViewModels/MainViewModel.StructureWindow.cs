using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;

namespace Sde.App.ViewModels;

/// <summary>Open in New Window: a structure's result, damage and photos in a read-only window beside the main one.</summary>
public sealed partial class MainViewModel
{
	/// <summary>The services every window shares (the extra structure windows are built over them).</summary>
	public AppServices Services => _app;

	/// <summary>Opens (or brings forward) a structure's window; set by the main window, which owns them.</summary>
	public Action<Guid> StructureWindowOpener { get; set; }

	/// <summary>
	/// A structure's own window, from the list's menu or File. <paramref name="structure"/> is as for
	/// <see cref="ShowCaseFile(object)"/>: null means the current structure.
	/// </summary>
	[RelayCommand]
	private void OpenInNewWindow(object structure)
	{
		if (StructureIdOf(structure) is Guid id && id != Guid.Empty)
		{
			OpenStructureWindow(id);
		}
		else
		{
			_app.Dialogs.Notify("No structure", "Choose a structure first.");
		}
	}

	public void OpenStructureWindow(Guid propertyId)
	{
		Editor?.Save();
		StructureWindowOpener?.Invoke(propertyId);
	}
}
