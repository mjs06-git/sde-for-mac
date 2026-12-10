using Avalonia;
using Avalonia.Controls;

namespace Sde.App.Controls;

/// <summary>
/// The title band's row. Its children are the title (at the left), the toolbar and, optionally, the search box (both at
/// the right). The toolbar keeps its full width; the search box takes the room left over, between its MinWidth and
/// MaxWidth; only then does the title give up width, its text ending in an ellipsis. Without this the toolbar ran past
/// the window's edge at the 1100 px minimum width.
/// </summary>
public sealed class TitleBandPanel : Panel
{
	private Control Title => Children[0];

	private Control Tools => Children[1];

	private Control Search => Children.Count > 2 && Children[2].IsVisible ? Children[2] : null;

	/// <summary>The title's width before any of it is cut short, from the last measure.</summary>
	private double _titleWidth;

	/// <summary>The search box's width, margin included, in a row <paramref name="width"/> wide (0 with no search box).</summary>
	private double SearchWidth(double width)
	{
		Control search = Search;
		if (search == null)
		{
			return 0;
		}
		double side = search.Margin.Left + search.Margin.Right;
		double max = Math.Max(search.MinWidth, search.MaxWidth) + side;
		return Math.Clamp(width - _titleWidth - Tools.DesiredSize.Width, search.MinWidth + side, max);
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		if (Children.Count < 2)
		{
			return base.MeasureOverride(availableSize);
		}
		Size natural = new Size(double.PositiveInfinity, availableSize.Height);
		Title.Measure(natural);
		Tools.Measure(natural);
		_titleWidth = Title.DesiredSize.Width;
		double search = SearchWidth(availableSize.Width);
		Search?.Measure(new Size(search, availableSize.Height));
		double room = availableSize.Width - Tools.DesiredSize.Width - search;
		if (_titleWidth > room)
		{
			Title.Measure(new Size(Math.Max(0, room), availableSize.Height));
		}
		double height = Math.Max(Math.Max(Title.DesiredSize.Height, Tools.DesiredSize.Height), Search?.DesiredSize.Height ?? 0);
		return new Size(Math.Min(_titleWidth, Math.Max(0, room)) + Tools.DesiredSize.Width + search, height);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		if (Children.Count < 2)
		{
			return base.ArrangeOverride(finalSize);
		}
		double search = SearchWidth(finalSize.Width);
		double tools = Tools.DesiredSize.Width;
		Search?.Arrange(new Rect(finalSize.Width - search, 0, search, finalSize.Height));
		Tools.Arrange(new Rect(finalSize.Width - search - tools, 0, tools, finalSize.Height));
		Title.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - search - tools), finalSize.Height));
		return finalSize;
	}
}
