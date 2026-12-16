using SkiaSharp;

namespace Sde.Reports;

/// <summary>
/// The community's logo, drawn at the left of every PDF report's header (null: none). The app sets it from the open
/// database (Settings, Reports and letters).
/// shortcut: one logo for the whole process, which is right while a process has one database open; pass it through the
/// report options if reports are ever made for several databases at once.
/// </summary>
public static class ReportLogo
{
	/// <summary>The largest logo accepted: a header image doesn't need more, and it is stored in the database.</summary>
	public const int MaxBytes = 1024 * 1024;

	/// <summary>A PNG or JPEG image's bytes, or null.</summary>
	public static byte[] Image { get; set; }

	/// <summary>
	/// Sets <see cref="Image"/> from a database's stored logo (or null). One stored before 4.0.2 wasn't re-encoded, so it
	/// is here. An unsupported or oversized logo is left out of reports.
	/// </summary>
	public static void Use(byte[] stored) => Image = Normalized(stored);

	/// <summary>True for a PNG or JPEG file no bigger than <see cref="MaxBytes"/>, the formats the PDF writer reads.</summary>
	public static bool IsUsable(byte[] bytes) =>
		bytes != null && bytes.Length is > 8 and <= MaxBytes
		&& (bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) || (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF));

	/// <summary>The tallest logo kept, in pixels: the header draws it about a quarter inch high, so this is well over print resolution.</summary>
	public const int MaxHeight = 300;

	private const int MaxWidth = 1200;
	private const int MaxSourceEdge = 8192;
	private const long MaxSourcePixels = 25_000_000;

	/// <summary>
	/// The picture re-encoded as a bounded 32-bit PNG, which the PDF writer always embeds
	/// (it drops some others, such as 1-bit grayscale PNGs, from every page). Null when unreadable or oversized.
	/// </summary>
	public static byte[] Normalized(byte[] picture)
	{
		// SKBitmap.Decode throws on a header with nothing readable after it; a codec that can't be made is null instead.
		using SKCodec codec = picture is { Length: > 0 } ? SKCodec.Create(new MemoryStream(picture)) : null;
		if (codec == null)
		{
			return null;
		}
		SKImageInfo source = codec.Info;
		if (source.Width is <= 0 or > MaxSourceEdge || source.Height is <= 0 or > MaxSourceEdge
			|| (long)source.Width * source.Height > MaxSourcePixels)
		{
			return null;
		}
		SKImageInfo pixels = source.WithColorType(SKColorType.Rgba8888);
		using SKBitmap decoded = new SKBitmap();
		if (!decoded.TryAllocPixels(pixels) || codec.GetPixels(pixels, decoded.GetPixels()) != SKCodecResult.Success)
		{
			return null;
		}
		double scale = Math.Min(1, Math.Min((double)MaxWidth / source.Width, (double)MaxHeight / source.Height));
		int width = Math.Max(1, (int)Math.Round(source.Width * scale));
		int height = Math.Max(1, (int)Math.Round(source.Height * scale));
		using SKBitmap rgba = decoded.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKCubicResampler.Mitchell));
		using SKData data = rgba?.Encode(SKEncodedImageFormat.Png, 100);
		return data?.ToArray();
	}
}
