using System.Net;
using System.Text;
using SkiaSharp;

namespace Sde.App.Tests;

/// <summary>Synthetic field photos: real (small) JPEG pictures with an EXIF block holding a date and GPS position.</summary>
internal static class FieldPhotos
{
	/// <summary>A 480×360 JPEG (or <paramref name="width"/> wide, 4:3, as noise when over 480) of a plain colour with a darker band, plus the given EXIF date and position.</summary>
	public static byte[] Jpeg(SKColor colour, DateTime? takenOn = null, double? latitude = null, double? longitude = null, int width = 480)
	{
		using SKBitmap bitmap = new SKBitmap(width, width * 3 / 4);
		using (SKCanvas canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(colour);
			using SKPaint band = new SKPaint { Color = colour.WithAlpha(255).WithRed((byte)(colour.Red / 2)).WithGreen((byte)(colour.Green / 2)).WithBlue((byte)(colour.Blue / 2)) };
			canvas.DrawRect(0, 240, 480, 120, band);
		}
		if (width > 480)
		{
			// Noise, so a large picture stays large when compressed (a flat one would not).
			Random noise = new Random(7);
			for (int y = 0; y < bitmap.Height; y++)
			{
				for (int x = 0; x < bitmap.Width; x++)
				{
					bitmap.SetPixel(x, y, new SKColor((byte)noise.Next(256), (byte)noise.Next(256), (byte)noise.Next(256)));
				}
			}
		}
		using SKData data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);
		byte[] picture = data.ToArray();
		if (takenOn == null && latitude == null)
		{
			return picture;
		}
		byte[] exif = SyntheticJpeg.ExifSegment(takenOn, latitude, longitude);
		using MemoryStream jpeg = new MemoryStream();
		jpeg.Write(picture, 0, 2);                         // SOI
		jpeg.Write(exif);                                  // APP1 "Exif"
		jpeg.Write(picture, 2, picture.Length - 2);        // the rest of the picture
		return jpeg.ToArray();
	}

	/// <summary>
	/// A made-up 960×720 photo of a house wall after a flood (sky, lap siding, a window, a door, a darker stain below the
	/// water line at 62% down), for the markup screenshots.
	/// </summary>
	public static byte[] Wall()
	{
		using SKBitmap bitmap = new SKBitmap(960, 720);
		using (SKCanvas canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(new SKColor(0xB8, 0xD4, 0xE8));
			using SKPaint siding = new SKPaint { Color = new SKColor(0xE9, 0xE2, 0xD3) };
			using SKPaint seam = new SKPaint { Color = new SKColor(0xC9, 0xC0, 0xAE), StrokeWidth = 2 };
			canvas.DrawRect(0, 90, 960, 630, siding);
			for (int y = 110; y < 720; y += 26)
			{
				canvas.DrawLine(0, y, 960, y, seam);
			}
			using SKPaint trim = new SKPaint { Color = new SKColor(0xFA, 0xFA, 0xF7) };
			using SKPaint glass = new SKPaint { Color = new SKColor(0x5D, 0x6D, 0x7E) };
			canvas.DrawRect(110, 210, 230, 190, trim);
			canvas.DrawRect(124, 224, 202, 162, glass);
			using SKPaint door = new SKPaint { Color = new SKColor(0x7B, 0x4A, 0x2E) };
			canvas.DrawRect(560, 250, 150, 470, trim);
			canvas.DrawRect(574, 264, 122, 456, door);
			using SKPaint stain = new SKPaint { Color = new SKColor(0x6B, 0x5A, 0x3E, 0x70) };
			canvas.DrawRect(0, 446, 960, 274, stain);
			using SKPaint ground = new SKPaint { Color = new SKColor(0x5E, 0x55, 0x45) };
			canvas.DrawRect(0, 690, 960, 30, ground);
		}
		using SKData data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 85);
		return data.ToArray();
	}
}

/// <summary>Answers the online services from the recorded fixtures (tests never touch the network).</summary>
internal sealed class FakeOnline : HttpMessageHandler
{
	private readonly Func<Uri, (HttpStatusCode Status, string Body)> _answer;

	public FakeOnline(Func<Uri, (HttpStatusCode, string)> answer) => _answer = answer;

	public List<string> Urls { get; } = new();

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		lock (Urls)
		{
			Urls.Add(request.RequestUri.AbsoluteUri);
		}
		(HttpStatusCode status, string body) = _answer(request.RequestUri);
		return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
	}

	public static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "online", name));

	/// <summary>The Census geocoder finds the address; the flood map says zone AE with a BFE, the panel and the community.</summary>
	public static FakeOnline Recorded(string zone = "nfhl-zone-ae.json") => new FakeOnline(uri =>
	{
		string file = uri.Host.Contains("geocoding", StringComparison.Ordinal) ? "census-capitol-match.json"
			: uri.AbsolutePath.Contains("/28/query", StringComparison.Ordinal) ? zone
			: uri.AbsolutePath.Contains("/3/query", StringComparison.Ordinal) ? "nfhl-panel.json"
			: uri.AbsolutePath.Contains("/22/query", StringComparison.Ordinal) ? "nfhl-community.json"
			: null;
		return file == null ? (HttpStatusCode.NotFound, "{}") : (HttpStatusCode.OK, Fixture(file));
	});

	/// <summary>Every request fails with a server error.</summary>
	public static FakeOnline Down() => new FakeOnline(_ => (HttpStatusCode.ServiceUnavailable, "<html>Service Unavailable</html>"));
}
