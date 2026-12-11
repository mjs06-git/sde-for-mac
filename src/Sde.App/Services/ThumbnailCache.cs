using System.Security.Cryptography;
using System.Text;
using Sde.Core.Photos;
using Sde.Reports;

namespace Sde.App.Services;

/// <summary>
/// Small JPEG previews of photos kept on disk, so the editor doesn't decode every photo again each time it opens.
/// Each preview is named by a hash of the photo's file name, size, last-write time and marks, so a changed photo or
/// changed marks never finds an old preview. It is only a cache: it lives in the Caches folder (not the database
/// folder, so backups skip it), and anything unreadable is rebuilt from the photo.
/// </summary>
public sealed class ThumbnailCache
{
	/// <summary>Long edge of a plain preview, in pixels.</summary>
	public const int Edge = 360;

	/// <summary>Long edge of a preview with marks drawn on it, in pixels.</summary>
	public const int MarkedEdge = 480;

	/// <summary>The most room previews may take: about 10,000 of them.</summary>
	public const long DefaultMaxBytes = 200L * 1024 * 1024;

	// Changing how previews are made means changing this, so old ones are not found.
	private const string Recipe = "1";

	// The folder is checked for size after this many new previews, not on every read.
	private const int TrimEvery = 200;

	private readonly string _folder;
	private readonly long _maxBytes;
	private int _writes;

	public ThumbnailCache(string folder, long maxBytes = DefaultMaxBytes)
	{
		_folder = folder;
		_maxBytes = maxBytes;
	}

	/// <summary>
	/// The app's cache: ~/Library/Caches/SDE/thumbnails, or, when SDE_HOME is set (the tests set it), a "cache" folder
	/// inside it, so tests never write to a person's own folders.
	/// </summary>
	public static ThumbnailCache Shared { get; } = new ThumbnailCache(DefaultFolder());

	private static string DefaultFolder()
	{
		string home = Environment.GetEnvironmentVariable("SDE_HOME");
		return !string.IsNullOrEmpty(home)
			? Path.Combine(home, "cache", "thumbnails")
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "SDE", "thumbnails");
	}

	public string Folder => _folder;

	/// <summary>The cache file name for this photo and these marks, or null when the photo file isn't there.</summary>
	public string KeyFor(string photoPath, PhotoMarkup markup)
	{
		FileInfo info = new FileInfo(photoPath);
		if (!info.Exists)
		{
			return null;
		}
		bool marked = markup != null && !markup.IsEmpty;
		string text = string.Join("|", Recipe, info.Name, info.Length, info.LastWriteTimeUtc.Ticks, marked ? markup.ToJson() : "");
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 16) + ".jpg";
	}

	/// <summary>
	/// The preview's JPEG bytes: from the cache when there, otherwise made from the photo and kept. Null when the photo
	/// can't be read as a picture. <paramref name="rebuild"/> skips the cache (for a file that turned out unreadable).
	/// </summary>
	public byte[] GetOrBuild(string photoPath, PhotoMarkup markup, bool rebuild = false)
	{
		string key = KeyFor(photoPath, markup);
		if (key == null)
		{
			return null;
		}
		string file = Path.Combine(_folder, key);
		if (!rebuild)
		{
			try
			{
				if (File.Exists(file))
				{
					return File.ReadAllBytes(file);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Read as a miss below.
			}
		}
		bool marked = markup != null && !markup.IsEmpty;
		if (PhotoMarkupRenderer.Render(photoPath, marked ? markup : null, marked ? MarkedEdge : Edge) is not (byte[] jpeg, _, _))
		{
			return null;
		}
		Store(file, jpeg);
		return jpeg;
	}

	/// <summary>Makes any missing previews one at a time on a low-priority thread, without blocking the caller.</summary>
	public Task BuildInBackground(IReadOnlyList<string> photoPaths)
	{
		List<string> paths = photoPaths.ToList();
		return Task.Factory.StartNew(() =>
		{
			Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
			foreach (string path in paths)
			{
				try
				{
					GetOrBuild(path, null);
				}
				catch (Exception ex) when (ex is not OutOfMemoryException)
				{
					AppLog.Write("Couldn't make a photo preview", ex);
				}
			}
		}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
	}

	/// <summary>
	/// Keeps the folder under the size limit: when previews take more, the ones written longest ago are deleted until
	/// they take 90% of it. Returns the bytes freed.
	/// </summary>
	public long Trim()
	{
		if (!Directory.Exists(_folder))
		{
			return 0;
		}
		List<FileInfo> files = new DirectoryInfo(_folder).EnumerateFiles("*.jpg").ToList();
		long total = files.Sum(f => f.Length);
		if (total <= _maxBytes)
		{
			return 0;
		}
		long target = _maxBytes / 10 * 9;
		long freed = 0;
		foreach (FileInfo file in files.OrderBy(f => f.LastWriteTimeUtc))
		{
			if (total - freed <= target)
			{
				break;
			}
			try
			{
				long length = file.Length;
				file.Delete();
				freed += length;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// In use: left for next time.
			}
		}
		return freed;
	}

	/// <summary>Writes to a temporary file and moves it into place, so a crash never leaves a half-written preview.</summary>
	private void Store(string file, byte[] jpeg)
	{
		try
		{
			Directory.CreateDirectory(_folder);
			string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
			File.WriteAllBytes(temp, jpeg);
			File.Move(temp, file, overwrite: true);
			if (Interlocked.Increment(ref _writes) % TrimEvery == 1)
			{
				_ = Task.Run(Trim);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// The preview still shows this time; it just isn't kept.
		}
	}
}
