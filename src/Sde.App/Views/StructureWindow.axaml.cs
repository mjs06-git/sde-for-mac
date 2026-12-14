using Avalonia.Controls;
using Sde.App.Services;
using Sde.App.ViewModels;

namespace Sde.App.Views;

/// <summary>
/// A structure in a window of its own (Open in New Window): read only, for reading beside the main window. It is not
/// owned by the main window: an owned window stays above its owner on macOS, which hides what it is meant to sit beside.
/// <see cref="StructureWindowHost"/> closes every one when the main window closes.
/// </summary>
public partial class StructureWindow : Window
{
	public StructureWindow()
	{
		InitializeComponent();
		// Styles animate only under this class, as in the main window.
		if (Motion.Enabled)
		{
			Classes.Add(Motion.Class);
		}
	}
}

/// <summary>The open structure windows, one for each structure, owned by the main window.</summary>
public sealed class StructureWindowHost(AppServices app)
{
	private readonly Dictionary<Guid, StructureWindow> _open = new();

	/// <summary>The windows open now, for the tests.</summary>
	public IReadOnlyCollection<StructureWindow> Windows => _open.Values;

	/// <summary>Opens a structure's window, or brings its window forward when it is open already. Null when the structure is gone.</summary>
	public StructureWindow Open(Guid propertyId)
	{
		if (_open.TryGetValue(propertyId, out StructureWindow existing))
		{
			if (existing.WindowState == WindowState.Minimized)
			{
				existing.WindowState = WindowState.Normal;
			}
			existing.Activate();
			return existing;
		}
		StructureWindowViewModel vm = new StructureWindowViewModel(app, propertyId);
		if (!vm.Load())
		{
			vm.Dispose();
			app.Dialogs.Notify("Can't open the structure", "That structure no longer exists or is in Recently Deleted.", isError: true);
			return null;
		}
		StructureWindow window = new StructureWindow { DataContext = vm };
		window.Closed += (_, _) =>
		{
			_open.Remove(propertyId);
			vm.Dispose();
		};
		_open[propertyId] = window;
		window.Show();
		return window;
	}

	/// <summary>Closes every structure window (the main window closed, or another database was opened).</summary>
	public void CloseAll()
	{
		foreach (StructureWindow window in _open.Values.ToList())
		{
			window.Close();
		}
	}
}
