using System.Globalization;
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
	/// <summary>
	/// The two limits a render must keep to. They come from the macOS CI runner, which draws glyph edges a little
	/// differently from a newer Mac: up to 0.18% of the pixels move by more than 2 (out of 255), at most 251 pixels move by
	/// more than 16, and none by more than 64. A color token shifted by 5 still moves over 0.5% of the pixels in some view,
	/// and a clear change moves thousands of pixels by more than 16.
	/// </summary>
	private const int SmallMove = 2;

	/// <summary>The share of the pixels that may move by more than <see cref="SmallMove"/>.</summary>
	private const double SmallMoveShare = 0.0035;

	/// <summary>A move this big is more than anti-aliasing noise.</summary>
	private const int LargeMove = 16;

	/// <summary>How many pixels may move by more than <see cref="LargeMove"/>.</summary>
	private const int LargeMovePixels = 600;

	private static readonly string BaselineFolder = Path.Combine(TestPaths.Root, "tests", "Sde.App.Tests", "Baselines");

	private static bool Accepting => Environment.GetEnvironmentVariable("SDE_ACCEPT_SNAPSHOTS") == "1";

	[AvaloniaTheory]
	[InlineData("light")]
	[InlineData("dark")]
	[InlineData("high-contrast")]
	[InlineData("compact")]
	[InlineData("larger-text")]
	[InlineData("largest-text")]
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
			Appearance.SetTextSize(app, look == "larger-text" ? TextSize.Larger : look == "largest-text" ? TextSize.Largest : TextSize.Default);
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
			Appearance.SetTextSize(app, TextSize.Default);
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
		int small = 0;
		int large = 0;
		int largest = 0;
		for (int i = 0; i + 3 < a.Length; i += 4)
		{
			int move = Math.Max(Math.Max(Math.Abs(a[i] - e[i]), Math.Abs(a[i + 1] - e[i + 1])), Math.Max(Math.Abs(a[i + 2] - e[i + 2]), Math.Abs(a[i + 3] - e[i + 3])));
			small += move > SmallMove ? 1 : 0;
			large += move > LargeMove ? 1 : 0;
			largest = Math.Max(largest, move);
		}
		double share = (double)small / (actual.Width * actual.Height);
		return share > SmallMoveShare || large > LargeMovePixels
			? string.Create(CultureInfo.InvariantCulture,
				$"{share * 100:0.00}% of the pixels moved by more than {SmallMove} (at most {SmallMoveShare * 100:0.00}% may) and {large} by more than {LargeMove} (at most {LargeMovePixels} may); the largest move is {largest}")
			: null;
	}

	/// <summary>
	/// The comparison itself: glyph-edge noise matches; a faint shift over an area, a strong change in a small spot and a
	/// different size do not.
	/// </summary>
	[Fact]
	public void TheComparison_IgnoresNoise_AndCatchesAChange()
	{
		using SKBitmap expected = new SKBitmap(500, 400);
		expected.Erase(new SKColor(240, 244, 248));
		using SKBitmap noisy = expected.Copy();
		for (int x = 0; x < 300; x++)
		{
			noisy.SetPixel(x, x % 7, new SKColor(200, 204, 208));
		}
		Assert.Null(Difference(noisy, expected));

		using SKBitmap faint = expected.Copy();
		Fill(faint, 100, new SKColor(235, 239, 243));
		Assert.StartsWith("5.00% of the pixels moved by more than 2", Difference(faint, expected));

		using SKBitmap spot = expected.Copy();
		Fill(spot, 25, new SKColor(23, 105, 194));
		Assert.Contains("and 625 by more than 16", Difference(spot, expected));

		using SKBitmap larger = new SKBitmap(500, 420);
		Assert.Contains("baseline is 500×400", Difference(larger, expected));
	}

	private static void Fill(SKBitmap bitmap, int size, SKColor color)
	{
		using SKCanvas canvas = new SKCanvas(bitmap);
		using SKPaint paint = new SKPaint { Color = color };
		canvas.DrawRect(0, 0, size, size, paint);
	}
}
