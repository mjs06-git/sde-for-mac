using Avalonia;
using Avalonia.Controls;

namespace Sde.App.Controls;

/// <summary>
/// Takes the width it is offered, kept between its MinWidth and MaxWidth, whatever its child would ask for. The title
/// band's search box sits in one, so it narrows before the toolbar runs past the window's edge (at the 1100 px minimum
/// window, or with a wide sidebar) and is full width when there is room.
/// </summary>
public sealed class ShrinkBox : Decorator
{
	protected override Size MeasureOverride(Size availableSize)
	{
		// availableSize already lies within MinWidth and MaxWidth (Layoutable applies them before this is called).
		Size child = base.MeasureOverride(availableSize);
		return new Size(double.IsInfinity(availableSize.Width) ? child.Width : availableSize.Width, child.Height);
	}
}
