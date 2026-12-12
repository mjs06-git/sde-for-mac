using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
