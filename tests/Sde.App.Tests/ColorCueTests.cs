using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SymbolStyle = Mapsui.Styles.SymbolStyle;
using SymbolType = Mapsui.Styles.SymbolType;
using Sde.App.Maps;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.Views;
using Sde.Core.Assessments;

namespace Sde.App.Tests;

/// <summary>Item 66: with Differentiate Without Color on, map dots take a shape per result and chart pieces a pattern; off, nothing changes.</summary>
public class ColorCueTests
{
	private static void Set(bool? on)
	{
		MacNative.DifferentiateWithoutColorOverride = on;
		DifferentiateWithoutColor.Refresh();
	}

	[Fact]
	public void EveryResult_HasItsOwnShape_AndTheEngineDrawsThemApart()
	{
		DeterminationClass[] all = Enum.GetValues<DeterminationClass>();
		MarkerShape[] shapes = all.Select(ColorCues.ShapeFor).ToArray();
		Assert.Equal(all.Length, shapes.Distinct().Count());

		List<MapMarker> markers = shapes.Select(s => new MapMarker(Guid.NewGuid(), 39, -84, Brushes.Red, null, s)).ToList();
		HashSet<(SymbolType, double)> drawn = StructureDots.Dots(markers, new MapTheme())
			.Select(f => f.Styles.OfType<SymbolStyle>().Single())
			.Select(s => (s.SymbolType, s.SymbolRotation))
			.ToHashSet();
		Assert.Equal(all.Length, drawn.Count);
	}

	[Fact]
	public void WebMapDots_CarryTheirShapeName_OnlyWhileTheSettingIsOn()
	{
		try
		{
			foreach (bool on in new[] { true, false })
			{
				Set(on);
				string[] names = Enum.GetValues<DeterminationClass>()
					.Select(c => MapView.ShapeName(on ? ColorCues.ShapeFor(c) : MarkerShape.Circle)).ToArray();
				Assert.Equal(on ? 5 : 1, names.Distinct().Count());
				Assert.Equal(on, names.Any(n => n != "circle"));
			}
			Assert.Equal("triangledown", MapView.ShapeName(MarkerShape.TriangleDown));
		}
		finally
		{
			Set(null);
		}
	}

	[Fact]
	public void ChartColours_ToldApartByColour_GetDifferentPatterns()
	{
		string[] keys = { "StatusSubstantialDot", "StatusCloseDot", "StatusIncompleteDot", "StatusUndeterminedDot", "GaugeDanger", "GaugeNear" };
		Assert.All(keys, k => Assert.NotEqual(CuePattern.None, ColorCues.PatternFor(k)));
		Assert.Equal(ColorCues.PatternFor("StatusSubstantialDot"), ColorCues.PatternFor("GaugeDanger"));
		Assert.Equal(4, new[] { "StatusSubstantialDot", "StatusCloseDot", "StatusIncompleteDot", "StatusUndeterminedDot" }.Select(ColorCues.PatternFor).Distinct().Count());
		Assert.Equal(CuePattern.None, ColorCues.PatternFor("StatusNotSubstantialDot"));
	}

	private static byte[] Draw(StackedBar bar)
	{
		RenderTargetBitmap bitmap = new(new PixelSize(200, 20));
		bar.Measure(new Size(200, 20));
		bar.Arrange(new Rect(0, 0, 200, 20));
		bitmap.Render(bar);
		using MemoryStream stream = new();
		bitmap.Save(stream);
		return stream.ToArray();
	}

	[AvaloniaFact]
	public void AStackedBar_DrawsPatterns_OnlyWhileTheSettingIsOn()
	{
		StackedBar bar = new()
		{
			Width = 200,
			Height = 20,
			Segments = new[] { new BarSegment(0.4, "StatusSubstantialDot"), new BarSegment(0.3, "StatusCloseDot"), new BarSegment(0.3, "StatusNotSubstantialDot") },
		};
		try
		{
			Set(false);
			byte[] plain = Draw(bar);
			Assert.Equal(plain, Draw(bar));
			Set(true);
			byte[] cued = Draw(bar);
			Assert.NotEqual(plain, cued);
			Set(false);
			Assert.Equal(plain, Draw(bar));
		}
		finally
		{
			Set(null);
		}
	}

	[AvaloniaFact]
	public void MapMarkers_TakeShapesWhileOn_AndAreCirclesOtherwise()
	{
		using UiSession ui = new();
		MapTestSupport.SetUpPlaces(ui);
		try
		{
			Set(false);
			MapView view = MapTestSupport.ShowMap(ui);
			Assert.NotEmpty(view.Map.Markers);
			Assert.All(view.Map.Markers, m => Assert.Equal(MarkerShape.Circle, m.Shape));
			Set(true);
			ui.Pump();
			Assert.Contains(view.Map.Markers, m => m.Shape != MarkerShape.Circle);
			Set(false);
			ui.Pump();
			Assert.All(view.Map.Markers, m => Assert.Equal(MarkerShape.Circle, m.Shape));
		}
		finally
		{
			Set(null);
		}
	}
}
