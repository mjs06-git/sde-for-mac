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

	/// <summary>Where <see cref="Named"/> puts its copies.</summary>
	internal static string CopiesFolder { get; set; } = Path.Combine(Path.GetTempPath(), "SDE drag out");

	/// <summary>
	/// The file to drag for <paramref name="path"/> so it lands named <paramref name="name"/> (its own extension kept).
	/// SDE stores photos and documents under ID names, so this copies the file into a temporary folder under the name the
	/// person knows. Returns <paramref name="path"/> itself when the name is blank or already right, or the copy fails.
	/// </summary>
	/// <param name="alwaysCopy">
	/// For a drag that offers Move: Finder may move what it is given, so the stored file is never handed out. A blank or
	/// matching name still gets a copy (under the stored name), and a failed copy gives null: no file to drag.
	/// </param>
	public static string Named(string path, string name, bool alwaysCopy = false)
	{
		if (!File.Exists(path))
		{
			return alwaysCopy ? null : path;
		}
		string ext = Path.GetExtension(path);
		string stem = (name ?? "").Trim();
		if (string.Equals(Path.GetExtension(stem), ext, StringComparison.OrdinalIgnoreCase))
		{
			stem = Path.GetFileNameWithoutExtension(stem);
		}
		char[] invalid = Path.GetInvalidFileNameChars();
		stem = string.Concat(stem.Select(ch => invalid.Contains(ch) || ch == ':' ? '-' : ch)).Trim(' ', '.');
		if (stem.Length == 0 || string.Equals(stem + ext, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
		{
			if (!alwaysCopy)
			{
				return path;
			}
			stem = Path.GetFileNameWithoutExtension(path);
		}
		try
		{
			// shortcut: the last drag's copy is removed when the next drag starts (the receiving app may still be reading it), and the OS clears temp; fine for one-at-a-time drags.
			if (Directory.Exists(CopiesFolder))
			{
				Directory.Delete(CopiesFolder, recursive: true);
			}
			string folder = Path.Combine(CopiesFolder, Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(folder);
			string copy = Path.Combine(folder, stem + ext);
			File.Copy(path, copy);
			return copy;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return alwaysCopy ? null : path;
		}
	}

	/// <summary>
	/// Starts dragging <paramref name="paths"/> (those that exist) from <paramref name="source"/>. <paramref name="extra"/>
	/// is data for drops inside the window (a photo's reorder handle adds its own). Returns without dragging when no file
	/// exists and there is nothing else to drag.
	/// </summary>
	public static async Task StartAsync(Control source, PointerPressedEventArgs trigger, IEnumerable<string> paths, DataTransferItem extra = null,
		DragDropEffects effects = DragDropEffects.Copy)
	{
		IStorageProvider storage = TopLevel.GetTopLevel(source)?.StorageProvider;
		if (storage == null || InProgress)
		{
			return;
		}
		List<IStorageItem> files = new List<IStorageItem>();
		foreach (string path in paths.Where(p => !string.IsNullOrEmpty(p) && File.Exists(p)))
		{
			if (await storage.TryGetFileFromPathAsync(path) is IStorageFile file)
			{
				files.Add(file);
			}
		}
		if (files.Count == 0 && extra == null)
		{
			return;
		}
		DataTransfer transfer = Transfer(files, extra);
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
	/// What a drag of <paramref name="files"/> carries: one item per file, with <paramref name="extra"/> on the first file's
	/// item rather than an item of its own. With a separate item, Avalonia on macOS starts the drag with two drag images
	/// but one pasteboard item, and AppKit throws an exception that quits the app.
	/// </summary>
	internal static DataTransfer Transfer(IEnumerable<IStorageItem> files, DataTransferItem extra)
	{
		DataTransfer transfer = new DataTransfer();
		foreach (IStorageItem file in files)
		{
			if (extra == null)
			{
				transfer.Add(DataTransferItem.CreateFile(file));
			}
			else
			{
				extra.SetFile(file);
				transfer.Add(extra);
				extra = null;
			}
		}
		if (extra != null)
		{
			transfer.Add(extra);
		}
		return transfer;
	}

	/// <summary>
	/// Makes a press on <paramref name="host"/>'s content that moves past the threshold a drag of the file(s) that
	/// <paramref name="pathsFor"/> names for the control under the pointer (null = no drag). <paramref name="nameFor"/>, when
	/// given, is the name the file lands under (see <see cref="Named"/>).
	/// </summary>
	public static void Attach(Control host, Func<Control, IEnumerable<string>> pathsFor, Func<Control, string> nameFor = null)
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
				string name = nameFor?.Invoke(pressedOn);
				await StartAsync(host, press, name == null ? paths : paths.Select(p => Named(p, name)));
			}
		}, RoutingStrategies.Bubble, handledEventsToo: true);
	}
}
