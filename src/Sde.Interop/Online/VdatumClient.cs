using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Sde.Interop.Online;

/// <summary>The vertical offset between NGVD 29 and NAVD 88 at one place, from NOAA's VDatum.</summary>
/// <param name="OffsetFt">Feet to add to a height in NGVD 29 to get the height in NAVD 88 (negative when NAVD 88 is lower).</param>
/// <param name="UncertaintyFt">VDatum's vertical uncertainty in feet, when it gives one.</param>
/// <param name="Latitude">The location asked about, rounded to about 1 km.</param>
/// <param name="Longitude">The location asked about, rounded to about 1 km.</param>
/// <param name="RetrievedOn">When SDE asked (UTC).</param>
public sealed record VdatumOffset(double OffsetFt, double? UncertaintyFt, double Latitude, double Longitude, DateTime RetrievedOn);

/// <summary>
/// Converts a height of 0 ft from NGVD 29 to NAVD 88 with NOAA's VDatum web service, which gives the offset at a place.
/// Request (vdatum.noaa.gov/docs/services.html): GET https://vdatum.noaa.gov/vdatumweb/api/convert with s_x (longitude),
/// s_y (latitude), s_z, s_h_frame, s_v_frame, s_v_unit, t_h_frame, t_v_frame and t_v_unit. The answer is a JSON object of
/// text values; t_z is the target height and uncertainty is the vertical uncertainty. VDatum asks for NAD27 as the
/// horizontal frame of an NGVD 29 source. Only the rounded latitude and longitude are sent, never an address, owner or
/// ID. Answers are kept in memory by location rounded to 2 decimals (about 1 km), for as long as the cache lives.
/// </summary>
public sealed class VdatumClient
{
	public const string DefaultBaseUrl = "https://vdatum.noaa.gov/vdatumweb/api/convert";

	/// <summary>The most an answer may be before SDE ignores it (a real one is under 2 KB).</summary>
	public const int MaxResponseBytes = 64 * 1024;

	private const string ServiceName = "NOAA VDatum service";

	private readonly HttpClient _http;
	private readonly ConcurrentDictionary<(int, int), VdatumOffset> _cache;

	/// <param name="cache">Share one across clients to keep answers for the session; null keeps them in this client only.</param>
	public VdatumClient(HttpClient http, ConcurrentDictionary<(int, int), VdatumOffset> cache = null)
	{
		_http = http;
		_cache = cache ?? new ConcurrentDictionary<(int, int), VdatumOffset>();
	}

	public string BaseUrl { get; set; } = DefaultBaseUrl;

	public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(20);

	/// <summary>The NGVD 29 to NAVD 88 offset near a place. Throws <see cref="OnlineServiceException"/> in plain English when there is none.</summary>
	public async Task<VdatumOffset> GetOffsetAsync(double latitude, double longitude, CancellationToken ct)
	{
		if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || latitude is < -90 or > 90 || longitude is < -180 or > 180)
		{
			throw new ArgumentException("The latitude or longitude isn't a real position.");
		}
		double lat = Math.Round(latitude, 2), lon = Math.Round(longitude, 2);
		(int, int) key = ((int)Math.Round(lat * 100), (int)Math.Round(lon * 100));
		if (_cache.TryGetValue(key, out VdatumOffset cached))
		{
			return cached;
		}
		CultureInfo inv = CultureInfo.InvariantCulture;
		string url = BaseUrl + "?s_x=" + lon.ToString("0.##", inv) + "&s_y=" + lat.ToString("0.##", inv)
			+ "&s_z=0&s_h_frame=NAD27&s_v_frame=NGVD29&s_v_unit=ft&t_h_frame=NAD83_2011&t_v_frame=NAVD88&t_v_unit=ft";
		using JsonDocument doc = await OnlineHttp.GetJsonAsync(_http, url, ServiceName, Timeout, ct, MaxResponseBytes).ConfigureAwait(false);
		JsonElement root = doc.RootElement;
		string message = OnlineHttp.Text(root, "message");
		if (message != null && OnlineHttp.Number(root, "errorCode") != null)
		{
			throw new OnlineServiceException("NOAA's VDatum couldn't convert at this location. Enter the offset yourself.", $"GET {url} answered: {message}");
		}
		double? z = OnlineHttp.Number(root, "t_z");
		if (z is not double offset || !double.IsFinite(offset) || offset <= -999 || Math.Abs(offset) > 20)
		{
			throw new OnlineServiceException("NOAA's VDatum has no NGVD 29 to NAVD 88 conversion at this location. It covers the contiguous United States. Enter the offset yourself.",
				$"GET {url} returned t_z {OnlineHttp.Text(root, "t_z") ?? "(missing)"}.");
		}
		VdatumOffset result = new VdatumOffset(Math.Round(offset, 3), OnlineHttp.Number(root, "uncertainty"), lat, lon, DateTime.UtcNow);
		_cache[key] = result;
		return result;
	}
}
