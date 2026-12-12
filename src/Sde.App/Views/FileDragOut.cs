using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Sde.App.Views;

/// <summary>
/// Dragging a file that SDE keeps (a document, a photo, a letter) out of the window into Finder, Mail or another app.
/// The drag carries the file on disk as a copy. While it runs, the window's own drop handling ignores it, so the
/// "drop to import" overlay does not light up for a file that started in SDE.
/// </summary>
public static class FileDragOut
{
	/// <summary>How far the pointer moves with the button down before a press becomes a drag, so a click still clicks.</summary>
	private const double Threshold = 8;

	/// <summary>True while a drag started by <see cref="StartAsync"/> is running.</summary>
	public static bool InProgress { get; internal set; }

	/// <summary>
	/// Starts dragging <paramref name="paths"/> (those that exist) from <paramref name="source"/>. <paramref name="data"/>
	/// can already hold other items (a photo's reorder handle adds its own). Returns without dragging when no file exists.
	/// </summary>
	public static async Task StartAsync(Control source, PointerPressedEventArgs trigger, IEnumerable<string> paths, DataTransfer data = null,
		DragDropEffects effects = DragDropEffects.Copy)
	{
		IStorageProvider storage = TopLevel.GetTopLevel(source)?.StorageProvider;
		if (storage == null || InProgress)
		{
			return;
		}
		DataTransfer transfer = data ?? new DataTransfer();
		int files = 0;
		foreach (string path in paths.Where(p => !string.IsNullOrEmpty(p) && File.Exists(p)))
		{
			if (await storage.TryGetFileFromPathAsync(path) is IStorageFile file)
			{
				transfer.Add(DataTransferItem.CreateFile(file));
				files++;
			}
		}
		if (files == 0)
		{
			return;
		}
		InProgress = true;
		try
		{
			await DragDrop.DoDragDropAsync(trigger, transfer, effects);
		}
		finally
		{
			InProgress = false;
		}
	}

	/// <summary>
	/// Makes a press on <paramref name="host"/>'s content that moves past the threshold a drag of the file(s) that
	/// <paramref name="pathsFor"/> names for the control under the pointer (null = no drag).
	/// </summary>
	public static void Attach(Control host, Func<Control, IEnumerable<string>> pathsFor)
	{
		Point? pressed = null;
		Control pressedOn = null;
		PointerPressedEventArgs press = null;
		host.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
		{
			pressed = null;
			if (e.Source is Control c && e.GetCurrentPoint(host).Properties.IsLeftButtonPressed && !InProgress && pathsFor(c) != null)
			{
				pressed = e.GetPosition(host);
				pressedOn = c;
				press = e;
			}
		}, RoutingStrategies.Tunnel, handledEventsToo: true);
		host.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pressed = null, RoutingStrategies.Bubble, handledEventsToo: true);
		host.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
		{
			if (pressed is not Point start || pressedOn == null || Math.Abs(e.GetPosition(host).X - start.X) + Math.Abs(e.GetPosition(host).Y - start.Y) < Threshold)
			{
				return;
			}
			pressed = null;
			IEnumerable<string> paths = pathsFor(pressedOn);
			if (paths != null)
			{
				await StartAsync(host, press, paths);
			}
		}, RoutingStrategies.Bubble, handledEventsToo: true);
	}
}
