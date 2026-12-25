using System.Diagnostics;

namespace Sde.App.Services;

/// <summary>
/// iPhones save photos as HEIC, which FEMA's SDE (Windows), the PDF reports and the thumbnails can't read. Such photos
/// are converted to JPEG with macOS's built-in <c>sips</c> as they are added; other formats are kept as they are.
/// </summary>
public static class PhotoConversion
{
	private static readonly string[] Convertible = { ".heic", ".heif" };

	/// <summary>How long one conversion may take.</summary>
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

	/// <summary>
	/// How many photos a batch (a folder, or a pile dropped on the editor) copies and converts at a time: half the
	/// Mac's cores, as sips keeps about one busy. The phone form has a limit of its own (two, in FieldServer), so
	/// neither waits for the other.
	/// </summary>
	public static int AtOnce { get; } = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

	/// <summary>
	/// The file to store: <paramref name="path"/> itself, or a JPEG copy in <paramref name="tempFolder"/>.
	/// Throws <see cref="IOException"/> when a conversion fails.
	/// </summary>
	public static string Compatible(string path, string tempFolder)
	{
		if (!Convertible.Contains(Path.GetExtension(path).ToLowerInvariant()))
		{
			return path;
		}
		Directory.CreateDirectory(tempFolder);
		string jpeg = Path.Combine(tempFolder, Path.GetFileNameWithoutExtension(path) + "-" + Guid.NewGuid().ToString("N")[..8] + ".jpg");
		ProcessStartInfo psi = new ProcessStartInfo("/usr/bin/sips") { RedirectStandardOutput = true, RedirectStandardError = true };
		foreach (string a in new[] { "-s", "format", "jpeg", "-s", "formatOptions", "90", path, "--out", jpeg })
		{
			psi.ArgumentList.Add(a);
		}
		using Process p = Process.Start(psi) ?? throw new IOException("Couldn't start sips to convert " + Path.GetFileName(path));
		// Both streams are read as sips writes them, so neither can fill up and stall it, and the wait can time out.
		Task<string> output = p.StandardOutput.ReadToEndAsync();
		Task<string> error = p.StandardError.ReadToEndAsync();
		if (!p.WaitForExit(Timeout))
		{
			try
			{
				p.Kill(entireProcessTree: true);
			}
			catch (InvalidOperationException)
			{
				// It ended just now.
			}
			File.Delete(jpeg);
			throw new IOException($"Couldn't convert {Path.GetFileName(path)} to JPEG: it took longer than a minute.");
		}
		p.WaitForExit();
		_ = output.Result;
		if (p.ExitCode != 0 || !File.Exists(jpeg))
		{
			throw new IOException($"Couldn't convert {Path.GetFileName(path)} to JPEG. {error.Result.Trim()}");
		}
		return jpeg;
	}
}
