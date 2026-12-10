using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sde.Interop.Online;

/// <summary>Shared request handling for the online services: time limit, HTTP errors and bad JSON become <see cref="OnlineServiceException"/>.</summary>
internal static class OnlineHttp
{
	/// <summary>Fetches a URL and parses the body as JSON. The caller owns the returned document.</summary>
	public static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, string serviceName, TimeSpan timeout, CancellationToken ct, int maxBytes = 0)
	{
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
		limit.CancelAfter(timeout);
		byte[] bytes;
		try
		{
			using HttpResponseMessage response = await http.GetAsync(url, limit.Token).ConfigureAwait(false);
			if (maxBytes > 0 && response.Content.Headers.ContentLength is long declared && declared > maxBytes)
			{
				throw TooBig(serviceName, url, maxBytes);
			}
			bytes = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
			if (maxBytes > 0 && bytes.Length > maxBytes)
			{
				throw TooBig(serviceName, url, maxBytes);
			}
			if (!response.IsSuccessStatusCode)
			{
				string body = Encoding.UTF8.GetString(bytes);
				throw new OnlineServiceException(
					$"The {serviceName} had a problem and couldn't answer (error {(int)response.StatusCode}). Try again in a few minutes.",
					$"GET {url} returned {(int)response.StatusCode} {response.ReasonPhrase}: {Truncate(body)}")
				{
					StatusCode = (int)response.StatusCode,
				};
			}
		}
		catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
		{
			throw new OnlineServiceException(
				$"The {serviceName} didn't answer within {(int)Math.Ceiling(timeout.TotalSeconds)} seconds. Check the internet connection and try again.",
				$"GET {url} timed out.", ex);
		}
		catch (HttpRequestException ex)
		{
			throw new OnlineServiceException(
				$"Couldn't reach the {serviceName}. Check the internet connection and try again.",
				$"GET {url} failed: {ex.Message}", ex);
		}

		try
		{
			return JsonDocument.Parse(bytes);
		}
		catch (JsonException ex)
		{
			string body = Encoding.UTF8.GetString(bytes);
			throw new OnlineServiceException(
				$"The {serviceName} sent back something SDE couldn't read. Try again later.",
				$"GET {url} returned invalid JSON: {Truncate(body)}", ex);
		}
	}

	/// <summary>
	/// <see cref="GetJsonAsync(HttpClient, string, string, TimeSpan, CancellationToken)"/>, asking again up to
	/// <paramref name="retries"/> more times, <paramref name="retryDelay"/> apart, when the service answers 502, 503 or
	/// 504 (a busy or restarting gateway, which usually passes).
	/// </summary>
	public static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, string serviceName, TimeSpan timeout, CancellationToken ct, int retries, TimeSpan retryDelay)
	{
		for (int attempt = 0; ; attempt++)
		{
			try
			{
				return await GetJsonAsync(http, url, serviceName, timeout, ct).ConfigureAwait(false);
			}
			catch (OnlineServiceException ex) when (ex.StatusCode is 502 or 503 or 504 && attempt < retries)
			{
				if (retryDelay > TimeSpan.Zero)
				{
					await Task.Delay(retryDelay, ct).ConfigureAwait(false);
				}
			}
		}
	}

	/// <summary>An object property, or null when the element isn't an object or lacks it (or it is JSON null).</summary>
	public static JsonElement? Prop(JsonElement element, string name)
	{
		if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null)
		{
			return value;
		}
		return null;
	}

	/// <summary>
	/// A property as trimmed text, or null when missing, blank, or the placeholder text <c>&lt;Null&gt;</c> (any case) that
	/// some ArcGIS services write instead of a real JSON null. Every caller gets this, so no field shows "&lt;Null&gt;".
	/// </summary>
	public static string Text(JsonElement element, string name)
	{
		JsonElement? v = Prop(element, name);
		if (v == null)
		{
			return null;
		}
		string s = v.Value.ValueKind == JsonValueKind.String ? v.Value.GetString() : v.Value.ToString();
		if (string.IsNullOrWhiteSpace(s))
		{
			return null;
		}
		s = s.Trim();
		return string.Equals(s, "<Null>", StringComparison.OrdinalIgnoreCase) ? null : s;
	}

	/// <summary>A property as a number (JSON numbers or numeric text), or null.</summary>
	public static double? Number(JsonElement element, string name)
	{
		JsonElement? v = Prop(element, name);
		if (v == null)
		{
			return null;
		}
		if (v.Value.ValueKind == JsonValueKind.Number)
		{
			return v.Value.GetDouble();
		}
		if (v.Value.ValueKind == JsonValueKind.String && double.TryParse(v.Value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
		{
			return d;
		}
		return null;
	}

	private static OnlineServiceException TooBig(string serviceName, string url, int maxBytes) =>
		new OnlineServiceException($"The {serviceName} sent back far more than expected, so SDE ignored it. Try again later.", $"GET {url} answered more than {maxBytes} bytes.");

	private static string Truncate(string s) => s != null && s.Length > 500 ? s.Substring(0, 500) + "..." : s;
}
