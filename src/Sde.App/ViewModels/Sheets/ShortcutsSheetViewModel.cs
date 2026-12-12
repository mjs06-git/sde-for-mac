using Sde.App.Services;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One keyboard shortcut: the keys and what they do.</summary>
public sealed record Shortcut(string Keys, string Action);

/// <summary>Help, then Keyboard Shortcuts.</summary>
public sealed class ShortcutsSheetViewModel() : SheetViewModel("Keyboard shortcuts")
{
	/// <summary>The sheet's width (see <see cref="SheetSize"/>).</summary>
	public override SheetSize Size => SheetSize.Medium;

	/// <summary>Every shortcut, from <see cref="ShortcutTable"/>.</summary>
	public IReadOnlyList<Shortcut> Shortcuts { get; } = ShortcutTable.All.Select(e => new Shortcut(e.Keys, e.Action)).ToList();
}
