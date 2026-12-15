using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Sde.Data;
using Sde.Reports;
using SkiaSharp;

namespace Sde.App.Tests;

/// <summary>Printing the map: the sheet, the PDF, tiles at print resolution, the legend, and tiles that never come.</summary>
public class MapPrintTests
{
	private static async Task<(UiSession Ui, MapView View)> MapWithZones(ThemeVariant theme = null)
	{
		UiSession ui = new UiSession(theme);
		MapTestSupport.SetUpPlaces(ui, Basemaps.UsgsTopo);
		MapView view = MapTestSupport.ShowMap(ui);
		await MapAnalysisTests.AddZones(ui);
		ui.Main.Map.AddFloodZonesCommand.Execute(null);
		view.Map.SetView(39.1066, -84.5060, 15.5);
		MapTestSupport.Settle(ui, view);
		return (ui, view);
	}

	[AvaloniaFact]
	public async Task Print_AsksTheTitleAndPage_SavesALetterPdf_AndOpensIt()
	{
		(UiSession ui, MapView view) = await MapWithZones();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			Task printing = map.PrintMapCommand.ExecuteAsync(null);
			ui.Pump();
			PrintMapSheetViewModel sheet = Assert.IsType<PrintMapSheetViewModel>(ui.Main.Sheets.Current);
			Assert.Equal("Structures", sheet.MapTitle);
			Assert.Equal(1, sheet.OrientationIndex);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
			sheet.MapTitle = "Mill Creek: flood damage";
			sheet.OrientationIndex = 0;
			string pdf = Path.Combine(ui.Folder, "Mill Creek- flood damage.pdf");
			ui.Dialogs.Answers.Enqueue(pdf);
			lock (FakeTiles.Requested)
			{
				FakeTiles.Requested.Clear();
			}
			sheet.PrintCommand.Execute(null);
			Stopwatch clock = Stopwatch.StartNew();
			while (!printing.IsCompleted && clock.ElapsedMilliseconds < 30000)
			{
				ui.Pump();
				Thread.Sleep(10);
			}
			await printing;

			Assert.True(File.Exists(pdf), map.Message + " | " + string.Join("; ", ui.Dialogs.Notifications));
			Assert.Contains(pdf, ui.Dialogs.Opened);
			Assert.Equal("Saved the map as Mill Creek- flood damage.pdf.", map.Message);
			using (PdfDocument doc = PdfReader.Open(pdf, PdfDocumentOpenMode.Import))
			{
				Assert.Equal(612, doc.Pages[0].Width.Point, 0.5);
				Assert.Equal(792, doc.Pages[0].Height.Point, 0.5);
			}

			// The flood zone overlay was fetched for print: FEMA's map service draws each piece for the page.
			List<string> asked;
			lock (FakeTiles.Requested)
			{
				asked = FakeTiles.Requested.ToList();
			}
			Assert.True(asked.Count > 0);
			Assert.All(asked, u => Assert.Contains("NFHL", u, StringComparison.Ordinal));
		}
	}

	[AvaloniaFact]
	public async Task ThePicture_HasTheDotsInPrintColours_TheLegendAndTheScale()
	{
		(UiSession ui, MapView view) = await MapWithZones();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			MapPrintScene scene = map.PrintScene();
			Assert.Equal(new[] { "Structures, by result", "FEMA flood zones", "flood zones" }, scene.Legend.Select(g => g.Title));
			MapLegendGroup structures = scene.Legend[0];
			MapLegendItem substantial = Assert.Single(structures.Items);
			Assert.Equal("Substantially damaged", substantial.Label);
			Avalonia.Media.Color red = MapTestSupport.ThemeColour("StatusSubstantialFg");
			Assert.Equal($"#{red.R:X2}{red.G:X2}{red.B:X2}FF", substantial.Fill);
			Assert.Single(scene.Legend[2].Items);

			(double w, double h) = MapPrintReport.MapFrame(landscape: true);
			MapPrintImage image = await MapPrinter.RenderAsync(scene, map.Tiles, w, h, TimeSpan.FromSeconds(20), CancellationToken.None);
			Assert.Equal((int)Math.Round(w * MapPrinter.Dpi), image.PixelWidth);
			Assert.Equal((int)Math.Round(h * MapPrinter.Dpi), image.PixelHeight);
			Assert.Equal(0, image.TilesMissing);
			Assert.True(image.TilesWanted > 0);
			Assert.Equal(16, image.TileZoom);
			Assert.InRange(image.Scale, 3000, 30000);
			Assert.Matches(@"^1:[\d,]+ \(1 inch = [\d,]+ feet\)$", MapViewModel.ScaleText(image));

			// River's dot, in the light theme's colour, where the map puts it.
			using SKBitmap bitmap = SKBitmap.Decode(image.Png);
			MapPointViewModel river = map.Visible.Single(p => p.Address.Contains("River ", StringComparison.Ordinal));
			(double cx, double cy, double resolution) = view.Map.ViewInMetres;
			(double rx, double ry) = WebMercator.ToMetres(river.Longitude, river.Latitude);
			double perPixel = Math.Max(scene.ScreenWidth * resolution / (w * 96), scene.ScreenHeight * resolution / (h * 96)) / (MapPrinter.Dpi / 96.0);
			int px = (int)Math.Round(image.PixelWidth / 2.0 + (rx - cx) / perPixel);
			int py = (int)Math.Round(image.PixelHeight / 2.0 - (ry - cy) / perPixel);
			SKColor dot = bitmap.GetPixel(px, py);
			Assert.True(Math.Abs(dot.Red - red.R) < 12 && Math.Abs(dot.Green - red.G) < 12 && Math.Abs(dot.Blue - red.B) < 12, dot.ToString());
			// An edge is the background map's paper, not white (the bottom edge: with the map edge to edge, the top edge
			// falls in one of the fake flood tiles' blue bands).
			SKColor corner = bitmap.GetPixel(image.PixelWidth / 2, image.PixelHeight - 4);
			Assert.True(Math.Abs(corner.Red - FakeTiles.Paper.Red) < 14 && Math.Abs(corner.Blue - FakeTiles.Paper.Blue) < 14, corner.ToString());
		}
	}

	[AvaloniaFact]
	public async Task PrintsTilesAndStructureDotsOnBothSidesOfTheDateLine()
	{
		using UiSession ui = new UiSession();
		MapWebParityTests.SetUpDateLinePlaces(ui, Basemaps.OpenStreetMap);
		ui.Store.SaveMapZone(new MapZoneRecord
		{
			Name = "Both banks",
			Ring = "[[179.997,9.996],[180.003,9.996],[180.003,9.998],[179.997,9.998]]"
		});
		MapView view = MapTestSupport.ShowMap(ui);
		Assert.Single(ui.Main.Map.Zones).IsShown = true;
		view.OnWebMessage("""{"type":"viewChanged","centerLat":10,"centerLon":-179.9998,"zoom":15,"minLon":-180.011,"minLat":9.99,"maxLon":-179.989,"maxLat":10.01}""");
		MapPrintScene scene = ui.Main.Map.PrintScene();
		Assert.Equal(-179.9998, WebMercator.FromMetres(scene.CenterX, scene.CenterY).Longitude, 8);
		MapFeatureLayer zones = Assert.Single(scene.Layers, l => l.Key == "zones");
		NetTopologySuite.Geometries.Geometry zone = Assert.Single(zones.Data.Features).Geometry;
		// The usual fake tile has a dark grid line at x=0, exactly where we check for a false seam stroke.
		using SKBitmap paper = new SKBitmap(256, 256);
		paper.Erase(FakeTiles.Paper);
		using SKData encoded = paper.Encode(SKEncodedImageFormat.Png, 100);
		byte[] tile = encoded.ToArray();
		System.Collections.Concurrent.ConcurrentBag<(int Z, int X)> requests = new();
		TileCache cache = new TileCache(Path.Combine(ui.Folder, "print-seam"), (url, _) =>
		{
			string[] segments = new Uri(url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
			requests.Add((int.Parse(segments[0], System.Globalization.CultureInfo.InvariantCulture),
				int.Parse(segments[1], System.Globalization.CultureInfo.InvariantCulture)));
			return Task.FromResult(tile);
		});
		(double w, double h) = MapPrintReport.MapFrame(landscape: true);
		MapPrintImage image = await MapPrinter.RenderAsync(scene, cache, w, h, TimeSpan.FromSeconds(5), CancellationToken.None);
		Assert.Equal(0, image.TilesMissing);
		Assert.Contains(requests, r => r.X == 0);
		Assert.Contains(requests, r => r.X == (1 << r.Z) - 1);
		using SKBitmap bitmap = SKBitmap.Decode(image.Png);
		double metresPerPixel = Math.Max(scene.ScreenWidth * scene.Resolution / image.PixelWidth, scene.ScreenHeight * scene.Resolution / image.PixelHeight);
		foreach (MapMarker marker in scene.Markers.Where(m => Math.Abs(m.Longitude) > 179))
		{
			double lon = marker.Longitude > 0 ? marker.Longitude - 360 : marker.Longitude;
			double x = WebMercator.ToMetres(lon, marker.Latitude).X;
			int px = (int)Math.Round(image.PixelWidth / 2.0 + (x - scene.CenterX) / metresPerPixel);
			SKColor pixel = bitmap.GetPixel(px, image.PixelHeight / 2);
			Avalonia.Media.Color fill = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(marker.Fill).Color;
			Assert.InRange(Math.Abs(pixel.Red - fill.R) + Math.Abs(pixel.Green - fill.G) + Math.Abs(pixel.Blue - fill.B), 0, 10);
		}
		List<SKColor> zonePixels = new();
		foreach (double lon in new[] { -180.0015, -180, -179.9985 })
		{
			Assert.True(zone.Covers(zone.Factory.CreatePoint(new NetTopologySuite.Geometries.Coordinate(MapDateLine.Wrap(lon), 9.997))));
			(double x, double y) = WebMercator.ToMetres(lon, 9.997);
			int px = (int)Math.Round(image.PixelWidth / 2.0 + (x - scene.CenterX) / metresPerPixel);
			int py = (int)Math.Round(image.PixelHeight / 2.0 - (y - scene.CenterY) / metresPerPixel);
			zonePixels.Add(bitmap.GetPixel(px, py));
		}
		foreach (double edge in new[] { -180.003, -179.997 })
		{
			(double x, double y) = WebMercator.ToMetres(edge, 9.997);
			int px = (int)Math.Round(image.PixelWidth / 2.0 + (x - scene.CenterX) / metresPerPixel);
			int py = (int)Math.Round(image.PixelHeight / 2.0 - (y - scene.CenterY) / metresPerPixel);
			Assert.True(bitmap.GetPixel(px, py).Blue < 50, "The actual outer edge is stroked.");
		}
		Assert.True(zonePixels.All(c => FakeTiles.Paper.Blue - c.Blue is >= 35 and <= 65),
			$"Zone pixels were {string.Join(", ", zonePixels)}.");
		Assert.InRange(zonePixels.Max(c => c.Blue) - zonePixels.Min(c => c.Blue), 0, 3);
	}

	[AvaloniaFact]
	public async Task TilesThatNeverCome_AreLeftBlank_AndNotedOnThePage()
	{
		(UiSession ui, MapView view) = await MapWithZones();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			// A tile server that never answers the flood zone tiles.
			TileCache slow = new TileCache(Path.Combine(ui.Folder, "slow-tiles"), async (url, cancel) =>
			{
				if (url.Contains("NFHL", StringComparison.Ordinal))
				{
					await Task.Delay(Timeout.Infinite, cancel);
				}
				return FakeTiles.PaperTile();
			});
			(double w, double h) = MapPrintReport.MapFrame(landscape: false);
			Stopwatch clock = Stopwatch.StartNew();
			MapPrintImage image = await MapPrinter.RenderAsync(map.PrintScene(), slow, w, h, TimeSpan.FromMilliseconds(400), CancellationToken.None);
			clock.Stop();
			Assert.True(image.TilesMissing > 0);
			Assert.True(image.TilesMissing < image.TilesWanted);
			Assert.True(clock.ElapsedMilliseconds < 10000, clock.ElapsedMilliseconds + " ms");
			Assert.StartsWith($"Some of the background map couldn't be downloaded in time ({image.TilesMissing} of {image.TilesWanted} pieces)", MapViewModel.TileNote(image));
		}
	}

	[AvaloniaFact]
	public async Task ScreenshotOfAPrintedPage()
	{
		(UiSession ui, MapView view) = await MapWithZones();
		using (ui)
		{
			MapViewModel map = ui.Main.Map;
			map.ApplyStyle(map.Layers.Single(l => l.Name == "flood zones"), new LayerStyleSheetViewModel.Result(
				Sde.Gis.Styles.LayerStyle.Categorized(map.Layers.Single(l => l.Name == "flood zones").Data, "FLD_ZONE"), null, null, null));
			map.ShowAddressLabels = true;
			view.Map.SetView(39.1066, -84.5060, 16.3);
			MapTestSupport.Settle(ui, view);
			string pdf = Path.Combine(ui.Folder, "map.pdf");
			Task<MapPrintImage> printing = map.PrintToAsync(new PrintMapSheetViewModel.Result("Mill Creek: flood damage", true), pdf);
			Stopwatch clock = Stopwatch.StartNew();
			while (!printing.IsCompleted && clock.ElapsedMilliseconds < 30000)
			{
				ui.Pump();
				Thread.Sleep(10);
			}
			MapPrintImage image = await printing;
			Assert.True(image != null, string.Join("\n", Directory.Exists(Path.Combine(ui.Folder, "Logs")) ? Directory.GetFiles(Path.Combine(ui.Folder, "Logs")).Select(File.ReadAllText) : new[] { "no logs" }));
			bool forDocs = OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("SDE_WRITE_SCREENSHOTS") == "1";
			string dir = forDocs ? Path.Combine(TestPaths.Root, "docs", "screenshots") : Path.Combine(Path.GetTempPath(), "sde-screenshots");
			Directory.CreateDirectory(dir);
			string target = Path.Combine(dir, "56j-map-print.png");
			string pdftoppm = new[] { "/opt/homebrew/bin/pdftoppm", "/usr/local/bin/pdftoppm", "/usr/bin/pdftoppm" }.FirstOrDefault(File.Exists);
			if (pdftoppm != null)
			{
				// The page itself, at 110 dpi.
				ProcessStartInfo psi = new ProcessStartInfo(pdftoppm) { UseShellExecute = false };
				foreach (string a in new[] { "-png", "-r", "110", "-singlefile", pdf, Path.Combine(ui.Folder, "page") })
				{
					psi.ArgumentList.Add(a);
				}
				using Process p = Process.Start(psi)!;
				p.WaitForExit();
				Assert.Equal(0, p.ExitCode);
				File.Copy(Path.Combine(ui.Folder, "page.png"), target, overwrite: true);
			}
			else
			{
				// Without poppler, the map picture.
				File.WriteAllBytes(target, image.Png);
			}
		}
	}
}
