using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sde.App.Controls;

/// <summary>One event on the cumulative chart: its own percent damaged and the running total once it is counted.</summary>
public readonly record struct CumulativePoint(double Percent, double Running);

/// <summary>
/// A small chart drawn with plain shapes (like the dashboard's bars, there is no chart library): one bar per event for
/// its own percent damaged, oldest on the left, a line for the running total, and a dashed line at the community's
/// threshold. The line turns red from the event where the total reaches the threshold. It is decoration: the page's
/// text says the same thing in words.
/// </summary>
public sealed class CumulativeChart : Control
{
	public static readonly StyledProperty<IReadOnlyList<CumulativePoint>> PointsProperty =
		AvaloniaProperty.Register<CumulativeChart, IReadOnlyList<CumulativePoint>>(nameof(Points));

	public static readonly StyledProperty<double> ThresholdProperty =
		AvaloniaProperty.Register<CumulativeChart, double>(nameof(Threshold), 50);

	static CumulativeChart() => AffectsRender<CumulativeChart>(PointsProperty, ThresholdProperty);

	public CumulativeChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

	/// <summary>The events, oldest first.</summary>
	public IReadOnlyList<CumulativePoint> Points
	{
		get => GetValue(PointsProperty);
		set => SetValue(PointsProperty, value);
	}

	/// <summary>The cumulative threshold in percent.</summary>
	public double Threshold
	{
		get => GetValue(ThresholdProperty);
		set => SetValue(ThresholdProperty, value);
	}

	public override void Render(DrawingContext context)
	{
		IReadOnlyList<CumulativePoint> pts = Points;
		if (pts == null || pts.Count == 0 || Bounds.Width < 1 || Bounds.Height < 1)
		{
			return;
		}
		double top = Math.Max(Threshold, pts.Max(p => Math.Max(p.Percent, p.Running))) * 1.1;
		double h = Bounds.Height;
		double slot = Bounds.Width / pts.Count;
		double Y(double v) => h - Math.Clamp(v / top, 0, 1) * h;
		IBrush bar = Brush("GaugeTrack", Brushes.LightGray);
		IBrush accent = Brush("Accent", Brushes.SteelBlue);
		IBrush danger = Brush("DangerFg", Brushes.Red);
		IBrush muted = Brush("TextSecondary", Brushes.Gray);

		for (int i = 0; i < pts.Count; i++)
		{
			double x = i * slot;
			context.DrawRectangle(bar, null, new Rect(x + slot * 0.2, Y(pts[i].Percent), slot * 0.6, h - Y(pts[i].Percent)));
		}
		context.DrawLine(new Pen(muted, 1, new DashStyle(new double[] { 4, 3 }, 0)), new Point(0, Y(Threshold)), new Point(Bounds.Width, Y(Threshold)));
		// A step line: the total holds across each event's slot, then steps up at the next.
		for (int i = 0; i < pts.Count; i++)
		{
			Pen pen = new(pts[i].Running >= Threshold ? danger : accent, 2);
			double y = Y(pts[i].Running);
			context.DrawLine(pen, new Point(i * slot, y), new Point((i + 1) * slot, y));
			if (i > 0)
			{
				context.DrawLine(pen, new Point(i * slot, Y(pts[i - 1].Running)), new Point(i * slot, y));
			}
		}
	}

	private IBrush Brush(string key, IBrush fallback) =>
		this.TryFindResource(key, ActualThemeVariant, out object value) && value is IBrush b ? b : fallback;
}
