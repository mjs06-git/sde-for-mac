using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Sde.App.Views;

/// <summary>One row of a chart's data: a bar's or point's label and its figures, one per column after the label.</summary>
public sealed record ChartRow(string Label, IReadOnlyList<string> Cells);

/// <summary>
/// What the Summary's charts share (they are drawn with plain shapes, as <see cref="StackedBar"/> is: the app has no
/// chart library). Every colour comes from the theme's resources, so a chart redraws when the theme changes. A screen
/// reader hears the chart as one piece of text that states its data in words (<see cref="SpokenText"/>); the drawing
/// itself has no parts of its own in the accessibility tree. Each chart also lists its data as <see cref="Rows"/> (one
/// per bar or point): the pointer shows a row in a tooltip and outlines its bar, the arrow keys step through the bars
/// with a focus ring while a screen reader hears each row, and <see cref="ChartTable"/> shows the same rows as a table.
/// </summary>
public abstract class ChartBase : Control
{
	/// <summary>The space between an axis and its labels, and above a bar's count (the drawing's geometry, not a token).</summary>
	protected const double LabelGap = 6;

	protected static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
	private static readonly int[] ScaleMultiples = { 1, 2, 5 };

	/// <summary>The name this chart last gave itself, so a name set in a view is never overwritten.</summary>
	private string _spokenName;
	private Dictionary<string, IBrush> _brushCache;
	private double _cachedCaptionSize;
	private readonly List<(int Row, Rect Bounds)> _parts = new();
	private int _hover = -1;
	private int _focus = -1;
	/// <summary>The chart's own name while a bar's is being announced in its place.</summary>
	private string _baseName;

	protected ChartBase()
	{
		Focusable = true;
		ActualThemeVariantChanged += (_, _) =>
		{
			_brushCache?.Clear();
			_cachedCaptionSize = 0;
			InvalidateVisual();
		};
	}

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		Services.DifferentiateWithoutColor.Changed += InvalidateVisual;
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		Services.DifferentiateWithoutColor.Changed -= InvalidateVisual;
	}

	/// <summary>The chart's data in words, for a screen reader.</summary>
	public abstract string SpokenText { get; }

	/// <summary>The column headings of the chart's table; the first is for the row's label.</summary>
	public abstract IReadOnlyList<string> Headers { get; }

	/// <summary>The chart's data, one row per bar or point, in the order it is drawn.</summary>
	public abstract IReadOnlyList<ChartRow> Rows { get; }

	/// <summary>Raised when the data changes, so a table showing it can rebuild.</summary>
	public event EventHandler DataChanged;

	/// <summary>The row at <paramref name="point"/> (its bar or slot), or -1.</summary>
	public int RowAt(Point point)
	{
		foreach ((int row, Rect bounds) in _parts)
		{
			if (bounds.Contains(point))
			{
				return row;
			}
		}
		return -1;
	}

	/// <summary>The row the arrow keys have reached, or -1.</summary>
	public int FocusedRow => _focus;

	/// <summary>A row in words: "Sep 15: Completed 2".</summary>
	public string Describe(int row)
	{
		IReadOnlyList<ChartRow> rows = Rows;
		if (row < 0 || row >= rows.Count)
		{
			return null;
		}
		ChartRow value = rows[row];
		return $"{value.Label}: " + string.Join(", ", value.Cells.Select((c, i) => $"{Headers[i + 1]} {c}"));
	}

	/// <summary>Called first in Render: forgets the bars drawn last time, and paints the chart's area clear so the pointer can land on it.</summary>
	protected void ResetParts(DrawingContext context)
	{
		_parts.Clear();
		context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
	}

	/// <summary>Records where row <paramref name="row"/> is drawn, for the pointer and the focus ring.</summary>
	protected void AddPart(int row, Rect bounds) => _parts.Add((row, bounds));

	/// <summary>Called last in Render: outlines the bar under the pointer, and the focused one in the focus ring.</summary>
	protected void DrawMarks(DrawingContext context)
	{
		foreach ((int row, Rect bounds) in _parts)
		{
			if (row == _hover)
			{
				context.DrawRectangle(null, new Pen(Brush("TextSecondary", Brushes.Gray), 1), bounds.Inflate(1));
			}
			if (row == _focus)
			{
				context.DrawRectangle(null, new Pen(Brush("Focus", Brushes.Blue), 2), bounds.Inflate(2));
			}
		}
	}

	protected override void OnPointerMoved(PointerEventArgs e)
	{
		base.OnPointerMoved(e);
		int row = RowAt(e.GetPosition(this));
		if (row != _hover)
		{
			_hover = row;
			ToolTip.SetTip(this, row < 0 ? null : Describe(row));
			InvalidateVisual();
		}
	}

	protected override void OnPointerExited(PointerEventArgs e)
	{
		base.OnPointerExited(e);
		_hover = -1;
		ToolTip.SetTip(this, null);
		InvalidateVisual();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		int step = e.Key is Key.Right or Key.Down ? 1 : e.Key is Key.Left or Key.Up ? -1 : 0;
		if (step != 0 && _parts.Count > 0)
		{
			int at = _parts.FindIndex(p => p.Row == _focus);
			MoveFocus(_parts[Math.Clamp(at < 0 ? (step > 0 ? 0 : _parts.Count - 1) : at + step, 0, _parts.Count - 1)].Row);
			e.Handled = true;
		}
		else if (e.Key == Key.Escape && _focus >= 0)
		{
			MoveFocus(-1);
			e.Handled = true;
		}
	}

	protected override void OnGotFocus(FocusChangedEventArgs e)
	{
		base.OnGotFocus(e);
		if (_focus < 0 && _parts.Count > 0)
		{
			MoveFocus(_parts[0].Row);
		}
	}

	protected override void OnLostFocus(FocusChangedEventArgs e)
	{
		base.OnLostFocus(e);
		MoveFocus(-1);
	}

	/// <summary>Moves the focus ring to <paramref name="row"/> (-1 for none) and has a screen reader say the row.</summary>
	private void MoveFocus(int row)
	{
		_focus = row;
		string before = AutomationProperties.GetName(this);
		if (row < 0)
		{
			if (_baseName != null)
			{
				AutomationProperties.SetName(this, _baseName);
				_baseName = null;
			}
		}
		else
		{
			_baseName ??= before;
			AutomationProperties.SetName(this, Describe(row));
		}
		ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, before, AutomationProperties.GetName(this));
		InvalidateVisual();
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new ChartAutomationPeer(this);

	/// <summary>Names the chart for screen readers from its data, unless a view gave it a name of its own.</summary>
	protected void UpdateSpokenName()
	{
		_parts.Clear();
		_hover = -1;
		_focus = -1;
		ToolTip.SetTip(this, null);
		if (_baseName != null)
		{
			AutomationProperties.SetName(this, _baseName);
			_baseName = null;
		}
		string current = AutomationProperties.GetName(this);
		if (string.IsNullOrEmpty(current) || current == _spokenName)
		{
			_spokenName = SpokenText;
			AutomationProperties.SetName(this, _spokenName);
		}
		DataChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>The theme's brush for <paramref name="key"/>, in the theme now showing.</summary>
	protected IBrush Brush(string key, IBrush fallback)
	{
		if (_brushCache != null && _brushCache.TryGetValue(key, out IBrush cached))
		{
			return cached ?? fallback;
		}
		IBrush found = this.TryFindResource(key, ActualThemeVariant, out object value) && value is IBrush b ? b : null;
		(_brushCache ??= new Dictionary<string, IBrush>(StringComparer.Ordinal))[key] = found;
		return found ?? fallback;
	}

	/// <summary>A caption (FontSizeCaption) in the app's typeface.</summary>
	protected FormattedText Caption(string text, IBrush brush, FontWeight weight = FontWeight.Normal)
	{
		double fontSize = _cachedCaptionSize > 0
			? _cachedCaptionSize
			: (_cachedCaptionSize = this.TryFindResource("FontSizeCaption", out object size) && size is double d ? d : 11);
		return new FormattedText(text, Us, FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, weight), fontSize, brush);
	}

	/// <summary>
	/// A round top for the scale: the smallest of 1, 2, 5, 10, 20, 50 ... times a power of ten that leaves at most
	/// <paramref name="lines"/> gridlines above zero and reaches <paramref name="max"/>. Returns the step and the top.
	/// </summary>
	protected static (int Step, int Top) NiceScale(int max, int lines = 4)
	{
		max = Math.Max(1, max);
		for (int power = 1; ; power *= 10)
		{
			for (int i = 0; i < ScaleMultiples.Length; i++)
			{
				int step = ScaleMultiples[i] * power;
				int top = (int)Math.Ceiling(max / (double)step) * step;
				if (top / step <= lines)
				{
					return (step, top);
				}
			}
		}
	}

	/// <summary>Light horizontal gridlines with their values at the left, from 0 to <paramref name="top"/>.</summary>
	protected void DrawGrid(DrawingContext context, Rect plot, int step, int top)
	{
		IBrush grid = Brush("ChartGrid", Brushes.LightGray);
		IBrush label = Brush("TextTertiary", Brushes.Gray);
		for (int v = 0; v <= top; v += step)
		{
			double y = Math.Round(plot.Bottom - plot.Height * v / top) + 0.5;
			if (v > 0)
			{
				context.DrawRectangle(grid, null, new Rect(plot.Left, y - 0.5, plot.Width, 1));
			}
			FormattedText text = Caption(v.ToString("N0", Us), label);
			context.DrawText(text, new Point(plot.Left - LabelGap - text.Width, y - text.Height / 2));
		}
	}

	/// <summary>How wide the value labels at the left are, so the plot starts after them.</summary>
	protected double AxisWidth(int top) => Caption(top.ToString("N0", Us), Brushes.Black).Width + LabelGap;

	/// <summary>Reads the chart to assistive technology as one piece of text.</summary>
	private sealed class ChartAutomationPeer(ChartBase owner) : ControlAutomationPeer(owner)
	{
		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

		protected override string GetClassNameCore() => Owner.GetType().Name;

		protected override bool IsControlElementCore() => true;
	}
}
