using System.Net.Http.Headers;

namespace Sde.Interop.Online;

/// <summary>
/// Asks again when a read-only online look-up fails for a reason that usually passes: HTTP 408, 429, 500, 502, 503 or
/// 504, a timeout, or a network failure with no status. Other answers (400, 404 and the like) and a cancelled caller
/// stop at once. Only GET look-ups go through here, so sending one twice changes nothing.
/// </summary>
internal static class OnlineRetry
{
	/// <summary>The first try and up to two more.</summary>
	public const int MaxAttempts = 3;

	/// <summary>The wait before the first retry; it doubles each time, plus up to half again as jitter.</summary>
	public static readonly TimeSpan DefaultBaseDelay = TimeSpan.FromMilliseconds(500);

	/// <summary>The longest wait a Retry-After header can ask for; a longer request is not worth waiting for.</summary>
	public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(10);

	/// <summary>How the helper waits. Tests replace it so nothing sleeps.</summary>
	public static Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (wait, ct) => Task.Delay(wait, ct);

	public static bool IsTransientStatus(int status) => status is 408 or 429 or 500 or 502 or 503 or 504;

	/// <summary>The wait a Retry-After header asks for (seconds or a date), or null when absent.</summary>
	public static TimeSpan? RetryAfter(HttpResponseHeaders headers)
	{
		RetryConditionHeaderValue value = headers.RetryAfter;
		TimeSpan? wait = value?.Delta ?? (value?.Date is DateTimeOffset date ? date - DateTimeOffset.UtcNow : null);
		return wait == null ? null : wait.Value < TimeSpan.Zero ? TimeSpan.Zero : wait;
	}

	/// <summary>
	/// Runs <paramref name="attempt"/>, up to <see cref="MaxAttempts"/> times, while it throws a transient
	/// <see cref="OnlineServiceException"/>. <paramref name="jitter"/> returns 0 to 1 (random by default).
	/// </summary>
	public static async Task<T> RunAsync<T>(Func<Task<T>> attempt, CancellationToken ct, TimeSpan? baseDelay = null, Func<double> jitter = null)
	{
		TimeSpan start = baseDelay ?? DefaultBaseDelay;
		for (int n = 1; ; n++)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				return await attempt().ConfigureAwait(false);
			}
			catch (OnlineServiceException ex) when (ex.Transient && n < MaxAttempts)
			{
				TimeSpan wait = ex.RetryAfter is TimeSpan asked
					? (asked > MaxRetryAfter ? MaxRetryAfter : asked)
					: TimeSpan.FromTicks((long)(start.Ticks * Math.Pow(2, n - 1) * (1 + 0.5 * (jitter?.Invoke() ?? Random.Shared.NextDouble()))));
				if (wait > TimeSpan.Zero)
				{
					await Delay(wait, ct).ConfigureAwait(false);
				}
			}
		}
	}
}
