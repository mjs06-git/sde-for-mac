using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.Views;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>Item 64 and 65: what the pointer and the arrow keys do on a chart, and the chart's table.</summary>
public class ChartInteractionTests
{
	private static DamageHistogram Show(out Window window)
	{
		DamageHistogram chart = new DamageHistogram
		{
			Bins = new[]
			{
				new HistogramBin(0, 50, 3, "GaugeWater"),
				new HistogramBin(50, 100, 0, "GaugeWater"),
				new HistogramBin(100, 150, 5, "GaugeDanger"),
			},
		};
		window = new Window { Width = 400, Height = 200, Content = chart };
		window.Show();
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
		return chart;
	}

	[AvaloniaFact]
	public void Pointer_FindsTheBarUnderIt_AndShowsItsFigures()
	{
		DamageHistogram chart = Show(out Window window);
		HashSet<int> hit = new();
		Point at = default;
		for (int x = 0; x < 400; x += 2)
		{
			for (int y = 0; y < 200; y += 2)
			{
				int row = chart.RowAt(new Point(x, y));
				if (row >= 0 && hit.Add(row))
				{
					at = new Point(x, y);
				}
			}
		}
		Assert.Equal(new[] { 0, 2 }, hit.Order());   // the empty band has no bar to point at
		Assert.Equal(-1, chart.RowAt(new Point(0, 0)));

		window.MouseMove(at);
		Dispatcher.UIThread.RunJobs();
		Assert.Equal("100 to 150 percent: Assessments 5", chart.Describe(2));
		Assert.Equal(chart.Describe(2), ToolTip.GetTip(chart));
		window.MouseMove(new Point(0, 0));
		Dispatcher.UIThread.RunJobs();
		Assert.Null(ToolTip.GetTip(chart));
	}

	[AvaloniaFact]
	public void ArrowKeys_MoveTheFocusedBar_AndTheNameFollows()
	{
		DamageHistogram chart = Show(out Window window);
		string whole = AutomationProperties.GetName(chart);
		chart.Focus();
		Assert.Equal(0, chart.FocusedRow);
		Assert.Equal("0 to 50 percent: Assessments 3", AutomationProperties.GetName(chart));

		window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
		Assert.Equal(2, chart.FocusedRow);   // skips the empty band
		Assert.Equal("100 to 150 percent: Assessments 5", AutomationProperties.GetName(chart));
		window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
		Assert.Equal(2, chart.FocusedRow);   // stops at the end
		window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
		Assert.Equal(0, chart.FocusedRow);

		window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
		Assert.Equal(-1, chart.FocusedRow);
		Assert.Equal(whole, AutomationProperties.GetName(chart));
	}

	[AvaloniaFact]
	public void ShrinkingProgress_ClearsHoverAndFocusBeforeTheNextRender()
	{
		ProgressPoint start = new ProgressPoint(new DateTime(2026, 9, 15), 2);
		ProgressChart chart = new ProgressChart
		{
			Points = new[] { start, new ProgressPoint(start.Date.AddDays(1), 5) },
		};
		Window window = new Window { Width = 400, Height = 200, Content = chart };
		try
		{
			window.Show();
			Point kept = new Point(80, 100);
			Point removed = new Point(320, 100);
			CaptureChartFrame(window, chart, kept);
			Assert.Equal(0, chart.RowAt(kept));
			Assert.Equal(1, chart.RowAt(removed));
			window.MouseMove(kept);
			Assert.Equal(chart.Describe(0), ToolTip.GetTip(chart));
			chart.Focus();
			window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
			Assert.Equal(1, chart.FocusedRow);

			chart.Points = new[] { start };
			// Raise events without a headless input helper, which can render before dispatching them.
			using Pointer pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
			chart.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, chart, pointer, chart, removed, 0,
				new PointerPointProperties(), KeyModifiers.None));
			chart.RaiseEvent(new FocusChangedEventArgs(InputElement.GotFocusEvent));
			KeyEventArgs key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left };
			chart.RaiseEvent(key);
			Assert.False(key.Handled);
			Assert.Equal(-1, chart.RowAt(kept));
			Assert.Equal(-1, chart.RowAt(removed));
			Assert.Equal(-1, chart.FocusedRow);
			Assert.Null(ToolTip.GetTip(chart));
			Assert.Null(chart.Describe(1));
			Assert.Null(chart.Describe(-1));
			Assert.Equal(chart.SpokenText, AutomationProperties.GetName(chart));

			CaptureChartFrame(window, chart, kept);
			Assert.Equal(0, chart.RowAt(removed)); // the remaining point now owns the whole plot
			window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
			Assert.Equal(0, chart.FocusedRow);
		}
		finally
		{
			window.Close();
		}
	}

	private static void CaptureChartFrame(Window window, ChartBase chart, Point insidePlot)
	{
		// Capture pumps layout and rendering. A frame can be available before the chart has rebuilt its hit targets.
		for (int attempt = 0; attempt < 3; attempt++)
		{
			using WriteableBitmap frame = window.CaptureRenderedFrame();
			if (frame != null && chart.RowAt(insidePlot) >= 0)
			{
				return;
			}
		}
		Assert.Fail("The chart did not build its hit targets after three frame captures.");
	}

	[AvaloniaFact]
	public void Summary_TableToggle_ShowsTheChartsNumbers()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Main.ShowCommand.Execute(Page.Dashboard);
		ui.Pump();
		foreach ((string toggle, string chartName) in new[] { ("DistributionTableToggle", "Distribution"), ("ProgressTableToggle", "ProgressOverTime") })
		{
			ChartBase chart = ui.Window.GetVisualDescendants().OfType<ChartBase>().Single(c => c.Name == chartName);
			ChartTable table = ui.Window.GetVisualDescendants().OfType<ChartTable>().Single(t => t.Source == chart);
			Assert.True(chart.IsEffectivelyVisible);
			Assert.False(table.IsEffectivelyVisible);

			ui.Window.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == toggle).IsChecked = true;
			ui.Pump();
			Assert.False(chart.IsEffectivelyVisible);
			Assert.True(table.IsEffectivelyVisible);
			Assert.Equal(chart.Headers.Concat(chart.Rows.SelectMany(r => r.Cells.Prepend(r.Label))),
				table.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		}
	}
}
