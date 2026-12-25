using System.Net;
using System.Reflection;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Sde.App.Maps;

/// <summary>A tile's bytes, and in plain English why it couldn't be downloaded (null when it could).</summary>
/// <param name="Bytes">The picture, or null when there is none.</param>
/// <param name="Problem">Why it couldn't be downloaded, or null.</param>
/// <param name="Refresh">
/// Set when <paramref name="Bytes"/> is an old copy being downloaded again in the background: ends with why that
/// couldn't be done, or null.
/// </param>
public readonly record struct TileFetch(byte[] Bytes, string Problem, Task<string> Refresh = null);

/// <summary>
/// Map tiles on disk and from the web. Every tile, whoever asks for it, goes through <see cref="FetchAsync"/>: it is
/// read from a folder on disk (so a place you looked at yesterday still shows with no internet) while it is younger
/// than <see cref="MaxAge"/>, and only otherwise downloaded, a few at a time, and kept. The map engine's tile source
/// (<see cref="SdeTileSource"/>) uses that; <see cref="TryGet"/> also keeps decoded tiles in memory for code that draws
/// tiles itself.
/// </summary>
public sealed class TileCache
{
	/// <summary>Tiles on disk older than this are downloaded again (the old one is kept if that fails, and shown on the map meanwhile).</summary>
	public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

	private const int MaxInMemory = 400;
	private const int MaxDownloadsAtOnce = 4;

	/// <summary>How many of the four may be refreshing old tiles already on screen, so a missing tile never waits behind them all.</summary>
	private const int MaxRefreshesAtOnce = 2;
	private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);

	private readonly string _folder;
	private readonly Func<string, CancellationToken, Task<byte[]>> _download;
	private readonly Dictionary<string, Bitmap> _memory = new();
	private readonly Queue<string> _order = new();
	private readonly HashSet<string> _loading = new();
	private readonly Dictionary<string, DateTime> _failed = new();
	private readonly SemaphoreSlim _slots = new SemaphoreSlim(MaxDownloadsAtOnce);
	private readonly SemaphoreSlim _refreshSlots = new SemaphoreSlim(MaxRefreshesAtOnce);
	private readonly Dictionary<string, Task<string>> _refreshes = new();
	private readonly CancellationTokenSource _stop = new CancellationTokenSource();
	private int _downloads;
	private int _diskReads;

	/// <param name="folder">Where tiles are kept on disk (created when the first one is saved).</param>
	/// <param name="download">
	/// Gets the bytes at a web address; null uses <see cref="DefaultDownload"/>, or <see cref="DownloadAsync"/> with
	/// SDE's own HTTP client when that isn't set.
	/// </param>
	public TileCache(string folder, Func<string, CancellationToken, Task<byte[]>> download = null)
	{
		_folder = folder;
		_download = download ?? DefaultDownload ?? ((url, cancel) => DownloadAsync(Http.Client, url, cancel));
		// Made on the screen's thread; background downloads report back to this dispatcher, never to whatever
		// Dispatcher.UIThread is when they finish (in the headless tests that can be the next test's).
		_ui = Dispatcher.UIThread;
	}

	private readonly Dispatcher _ui;

	/// <summary>
	/// The downloader a cache made without one uses. Null (the app) means the network; the UI tests set one that
	/// answers with made-up tiles, so no test goes online.
	/// </summary>
	public static Func<string, CancellationToken, Task<byte[]>> DefaultDownload { get; set; }

	/// <summary>
	/// How SDE names itself to the tile server, with the app's version: OpenStreetMap's tile rules ask every app to say
	/// who it is.
	/// </summary>
	public static string UserAgent { get; } = "SDE-for-Mac/"
		+ (typeof(TileCache).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1")
		+ " (Substantial Damage Estimator)";

	/// <summary>
	/// An HTTP client for map tiles that sends <see cref="UserAgent"/>. With no handler it uses the network; tests pass
	/// one that answers without it.
	/// </summary>
	public static HttpClient CreateClient(HttpMessageHandler handler = null)
	{
		HttpClient c = handler == null ? new HttpClient() : new HttpClient(handler);
		c.Timeout = TimeSpan.FromSeconds(15);
		c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
		return c;
	}

	/// <summary>Gets one tile's bytes. An answer other than success throws HttpRequestException with its status code.</summary>
	public static async Task<byte[]> DownloadAsync(HttpClient client, string url, CancellationToken cancel)
	{
		using HttpResponseMessage response = await client.GetAsync(url, cancel).ConfigureAwait(false);
		response.EnsureSuccessStatusCode();
		return await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
	}

	/// <summary>Raised on the screen's thread when a tile has arrived or could not be had, so the map should redraw.</summary>
	public event Action Changed;

	/// <summary>Raised on the screen's thread (once per failed tile) with a plain-English reason when a tile could not be downloaded.</summary>
	public event Action<string> DownloadFailed;

	/// <summary>Tiles that could not be downloaded since the last <see cref="ResetFailures"/>.</summary>
	public int FailureCount { get; private set; }

	/// <summary>Tiles downloaded so far (all callers).</summary>
	public int Downloads => _downloads;

	/// <summary>Tiles read from the folder on disk so far (all callers).</summary>
	public int DiskReads => _diskReads;

	/// <summary>Where the tiles are kept.</summary>
	public string Folder => _folder;

	/// <summary>
	/// The disk-or-download step: tile z/x/y of <paramref name="basemap"/> from the folder while it is younger than
	/// <see cref="MaxAge"/>, otherwise downloaded (at most four at a time) and kept. When a download fails, an older copy
	/// is used if there is one, and the reason is given either way. <paramref name="scale"/> 2 asks for a Retina tile
	/// where the service draws them (they are kept apart from the ordinary ones). Safe to call from any thread.
	/// </summary>
	/// <param name="oldAtOnce">
	/// For a map on screen: a tile past <see cref="MaxAge"/> is returned at once and downloaded again in the background
	/// (<see cref="TileFetch.Refresh"/>) for the next view, so a slow connection doesn't hold up tiles that are on disk.
	/// Printing and keeping an area offline leave it off, and wait for the new tile; FEMA's flood zones always wait.
	/// </param>
	public async Task<TileFetch> FetchAsync(Basemap basemap, int z, int x, int y, int scale, CancellationToken cancel, bool oldAtOnce = false)
	{
		int factor = basemap.HasRetinaTiles && scale > 1 ? 2 : 1;
		string path = PathOf(Key(basemap, z, x, y) + (factor > 1 ? "@2x" : ""));
		string url = basemap.TileUrl(z, x, y, factor);
		byte[] stale = null;
		if (File.Exists(path))
		{
			try
			{
				// The age first: a background refresh may replace the file during the read, and bytes read before it
				// must not pass for the new tile.
				DateTime written = File.GetLastWriteTimeUtc(path);
				byte[] onDisk = await File.ReadAllBytesAsync(path, cancel).ConfigureAwait(false);
				if (DateTime.UtcNow - written < MaxAge)
				{
					Interlocked.Increment(ref _diskReads);
					return new TileFetch(onDisk, null);
				}
				// A flood zone map must not look current when it isn't, so its old tiles always wait for the new one.
				if (oldAtOnce && basemap != TileOverlays.FloodZones)
				{
					Interlocked.Increment(ref _diskReads);
					return new TileFetch(onDisk, null, Refresh(url, path, cancel));
				}
				stale = onDisk;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Unreadable on disk: download it again.
			}
		}
		using CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
		return await DownloadAndKeepAsync(url, path, stale, both.Token).ConfigureAwait(false);
	}

	/// <summary>Downloads an old tile again in the background, or joins the download already doing so.</summary>
	private Task<string> Refresh(string url, string path, CancellationToken cancel)
	{
		lock (_refreshes)
		{
			if (!_refreshes.TryGetValue(path, out Task<string> refresh))
			{
				CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
				refresh = Task.Run(() => RefreshAsync(url, path, both));
				_refreshes[path] = refresh;
			}
			return refresh;
		}
	}

	private async Task<string> RefreshAsync(string url, string path, CancellationTokenSource stop)
	{
		using CancellationTokenSource both = stop;
		try
		{
			await _refreshSlots.WaitAsync(both.Token).ConfigureAwait(false);
			try
			{
				return (await DownloadAndKeepAsync(url, path, null, both.Token).ConfigureAwait(false)).Problem;
			}
			finally
			{
				_refreshSlots.Release();
			}
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		finally
		{
			lock (_refreshes)
			{
				_refreshes.Remove(path);
			}
		}
	}

	/// <summary>Downloads a tile when one of the four turns is free, and keeps it; <paramref name="stale"/> is used if that fails.</summary>
	private async Task<TileFetch> DownloadAndKeepAsync(string url, string path, byte[] stale, CancellationToken cancel)
	{
		try
		{
			await _slots.WaitAsync(cancel).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			return new TileFetch(stale, null);
		}
		byte[] bytes;
		try
		{
			bytes = await _download(url, cancel).ConfigureAwait(false);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException && !cancel.IsCancellationRequested)
		{
			return new TileFetch(stale, DownloadProblem(ex));
		}
		catch (OperationCanceledException)
		{
			return new TileFetch(stale, null);
		}
		finally
		{
			_slots.Release();
		}
		Interlocked.Increment(ref _downloads);
		Save(path, bytes);
		return new TileFetch(bytes, null);
	}

	/// <summary>Tells the page a tile couldn't be had (from any thread): counted, and <see cref="DownloadFailed"/> raised on the screen's thread.</summary>
	public void ReportProblem(string problem)
	{
		if (problem == null)
		{
			return;
		}
		_ui.Post(() =>
		{
			FailureCount++;
			DownloadFailed?.Invoke(problem);
		});
	}

	/// <summary>The tile if it is in memory; otherwise null, and it is loaded in the background.</summary>
	public Bitmap TryGet(Basemap basemap, int z, int x, int y)
	{
		if (!basemap.HasTiles)
		{
			return null;
		}
		string key = Key(basemap, z, x, y);
		if (_memory.TryGetValue(key, out Bitmap bitmap))
		{
			return bitmap;
		}
		if (_loading.Contains(key) || _failed.TryGetValue(key, out DateTime when) && DateTime.UtcNow - when < RetryAfterFailure)
		{
			return null;
		}
		_loading.Add(key);
		_ = Task.Run(() => LoadAsync(basemap, z, x, y, key));
		return null;
	}

	/// <summary>Forgets which tiles failed, so the next draw tries them again.</summary>
	public void ResetFailures()
	{
		_failed.Clear();
		FailureCount = 0;
	}

	/// <summary>Stops downloads that are still running (when the page is closed).</summary>
	public void Stop() => _stop.Cancel();

	/// <summary>How much room the tiles kept in <paramref name="folder"/> take, in bytes, and how many there are.</summary>
	public static (long Bytes, int Count) SizeOf(string folder)
	{
		long bytes = 0;
		int count = 0;
		if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
		{
			return (0, 0);
		}
		foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*.tile", SearchOption.AllDirectories))
		{
			try
			{
				bytes += file.Length;
				count++;
			}
			catch (IOException)
			{
				// Replaced or removed while counting.
			}
		}
		return (bytes, count);
	}

	/// <summary>
	/// Deletes the tiles kept in <paramref name="folder"/> (only tile files, and the folders they leave empty); they are
	/// downloaded again when a map needs them. Returns the bytes freed. A tile being written at that moment is skipped.
	/// </summary>
	public static long ClearFolder(string folder)
	{
		long freed = 0;
		if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
		{
			return 0;
		}
		foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*.tile", SearchOption.AllDirectories).ToList())
		{
			try
			{
				long length = file.Length;
				file.Delete();
				freed += length;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// In use: it stays.
			}
		}
		foreach (string dir in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList())
		{
			try
			{
				if (!Directory.EnumerateFileSystemEntries(dir).Any())
				{
					Directory.Delete(dir);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Something was written there meanwhile.
			}
		}
		return freed;
	}

	/// <summary>
	/// The most room kept tiles may take on disk. Generous, because areas kept offline (up to about 100 MB each) live in
	/// the same folder and should survive; past it <see cref="TrimFolder"/> removes the oldest.
	/// </summary>
	public const long MaxDiskBytes = 2L * 1024 * 1024 * 1024;

	/// <summary>
	/// Keeps the tiles in <paramref name="folder"/> under <paramref name="maxBytes"/>: when they take more, the ones
	/// written longest ago are deleted until they take 90% of it (so it doesn't trim again at the next tile). Returns the
	/// bytes freed. A tile that can't be deleted (being read) is skipped.
	/// </summary>
	public static long TrimFolder(string folder, long maxBytes)
	{
		if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
		{
			return 0;
		}
		List<FileInfo> tiles = new DirectoryInfo(folder).EnumerateFiles("*.tile", SearchOption.AllDirectories).ToList();
		long total = 0;
		foreach (FileInfo f in tiles)
		{
			total += f.Length;
		}
		if (total <= maxBytes)
		{
			return 0;
		}
		long target = maxBytes / 10 * 9;
		long freed = 0;
		foreach (FileInfo file in tiles.OrderBy(f => f.LastWriteTimeUtc))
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
				// In use: it stays.
			}
		}
		return freed;
	}

	private static string Key(Basemap b, int z, int x, int y) => $"{b.Id}/{z}/{x}/{y}";

	private string PathOf(string key)
	{
		string rel = System.IO.Path.DirectorySeparatorChar == '/' ? key : key.Replace('/', System.IO.Path.DirectorySeparatorChar);
		return System.IO.Path.Combine(_folder, rel + ".tile");
	}

	private async Task LoadAsync(Basemap basemap, int z, int x, int y, string key)
	{
		Bitmap bitmap = null;
		string error;
		try
		{
			TileFetch fetch = await FetchAsync(basemap, z, x, y, 1, _stop.Token).ConfigureAwait(false);
			error = fetch.Problem;
			if (fetch.Bytes != null)
			{
				using MemoryStream stream = new MemoryStream(fetch.Bytes);
				bitmap = new Bitmap(stream);
			}
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
		{
			bitmap = null;
			error = "A map tile couldn't be read.";
		}
		if (_stop.IsCancellationRequested)
		{
			return;
		}
		await _ui.InvokeAsync(() =>
		{
			_loading.Remove(key);
			if (bitmap != null)
			{
				Remember(key, bitmap);
			}
			else
			{
				_failed[key] = DateTime.UtcNow;
				FailureCount++;
			}
			if (error != null)
			{
				DownloadFailed?.Invoke(error);
			}
			Changed?.Invoke();
		});
	}

	/// <summary>Why a tile couldn't be downloaded, in plain English.</summary>
	private static string DownloadProblem(Exception ex)
	{
		if (ex is HttpRequestException { StatusCode: HttpStatusCode status })
		{
			// The map service answered, so the connection works: say what it answered instead.
			int code = (int)status;
			return status switch
			{
				HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"The map service refused the request (HTTP {code}).",
				HttpStatusCode.NotFound => $"The map service couldn't find this part of the map (HTTP {code}).",
				_ => $"The map service couldn't send this part of the map (HTTP {code}).",
			};
		}
		return ex is HttpRequestException ? "The map service didn't answer. Check the internet connection." : "The map service took too long to answer.";
	}

	private void Remember(string key, Bitmap bitmap)
	{
		_memory[key] = bitmap;
		_order.Enqueue(key);
		while (_order.Count > MaxInMemory)
		{
			string old = _order.Dequeue();
			if (_memory.Remove(old, out Bitmap gone))
			{
				gone.Dispose();
			}
		}
	}

	/// <summary>Writes through a temporary file so a half-written tile is never read back.</summary>
	private static void Save(string path, byte[] bytes)
	{
		try
		{
			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
			string temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
			File.WriteAllBytes(temp, bytes);
			File.Move(temp, path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// A tile that can't be kept is still shown this time.
		}
	}

	/// <summary>Holds the one HTTP client every tile download shares, made on first use.</summary>
	private static class Http
	{
		public static readonly HttpClient Client = CreateClient();
	}
}
