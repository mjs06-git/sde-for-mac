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
	/// Starts dragging existing files from <paramref name="source"/>, using <paramref name="name"/> when supplied.
	/// A drag that offers Move always uses copies. <paramref name="extra"/> carries in-window drop data, such as a photo
	/// to reorder. Returns without dragging when no file exists and there is nothing else to drag.
	/// </summary>
	public static async Task StartAsync(Control source, PointerPressedEventArgs trigger, IEnumerable<string> paths, string name = null,
		DataTransferItem extra = null, DragDropEffects effects = DragDropEffects.Copy)
	{
		IStorageProvider storage = TopLevel.GetTopLevel(source)?.StorageProvider;
		if (storage == null || InProgress)
		{
			return;
		}
		InProgress = true;
		try
		{
			string[] existing = paths.Where(File.Exists).ToArray();
			if (existing.Length == 0 && extra == null)
			{
				return;
			}
			// Keep the previous drag's copies until the next drag starts, in case the receiver is still reading them.
			try
			{
				if (Directory.Exists(CopiesFolder))
				{
					Directory.Delete(CopiesFolder, recursive: true);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// A stale copy can remain until the next drag or until the OS clears temp.
			}
			bool alwaysCopy = (effects & DragDropEffects.Move) != 0;
			List<IStorageItem> files = new List<IStorageItem>();
			foreach (string path in existing)
			{
				string offered = alwaysCopy || name != null ? Named(path, name, alwaysCopy) : path;
				if (offered != null && await storage.TryGetFileFromPathAsync(offered) is IStorageFile file)
				{
					files.Add(file);
				}
			}
			if (files.Count > 0 || extra != null)
			{
				await DragDrop.DoDragDropAsync(trigger, Transfer(files, extra), effects);
			}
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
		AttachDragHandler(host, c => pathsFor(c) == null ? null : c, async (c, press) =>
		{
			if (pathsFor(c) is IEnumerable<string> paths)
			{
				await StartAsync(host, press, paths, nameFor?.Invoke(c));
			}
		});
	}

	/// <summary>Starts a drag when the pointer that pressed <paramref name="host"/> moves past the threshold with the button held.</summary>
	internal static void AttachDragHandler<T>(Control host, Func<Control, T> itemFor, Func<T, PointerPressedEventArgs, Task> startDrag) where T : class
	{
		(Point Origin, T Item, PointerPressedEventArgs Press)? pending = null;
		InputElement owner = null;
		void Watch(InputElement next)
		{
			if (owner == next)
			{
				return;
			}
			owner?.RemoveHandler(InputElement.PointerCaptureLostEvent, LostCapture);
			owner = next;
			owner?.AddHandler(InputElement.PointerCaptureLostEvent, LostCapture, RoutingStrategies.Direct, handledEventsToo: true);
		}
		void Clear()
		{
			pending = null;
			Watch(null);
		}
		void Cancel(IPointer pointer)
		{
			if (pending is { } drag && drag.Press.Pointer == pointer)
			{
				Clear();
			}
		}
		void LostCapture(object sender, PointerCaptureLostEventArgs e) => Cancel(e.Pointer);

		host.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
		{
			Clear();
			if (e.Source is Control c && e.Properties.IsLeftButtonPressed && !InProgress && itemFor(c) is T item)
			{
				pending = (e.GetPosition(host), item, e);
				// Capture loss is direct. A transfer between siblings need never reach the host.
				Watch(c);
			}
		}, RoutingStrategies.Tunnel, handledEventsToo: true);
		host.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
		{
			// A control such as a button may have captured the pointer while handling the press.
			if (pending?.Press == e && e.Pointer.Captured is InputElement captured)
			{
				Watch(captured);
			}
		}, RoutingStrategies.Bubble, handledEventsToo: true);
		host.DetachedFromVisualTree += (_, _) => Clear();
		host.AddHandler(InputElement.PointerReleasedEvent, (_, e) => Cancel(e.Pointer), RoutingStrategies.Bubble, handledEventsToo: true);
		host.AddHandler(InputElement.PointerCaptureLostEvent, (_, e) => Cancel(e.Pointer), RoutingStrategies.Direct, handledEventsToo: true);
		host.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
		{
			if (pending is not { } drag || drag.Press.Pointer != e.Pointer)
			{
				return;
			}
			if (!e.Properties.IsLeftButtonPressed)
			{
				Clear();
				return;
			}
			Point at = e.GetPosition(host);
			if (Math.Abs(at.X - drag.Origin.X) + Math.Abs(at.Y - drag.Origin.Y) < Threshold)
			{
				return;
			}
			Clear();
			await startDrag(drag.Item, drag.Press);
		}, RoutingStrategies.Bubble, handledEventsToo: true);
	}
}
