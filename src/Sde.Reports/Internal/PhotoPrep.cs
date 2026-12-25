using Sde.Core.Photos;
using SkiaSharp;

namespace Sde.Reports.Internal;

/// <summary>
/// Makes a photo fit for a PDF: turned upright (phone cameras store portrait photos sideways plus an EXIF
/// orientation flag, which PDF viewers ignore), shrunk to <see cref="MaxEdge"/> pixels on the long side (a 12 MP
/// photo printed 3 inches wide doesn't need 4,000 pixels), and re-encoded as JPEG. The file on disk is not changed.
/// FEMA's ReportViewer embedded photos as they were, so its PDFs could run to hundreds of megabytes.
/// SkiaSharp also reads GIF and WebP, which PDFsharp can't embed directly.
/// </summary>
internal static class PhotoPrep
{
	/// <summary>Long edge in pixels: about 300 dpi at the largest size a report prints a photo (about 5 inches).</summary>
	public const int MaxEdge = 1600;

	public const int JpegQuality = 85;

	/// <summary>
	/// The upright, resized JPEG and its size, with <paramref name="markup"/> drawn on it when given, or null when the
	/// file isn't an image Skia can read.
	/// </summary>
	public static (byte[] Jpeg, int Width, int Height)? Prepare(string path, PhotoMarkup markup = null, int maxEdge = MaxEdge)
	{
		using SKCodec codec = SKCodec.Create(path);
		if (codec == null || codec.Info.Width == 0 || codec.Info.Height == 0)
		{
			return null;
		}
		SKSizeI full = codec.Info.Size;
		double scale = Math.Min(1.0, (double)maxEdge / Math.Max(full.Width, full.Height));
		// JPEG decodes straight to 1/8, 2/8 … of its size: take the smallest that still covers the output, so a 12 MP photo
		// becomes about 1,500 pixels wide in memory instead of 4,000 (7 MB, not 48), and libjpeg does less work.
		using SKBitmap decoded = SKBitmap.Decode(codec, codec.Info.WithSize(DecodeSize(codec, scale, maxEdge)));
		if (decoded == null || decoded.Width == 0 || decoded.Height == 0)
		{
			return null;
		}

		SKEncodedOrigin origin = codec.EncodedOrigin;
		int w = Math.Max(1, (int)Math.Round(full.Width * scale));
		int h = Math.Max(1, (int)Math.Round(full.Height * scale));
		bool quarterTurn = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
		int outW = quarterTurn ? h : w;
		int outH = quarterTurn ? w : h;

		using SKBitmap output = new SKBitmap(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul);
		using (SKCanvas canvas = new SKCanvas(output))
		{
			canvas.Clear(SKColors.White); // JPEG has no transparency; transparent PNG areas print white
			canvas.SetMatrix(Orientation(origin, outW, outH));
			decoded.SetImmutable();   // so the image shares the decoded pixels instead of copying them (about 48 MB for 12 MP)
			using SKImage image = SKImage.FromBitmap(decoded);
			// The cubic filter reads 4 pixels across. Shrinking further than that (a big PNG) would skip pixels and turn
			// siding or shingles into stripes, so average first.
			SKSamplingOptions sampling = decoded.Width > w * 4
				? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
				: new SKSamplingOptions(SKCubicResampler.Mitchell);
			canvas.DrawImage(image, SKRect.Create(0, 0, w, h), sampling);
			canvas.ResetMatrix();
			PhotoMarkupRenderer.Draw(canvas, markup, outW, outH);
		}
		using SKData data = output.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
		return data == null ? null : (data.ToArray(), outW, outH);
	}

	/// <summary>
	/// The smallest size the codec can decode to whose long edge is still at least <paramref name="maxEdge"/> (or the
	/// full size): formats that can't decode smaller (PNG, GIF) always answer their full size.
	/// </summary>
	internal static SKSizeI DecodeSize(SKCodec codec, double scale, int maxEdge)
	{
		SKSizeI full = codec.Info.Size;
		if (scale >= 1.0)
		{
			return full;
		}
		for (float s = (float)scale; s < 1f; s += 0.125f)
		{
			SKSizeI size = codec.GetScaledDimensions(s);
			if (Math.Max(size.Width, size.Height) >= maxEdge)
			{
				return size;
			}
		}
		return full;
	}

	/// <summary>Maps the stored image (drawn at 0,0) onto the upright output, for each EXIF orientation (1–8).</summary>
	private static SKMatrix Orientation(SKEncodedOrigin origin, int outW, int outH) => origin switch
	{
		// x' = ScaleX·x + SkewX·y + TransX;  y' = SkewY·x + ScaleY·y + TransY
		SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, outW, 0, 1, 0, 0, 0, 1),        // 2: mirrored
		SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, outW, 0, -1, outH, 0, 0, 1), // 3: upside down
		SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, outH, 0, 0, 1),      // 4: mirrored, upside down
		SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),             // 5: transposed
		SKEncodedOrigin.RightTop => new SKMatrix(0, -1, outW, 1, 0, 0, 0, 0, 1),        // 6: turn 90° clockwise (phone held upright)
		SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, outW, -1, 0, outH, 0, 0, 1), // 7: transverse
		SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, outH, 0, 0, 1),      // 8: turn 90° anticlockwise
		_ => SKMatrix.Identity,
	};
}
