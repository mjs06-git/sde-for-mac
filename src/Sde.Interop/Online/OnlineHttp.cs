using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sde.Interop.Online;

/// <summary>Shared request handling for the online services: time limit, HTTP errors and bad JSON become <see cref="OnlineServiceException"/>.</summary>
internal static class OnlineHttp
{
	/// <summary>
	/// Fetches a URL and parses the body as JSON, asking again (see <see cref="OnlineRetry"/>) when the service is busy or
	/// the connection drops. The caller owns the returned document. <paramref name="retryDelay"/> is the wait before the
	/// first retry (null for the default).
	/// </summary>
	public static Task<JsonDocument> GetJsonAsync(HttpClient http, string url, string serviceName, TimeSpan timeout, CancellationToken ct, int maxBytes = 0, TimeSpan? retryDelay = null) =>
		OnlineRetry.RunAsync(() => GetJsonOnceAsync(http, url, serviceName, timeout, maxBytes, ct), ct, retryDelay);

	private static async Task<JsonDocument> GetJsonOnceAsync(HttpClient http, string url, string serviceName, TimeSpan timeout, int maxBytes, CancellationToken ct)
	{
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
		// With ResponseHeadersRead, HttpClient.Timeout stops at the headers. Keep it in force for the body too.
		TimeSpan clientTimeout = http.Timeout;
		bool clientTimesOutFirst = clientTimeout != Timeout.InfiniteTimeSpan
			&& (timeout == Timeout.InfiniteTimeSpan || clientTimeout < timeout);
		limit.CancelAfter(clientTimesOutFirst ? clientTimeout : timeout);
		byte[] bytes;
		try
		{
			HttpCompletionOption completion = maxBytes > 0 ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
			using HttpResponseMessage response = await http.GetAsync(url, completion, limit.Token).ConfigureAwait(false);
			if (maxBytes > 0 && response.Content.Headers.ContentLength is long declared && declared > maxBytes)
			{
				throw TooBig(serviceName, url, maxBytes);
			}
			bytes = maxBytes > 0
				? await ReadLimitedAsync(response.Content, serviceName, url, maxBytes, limit.Token).ConfigureAwait(false)
				: await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				string body = Encoding.UTF8.GetString(bytes);
				throw new OnlineServiceException(
					$"The {serviceName} had a problem and couldn't answer (error {(int)response.StatusCode}). Try again in a few minutes.",
					$"GET {url} returned {(int)response.StatusCode} {response.ReasonPhrase}: {Truncate(body)}")
				{
					StatusCode = (int)response.StatusCode,
					Transient = OnlineRetry.IsTransientStatus((int)response.StatusCode),
					RetryAfter = OnlineRetry.RetryAfter(response.Headers),
				};
			}
		}
		catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
		{
			throw new OnlineServiceException(
				$"The {serviceName} didn't answer within {(int)Math.Ceiling(timeout.TotalSeconds)} seconds. Check the internet connection and try again.",
				$"GET {url} timed out.", ex)
			{
				Transient = true,
			};
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException)
		{
			throw new OnlineServiceException(
				$"Couldn't reach the {serviceName}. Check the internet connection and try again.",
				$"GET {url} failed: {ex.Message}", ex)
			{
				// A dropped connection during a body read is transient too.
				Transient = (ex as HttpRequestException)?.StatusCode == null,
			};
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

	private static async Task<byte[]> ReadLimitedAsync(HttpContent content, string serviceName, string url, int maxBytes, CancellationToken ct)
	{
		using Stream body = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		using MemoryStream bytes = new();
		byte[] chunk = new byte[Math.Min(8192, maxBytes)];
		while (true)
		{
			long remaining = maxBytes - bytes.Length;
			// Read at most one byte past the cap, enough to distinguish overflow from EOF.
			int read = await body.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, remaining + 1)), ct).ConfigureAwait(false);
			if (read == 0)
			{
				return bytes.ToArray();
			}
			if (read > remaining)
			{
				throw TooBig(serviceName, url, maxBytes);
			}
			bytes.Write(chunk, 0, read);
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
