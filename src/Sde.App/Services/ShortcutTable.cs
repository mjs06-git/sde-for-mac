using Avalonia.Input;

namespace Sde.App.Services;

/// <summary>
/// One keyboard shortcut. <see cref="Gesture"/> is the text used in MainWindow.axaml ("Cmd+Shift+N"), or null for keys
/// that are not menu or window bindings (the sidebar's ⌘1 to ⌘9 are added in code, Return and the slider keys belong to
/// the controls). <see cref="Keys"/> is what a Mac shows ("⇧⌘N").
/// </summary>
public sealed record ShortcutEntry(string Gesture, string Action, string Group, string KeysText = null)
{
	public string Keys => KeysText ?? Converters.MacGesture(KeyGesture.Parse(Gesture));
}

/// <summary>
/// Every shortcut in one place. The shortcuts sheet and the ⌘K palette's hints read it, and a test checks that the
/// gestures in MainWindow.axaml are exactly those listed here with a gesture. Add a shortcut here when you bind a key.
/// </summary>
public static class ShortcutTable
{
	public static IReadOnlyList<ShortcutEntry> All { get; } = new[]
	{
		new ShortcutEntry("Cmd+N", "New residential structure", "File"),
		new ShortcutEntry("Cmd+Shift+N", "New non-residential structure", "File"),
		new ShortcutEntry("Cmd+O", "Open database…", "File"),
		new ShortcutEntry("Cmd+S", "Save now (it also saves by itself)", "File"),
		new ShortcutEntry("Cmd+P", "Print or make a report of the page showing", "File"),
		new ShortcutEntry("Cmd+I", "Import SDE data…", "File"),
		new ShortcutEntry("Cmd+Shift+I", "Import inspections or parcels…", "File"),
		new ShortcutEntry("Cmd+E", "Export all to SDE…", "File"),
		new ShortcutEntry("Cmd+Z", "Undo", "Edit"),
		new ShortcutEntry("Cmd+Shift+Z", "Redo", "Edit"),
		new ShortcutEntry("Cmd+X", "Cut", "Edit"),
		new ShortcutEntry("Cmd+C", "Copy", "Edit"),
		new ShortcutEntry("Cmd+V", "Paste (in a damage box, a column of percentages from a spreadsheet fills it and the rows below)", "Edit"),
		new ShortcutEntry("Cmd+A", "Select all", "Edit"),
		new ShortcutEntry("Cmd+F", "Search the structures", "Edit"),
		new ShortcutEntry(null, "In the assessment: fill the field with the last value you entered for it", "Edit", "⌘D"),
		new ShortcutEntry(null, "Structures, Map, Summary, Review, Compliance, Assignments, Recently deleted, Import & export, Agenda", "View", "⌘1 to ⌘9"),
		new ShortcutEntry("Ctrl+Cmd+S", "Hide or show the sidebar", "View"),
		new ShortcutEntry("Alt+Cmd+I", "Hide or show the inspector", "View"),
		new ShortcutEntry("Cmd+K", "Search and commands", "View"),
		new ShortcutEntry("Cmd+Shift+U", "Open the next assessment waiting for review", "View"),
		new ShortcutEntry("Cmd+OemOpenBrackets", "Back", "View"),
		new ShortcutEntry("Cmd+OemCloseBrackets", "Forward", "View"),
		new ShortcutEntry("Cmd+Alt+OemOpenBrackets", "Previous step of the assessment", "View"),
		new ShortcutEntry("Cmd+Alt+OemCloseBrackets", "Next step of the assessment", "View"),
		new ShortcutEntry(null, "On a damage slider: 0, 25, 50, 75 or 100 percent", "View", "0 to 4"),
		new ShortcutEntry("Cmd+M", "Minimize the window", "Window"),
		new ShortcutEntry(null, "Open the selected structure; in the assessment, move to the next field (not in notes)", "Window", "Return"),
		new ShortcutEntry("Escape", "Close the panel in front", "Window", "Esc"),
	};

	/// <summary>The keys for an action, as the palette shows them (null when the action has no shortcut).</summary>
	public static string KeysFor(string action) => All.FirstOrDefault(e => e.Action == action)?.Keys;
}
