using System.Diagnostics;
using MetadataExtractor.Formats.Jpeg;
using Sde.Interop.Photos;

namespace Sde.App.Services;

/// <summary>A stored JPEG whose long edge is over the chosen size.</summary>
public sealed record DownsizeCandidate(string Path, long Bytes, int LongEdge);

/// <summary>
/// Shrinks stored photos with macOS's built-in <c>sips</c> (the tool <see cref="PhotoConversion"/> uses). Only JPEG
/// files are touched: HEIC photos are already converted to JPEG when added, and other formats (PNG, TIFF) are left
/// alone because sips can't be relied on to keep their date and position. Each photo is written to a temporary file
/// next to it and moved over the original only when it is smaller and still has the same EXIF date and GPS position,
/// so a photo is always either untouched or fully replaced. Markup is stored as fractions of the photo, so it stays in
/// place at any size.
/// </summary>
public static class PhotoDownsizer
{
	/// <summary>The long edges the Settings list offers, in pixels.</summary>
	public static readonly int[] Edges = { 4000, 3000, 2000 };

	/// <summary>JPEG quality of the shrunken copy.</summary>
	public const int Quality = 85;

	private const string TempPrefix = "shrinking-";

	/// <summary>The JPEG files among <paramref name="paths"/> whose long edge is over <paramref name="maxEdge"/>.</summary>
	public static List<DownsizeCandidate> Find(IEnumerable<string> paths, int maxEdge, CancellationToken cancel = default)
	{
		List<DownsizeCandidate> found = new List<DownsizeCandidate>();
		foreach (string path in paths.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg"))
		{
			cancel.ThrowIfCancellationRequested();
			try
			{
				JpegDirectory jpeg = MetadataExtractor.ImageMetadataReader.ReadMetadata(path).OfType<JpegDirectory>().FirstOrDefault();
				int edge = jpeg == null ? 0 : Math.Max(jpeg.GetImageWidth(), jpeg.GetImageHeight());
				if (edge > maxEdge)
				{
					found.Add(new DownsizeCandidate(path, new FileInfo(path).Length, edge));
				}
			}
			catch (Exception ex) when (ex is MetadataExtractor.ImageProcessingException or IOException or MetadataExtractor.MetadataException)
			{
				// Not a readable JPEG: leave it alone.
			}
		}
		return found;
	}

	/// <summary>A rough size after shrinking: the file's size scaled by the change in pixels.</summary>
	public static long EstimatedSaving(DownsizeCandidate c, int maxEdge) => (long)(c.Bytes * (1 - Math.Pow((double)maxEdge / c.LongEdge, 2)));

	/// <summary>
	/// Shrinks each photo in turn, calling <paramref name="done"/> with the number finished and the bytes saved so far after each one. Stopping
	/// (<paramref name="cancel"/>) is checked between photos, so every photo is untouched or fully replaced. Returns the bytes saved.
	/// </summary>
	public static long ShrinkAll(IReadOnlyList<DownsizeCandidate> photos, int maxEdge, Action<int, long> done, CancellationToken cancel)
	{
		long saved = 0;
		for (int i = 0; i < photos.Count; i++)
		{
			cancel.ThrowIfCancellationRequested();
			saved += Shrink(photos[i], maxEdge);
			done(i + 1, saved);
		}
		return saved;
	}

	/// <summary>
	/// Shrinks one photo. Returns the bytes saved, or 0 when it was left as it was (it wouldn't get smaller, or the copy
	/// lost the date or position). Throws <see cref="IOException"/> when sips fails; the photo is untouched then too.
	/// </summary>
	public static long Shrink(DownsizeCandidate c, int maxEdge)
	{
		string temp = Path.Combine(Path.GetDirectoryName(c.Path)!, TempPrefix + Guid.NewGuid().ToString("N")[..8] + ".tmp");
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("/usr/bin/sips") { RedirectStandardOutput = true, RedirectStandardError = true };
			foreach (string a in new[] { "-Z", maxEdge.ToString(), "-s", "format", "jpeg", "-s", "formatOptions", Quality.ToString(), c.Path, "--out", temp })
			{
				psi.ArgumentList.Add(a);
			}
			using Process p = Process.Start(psi) ?? throw new IOException("Couldn't start sips.");
			Task<string> error = p.StandardError.ReadToEndAsync();
			_ = p.StandardOutput.ReadToEndAsync();
			if (!p.WaitForExit(TimeSpan.FromMinutes(1)))
			{
				p.Kill(entireProcessTree: true);
				throw new IOException($"Shrinking {Path.GetFileName(c.Path)} took longer than a minute.");
			}
			p.WaitForExit();
			if (p.ExitCode != 0 || !File.Exists(temp))
			{
				throw new IOException($"Couldn't shrink {Path.GetFileName(c.Path)}. {error.Result.Trim()}");
			}
			long after = new FileInfo(temp).Length;
			if (after >= c.Bytes || !SameDateAndPosition(PhotoMetadata.Read(c.Path), PhotoMetadata.Read(temp)))
			{
				return 0;
			}
			File.Move(temp, c.Path, overwrite: true);
			return c.Bytes - after;
		}
		finally
		{
			if (File.Exists(temp))
			{
				File.Delete(temp);
			}
		}
	}

	private static bool SameDateAndPosition(PhotoInfo before, PhotoInfo after) =>
		before.TakenOn == after.TakenOn
		&& (before.Latitude == null ? after.Latitude == null : after.Latitude != null && Math.Abs(before.Latitude.Value - after.Latitude.Value) < 1e-4)
		&& (before.Longitude == null ? after.Longitude == null : after.Longitude != null && Math.Abs(before.Longitude.Value - after.Longitude.Value) < 1e-4);
}
