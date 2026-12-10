using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Sde.Core.Records;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>
/// Image regression tests: Structures, the editor's Result step, Review, Summary, the Bulk Edit sheet and the component
/// gallery, rendered in each look and compared pixel by pixel with the PNGs in Baselines/. macOS only: Skia draws text
/// a little differently on Linux. SDE_ACCEPT_SNAPSHOTS=1 writes the renders as the new baselines (see CONTRIBUTING.md).
/// </summary>
public class SnapshotTests
{
	/// <summary>How far one color channel (0 to 255) may drift before the pixel counts as changed.</summary>
	private const int ChannelTolerance = 2;

	/// <summary>How many changed pixels a render may have and still match (anti-aliasing noise between Macs).</summary>
	private const int AllowedChangedPixels = 200;

	private static readonly string BaselineFolder = Path.Combine(TestPaths.Root, "tests", "Sde.App.Tests", "Baselines");

	private static bool Accepting => Environment.GetEnvironmentVariable("SDE_ACCEPT_SNAPSHOTS") == "1";

	[AvaloniaTheory]
	[InlineData("light")]
	[InlineData("dark")]
	[InlineData("high-contrast")]
	[InlineData("compact")]
	[InlineData("larger-text")]
	[InlineData("minimum-window")]
	public void KeyViews_MatchTheirBaselines(string look)
	{
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "The baselines are macOS renders; Skia's text differs on Linux.");
		Application app = Application.Current!;
		bool small = look == "minimum-window";
		List<string> problems = new();
		try
		{
			// Set every switch, so neither another test nor SDE_TEST_COMPACT changes the look.
			HighContrast.Set(app, look == "high-contrast");
			Appearance.SetDensity(app, look == "compact");
			Appearance.SetLargerText(app, look == "larger-text");
			using (UiSession ui = new UiSession(look == "dark" ? ThemeVariant.Dark : ThemeVariant.Light, small ? 1100 : 1440, small ? 680 : 900))
			{
				ScreenTourTests.AddSamples(ui.Store);
				// New assessments are inspected today: a fixed date keeps the renders the same from day to day.
				foreach (Guid id in ui.Store.ListStructures().Where(r => r.AssessmentID != null).Select(r => r.AssessmentID!.Value))
				{
					ui.Store.Apply(id, f => f.Assessment.DateofInspection = new DateTime(2026, 9, 15));
				}
				ui.Services.RaiseDataChanged();
				StructuresViewModel structures = ui.Main.Structures;
				// The default order is by last change, kept to the second, so rows saved in the same second could swap.
				structures.SortBy("Damaged");
				structures.Selected = structures.Rows[0];
				Check(ui, look, "structures", problems);

				ui.Main.OpenAssessment(structures.Rows.First(r => r.Address.StartsWith("123", StringComparison.Ordinal)).AssessmentID!.Value);
				ui.Main.Editor.SelectedSection = ui.Main.Editor.Sections.OfType<ResultSectionViewModel>().Single();
				Check(ui, look, "editor-result", problems);

				ui.Main.ShowCommand.Execute(Page.Review);
				ui.Main.Review.Reload();
				ui.Main.Review.Selected = ui.Main.Review.Rows[0];
				Check(ui, look, "review", problems);

				ui.Main.ShowCommand.Execute(Page.Dashboard);
				Check(ui, look, "summary", problems);

				ui.Main.ShowCommand.Execute(Page.Structures);
				structures.Rows[0].IsChecked = true;
				structures.Rows[1].IsChecked = true;
				_ = structures.BulkEditCommand.ExecuteAsync(null);
				ui.Pump();
				BulkEditSheetViewModel sheet = Assert.IsType<BulkEditSheetViewModel>(ui.Main.Sheets.Current);
				sheet.SelectedField = sheet.Fields.Single(f => f.Field.Member == nameof(AssessmentRecord.InspectorName));
				Check(ui, look, "bulk-edit-sheet", problems);
			}

			Window gallery = new Window { Width = small ? 1100 : 1440, Height = small ? 680 : 900, Content = new ComponentGalleryView() };
			gallery.Show();
			try
			{
				for (int i = 0; i < 3; i++)
				{
					Dispatcher.UIThread.RunJobs();
					AvaloniaHeadlessPlatform.ForceRenderTimerTick();
				}
				Compare(gallery, "gallery-" + look, problems);
			}
			finally
			{
				gallery.Close();
			}
		}
		finally
		{
			HighContrast.Set(app, false);
			Appearance.SetDensity(app, Appearance.StartCompact);
			Appearance.SetLargerText(app, false);
			app.RequestedThemeVariant = ThemeVariant.Light;
		}
		Assert.True(problems.Count == 0, string.Join("\n", problems));
	}

	private static void Check(UiSession ui, string look, string view, List<string> problems)
	{
		ui.Pump();
		Compare(ui.Window, view + "-" + look, problems);
	}

	/// <summary>
	/// Compares the window's rendered frame with Baselines/<paramref name="name"/>.png and adds a line to
	/// <paramref name="problems"/> when they differ. A mismatched render is saved to a temporary folder to look at.
	/// </summary>
	internal static void Compare(TopLevel window, string name, List<string> problems)
	{
		string baseline = Path.Combine(BaselineFolder, name + ".png");
		byte[] png;
		using (MemoryStream stream = new MemoryStream())
		{
			using WriteableBitmap frame = window.CaptureRenderedFrame();
			frame!.Save(stream, PngBitmapEncoderOptions.Default);
			png = stream.ToArray();
		}
		if (Accepting)
		{
			Directory.CreateDirectory(BaselineFolder);
			File.WriteAllBytes(baseline, png);
			return;
		}
		if (!File.Exists(baseline))
		{
			problems.Add($"{name}: no baseline. Run the tests with SDE_ACCEPT_SNAPSHOTS=1 to make one.");
			return;
		}
		// Both images go through the same decoder, so their pixels are in the same format.
		using SKBitmap actual = SKBitmap.Decode(png);
		using SKBitmap expected = SKBitmap.Decode(baseline);
		string problem = Difference(actual, expected);
		if (problem != null)
		{
			string saved = Path.Combine(Path.GetTempPath(), "sde-snapshot-failures", name + ".png");
			Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
			File.WriteAllBytes(saved, png);
			problems.Add($"{name}: {problem}. The render is at {saved}.");
		}
	}

	/// <summary>Why two images do not match, or null when they do (within the tolerances above).</summary>
	internal static string Difference(SKBitmap actual, SKBitmap expected)
	{
		if (actual.Width != expected.Width || actual.Height != expected.Height)
		{
			return $"{actual.Width}×{actual.Height}, the baseline is {expected.Width}×{expected.Height}";
		}
		ReadOnlySpan<byte> a = actual.GetPixelSpan();
		ReadOnlySpan<byte> e = expected.GetPixelSpan();
		int changed = 0;
		int largest = 0;
		// How many changed pixels moved by more than 8, 16, 32 and 64: how big a difference is, to tell noise from a change.
		int[] over = new int[4];
		for (int i = 0; i + 3 < a.Length; i += 4)
		{
			int delta = Math.Max(Math.Max(Math.Abs(a[i] - e[i]), Math.Abs(a[i + 1] - e[i + 1])), Math.Max(Math.Abs(a[i + 2] - e[i + 2]), Math.Abs(a[i + 3] - e[i + 3])));
			if (delta > ChannelTolerance)
			{
				changed++;
				largest = Math.Max(largest, delta);
				for (int k = 0; k < over.Length; k++)
				{
					over[k] += delta > 8 << k ? 1 : 0;
				}
			}
		}
		return changed > AllowedChangedPixels
			? $"{changed} pixels changed (at most {AllowedChangedPixels} may; over 8: {over[0]}, 16: {over[1]}, 32: {over[2]}, 64: {over[3]}; largest {largest})"
			: null;
	}

	/// <summary>The comparison itself: noise within the tolerances matches, a changed block of color does not.</summary>
	[Fact]
	public void TheComparison_IgnoresNoise_AndCatchesAChange()
	{
		using SKBitmap expected = new SKBitmap(100, 100);
		expected.Erase(new SKColor(240, 244, 248));
		using SKBitmap noisy = expected.Copy();
		noisy.SetPixel(10, 10, new SKColor(0, 0, 0));
		noisy.SetPixel(20, 20, new SKColor(244, 248, 252));
		Assert.Null(Difference(noisy, expected));

		using SKBitmap changed = expected.Copy();
		using (SKCanvas canvas = new SKCanvas(changed))
		{
			canvas.DrawRect(0, 0, 20, 20, new SKPaint { Color = new SKColor(23, 105, 194) });
		}
		Assert.Contains("400 pixels changed", Difference(changed, expected));

		using SKBitmap larger = new SKBitmap(100, 120);
		Assert.Contains("baseline is 100×100", Difference(larger, expected));
	}
}
