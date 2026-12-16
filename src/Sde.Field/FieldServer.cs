using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using ListenOptions = Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Photos;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.Field;

/// <summary>How to run the phone form.</summary>
public sealed class FieldServerOptions
{
	/// <summary>The port; 0 picks a free one.</summary>
	public int Port { get; init; }

	/// <summary>
	/// The IPv4 address to listen on: a private LAN address (10/8, 172.16/12, 192.168/16) or loopback.
	/// Null finds the Mac's address on its active private network. Never "any" (0.0.0.0).
	/// </summary>
	public IPAddress BindAddress { get; init; }

	/// <summary>
	/// The port to try first (the one used last time, so the address phones bookmark stays the same); when it is taken, a
	/// free one is used. Ignored when <see cref="Port"/> is set.
	/// </summary>
	public int PreferredPort { get; init; }

	/// <summary>
	/// Serve the phone form over HTTPS, with a certificate made for the listening address by <see cref="Authority"/>, and
	/// run a second, plain-HTTP listener that serves only the authority's profile download (<see cref="FieldServer.ProfileAddress"/>).
	/// </summary>
	public bool Https { get; init; }

	/// <summary>The certificate authority for <see cref="Https"/> mode.</summary>
	public LocalCertificateAuthority Authority { get; init; }

	/// <summary>The port of the profile download listener in HTTPS mode; 0 picks a free one.</summary>
	public int ProfilePort { get; init; }

	/// <summary>How long a certificate made for one start stays valid: the 12-hour life plus slack for a Mac that slept or a phone with a wrong clock.</summary>
	public TimeSpan CertificateLife { get; init; } = TimeSpan.FromDays(2);

	/// <summary>Also listen on 127.0.0.1 (same port), for trying the page on the Mac itself.</summary>
	public bool IncludeLoopback { get; init; }

	/// <summary>The server stops itself after this long (12 hours).</summary>
	public TimeSpan Lifetime { get; init; } = TimeSpan.FromHours(12);

	/// <summary>The current time in UTC for pairing codes and lockouts (tests replace it).</summary>
	public Func<DateTime> Clock { get; init; }

	/// <summary>Where uploaded photos wait while they are checked and converted. Null = a folder in the system's temp folder.</summary>
	public string TempFolder { get; init; }
}

/// <summary>
/// The phone form's web server: plain HTTP on the local network (the page says so; HTTPS is an opt-in mode, see
/// <see cref="FieldServerOptions.Https"/>), listening only on a private LAN
/// address (and loopback), refusing anyone whose address isn't private or loopback, and serving nothing but the pairing
/// screen until a phone has paired with the one-time QR token or PIN. Every API call needs the session cookie; every
/// call that changes something also needs the <c>X-SDE: 1</c> header, which a page on another site can't send without
/// the browser asking first (and this server never says yes). Requests naming another host are refused, so a web page
/// can't reach the server through a look-alike domain name.
/// </summary>
public sealed partial class FieldServer : IAsyncDisposable
{
	public const string CookieName = "sde_session";
	public const string CsrfHeader = "X-SDE";
	public const long MaxJsonBytes = 1024 * 1024;
	public const int MaxChanges = 200;

	/// <summary>
	/// Every file the page is made of, by the path it is served at (without the leading slash), with its content type.
	/// This list is the whole allow-list: each is embedded in the assembly, and nothing else is served. The fonts are
	/// Public Sans (SIL Open Font License), linked from src/Sde.Reports/Fonts so there is one copy of the files.
	/// Declared before <see cref="Assets"/>, which is loaded from it.
	/// </summary>
	internal static readonly IReadOnlyDictionary<string, string> AssetFiles = new Dictionary<string, string>
	{
		["index.html"] = "text/html; charset=utf-8",
		["app.js"] = "text/javascript; charset=utf-8",
		["app.css"] = "text/css; charset=utf-8",
		["favicon.svg"] = "image/svg+xml",
		["apple-touch-icon.png"] = "image/png",
		["fonts/PublicSans-Regular.ttf"] = "font/ttf",
		["fonts/PublicSans-SemiBold.ttf"] = "font/ttf",
	};

	private static readonly IReadOnlyDictionary<string, (byte[] Body, string Type)> Assets = LoadAssets();
	private static readonly JsonSerializerOptions WebJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
	private static readonly ConditionalWeakTable<ReferenceData, byte[]> LookupsJsonCache = new ConditionalWeakTable<ReferenceData, byte[]>();

	private readonly Func<SdeStore> _store;
	private readonly IFieldWriter _writer;
	private readonly IPhotoConverter _photos;
	private readonly SemaphoreSlim _lifecycle = new SemaphoreSlim(1);
	private volatile WebApplication _app;
	private X509Certificate2 _leaf;
	private Timer _autoStop;
	private HashSet<string> _hosts;
	private HashSet<string> _profileHosts;
	private int _profilePort;
	private bool _https;
	private byte[] _profileDer;
	private byte[] _profileConfig;
	private string _profilePage;
	private string _tempFolder;
	private Func<DateTime> _clock = () => DateTime.UtcNow;
	// HEIC conversions waited for without holding a thread (the converter itself blocks while sips runs).
	private readonly SemaphoreSlim _conversions = new SemaphoreSlim(2);

	/// <summary>
	/// Changes one phone may have in flight at once: the page sends its saves one after another and one photo at a time,
	/// so more means something other than the page is sending them.
	/// </summary>
	internal const int MaxChangesPerPhone = 2;

	public FieldServer(Func<SdeStore> store, IFieldWriter writer, IPhotoConverter photos = null)
	{
		_store = store;
		_writer = writer;
		_photos = photos ?? new KeepPhotoConverter();
	}

	/// <summary>Pairing and sessions; replaced on each start.</summary>
	public PairingManager Pairing { get; private set; } = new PairingManager();

	/// <summary>
	/// New on each start. The page keeps its send queue per address and port, and the Mac reuses the last port, so the page
	/// stores this with each queued change and asks before sending one left from an earlier run.
	/// </summary>
	public string RunId { get; private set; }

	public bool IsRunning => _app != null;

	/// <summary>The address phones use, e.g. http://192.168.1.20:52814/.</summary>
	public Uri BaseAddress { get; private set; }

	/// <summary>In HTTPS mode, where phones download the certificate authority's profile (plain HTTP, that and nothing else); otherwise null.</summary>
	public Uri ProfileAddress { get; private set; }

	/// <summary>When the server stops itself (UTC).</summary>
	public DateTime StopsAtUtc { get; private set; }

	/// <summary>The link in the QR code: the base address, /pair and the current one-time token.</summary>
	public string PairingUrl => BaseAddress == null ? null : BaseAddress + "pair?t=" + Pairing.Current.Token;

	/// <summary>Raised (on any thread) when the server stops, with the reason ("Stopped", or the 12 hours ran out).</summary>
	public event Action<string> Stopped;

	/// <summary>Raised (on any thread) for an unexpected error while handling a request, so the app can log it.</summary>
	public event Action<Exception> Failed;

	public void Start(FieldServerOptions options) => StartAsync(options).GetAwaiter().GetResult();

	public void Stop() => StopAsync().GetAwaiter().GetResult();

	public Task StartAsync(FieldServerOptions options, CancellationToken cancellationToken = default) =>
		StartAsync(options, (authority, names, life) => authority.MintLeaf(names, life), cancellationToken);

	internal async Task StartAsync(FieldServerOptions options, Func<LocalCertificateAuthority, IEnumerable<IPAddress>, TimeSpan, X509Certificate2> mintLeaf,
		CancellationToken cancellationToken = default)
	{
		await _lifecycle.WaitAsync(cancellationToken);
		try
		{
			options ??= new FieldServerOptions();
			bool automaticPorts = options.Port == 0 && (!options.Https || options.ProfilePort == 0);
			for (int attempt = 1; ; attempt++)
			{
				try
				{
					await StartCoreAsync(options, mintLeaf, cancellationToken);
					return;
				}
				catch (IOException ex) when (automaticPorts && attempt < 3 && ex.InnerException is AddressInUseException)
				{
					// A probe cannot reserve a port until Kestrel binds. StartCoreAsync has already
					// disposed the failed host and leaf, so select the ports again under the same lock.
					cancellationToken.ThrowIfCancellationRequested();
				}
			}
		}
		finally
		{
			_lifecycle.Release();
		}
	}

	private async Task StartCoreAsync(FieldServerOptions options, Func<LocalCertificateAuthority, IEnumerable<IPAddress>, TimeSpan, X509Certificate2> mintLeaf,
		CancellationToken cancellationToken)
	{
		if (IsRunning)
		{
			throw new InvalidOperationException("The phone form is already running.");
		}
		IPAddress address = options.BindAddress ?? NetworkAccess.FindLanAddress()
			?? throw new InvalidOperationException("This Mac isn't connected to a private Wi-Fi or wired network, so phones can't reach it. Join your office or field Wi-Fi and try again.");
		if (address.IsIPv4MappedToIPv6)
		{
			address = address.MapToIPv4();
		}
		// The installed HTTPS profiles permit IPv4 only. Keep the same binding policy in both modes.
		if (address.AddressFamily != AddressFamily.InterNetwork)
		{
			throw new ArgumentException("The phone form only listens on IPv4. Use 127.0.0.1 to listen on this computer.", nameof(options));
		}
		if (!NetworkAccess.IsPrivateOrLoopback(address))
		{
			throw new ArgumentException("The phone form only listens on a private network address or on this computer.", nameof(options));
		}
		bool alsoLoopback = options.IncludeLoopback && !IPAddress.IsLoopback(address);
		if (options.Https && options.Authority == null)
		{
			throw new ArgumentException("HTTPS mode needs a certificate authority.", nameof(options));
		}
		int port = options.Port != 0 ? options.Port
			: options.PreferredPort > 0 && NetworkAccess.IsPortFree(address, options.PreferredPort) && (!alsoLoopback || NetworkAccess.IsPortFree(IPAddress.Loopback, options.PreferredPort)) ? options.PreferredPort
			: NetworkAccess.FreePort(address);
		_https = options.Https;
		_profilePort = 0;
		List<IPAddress> names = new List<IPAddress> { address };
		if (alsoLoopback)
		{
			names.Add(IPAddress.Loopback);
		}
		if (_https)
		{
			do
			{
				_profilePort = options.ProfilePort != 0 ? options.ProfilePort : NetworkAccess.FreePort(address);
			}
			while (_profilePort == port && options.ProfilePort == 0);
			_profileDer = options.Authority.Der;
			_profileConfig = Encoding.UTF8.GetBytes(options.Authority.MobileConfig());
			_profilePage = ProfilePage(options.Authority.Fingerprint);
		}
		Func<DateTime> clock = options.Clock ?? (() => DateTime.UtcNow);
		_clock = clock;
		Pairing = new PairingManager(clock);
		RunId = Guid.NewGuid().ToString("N");
		_tempFolder = options.TempFolder ?? Path.Combine(Path.GetTempPath(), "sde-phone-" + Guid.NewGuid().ToString("N")[..8]);
		_hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HostName(address, port) };
		if (alsoLoopback)
		{
			_hosts.Add(HostName(IPAddress.Loopback, port));
			_hosts.Add("localhost:" + port);
		}
		_profileHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (_https)
		{
			_profileHosts.Add(HostName(address, _profilePort));
			if (alsoLoopback)
			{
				_profileHosts.Add(HostName(IPAddress.Loopback, _profilePort));
				_profileHosts.Add("localhost:" + _profilePort);
			}
		}
		Uri baseAddress = new Uri((_https ? "https://" : "http://") + HostName(address, port) + "/");
		Uri profileAddress = _https ? new Uri("http://" + HostName(address, _profilePort) + "/") : null;

		WebApplication app = null;
		X509Certificate2 leaf = null;
		try
		{
			leaf = _https ? mintLeaf(options.Authority, names, options.CertificateLife) : null;
			app = BuildApplication(address, port, alsoLoopback, leaf);
			// Routing first, so the guard knows which endpoint a request reached, however its path was spelled.
			app.UseRouting();
			app.Use(Guard);
			MapEndpoints(app);
			// Set before the first request can arrive: the guard refuses everything after it.
			StopsAtUtc = clock() + options.Lifetime;
			cancellationToken.ThrowIfCancellationRequested();
			await app.StartAsync(cancellationToken);
			cancellationToken.ThrowIfCancellationRequested();

			_autoStop = new Timer(_ => _ = StopAsync(LifetimeOver, app), null, options.Lifetime, Timeout.InfiniteTimeSpan);
			BaseAddress = baseAddress;
			ProfileAddress = profileAddress;
			_leaf = leaf;
			_app = app;
		}
		catch
		{
			await DisposeApplicationAsync(app, leaf);
			throw;
		}
	}

	private WebApplication BuildApplication(IPAddress address, int port, bool alsoLoopback, X509Certificate2 leaf)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
		{
			ApplicationName = typeof(FieldServer).Assembly.GetName().Name,
			ContentRootPath = AppContext.BaseDirectory,
			EnvironmentName = Environments.Production,
		});
		builder.Logging.ClearProviders();
		builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
		builder.WebHost.ConfigureKestrel(k =>
		{
			k.AddServerHeader = false;
			k.Limits.MaxRequestBodySize = MaxJsonBytes;
			Action<ListenOptions> secure = o => Microsoft.AspNetCore.Hosting.ListenOptionsHttpsExtensions.UseHttps(o, leaf);
			k.Listen(address, port, _https ? secure : _ => { });
			if (alsoLoopback)
			{
				k.Listen(IPAddress.Loopback, port, _https ? secure : _ => { });
			}
			if (_https)
			{
				k.Listen(address, _profilePort);
				if (alsoLoopback)
				{
					k.Listen(IPAddress.Loopback, _profilePort);
				}
			}
		});
		return builder.Build();
	}

	public Task StopAsync(string reason = "Stopped") => StopAsync(reason, null);

	private async Task StopAsync(string reason, WebApplication expected)
	{
		await _lifecycle.WaitAsync();
		bool stopped = false;
		try
		{
			WebApplication app = _app;
			if (app == null || (expected != null && !ReferenceEquals(app, expected)))
			{
				return;
			}
			stopped = true;
			_app = null;
			X509Certificate2 leaf = _leaf;
			_leaf = null;
			_autoStop?.Dispose();
			_autoStop = null;
			try
			{
				Pairing.Reset();
				await app.StopAsync();
			}
			finally
			{
				try
				{
					await DisposeApplicationAsync(app, leaf);
				}
				finally
				{
					BaseAddress = null;
					ProfileAddress = null;
					DeleteTempFolder();
				}
			}
		}
		finally
		{
			_lifecycle.Release();
			if (stopped)
			{
				Stopped?.Invoke(reason);
			}
		}
	}

	private static async ValueTask DisposeApplicationAsync(WebApplication app, X509Certificate2 leaf)
	{
		try
		{
			if (app != null)
			{
				await app.DisposeAsync();
			}
		}
		finally
		{
			leaf?.Dispose();
		}
	}

	private void DeleteTempFolder()
	{
		try
		{
			if (Directory.Exists(_tempFolder))
			{
				Directory.Delete(_tempFolder, recursive: true);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	public async ValueTask DisposeAsync() => await StopAsync();

	private static string HostName(IPAddress address, int port) => address + ":" + port;

	private const string LifetimeOver = "The phone form stopped itself after 12 hours.";

	// ───────────────────────── Guard: who may ask what ─────────────────────────

	private async Task Guard(HttpContext ctx, Func<Task> next)
	{
		HttpResponse res = ctx.Response;
		res.Headers["X-Content-Type-Options"] = "nosniff";
		res.Headers["Referrer-Policy"] = "no-referrer";
		res.Headers["X-Frame-Options"] = "DENY";
		// Nothing is kept by the phone's browser, the page's files and fonts included: one rule for every response.
		res.Headers["Cache-Control"] = "no-store";
		res.Headers["Content-Security-Policy"] =
			"default-src 'self'; img-src 'self' data: blob:; style-src 'self'; script-src 'self'; connect-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";

		if (!NetworkAccess.IsPrivateOrLoopback(ctx.Connection.RemoteIpAddress))
		{
			await Fail(ctx, StatusCodes.Status403Forbidden, "The phone form only answers devices on a private local network.");
			return;
		}
		if (_profilePort != 0 && ctx.Connection.LocalPort == _profilePort)
		{
			await ServeProfile(ctx);
			return;
		}
		if (!_hosts.Contains(ctx.Request.Host.Value ?? ""))
		{
			await Fail(ctx, StatusCodes.Status400BadRequest, "Open the phone form with the address shown on the Mac.");
			return;
		}
		// The 12 hours hold on every request, even if the timer that stops the server runs late (after the Mac slept).
		if (_clock() >= StopsAtUtc)
		{
			_ = StopAsync(LifetimeOver);
			await Fail(ctx, StatusCodes.Status503ServiceUnavailable, "The phone form has stopped. Start it again on the Mac, then pair this phone again.");
			return;
		}
		bool changes = !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method));
		if (changes && ctx.Request.Headers[CsrfHeader] != "1")
		{
			await Fail(ctx, StatusCodes.Status403Forbidden, "Refused: this request didn't come from the phone form.");
			return;
		}
		// Decided by the endpoint the request reached, not its path text: routing ignores case and decodes %-escapes, so
		// "/API/…" or "/%61pi/…" reach the same endpoints as "/api/…". Only the page and pairing are open; everything
		// else, including a path that matches nothing, needs a paired phone.
		if (ctx.GetEndpoint()?.Metadata.GetMetadata<OpenToUnpaired>() == null)
		{
			PairedPhone phone = Pairing.FindSession(ctx.Request.Cookies[CookieName]);
			// A second tab can replace the session cookie after a restart. Don't accept the first tab's
			// old edits under the new pairing until it has asked what to do with them.
			if (phone == null || (ctx.Request.Headers.TryGetValue("X-SDE-Run", out Microsoft.Extensions.Primitives.StringValues run) && run != RunId))
			{
				await Fail(ctx, StatusCodes.Status401Unauthorized, "This phone isn't paired. Pair it with the QR code or PIN on the Mac.");
				return;
			}
			ctx.Items[typeof(PairedPhone)] = phone;
		}
		// Each change waits for the Mac's window to save it, so one phone can't queue up an unbounded number.
		PairedPhone counted = changes && ctx.Items.TryGetValue(typeof(PairedPhone), out object who) ? who as PairedPhone : null;
		if (counted != null && Interlocked.Increment(ref counted.ChangesInFlight) > MaxChangesPerPhone)
		{
			Interlocked.Decrement(ref counted.ChangesInFlight);
			await Fail(ctx, StatusCodes.Status429TooManyRequests, "The Mac is still saving this phone's last changes. Wait a moment and try again.");
			return;
		}

		try
		{
			await next();
		}
		catch (NotPairedException)
		{
			await Fail(ctx, StatusCodes.Status401Unauthorized, "This phone isn't paired. Pair it with the QR code or PIN on the Mac.");
		}
		catch (Exception ex) when (ex is DatabaseTransitionException or SqliteException { SqliteErrorCode: 5 or 6 })
		{
			await Fail(ctx, StatusCodes.Status503ServiceUnavailable, "The database on the Mac is busy. Try again in a moment.");
		}
		catch (Exception ex) when (ex is AssessmentLockedException or AssessmentCheckedOutException or StatusNotChangeableException)
		{
			await Fail(ctx, StatusCodes.Status409Conflict, ex.Message);
		}
		catch (FieldInputException ex)
		{
			await Fail(ctx, StatusCodes.Status400BadRequest, ex.Message);
		}
		catch (ArgumentException ex) when (ex.GetType() == typeof(ArgumentException))
		{
			await Fail(ctx, StatusCodes.Status404NotFound, "That assessment no longer exists.");
		}
		catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
		{
			await Fail(ctx, StatusCodes.Status413PayloadTooLarge, "That is too large to send. Photos can be up to 25 MB.");
		}
		catch (Exception ex) when (ex is BadHttpRequestException or JsonException or InvalidDataException)
		{
			await Fail(ctx, StatusCodes.Status400BadRequest, "The phone sent something SDE couldn't read. Reload the page and try again.");
		}
		catch (Exception ex) when (ex is not OutOfMemoryException && !ctx.RequestAborted.IsCancellationRequested)
		{
			Failed?.Invoke(ex);
			await Fail(ctx, StatusCodes.Status500InternalServerError, "Something went wrong on the Mac, so that wasn't saved. Try again; if it keeps happening, check SDE on the Mac.");
		}
		finally
		{
			if (counted != null)
			{
				Interlocked.Decrement(ref counted.ChangesInFlight);
			}
		}
	}

	/// <summary>
	/// The plain-HTTP listener of HTTPS mode: the authority's profile and certificate, a page linking them, and nothing
	/// else (no session, no API). Phones can't trust the HTTPS address until they have these. Same address and host
	/// checks as the main listener, and the same 12 hours.
	/// </summary>
	private async Task ServeProfile(HttpContext ctx)
	{
		HttpResponse res = ctx.Response;
		res.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
		if (!_profileHosts.Contains(ctx.Request.Host.Value ?? ""))
		{
			await Fail(ctx, StatusCodes.Status400BadRequest, "Open the profile page with the address shown on the Mac.");
			return;
		}
		if (_clock() >= StopsAtUtc)
		{
			_ = StopAsync(LifetimeOver);
			await Fail(ctx, StatusCodes.Status503ServiceUnavailable, "The phone form has stopped. Start it again on the Mac.");
			return;
		}
		string path = ctx.Request.Path.Value;
		bool read = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method);
		(byte[] body, string type) = !read ? (null, null) : path switch
		{
			"/" => (Encoding.UTF8.GetBytes(_profilePage), "text/html; charset=utf-8"),
			"/sde-ca.mobileconfig" => (_profileConfig, "application/x-apple-aspen-config"),
			"/sde-ca.cer" => (_profileDer, "application/x-x509-ca-cert"),
			_ => (null, null),
		};
		if (body == null)
		{
			res.StatusCode = StatusCodes.Status404NotFound;
			return;
		}
		res.ContentType = type;
		res.ContentLength = body.Length;
		if (!HttpMethods.IsHead(ctx.Request.Method))
		{
			await res.Body.WriteAsync(body);
		}
	}

	private static string ProfilePage(string fingerprint) => $"""
		<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
		<title>Install the SDE phone form certificate</title>
		<body style="font: 17px/1.4 -apple-system, sans-serif; margin: 20px; max-width: 34em">
		<h1 style="font-size: 22px">Install the SDE phone form certificate</h1>
		<p>Do this once on each phone. It lets the phone trust the phone form's address on this network, and nothing else.</p>
		<p><a href="/sde-ca.mobileconfig">iPhone: download the profile</a></p>
		<ol>
		<li>Tap Allow when Safari asks to download a configuration profile.</li>
		<li>Open Settings, tap Profile Downloaded, then Install.</li>
		<li>Open Settings, General, About, Certificate Trust Settings, and turn on full trust for "{LocalCertificateAuthority.DisplayName}".</li>
		</ol>
		<p><a href="/sde-ca.cer">Android: download the certificate</a> (untested). Install it as a CA certificate in Settings, Security.</p>
		<p>Fingerprint (SHA-256), to check against the Mac's screen:<br><code style="word-break: break-all">{fingerprint}</code></p>
		</body></html>
		""";

	private static async Task Fail(HttpContext ctx, int status, string message)
	{
		if (ctx.Response.HasStarted)
		{
			return;
		}
		ctx.Response.StatusCode = status;
		ctx.Response.Headers["Cache-Control"] = "no-store";
		await ctx.Response.WriteAsJsonAsync(new { error = message });
	}

	/// <summary>The paired phone making the request; a request the guard let through unpaired never gets this far.</summary>
	private static PairedPhone PhoneOf(HttpContext ctx) =>
		ctx.Items.TryGetValue(typeof(PairedPhone), out object phone) && phone is PairedPhone p ? p : throw new NotPairedException();

	/// <summary>Marks the endpoints a phone may reach before pairing: the page itself and pairing.</summary>
	private sealed class OpenToUnpaired
	{
		public static readonly OpenToUnpaired Yes = new OpenToUnpaired();
	}

	private sealed class NotPairedException : Exception;

	private static SaveContext ContextFor(HttpContext ctx, string uploadId = null) =>
		new SaveContext { Via = SaveVia.Phone, User = PhoneOf(ctx).Name, PhonePhotoUploadId = uploadId };

	// ───────────────────────── Endpoints ─────────────────────────

	private void MapEndpoints(WebApplication app)
	{
		app.MapGet("/", () => Asset("index.html")).WithMetadata(OpenToUnpaired.Yes);
		app.MapGet("/pair", () => Asset("index.html")).WithMetadata(OpenToUnpaired.Yes);
		// The page's files, each at its own exact path. Nothing is read from disk, so no path can reach another file.
		foreach (string name in AssetFiles.Keys.Where(n => n != "index.html"))
		{
			string file = name;
			app.MapGet("/" + file, () => Asset(file)).WithMetadata(OpenToUnpaired.Yes);
		}

		app.MapPost("/api/pair", (HttpContext ctx, PairRequest req) => Pair(ctx, req)).WithMetadata(OpenToUnpaired.Yes);
		app.MapGet("/api/session", (HttpContext ctx) => Results.Json(new { paired = true, name = PhoneOf(ctx).Name, run = RunId }));
		app.MapGet("/api/lookups", () =>
		{
			byte[] json = LookupsJsonCache.GetValue(_store().Reference, static r => JsonSerializer.SerializeToUtf8Bytes(FieldApi.Lookups(r), WebJsonOptions));
			return Results.Bytes(json, "application/json; charset=utf-8");
		});
		app.MapGet("/api/structures", (HttpContext ctx) => Results.Json(FieldApi.Search(_store(), ctx.Request.Query["q"].ToString())));
		app.MapPost("/api/structures", AddStructure);
		app.MapGet("/api/teams", () => Results.Json(FieldApi.Teams(_store())));
		app.MapGet("/api/teams/{id:guid}/assignments", (Guid id) => Results.Json(FieldApi.Assignments(_store(), id)));
		app.MapPost("/api/properties/{id:guid}/assessments", (HttpContext ctx, Guid id,
			[Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] NewAssessmentRequest req) => AddAssessment(ctx, id, req));
		app.MapGet("/api/assessments/{id:guid}", (Guid id) =>
		{
			SdeStore store = _store();
			AssessmentFile file = Load(store, id);
			return file == null ? NotFound() : Results.Json(FieldApi.Describe(store, file));
		});
		app.MapPost("/api/assessments/{id:guid}/changes", ApplyChanges);
		app.MapPost("/api/assessments/{id:guid}/elements", ApplyElements);
		app.MapPost("/api/assessments/{id:guid}/costs", ApplyCosts);
		app.MapPost("/api/assessments/{id:guid}/status", SetStatus);
		app.MapPost("/api/assessments/{id:guid}/photos", UploadPhoto);
	}

	private static IResult NotFound() => Results.Json(new { error = "That assessment no longer exists." }, statusCode: StatusCodes.Status404NotFound);

	/// <summary>A 409 when the phone can't change the assessment (Final or Letter sent, or checked out to another Mac), or null.</summary>
	private static IResult Refusal(SdeStore store, Guid id)
	{
		AssessmentStatusRecord status = store.GetStatus(id);
		if (status.IsLocked)
		{
			return Conflict(new AssessmentLockedException(id, status.Value, Array.Empty<FieldDiff>()).Message);
		}
		return store.GetCheckOut(id) is CheckOutRecord checkOut ? Conflict(new AssessmentCheckedOutException(id, checkOut).Message) : null;
	}

	private static IResult Conflict(string message) => Results.Json(new { error = message }, statusCode: StatusCodes.Status409Conflict);

	/// <summary>
	/// A save from the phone counts as a visit: the structure's Assigned stop becomes Visited, through the writer so the Mac's
	/// Assignments page refreshes. Never fails the save that already went through.
	/// </summary>
	private async Task MarkVisited(SdeStore store, Guid propertyId, Guid assessmentId, HttpContext ctx)
	{
		try
		{
			if (store.HasAssignedStop(propertyId))
			{
				SaveContext context = ContextFor(ctx);
				await _writer.SetStatusAsync(assessmentId, () => store.MarkVisitedFromPhone(propertyId, context), context);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			try
			{
				Failed?.Invoke(ex);
			}
			catch (Exception reportError) when (reportError is not OutOfMemoryException)
			{
				// A failed error report can't change the outcome of a save either.
			}
		}
	}

	private static AssessmentFile Load(SdeStore store, Guid id)
	{
		AssessmentFile file = store.LoadAssessment(id);
		return file == null || !file.Assessment.Active || file.Property?.Active != true ? null : file;
	}

	private IResult Pair(HttpContext ctx, PairRequest req)
	{
		string remote = ctx.Connection.RemoteIpAddress?.ToString();
		PairResult result = !string.IsNullOrEmpty(req?.Token)
			? Pairing.PairWithToken(req.Token, req.Name, remote)
			: Pairing.PairWithPin(req?.Pin, req?.Name, remote);
		if (result.Outcome != PairOutcome.Paired)
		{
			int status = result.Outcome == PairOutcome.LockedOut ? StatusCodes.Status429TooManyRequests : StatusCodes.Status403Forbidden;
			return Results.Json(new { error = result.Message }, statusCode: status);
		}
		ctx.Response.Cookies.Append(CookieName, result.SessionToken, new CookieOptions
		{
			HttpOnly = true,
			SameSite = SameSiteMode.Strict,
			Path = "/",
			Secure = _https,         // false: plain HTTP on the local network, the default; see docs/PHONE-FORM.md
			IsEssential = true,
			Expires = new DateTimeOffset(StopsAtUtc, TimeSpan.Zero),
		});
		return Results.Json(new { paired = true, name = result.Phone.Name, run = RunId });
	}

	private async Task<IResult> AddStructure(HttpContext ctx, AddStructureRequest req)
	{
		SdeStore store = _store();
		if ((req?.Changes?.Count ?? 0) > MaxChanges)
		{
			throw new FieldInputException("Too many changes at once.");
		}
		AssessmentFile file = FieldApi.NewStructure(store, req);
		AssessmentFile saved = await _writer.AddAsync(file, ContextFor(ctx));
		return Results.Json(FieldApi.Describe(store, saved));
	}

	private async Task<IResult> AddAssessment(HttpContext ctx, Guid id, NewAssessmentRequest req)
	{
		SdeStore store = _store();
		// A second assessment (a re-inspection) only when the phone says so, so a slow double tap on a structure with no
		// assessment can't start two. The Mac starts one whatever the other assessments' statuses; the store still keeps
		// the structure's own fields from changing through it while another assessment is Final, Letter sent or checked out.
		if (req?.Another != true && store.GetAssessmentsForProperty(id).Count > 0)
		{
			return Results.Json(new { error = "That structure already has an assessment. Open it, or start another one from it." }, statusCode: StatusCodes.Status409Conflict);
		}
		AssessmentFile file = FieldApi.NewAssessment(store, id);
		if (file == null)
		{
			return Results.Json(new { error = "That structure no longer exists." }, statusCode: StatusCodes.Status404NotFound);
		}
		AssessmentFile saved = await _writer.AddAsync(file, ContextFor(ctx));
		await MarkVisited(store, saved.Property.PropertyID, saved.Assessment.AssessmentID, ctx);
		return Results.Json(FieldApi.Describe(store, saved));
	}

	private async Task<IResult> ApplyChanges(HttpContext ctx, Guid id, ChangesRequest req)
	{
		SdeStore store = _store();
		AssessmentFile current = Load(store, id);
		if (current == null)
		{
			return NotFound();
		}
		if (Refusal(store, id) is IResult refused)
		{
			return refused;
		}
		IReadOnlyList<ChangeDto> changes = req?.Changes ?? Array.Empty<ChangeDto>();
		if (changes.Count > MaxChanges)
		{
			throw new FieldInputException("Too many changes at once.");
		}
		// Check everything on a copy first, so a bad value never reaches the Mac's editor.
		FieldApi.Apply(current, changes, store.Reference, store.Calculator);
		AssessmentFile saved = await _writer.ApplyAsync(id, f => FieldApi.Apply(f, changes, store.Reference, store.Calculator), ContextFor(ctx));
		await MarkVisited(store, saved.Property.PropertyID, id, ctx);
		return Results.Json(FieldApi.Describe(store, saved));
	}

	private async Task<IResult> ApplyElements(HttpContext ctx, Guid id, ElementsRequest req)
	{
		SdeStore store = _store();
		AssessmentFile current = Load(store, id);
		if (current == null)
		{
			return NotFound();
		}
		if (Refusal(store, id) is IResult refused)
		{
			return refused;
		}
		IReadOnlyList<ElementChangeDto> changes = req?.Elements ?? Array.Empty<ElementChangeDto>();
		if (changes.Count > MaxChanges)
		{
			throw new FieldInputException("Too many changes at once.");
		}
		// Checked on a copy first, as field changes are; the engine works out the result in the save, as after an edit on the Mac.
		FieldApi.ApplyElements(current, changes, store.Calculator);
		AssessmentFile saved = await _writer.ApplyAsync(id, f => FieldApi.ApplyElements(f, changes, store.Calculator), ContextFor(ctx));
		await MarkVisited(store, saved.Property.PropertyID, id, ctx);
		return Results.Json(FieldApi.Describe(store, saved));
	}

	private async Task<IResult> ApplyCosts(HttpContext ctx, Guid id, CostsRequest req)
	{
		SdeStore store = _store();
		AssessmentFile current = Load(store, id);
		if (current == null)
		{
			return NotFound();
		}
		if (Refusal(store, id) is IResult refused)
		{
			return refused;
		}
		if ((req?.Adjustments?.Count ?? 0) + (req?.Additional?.Count ?? 0) > MaxChanges)
		{
			throw new FieldInputException("Too many changes at once.");
		}
		FieldApi.ApplyCosts(current, req, store.Calculator, store.Reference);
		AssessmentFile saved = await _writer.ApplyAsync(id, f => FieldApi.ApplyCosts(f, req, store.Calculator, store.Reference), ContextFor(ctx));
		await MarkVisited(store, saved.Property.PropertyID, id, ctx);
		return Results.Json(FieldApi.Describe(store, saved));
	}

	/// <summary>
	/// Moves an assessment between Draft and Reviewed (<see cref="FieldApi.PhoneStatuses"/>). Never to or from Final or
	/// Letter sent, never out of Appeal, never while checked out; the store records the change with the inspector's name.
	/// </summary>
	private async Task<IResult> SetStatus(HttpContext ctx, Guid id, StatusRequest req)
	{
		SdeStore store = _store();
		if (!store.AssessmentExistsActive(id))
		{
			return NotFound();
		}
		AssessmentStatus next = FieldApi.ParsePhoneStatus(req?.Status);
		if (Refusal(store, id) is IResult refused)
		{
			return refused;
		}
		SaveContext context = ContextFor(ctx);
		await _writer.SetStatusAsync(id, () =>
		{
			// Checked again inside the write, so a status set on the Mac a moment ago is never overwritten from here.
			AssessmentStatusRecord now = store.GetStatus(id);
			if (now.IsLocked)
			{
				throw new AssessmentLockedException(id, now.Value, Array.Empty<FieldDiff>());
			}
			if (!FieldApi.PhoneStatuses.Contains(now.Value))
			{
				throw new StatusNotChangeableException($"This assessment is {AssessmentStatuses.Label(now.Value)}, so its status is changed on the Mac.");
			}
			// No reason is passed, so this can never reopen an assessment that became Final meanwhile: the store refuses that.
			try
			{
				store.SetStatus(id, next, null, context);
			}
			catch (ArgumentException) when (store.GetStatus(id) is { IsLocked: true } locked)
			{
				throw new AssessmentLockedException(id, locked.Value, Array.Empty<FieldDiff>());
			}
		}, context);
		AssessmentFile after = Load(store, id);
		if (after == null)
		{
			return NotFound();   // deleted on the Mac while the status was being set
		}
		await MarkVisited(store, after.Property.PropertyID, id, ctx);
		return Results.Json(FieldApi.Describe(store, Load(store, id) ?? after));
	}

	/// <summary>A status the phone can't change (Appeal); answered with 409.</summary>
	private sealed class StatusNotChangeableException(string message) : Exception(message);

	private async Task<IResult> UploadPhoto(HttpContext ctx, Guid id)
	{
		SdeStore store = _store();
		if (!store.AssessmentExistsActive(id))
		{
			return NotFound();
		}
		const long slack = 1024 * 1024;   // the form's other parts and boundaries
		if (ctx.Request.ContentLength > PhotoUpload.MaxBytes + slack)
		{
			return TooLarge();
		}
		IHttpMaxRequestBodySizeFeature limit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
		if (limit is { IsReadOnly: false })
		{
			limit.MaxRequestBodySize = PhotoUpload.MaxBytes + slack;
		}
		if (!ctx.Request.HasFormContentType)
		{
			return Unsupported();
		}
		IFormCollection form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
		// The page's retry id: a photo sent twice (the answer was lost) is added once. 8 to 64 letters, digits and hyphens.
		string uploadId = form["uploadId"].ToString();
		if (uploadId.Length > 0 && !UploadIdPattern().IsMatch(uploadId))
		{
			return Results.Json(new { error = "That photo's upload id isn't valid." }, statusCode: StatusCodes.Status400BadRequest);
		}
		IFormFile photo = form.Files.GetFile("photo");
		if (photo == null || photo.Length == 0)
		{
			return Results.Json(new { error = "Choose or take a photo first." }, statusCode: StatusCodes.Status400BadRequest);
		}
		if (photo.Length > PhotoUpload.MaxBytes)
		{
			return TooLarge();
		}
		string contentType = photo.ContentType;
		if (!string.IsNullOrWhiteSpace(contentType) && !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
			&& !contentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
		{
			return Unsupported();
		}
		string description = PairingManager.CleanText(form["description"].ToString(), 200);
		// The water line drawn on the phone: checked before anything is added, so a bad request adds nothing.
		string markupJson = null;
		string markupField = form["markup"].ToString();
		if (!string.IsNullOrWhiteSpace(markupField))
		{
			PhotoMarkup parsed = markupField.Length <= MaxMarkupChars ? PhotoMarkup.Parse(markupField) : null;
			if (parsed == null)
			{
				return Results.Json(new { error = "The water line on that photo couldn't be read." }, statusCode: StatusCodes.Status400BadRequest);
			}
			// Only a water line comes from the phone; the other marks are drawn on the Mac.
			parsed.Shapes = parsed.Shapes.Where(m => m.Kind == MarkupKinds.WaterLine).Take(1).ToList();
			markupJson = parsed.IsEmpty ? null : parsed.ToJson();
		}

		// A lost reply can come back after another pairing or even after the assessment was locked.
		if (uploadId.Length > 0 && store.HasPhonePhotoReceipt(id, uploadId))
		{
			return Load(store, id) is AssessmentFile previous ? Results.Json(new { photoCount = previous.Attachments.Count }) : NotFound();
		}
		if (Refusal(store, id) is IResult refused)
		{
			return refused;
		}
		PairedPhone phone = PhoneOf(ctx);
		string uploadKey = id.ToString("N") + ":" + uploadId;
		bool? seen = uploadId.Length > 0 ? phone.BeginUpload(uploadKey) : null;
		if (seen == true)
		{
			return Load(store, id) is AssessmentFile already ? Results.Json(new { photoCount = already.Attachments.Count }) : NotFound();
		}
		if (seen == false)
		{
			// The first try is still being added (its answer was lost on the way): the page tries again shortly.
			return Results.Json(new { error = "The Mac is still adding that photo." }, statusCode: StatusCodes.Status503ServiceUnavailable);
		}
		// From here every way out ends the reservation (in the finally below).
		bool photoAdded = false;
		string tempFolder = _tempFolder;
		string name = Guid.NewGuid().ToString("N");
		string upload = Path.Combine(tempFolder, name + ".upload");
		string converted = null;
		try
		{
			Directory.CreateDirectory(tempFolder);
			// Checked on the copy (by content, not name), then named for its kind, which the converter goes by.
			string extension;
			await using (FileStream f = new FileStream(upload, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
			{
				await photo.CopyToAsync(f, ctx.RequestAborted);
				extension = PhotoUpload.Detect(f);
			}
			if (extension == null)
			{
				return Unsupported();
			}
			string typed = Path.Combine(tempFolder, name + extension);
			File.Move(upload, typed);
			upload = typed;
			if (!await _conversions.WaitAsync(TimeSpan.FromSeconds(60), ctx.RequestAborted))
			{
				return Results.Json(new { error = "The Mac is busy with other photos. Try again in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable);
			}
			PhotoPlace details;
			try
			{
				details = _photos.ReadDetails(upload);
				converted = _photos.ToCompatible(upload, tempFolder);
			}
			catch (IOException)
			{
				return Results.Json(new { error = "The Mac couldn't convert that photo. Try taking it again, or set the camera to save JPEG (Most Compatible)." },
					statusCode: StatusCodes.Status422UnprocessableEntity);
			}
			finally
			{
				_conversions.Release();
			}
			// A converted HEIC is checked like an upload: its picture size comes from the HEIC, which wasn't checked.
			if (converted != upload)
			{
				using FileStream f = File.OpenRead(converted);
				if (PhotoUpload.Detect(f) == null)
				{
					return Unsupported();
				}
			}
			// Copied into the attachments folder here, on the web server's thread: the save itself runs on the Mac
			// app's UI thread, which a 25 MB copy would freeze.
			Sde.Core.Records.AttachmentRecord added = store.ImportPhoto(id, converted, description);
			try
			{
				bool attached = false;
				AssessmentFile saved = await _writer.ApplyAsync(id, f =>
				{
					f.Attachments.Add(added);
					attached = true;
				}, ContextFor(ctx, uploadId));
				photoAdded = true;
				if (!attached)
				{
					// Another pairing committed this upload while this request was preparing the file.
					store.DiscardPhotoCopy(added);
					return Results.Json(new { photoCount = saved.Attachments.Count });
				}
				await MarkVisited(store, saved.Property.PropertyID, id, ctx);
				if (details != null)
				{
					// The details are an extra: the photo is saved either way.
					try
					{
						store.SavePhotoInfo(new PhotoInfoRecord { FileName = added.FileName, AssessmentID = id, TakenOn = details.TakenOn, Latitude = details.Latitude, Longitude = details.Longitude });
					}
					catch (Exception ex) when (ex is not OutOfMemoryException)
					{
						// Left out: the photo is attached, and the position check says it isn't checked.
					}
				}
				if (markupJson != null)
				{
					// The water line is an extra too: the photo is saved either way (a retry never gets here, it returns above).
					try
					{
						store.SavePhotoMarkup(added.FileName, markupJson, ContextFor(ctx));
					}
					catch (Exception ex) when (ex is not OutOfMemoryException)
					{
						// Left out: the water line can be drawn again on the Mac.
					}
				}
				return Results.Json(new { photoCount = saved.Attachments.Count });
			}
			catch when (!photoAdded)
			{
				// The writer may have failed after commit. Only remove a provably unused copy.
				store.DiscardPhotoCopy(added);
				throw;
			}
		}
		finally
		{
			if (uploadId.Length > 0)
			{
				phone.EndUpload(uploadKey, photoAdded);
			}
			TryDeleteFile(upload);
			if (converted != null && converted != upload)
			{
				TryDeleteFile(converted);
			}
		}
	}

	private static void TryDeleteFile(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// StopAsync can remove the temp folder while a request is finishing.
		}
	}

	/// <summary>The longest water line markup the phone may send (one line with a 200 character label is about 300).</summary>
	private const int MaxMarkupChars = 2048;

	[System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
	private static partial System.Text.RegularExpressions.Regex UploadIdPattern();

	private static IResult TooLarge() =>
		Results.Json(new { error = "That photo is larger than 25 MB. Take it again at a lower resolution." }, statusCode: StatusCodes.Status413PayloadTooLarge);

	private static IResult Unsupported() =>
		Results.Json(new { error = "Only photos (JPEG, PNG or HEIC) can be added." }, statusCode: StatusCodes.Status415UnsupportedMediaType);

	// ───────────────────────── The page ─────────────────────────

	private static IResult Asset(string name)
	{
		(byte[] body, string type) = Assets[name];
		return Results.Bytes(body, type);
	}

	private static Dictionary<string, (byte[], string)> LoadAssets()
	{
		Assembly asm = typeof(FieldServer).Assembly;
		Dictionary<string, (byte[], string)> assets = new();
		foreach ((string name, string type) in AssetFiles)
		{
			string resource = "Sde.Field.wwwroot." + name.Replace('/', '.');
			using Stream s = asm.GetManifestResourceStream(resource) ?? throw new InvalidOperationException("Missing " + name);
			using MemoryStream m = new MemoryStream();
			s.CopyTo(m);
			assets[name] = (m.ToArray(), type);
		}
		return assets;
	}
}
