using System.Net;
using Sde.Interop.Online;

namespace Sde.Interop.Tests;

/// <summary>Client limits apply to every request, including each NFHL layer and both STN endpoints.</summary>
public class OnlineClientLimitTests
{
	private const int MiB = 1024 * 1024;

	[Fact]
	public async Task CensusRejectsAnOversizedResponseWithoutRetrying()
	{
		FakeHandler handler = new FakeHandler((_, _) => Task.FromResult(Oversized(MiB)));
		CensusGeocoder client = new CensusGeocoder(new HttpClient(handler));
		OnlineServiceException error = await Assert.ThrowsAsync<OnlineServiceException>(() => client.GeocodeAsync("1 Example St", CancellationToken.None));
		Assert.Contains($"answered more than {MiB} bytes", error.Detail);
		Assert.Single(handler.Urls);
	}

	[Theory]
	[InlineData(28)]
	[InlineData(3)]
	[InlineData(22)]
	public async Task NfhlRejectsAnOversizedResponseFromEachLayer(int layer)
	{
		FakeHandler handler = new FakeHandler((request, _) => Task.FromResult(
			request.RequestUri.AbsolutePath.Contains($"/{layer}/query") ? Oversized(4 * MiB)
			: FakeHandler.Json(request.RequestUri.AbsolutePath.Contains("/28/query") ? FakeHandler.ZoneJson("AE") : "{\"features\":[]}")));
		NfhlClient client = new NfhlClient(new HttpClient(handler));
		OnlineServiceException error = await Assert.ThrowsAsync<OnlineServiceException>(() => client.LookupAsync(38, -77, CancellationToken.None));
		Assert.Contains($"answered more than {4 * MiB} bytes", error.Detail);
		Assert.Equal(3, handler.Urls.Count);
	}

	[Theory]
	[InlineData(false, 16)]
	[InlineData(true, 128)]
	public async Task StnRejectsAnOversizedResponseWithoutRetrying(bool marks, int limitMiB)
	{
		FakeHandler handler = new FakeHandler((_, _) => Task.FromResult(Oversized(limitMiB * MiB)));
		StnClient client = new StnClient(new HttpClient(handler)) { RetryDelay = TimeSpan.Zero };
		OnlineServiceException error = await Assert.ThrowsAsync<OnlineServiceException>(async () =>
		{
			if (marks)
			{
				await client.GetHighWaterMarksAsync(1, new[] { "VT", "NH" }, CancellationToken.None);
			}
			else
			{
				await client.GetEventsAsync(CancellationToken.None);
			}
		});
		Assert.Contains($"answered more than {limitMiB * MiB} bytes", error.Detail);
		Assert.Single(handler.Urls);
	}

	[Fact]
	public async Task StnAcceptsMultiStateMarksLargerThanTheObservedSingleStateResponse()
	{
		// Synthetic extra fields represent the many fields STN returns but the client does not use.
		string padding = new string('x', 1500);
		string mark = "{\"id\":1,\"latitude_dd\":38,\"longitude_dd\":-77,\"elev_ft\":10,\"unused\":\"" + padding + "\"}";
		string json = "[" + string.Join(",", Enumerable.Repeat(mark, 1000)) + "]";
		FakeHandler handler = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(json)));
		StnClient client = new StnClient(new HttpClient(handler));
		StnHighWaterMarks result = await client.GetHighWaterMarksAsync(1, new[] { "VT", "NH" }, CancellationToken.None);
		Assert.True(json.Length > 1_260_000);
		Assert.Equal(1000, result.Marks.Count);
		Assert.Equal(new[] { "VT", "NH" }, result.States);
	}

	private static HttpResponseMessage Oversized(int limit)
	{
		// A declared oversized length exercises the header check without allocating a 128 MiB body.
		HttpResponseMessage response = FakeHandler.Json("[]", HttpStatusCode.OK);
		response.Content.Headers.ContentLength = (long)limit + 1;
		return response;
	}
}
