using System.Text.Json;
using Sde.Core.Geo;

namespace Sde.Interop.Online;

/// <summary>
/// A geocoder hit: where the address is and how the service wrote it. <paramref name="MatchIndicator"/> is the service's
/// "Match" style answer ("Match", "No_Match" or "Tie") and <paramref name="MatchType"/> is "Exact" or
/// "Non_Exact"; either is null when the service didn't say.
/// </summary>
public sealed record GeocodeMatch(double Latitude, double Longitude, string MatchedAddress, string MatchIndicator = null, string MatchType = null)
{
	/// <summary>How many separate places fit the address (matches more than <see cref="CensusGeocoder.SamePlaceMeters"/> from the first count apart).</summary>
	public int Places { get; init; } = 1;

	/// <summary>False for a tie or a non-exact match: the person should confirm it before it is used. A response that says neither counts as exact.</summary>
	public bool IsExact =>
		(MatchIndicator == null || string.Equals(MatchIndicator, "Match", StringComparison.OrdinalIgnoreCase))
		&& (MatchType == null || string.Equals(MatchType, "Exact", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Looks up an address with the U.S. Census Bureau's free geocoder (one-line address search).
/// Format: https://geocoding.geo.census.gov/geocoder/locations/onelineaddress?address=...&amp;benchmark=Public_AR_Current&amp;format=json;
/// the answer is result.addressMatches[], each with matchedAddress and coordinates.x (longitude) / coordinates.y (latitude).
/// </summary>
public sealed class CensusGeocoder
{
	// One address can yield several matches; 1 MiB leaves room for many without accepting an unlimited body.
	private const int MaxResponseBytes = 1024 * 1024;

	private readonly HttpClient _http;

	public CensusGeocoder(HttpClient http)
	{
		_http = http;
	}

	/// <summary>Matches closer than this to the first are the same place; farther ones make the answer a tie.</summary>
	public const double SamePlaceMeters = 250;

	/// <summary>The service's address; change it only for testing.</summary>
	public string BaseUrl { get; set; } = "https://geocoding.geo.census.gov/geocoder/locations/onelineaddress";

	public string Benchmark { get; set; } = "Public_AR_Current";

	/// <summary>How long to wait for an answer before giving up.</summary>
	public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(20);

	/// <summary>The first match for the address, or null when the service finds none.</summary>
	public async Task<GeocodeMatch> GeocodeAsync(string oneLineAddress, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(oneLineAddress))
		{
			return null;
		}
		string url = BaseUrl + "?address=" + Uri.EscapeDataString(oneLineAddress.Trim())
			+ "&benchmark=" + Uri.EscapeDataString(Benchmark) + "&format=json";
		using JsonDocument doc = await OnlineHttp.GetJsonAsync(_http, url, "Census geocoder", Timeout, ct, MaxResponseBytes).ConfigureAwait(false);
		try
		{
			JsonElement? result = OnlineHttp.Prop(doc.RootElement, "result");
			JsonElement? matches = result == null ? null : OnlineHttp.Prop(result.Value, "addressMatches");
			if (matches == null || matches.Value.ValueKind != JsonValueKind.Array)
			{
				throw new FormatException("result.addressMatches is missing.");
			}
			if (matches.Value.GetArrayLength() == 0)
			{
				return null;
			}
			JsonElement first = matches.Value[0];
			JsonElement? coordinates = OnlineHttp.Prop(first, "coordinates");
			double? x = coordinates == null ? null : OnlineHttp.Number(coordinates.Value, "x");
			double? y = coordinates == null ? null : OnlineHttp.Number(coordinates.Value, "y");
			if (x == null || y == null)
			{
				throw new FormatException("The first match has no coordinates.");
			}
			// This service sends no match type, but an address that fits several places ("100 Main St, Springfield")
			// comes back as several matches; spread apart, they are a tie for the person to settle.
			int places = 1;
			for (int i = 1; i < matches.Value.GetArrayLength(); i++)
			{
				JsonElement? other = OnlineHttp.Prop(matches.Value[i], "coordinates");
				double? ox = other == null ? null : OnlineHttp.Number(other.Value, "x");
				double? oy = other == null ? null : OnlineHttp.Number(other.Value, "y");
				if (ox != null && oy != null && GeoMath.Meters(y.Value, x.Value, oy.Value, ox.Value) > SamePlaceMeters)
				{
					places++;
				}
			}
			string indicator = OnlineHttp.Text(first, "matchIndicator") ?? (places > 1 ? "Tie" : null);
			return new GeocodeMatch(y.Value, x.Value, OnlineHttp.Text(first, "matchedAddress") ?? oneLineAddress.Trim(),
				indicator, OnlineHttp.Text(first, "matchType")) { Places = places };
		}
		catch (FormatException ex)
		{
			throw new OnlineServiceException("The Census geocoder sent back something SDE couldn't read. Try again later.",
				$"Unexpected response shape for {url}: {ex.Message}", ex);
		}
	}
}
