using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Sde.Core.Assessments;

namespace Sde.App.Services;

/// <summary>The shape of a map dot. The circle is the plain dot; the others tell results apart without colour.</summary>
public enum MarkerShape { Circle, Square, Triangle, Diamond, TriangleDown }

/// <summary>A fill drawn over a chart piece so it differs from its neighbours without colour.</summary>
public enum CuePattern { None, Diagonal, Dots, Vertical, Crosshatch }

/// <summary>
/// Differentiate Without Color (System Settings, Accessibility, Display): while it is on, map dots take a shape per
/// result and chart pieces told apart by colour take a pattern. Read at launch, whenever the Mac reports a change of
/// appearance (<c>ColorValuesChanged</c>) and whenever the window becomes active again (MainWindow), since Avalonia has
/// no event of its own for this setting and it is changed in System Settings.
/// </summary>
public static class DifferentiateWithoutColor
{
	private static bool _last;
	private static EventHandler<PlatformColorValues> _following;

	/// <summary>True while shapes and patterns are drawn.</summary>
	public static bool IsOn => MacNative.DifferentiateWithoutColor;

	/// <summary>Raised when the setting turns on or off.</summary>
	public static event Action Changed;

	/// <summary>Reads the setting and keeps following the Mac's appearance changes.</summary>
	public static void Follow(Application app)
	{
		_last = IsOn;
		if (_following == null && app.PlatformSettings is IPlatformSettings platform)
		{
			_following = (_, _) => Refresh();
			platform.ColorValuesChanged += _following;
		}
	}

	/// <summary>Reads the setting again and raises <see cref="Changed"/> if it differs.</summary>
	public static void Refresh()
	{
		bool now = IsOn;
		if (now != _last)
		{
			_last = now;
			Changed?.Invoke();
		}
	}
}

/// <summary>Which shape or pattern stands for which result (the cues drawn while Differentiate Without Color is on).</summary>
public static class ColorCues
{
	/// <summary>A result's dot shape: a triangle for substantial damage, a circle for not substantial.</summary>
	public static MarkerShape ShapeFor(DeterminationClass c) => c switch
	{
		DeterminationClass.Substantial => MarkerShape.Triangle,
		DeterminationClass.Close => MarkerShape.Diamond,
		DeterminationClass.Incomplete => MarkerShape.Square,
		DeterminationClass.Undetermined => MarkerShape.TriangleDown,
		_ => MarkerShape.Circle,
	};

	/// <summary>The pattern for a chart colour key; the plain colours (not substantial, water, accent) stay solid.</summary>
	public static CuePattern PatternFor(string colourKey) => colourKey switch
	{
		"StatusSubstantialDot" or "GaugeDanger" => CuePattern.Diagonal,
		"StatusCloseDot" or "GaugeNear" => CuePattern.Dots,
		"StatusIncompleteDot" => CuePattern.Vertical,
		"StatusUndeterminedDot" => CuePattern.Crosshatch,
		_ => CuePattern.None,
	};

	private const double Step = 4;

	/// <summary>Draws <paramref name="pattern"/> over <paramref name="area"/> in <paramref name="ink"/>.</summary>
	public static void DrawPattern(DrawingContext context, Rect area, CuePattern pattern, IBrush ink)
	{
		if (pattern == CuePattern.None || area.Width < 1 || area.Height < 1)
		{
			return;
		}
		Pen pen = new(ink, 1);
		using (context.PushClip(area))
		{
			if (pattern is CuePattern.Diagonal or CuePattern.Crosshatch)
			{
				for (double x = area.Left - area.Height; x < area.Right; x += Step)
				{
					context.DrawLine(pen, new Point(x, area.Bottom), new Point(x + area.Height, area.Top));
				}
			}
			if (pattern is CuePattern.Vertical or CuePattern.Crosshatch)
			{
				for (double x = area.Left + Step / 2; x < area.Right; x += Step)
				{
					context.DrawLine(pen, new Point(x, area.Top), new Point(x, area.Bottom));
				}
			}
			if (pattern == CuePattern.Dots)
			{
				for (double x = area.Left + Step / 2; x < area.Right; x += Step)
				{
					for (double y = area.Top + Step / 2; y < area.Bottom; y += Step)
					{
						context.DrawEllipse(ink, null, new Point(x, y), 0.8, 0.8);
					}
				}
			}
		}
	}
}
