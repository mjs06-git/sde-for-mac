using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core.Photos;
using Sde.Core.Records;
using SkiaSharp;

namespace Sde.App.Tests;

/// <summary>Timing of the editor's photo previews with and without the on-disk thumbnail cache.</summary>
public class ThumbnailCacheTests
{
	private readonly ITestOutputHelper _output;

	public ThumbnailCacheTests(ITestOutputHelper output)
	{
		_output = output;
	}

	/// <summary>A 4000 by 3000 JPEG with noise, so it is as costly to decode as a phone photo.</summary>
	internal static string BigPhoto(string folder, int seed)
	{
		string path = Path.Combine(folder, $"photo-{seed}.jpg");
		using SKBitmap bitmap = new SKBitmap(4000, 3000);
		Random rng = new Random(seed);
		using (SKCanvas canvas = new SKCanvas(bitmap))
		using (SKPaint paint = new SKPaint())
		{
			canvas.Clear(new SKColor((byte)(seed * 7), 120, 200));
			for (int i = 0; i < 400; i++)
			{
				paint.Color = new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
				canvas.DrawRect(rng.Next(4000), rng.Next(3000), rng.Next(600), rng.Next(600), paint);
			}
		}
		// Grain on top, as a phone's sensor leaves, so the file is several MB like a real photo.
		Span<byte> pixels = bitmap.GetPixelSpan();
		for (int i = 0; i < pixels.Length; i += 4)
		{
			int grain = rng.Next(-24, 25);
			pixels[i] = (byte)Math.Clamp(pixels[i] + grain, 0, 255);
			pixels[i + 1] = (byte)Math.Clamp(pixels[i + 1] + grain, 0, 255);
			pixels[i + 2] = (byte)Math.Clamp(pixels[i + 2] + grain, 0, 255);
		}
		using SKData data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
		File.WriteAllBytes(path, data.ToArray());
		return path;
	}

	private static async Task<long> OpenAllAsync(IReadOnlyList<string> paths)
	{
		Stopwatch clock = Stopwatch.StartNew();
		List<PhotoViewModel> rows = paths.Select(p => new PhotoViewModel(new AttachmentRecord { FileName = Path.GetFileName(p) }, p, () => { }, _ => { }, _ => { }, _ => { })).ToList();
		await Task.WhenAll(rows.Select(r => r.ThumbnailLoaded));
		clock.Stop();
		Assert.All(rows, r => Assert.NotNull(r.Thumbnail));
		return clock.ElapsedMilliseconds;
	}

	private static string Scratch()
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-thumb-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		return folder;
	}

	private static PhotoMarkup Marks(double y)
	{
		PhotoMarkup markup = new PhotoMarkup();
		markup.Shapes.Add(new MarkupShape { Kind = MarkupKinds.WaterLine, X1 = 0.1, Y1 = y, X2 = 0.9, Y2 = y });
		return markup;
	}

	[Fact]
	public void SecondRead_ComesFromTheCache_WithoutTheOriginalBeingDecoded()
	{
		string folder = Scratch();
		try
		{
			string photo = BigPhoto(folder, 1);
			ThumbnailCache cache = new ThumbnailCache(Path.Combine(folder, "cache"));
			byte[] first = cache.GetOrBuild(photo, null);
			Assert.NotNull(first);
			Assert.Single(Directory.GetFiles(cache.Folder, "*.jpg"));
			Assert.Empty(Directory.GetFiles(cache.Folder, "*.tmp"));
			// Overwrite the file with nothing but keep its size and time: only the cache can answer.
			string key = cache.KeyFor(photo, null);
			byte[] marker = { 1, 2, 3 };
			File.WriteAllBytes(Path.Combine(cache.Folder, key), marker);
			Assert.Equal(marker, cache.GetOrBuild(photo, null));
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public void ChangedPhoto_OrChangedMarks_MissTheCache()
	{
		string folder = Scratch();
		try
		{
			string photo = BigPhoto(folder, 2);
			ThumbnailCache cache = new ThumbnailCache(Path.Combine(folder, "cache"));
			string plain = cache.KeyFor(photo, null);
			Assert.Equal(plain, cache.KeyFor(photo, new PhotoMarkup()));
			string marked = cache.KeyFor(photo, Marks(0.5));
			Assert.NotEqual(plain, marked);
			Assert.NotEqual(marked, cache.KeyFor(photo, Marks(0.6)));
			File.SetLastWriteTimeUtc(photo, File.GetLastWriteTimeUtc(photo).AddMinutes(1));
			Assert.NotEqual(plain, cache.KeyFor(photo, null));
			File.WriteAllBytes(photo, File.ReadAllBytes(BigPhoto(folder, 3)));
			Assert.NotEqual(plain, cache.KeyFor(photo, null));
			Assert.Null(cache.KeyFor(Path.Combine(folder, "gone.jpg"), null));
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[AvaloniaFact]
	public async Task ACorruptCacheFile_FallsBackToDecodingThePhoto()
	{
		string folder = Scratch();
		try
		{
			string photo = BigPhoto(folder, 4);
			ThumbnailCache cache = ThumbnailCache.Shared;
			cache.GetOrBuild(photo, null);
			string file = Path.Combine(cache.Folder, cache.KeyFor(photo, null));
			File.WriteAllBytes(file, new byte[] { 0xFF, 0xD8, 0, 1, 2 });
			PhotoViewModel row = new PhotoViewModel(new AttachmentRecord { FileName = Path.GetFileName(photo) }, photo, () => { }, _ => { }, _ => { }, _ => { });
			await row.ThumbnailLoaded;
			Assert.NotNull(row.Thumbnail);
			Assert.True(new FileInfo(file).Length > 100, "the bad file was replaced");
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public void TheSizeCap_RemovesTheOldestFirst()
	{
		string folder = Scratch();
		try
		{
			ThumbnailCache cache = new ThumbnailCache(folder, maxBytes: 1000);
			DateTime start = DateTime.UtcNow.AddHours(-1);
			for (int i = 0; i < 10; i++)
			{
				string file = Path.Combine(folder, $"{i}.jpg");
				File.WriteAllBytes(file, new byte[200]);
				File.SetLastWriteTimeUtc(file, start.AddMinutes(i));
			}
			Assert.True(cache.Trim() > 0);
			string[] left = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n).ToArray();
			// 2000 bytes down to 900 or less: the four newest stay.
			Assert.Equal(new[] { "6.jpg", "7.jpg", "8.jpg", "9.jpg" }, left);
			Assert.Equal(0, cache.Trim());
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public async Task BuildInBackground_FillsTheCache_AndSkipsMissingFiles()
	{
		string folder = Scratch();
		try
		{
			List<string> photos = Enumerable.Range(10, 3).Select(i => BigPhoto(folder, i)).ToList();
			photos.Add(Path.Combine(folder, "gone.jpg"));
			ThumbnailCache cache = new ThumbnailCache(Path.Combine(folder, "cache"));
			await cache.BuildInBackground(photos);
			Assert.Equal(3, Directory.GetFiles(cache.Folder, "*.jpg").Length);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[AvaloniaFact]
	[Trait("Category", "Slow")] // a timing printout for item 33, not a check: CI skips it
	public async Task ThirtyLargePhotos_TimeToAllThumbnails_FirstAndSecondOpen()
	{
		string folder = Scratch();
		try
		{
			List<string> paths = Enumerable.Range(1, 30).Select(i => BigPhoto(folder, i + 100)).ToList();
			await OpenAllAsync(paths.Take(2).ToList()); // warms up the decoders
			// The way the editor made previews before the cache: decode every photo to 360 pixels.
			Stopwatch clock = Stopwatch.StartNew();
			await Task.WhenAll(paths.Select(p => Task.Run(() =>
			{
				using FileStream s = File.OpenRead(p);
				using Avalonia.Media.Imaging.Bitmap b = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(s, 360);
			})));
			long before = clock.ElapsedMilliseconds;
			long first = await OpenAllAsync(paths);
			long second = await OpenAllAsync(paths);
			_output.WriteLine($"30 photos: before the cache {before} ms, first open {first} ms, second open {second} ms");
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}
}
