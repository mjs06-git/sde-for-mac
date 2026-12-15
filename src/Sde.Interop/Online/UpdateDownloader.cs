using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Sde.Interop.Online;

/// <summary>How a download ended.</summary>
public enum UpdateDownloadOutcome
{
	/// <summary>The zip matched its line in SHA256SUMS and is saved (see <see cref="UpdateDownloadResult.Path"/>).</summary>
	Verified,

	/// <summary>The zip did not match its SHA256SUMS line.</summary>
	HashMismatch,

	/// <summary>The release has no zip for this Mac, or no SHA256SUMS; nothing was saved.</summary>
	MissingAsset,

	/// <summary>SHA256SUMS has no line for the zip; nothing was saved.</summary>
	MissingChecksum,

	/// <summary>The person cancelled.</summary>
	Cancelled,

	/// <summary>Something else went wrong (no connection, a file too large, a download from the wrong host).</summary>
	Failed,
}

/// <summary>The answer to a download.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Path">The saved zip, only when verified.</param>
/// <param name="Message">What happened, in plain English, when it did not end verified.</param>
/// <param name="Detail">Technical detail for the log.</param>
public sealed record UpdateDownloadResult(UpdateDownloadOutcome Outcome, string Path, string Message, string Detail = null);

/// <summary>
/// Downloads a newer release's zip for this Mac, only when asked (from the Check for Updates sheet). It fetches the
/// release's SHA256SUMS first, then the zip to a temporary name in the chosen folder, and compares the zip's SHA-256
/// with its line. Only a match is kept: it gets the zip's own name (never over an existing file; " 2" is added like
/// Finder does) and the quarantine mark a browser download has, so macOS's Gatekeeper checks the app when it is
/// unzipped and opened. On failure SDE tries to remove the partial file and reports any cleanup error. It never unzips, installs or opens anything.
/// Addresses are used only when they are on github.com in SDE's repository (<see cref="UpdateChecker.IsDownloadUrl"/>);
/// GitHub sends them on to its file host, which must be HTTPS on <see cref="FileHosts"/>.
/// </summary>
public sealed class UpdateDownloader
{
	/// <summary>The hosts GitHub sends release downloads to (https only). GitHub's docs list them only as *.githubusercontent.com.</summary>
	public static readonly string[] FileHosts = { "release-assets.githubusercontent.com", "objects.githubusercontent.com" };

	/// <summary>The most of the zip that is ever accepted, whatever the release says.</summary>
	public const long MaxZipBytes = 500L * 1024 * 1024;

	/// <summary>The most of SHA256SUMS that is read; it has two short lines.</summary>
	public const int MaxSumsBytes = 64 * 1024;

	private const string SumsName = "SHA256SUMS";

	private readonly HttpClient _http;
	private readonly string _userAgent;

	/// <param name="http">The shared HTTP client (tests pass one whose handler answers without the network).</param>
	/// <param name="userAgent">The User-Agent to send: the app's name and version.</param>
	public UpdateDownloader(HttpClient http, string userAgent)
	{
		_http = http;
		_userAgent = userAgent;
	}

	/// <summary>The zip's name for a release and a Mac, such as "SDE-3.5.1-osx-arm64.zip"; null for a processor SDE isn't built for.</summary>
	public static string ZipName(string version, Architecture architecture) => architecture switch
	{
		Architecture.Arm64 => $"SDE-{version}-osx-arm64.zip",
		Architecture.X64 => $"SDE-{version}-osx-x64.zip",
		_ => null,
	};

	/// <summary>
	/// Downloads and checks the release's zip for <paramref name="architecture"/> into <paramref name="folder"/>.
	/// <paramref name="progress"/> gets the fraction of the zip received, 0 to 1. Never throws for a network, file or
	/// answer problem, or for a cancel: those come back in the result.
	/// </summary>
	public async Task<UpdateDownloadResult> DownloadAsync(ReleaseInfo release, string folder, Architecture architecture, IProgress<double> progress, CancellationToken ct)
	{
		string zipName = ZipName(release.Version, architecture);
		ReleaseAsset zip = release.Assets?.FirstOrDefault(a => a.Name == zipName);
		ReleaseAsset sums = release.Assets?.FirstOrDefault(a => a.Name == SumsName);
		if (zip == null || sums == null)
		{
			string which = zip == null ? (zipName ?? "a zip for this Mac's processor") : SumsName;
			return new UpdateDownloadResult(UpdateDownloadOutcome.MissingAsset, null,
				$"The release has no file named {which}, so SDE can't check a download. Use Open the Download Page instead.",
				"Assets: " + string.Join(", ", release.Assets?.Select(a => a.Name) ?? Array.Empty<string>()));
		}
		if (zip.Size <= 0 || zip.Size > MaxZipBytes)
		{
			return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, $"{zipName} is larger than SDE will download. Use Open the Download Page instead.", $"Stated size {zip.Size}");
		}

		string temp = Path.Combine(folder, ".SDE-update-" + Guid.NewGuid().ToString("N") + ".part");
		UpdateDownloadResult result = null;
		Exception cleanupError = null;
		try
		{
			result = await DownloadToFileAsync(zip, sums, zipName, folder, temp, progress, ct).ConfigureAwait(false);
		}
		finally
		{
			if (result?.Outcome != UpdateDownloadOutcome.Verified)
			{
				try
				{
					File.Delete(temp);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					cleanupError = ex;
				}
			}
		}
		return cleanupError == null ? result : result with
		{
			Message = $"{result.Message} SDE couldn't remove the partial file {Path.GetFileName(temp)}. Delete it before trying again.",
			Detail = $"{result.Detail} Cleanup failed: {cleanupError.Message}".Trim(),
		};
	}

	private async Task<UpdateDownloadResult> DownloadToFileAsync(ReleaseAsset zip, ReleaseAsset sums, string zipName,
		string folder, string temp, IProgress<double> progress, CancellationToken ct)
	{
		try
		{
			string expected;
			using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				limit.CancelAfter(TimeSpan.FromSeconds(30));
				try
				{
					byte[] bytes = await FetchAsync(sums.Url, MaxSumsBytes, null, null, limit.Token).ConfigureAwait(false);
					expected = FindHash(Encoding.UTF8.GetString(bytes), zipName);
				}
				catch (OperationCanceledException) when (!ct.IsCancellationRequested)
				{
					return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, "GitHub didn't answer in time. Check the internet connection and try again.", "SHA256SUMS timed out.");
				}
			}
			if (expected == null)
			{
				return new UpdateDownloadResult(UpdateDownloadOutcome.MissingChecksum, null,
					$"SHA256SUMS has no line for {zipName}, so SDE can't check the download. Nothing was saved.", "No matching line.");
			}

			Directory.CreateDirectory(folder);
			string actual;
			await using (FileStream file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
			{
				await FetchAsync(zip.Url, zip.Size, new HashingWriter(file, hash), progress, ct).ConfigureAwait(false);
				actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
			}
			if (actual != expected)
			{
				return new UpdateDownloadResult(UpdateDownloadOutcome.HashMismatch, null,
					$"{zipName} did not match the checksum in the release's SHA256SUMS. Use Open the Download Page to get a verified copy.", $"Expected {expected}, got {actual}.");
			}

			// The quarantine mark goes on while the file still has its temporary name, so it never sits unmarked under its real one.
			if (OperatingSystem.IsMacOS() && !SetQuarantine(temp))
			{
				return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, "SDE couldn't mark the download for macOS to check.", "setxattr failed.");
			}
			string final = MoveToFinalName(temp, folder, zipName);
			return new UpdateDownloadResult(UpdateDownloadOutcome.Verified, final, null);
		}
		catch (OperationCanceledException)
		{
			return new UpdateDownloadResult(UpdateDownloadOutcome.Cancelled, null, "The download was cancelled.");
		}
		catch (SizeLimitException ex)
		{
			return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, "GitHub sent more than the release says, so SDE stopped the download.", ex.Message);
		}
		catch (HttpRequestException ex)
		{
			return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, "Couldn't download from GitHub. Check the internet connection and try again.", ex.Message);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return new UpdateDownloadResult(UpdateDownloadOutcome.Failed, null, "SDE couldn't save the file in the Downloads folder.", ex.Message);
		}
	}

	/// <summary>The hash for <paramref name="fileName"/> from SHA256SUMS text ("hex  name" per line, as shasum writes), lower case; null when there is no line.</summary>
	public static string FindHash(string sums, string fileName)
	{
		foreach (Match m in Regex.Matches(sums, @"^([0-9a-fA-F]{64}) [ *](.+?)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant))
		{
			if (m.Groups[2].Value == fileName)
			{
				return m.Groups[1].Value.ToLowerInvariant();
			}
		}
		return null;
	}

	/// <summary>Where a download goes: <paramref name="name"/> in <paramref name="folder"/>, or "name 2.zip", "name 3.zip" when that exists. Never overwrites.</summary>
	private static string MoveToFinalName(string temp, string folder, string name)
	{
		string stem = Path.GetFileNameWithoutExtension(name);
		string ext = Path.GetExtension(name);
		for (int n = 1; ; n++)
		{
			string candidate = Path.Combine(folder, n == 1 ? name : $"{stem} {n}{ext}");
			try
			{
				File.Move(temp, candidate, overwrite: false);
				return candidate;
			}
			catch (IOException) when (File.Exists(candidate) && n < 1000)
			{
				// Taken (maybe a moment ago by something else): try the next number.
			}
		}
	}

	/// <summary>
	/// Gets <paramref name="url"/>. With <paramref name="sink"/> it streams into it (counting against
	/// <paramref name="maxBytes"/> and reporting progress); without, it returns the bytes. Refuses an answer that did
	/// not come from github.com or a file host in <see cref="FileHosts"/> over HTTPS.
	/// </summary>
	private async Task<byte[]> FetchAsync(string url, long maxBytes, Stream sink, IProgress<double> progress, CancellationToken ct)
	{
		if (!UpdateChecker.IsDownloadUrl(url))
		{
			throw new HttpRequestException("Not a release download address: " + url);
		}
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
		request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
		using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
		Uri final = response.RequestMessage?.RequestUri ?? request.RequestUri;
		bool fromGitHub = final.Scheme == Uri.UriSchemeHttps && final.IsDefaultPort && string.IsNullOrEmpty(final.UserInfo)
			&& (UpdateChecker.IsDownloadUrl(final.AbsoluteUri) || FileHosts.Contains(final.Host, StringComparer.OrdinalIgnoreCase));
		if (!fromGitHub)
		{
			throw new HttpRequestException("GitHub sent the download to an unexpected address: " + final.Host);
		}
		if (response.Content.Headers.ContentLength is long length && length > maxBytes)
		{
			throw new SizeLimitException($"Content-Length {length} is over {maxBytes}.");
		}
		await using Stream body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		Stream target = sink ?? new MemoryStream();
		byte[] chunk = new byte[64 * 1024];
		long total = 0;
		int read;
		while ((read = await body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
		{
			total += read;
			if (total > maxBytes)
			{
				throw new SizeLimitException($"More than {maxBytes} bytes arrived.");
			}
			await target.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
			progress?.Report((double)total / maxBytes);
		}
		return sink == null ? ((MemoryStream)target).ToArray() : null;
	}

	/// <summary>Marks the file as downloaded from the internet, as a browser does, so Gatekeeper checks what is unzipped from it.</summary>
	private static bool SetQuarantine(string path)
	{
		// Flags 0081, the time in hex and the downloading app, in the form a browser writes.
		byte[] value = Encoding.UTF8.GetBytes($"0081;{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x};SDE for Mac;");
		return SetXattr(path, "com.apple.quarantine", value, (nuint)value.Length, 0, 0) == 0;
	}

	[DllImport("libc", EntryPoint = "setxattr", SetLastError = true)]
	private static extern int SetXattr([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nuint size, uint position, int options);

	/// <summary>Reads the quarantine mark of a file (null when it has none); used by tests.</summary>
	internal static string GetQuarantine(string path)
	{
		byte[] buffer = new byte[256];
		int n = GetXattr(path, "com.apple.quarantine", buffer, (nuint)buffer.Length, 0, 0);
		return n < 0 ? null : Encoding.UTF8.GetString(buffer, 0, n);
	}

	[DllImport("libc", EntryPoint = "getxattr", SetLastError = true)]
	private static extern int GetXattr([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nuint size, uint position, int options);

	private sealed class SizeLimitException(string message) : Exception(message);

	/// <summary>Writes to the file and feeds the same bytes to the hash.</summary>
	private sealed class HashingWriter(Stream file, IncrementalHash hash) : Stream
	{
		public override bool CanRead => false;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() => file.Flush();
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

		public override void Write(ReadOnlySpan<byte> buffer)
		{
			hash.AppendData(buffer);
			file.Write(buffer);
		}

		public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
		{
			hash.AppendData(buffer.Span);
			await file.WriteAsync(buffer, ct).ConfigureAwait(false);
		}
	}
}
