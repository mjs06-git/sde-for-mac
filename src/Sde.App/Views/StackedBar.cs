using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Sde.App.Services;
using Sde.App.ViewModels;

namespace Sde.App.Views;

/// <summary>
/// A horizontal bar made of coloured pieces, drawn with plain shapes (the dashboard has no chart library). Each piece
/// is a share of the full width. It is decoration: the numbers beside it say the same thing in words.
/// </summary>
public sealed class StackedBar : Control
{
	public static readonly StyledProperty<IReadOnlyList<BarSegment>> SegmentsProperty =
		AvaloniaProperty.Register<StackedBar, IReadOnlyList<BarSegment>>(nameof(Segments));

	static StackedBar() => AffectsRender<StackedBar>(SegmentsProperty);

	public StackedBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		DifferentiateWithoutColor.Changed += InvalidateVisual;
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		DifferentiateWithoutColor.Changed -= InvalidateVisual;
	}

	public IReadOnlyList<BarSegment> Segments
	{
		get => GetValue(SegmentsProperty);
		set => SetValue(SegmentsProperty, value);
	}

	public override void Render(DrawingContext context)
	{
		Rect all = new Rect(Bounds.Size);
		// The same dry staff as the staff gauge, fully rounded
		double radius = all.Height / 2;
		IBrush track = Brush("GaugeTrack", Brushes.LightGray);
		context.DrawRectangle(track, null, new RoundedRect(all, radius));
		if (Segments == null || all.Width < 1)
		{
			return;
		}
		using (context.PushClip(new RoundedRect(all, radius)))
		{
			double x = 0;
			foreach (BarSegment s in Segments)
			{
				double w = Math.Clamp(s.Fraction, 0, 1) * all.Width;
				Rect piece = new Rect(x, 0, w, all.Height);
				context.DrawRectangle(Brush(s.ColourKey, Brushes.Gray), null, piece);
				if (DifferentiateWithoutColor.IsOn)
				{
					ColorCues.DrawPattern(context, piece, ColorCues.PatternFor(s.ColourKey), Brush("BgSurface", Brushes.White));
				}
				x += w;
			}
		}
	}

	private IBrush Brush(string key, IBrush fallback) =>
		this.TryFindResource(key, ActualThemeVariant, out object value) && value is IBrush b ? b : fallback;
}
