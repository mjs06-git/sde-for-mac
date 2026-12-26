using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Sde.Interop.Online;

namespace Sde.Interop.Tests;

// These tests replace the process-wide delay. Concurrent look-ups would add their retries to the recorded waits.
[CollectionDefinition(nameof(OnlineRetryTests), DisableParallelization = true)]
public sealed class OnlineRetryCollection;

/// <summary>The shared retry rules for online look-ups, with a fake handler and a fake delay: nothing sleeps.</summary>
[Collection(nameof(OnlineRetryTests))]
public class OnlineRetryTests
{
	/// <summary>No test in this assembly waits for a retry.</summary>
	[ModuleInitializer]
	internal static void NoSleeping() => OnlineRetry.Delay = (wait, ct) => Task.CompletedTask;

	private static async Task<(List<TimeSpan> Waits, int Calls, Exception Error)> Run(Func<int, HttpResponseMessage> answer, CancellationToken ct = default, Func<TimeSpan, CancellationToken, Task> delay = null)
	{
		List<TimeSpan> waits = new();
		int calls = 0;
		Func<TimeSpan, CancellationToken, Task> saved = OnlineRetry.Delay;
		OnlineRetry.Delay = delay ?? ((w, c) => { waits.Add(w); return Task.CompletedTask; });
		try
		{
			using HttpClient http = new HttpClient(new FakeHandler((r, c) => Task.FromResult(answer(++calls))));
			Exception error = null;
			try
			{
				using JsonDocument doc = await OnlineHttp.GetJsonAsync(http, "https://x.test/q", "test service", TimeSpan.FromSeconds(5), ct, 1024);
			}
			catch (Exception ex)
			{
				error = ex;
			}
			return (waits, calls, error);
		}
		finally
		{
			OnlineRetry.Delay = saved;
		}
	}

	[Fact]
	public async Task A503_ThenSuccess_IsRetriedWithBackoff()
	{
		var r = await Run(n => n < 3 ? FakeHandler.Json("busy", HttpStatusCode.ServiceUnavailable) : FakeHandler.Json("{}"));
		Assert.Null(r.Error);
		Assert.Equal(3, r.Calls);
		Assert.Equal(2, r.Waits.Count);   // 0.5 s and 1 s, each with up to half again as jitter
		Assert.InRange(r.Waits[0].TotalMilliseconds, 500, 750);
		Assert.InRange(r.Waits[1].TotalMilliseconds, 1000, 1500);
	}

	[Fact]
	public async Task GivesUpAfterThreeAttempts()
	{
		var r = await Run(n => FakeHandler.Json("busy", HttpStatusCode.BadGateway));
		Assert.Equal(3, r.Calls);
		Assert.Contains("returned 502", Assert.IsType<OnlineServiceException>(r.Error).Detail);
	}

	[Theory]
	[InlineData(408)]
	[InlineData(429)]
	[InlineData(500)]
	[InlineData(504)]
	public async Task EveryTransientStatus_IsRetried(int status)
	{
		var r = await Run(n => n == 1 ? FakeHandler.Json("x", (HttpStatusCode)status) : FakeHandler.Json("{}"));
		Assert.Null(r.Error);
		Assert.Equal(2, r.Calls);
	}

	[Theory]
	[InlineData(400)]
	[InlineData(401)]
	[InlineData(404)]
	[InlineData(501)]
	public async Task OtherErrors_AreNotRetried(int status)
	{
		var r = await Run(n => FakeHandler.Json("x", (HttpStatusCode)status));
		Assert.Equal(1, r.Calls);
		Assert.Contains($"returned {status}", Assert.IsType<OnlineServiceException>(r.Error).Detail);
	}

	[Fact]
	public async Task RetryAfter_IsHonored_UpToTheCap()
	{
		var r = await Run(n =>
		{
			HttpResponseMessage m = FakeHandler.Json("slow down", HttpStatusCode.TooManyRequests);
			m.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(n == 1 ? 3 : 600));
			return m;
		});
		Assert.Equal(new[] { TimeSpan.FromSeconds(3), OnlineRetry.MaxRetryAfter }, r.Waits);
	}

	[Fact]
	public async Task ANetworkFailureWithNoStatus_IsRetried()
	{
		int calls = 0;
		using HttpClient http = new HttpClient(new FakeHandler((r, c) => ++calls < 2 ? throw new HttpRequestException("reset") : Task.FromResult(FakeHandler.Json("{}"))));
		using JsonDocument doc = await OnlineHttp.GetJsonAsync(http, "https://x.test/q", "test service", TimeSpan.FromSeconds(5), CancellationToken.None, 1024);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task ATimeout_IsRetried()
	{
		int calls = 0;
		using HttpClient http = new HttpClient(new FakeHandler(async (r, c) =>
		{
			if (++calls < 2)
			{
				await Task.Delay(Timeout.Infinite, c);
			}
			return FakeHandler.Json("{}");
		}));
		using JsonDocument doc = await OnlineHttp.GetJsonAsync(http, "https://x.test/q", "test service", TimeSpan.FromMilliseconds(50), CancellationToken.None, 1024);
		Assert.Equal(2, calls);
	}

	[Fact]
	public async Task Cancelling_StopsAtOnce_WithoutAnotherTry()
	{
		using CancellationTokenSource cts = new CancellationTokenSource();
		var r = await Run(n => FakeHandler.Json("busy", HttpStatusCode.ServiceUnavailable), cts.Token, (w, c) =>
		{
			cts.Cancel();
			c.ThrowIfCancellationRequested();
			return Task.CompletedTask;
		});
		Assert.Equal(1, r.Calls);
		Assert.IsAssignableFrom<OperationCanceledException>(r.Error);
	}
}
