using System.Collections.Concurrent;
using System.Net;
using Sde.Interop.Online;

namespace Sde.Interop.Tests;

/// <summary>The NOAA VDatum client, answered from a recorded JSON answer (never the live service).</summary>
public class VdatumClientTests
{
	private static FakeHandler Answer(string body = null, HttpStatusCode status = HttpStatusCode.OK) =>
		new FakeHandler((request, ct) => Task.FromResult(FakeHandler.Json(body ?? FakeHandler.Fixture("vdatum-ngvd29-navd88.json"), status)));

	[Fact]
	public async Task Offset_IsRead_AndOnlyRoundedCoordinatesAreSent()
	{
		FakeHandler handler = Answer();
		VdatumOffset r = await new VdatumClient(new HttpClient(handler)).GetOffsetAsync(39.70123, -84.20456, CancellationToken.None);

		Assert.Equal(-0.64, r.OffsetFt);
		Assert.Equal(0.165, r.UncertaintyFt);
		Assert.Equal((39.7, -84.2), (r.Latitude, r.Longitude));
		Uri url = new Uri(Assert.Single(handler.Urls));
		Assert.Equal("https://vdatum.noaa.gov/vdatumweb/api/convert", url.GetLeftPart(UriPartial.Path));
		Assert.Equal("s_x=-84.2&s_y=39.7&s_z=0&s_h_frame=NAD27&s_v_frame=NGVD29&s_v_unit=ft&t_h_frame=NAD83_2011&t_v_frame=NAVD88&t_v_unit=ft", url.Query.TrimStart('?'));
	}

	[Fact]
	public async Task NearbyPlaces_ShareOneCachedAnswer_ButFarOnesDoNot()
	{
		FakeHandler handler = Answer();
		VdatumClient client = new VdatumClient(new HttpClient(handler));
		await client.GetOffsetAsync(39.7001, -84.2001, CancellationToken.None);
		await client.GetOffsetAsync(39.7040, -84.1960, CancellationToken.None);
		Assert.Single(handler.Urls);
		await client.GetOffsetAsync(39.80, -84.2, CancellationToken.None);
		Assert.Equal(2, handler.Urls.Count);

		ConcurrentDictionary<(int, int), VdatumOffset> shared = new();
		await new VdatumClient(new HttpClient(handler), shared).GetOffsetAsync(41.0, -81.0, CancellationToken.None);
		await new VdatumClient(new HttpClient(handler), shared).GetOffsetAsync(41.0, -81.0, CancellationToken.None);
		Assert.Equal(3, handler.Urls.Count);
	}

	[Theory]
	[InlineData("{\"t_x\":\"-999999\",\"t_y\":\"-999999\",\"t_z\":\"-999999\",\"uncertainty\":\"\"}", "no NGVD 29 to NAVD 88 conversion")]
	[InlineData("{\"errorCode\":412,\"message\":\"Source Horizontal Frame should be NAD27\"}", "couldn't convert")]
	[InlineData("{\"region\":\"CONTIGUOUS\"}", "no NGVD 29 to NAVD 88 conversion")]
	public async Task NoAnswer_IsAPlainEnglishError_AndNotCached(string body, string expected)
	{
		FakeHandler handler = Answer(body);
		VdatumClient client = new VdatumClient(new HttpClient(handler));
		OnlineServiceException ex = await Assert.ThrowsAsync<OnlineServiceException>(() => client.GetOffsetAsync(5, -10, CancellationToken.None));
		Assert.Contains(expected, ex.Message);
		await Assert.ThrowsAsync<OnlineServiceException>(() => client.GetOffsetAsync(5, -10, CancellationToken.None));
		Assert.Equal(2, handler.Urls.Count);
	}

	[Fact]
	public async Task ServerError_BadJson_AndTooLargeAnswers_AreErrors()
	{
		OnlineServiceException ex = await Assert.ThrowsAsync<OnlineServiceException>(() =>
			new VdatumClient(new HttpClient(Answer("{}", HttpStatusCode.InternalServerError))).GetOffsetAsync(39.7, -84.2, CancellationToken.None));
		Assert.Contains("returned 500", ex.Detail);
		await Assert.ThrowsAsync<OnlineServiceException>(() =>
			new VdatumClient(new HttpClient(Answer("<html>"))).GetOffsetAsync(39.7, -84.2, CancellationToken.None));
		string big = "{\"t_z\":\"1\",\"pad\":\"" + new string('x', VdatumClient.MaxResponseBytes) + "\"}";
		OnlineServiceException tooBig = await Assert.ThrowsAsync<OnlineServiceException>(() =>
			new VdatumClient(new HttpClient(Answer(big))).GetOffsetAsync(39.7, -84.2, CancellationToken.None));
		Assert.Contains("far more than expected", tooBig.Message);
	}

	[Fact]
	public async Task Timeout_IsAPlainEnglishError_ButCancelling_IsNot()
	{
		FakeHandler slow = new FakeHandler(async (request, ct) =>
		{
			await Task.Delay(System.Threading.Timeout.Infinite, ct);
			return null;
		});
		VdatumClient client = new VdatumClient(new HttpClient(slow)) { Timeout = TimeSpan.FromMilliseconds(50) };
		OnlineServiceException ex = await Assert.ThrowsAsync<OnlineServiceException>(() => client.GetOffsetAsync(39.7, -84.2, CancellationToken.None));
		Assert.Contains("didn't answer", ex.Message);

		using CancellationTokenSource cts = new CancellationTokenSource(50);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new VdatumClient(new HttpClient(slow)).GetOffsetAsync(39.7, -84.2, cts.Token));
	}

	[Fact]
	public async Task Unreachable_IsAPlainEnglishError_AndBadPositionsAreRefused()
	{
		FakeHandler down = new FakeHandler((request, ct) => throw new HttpRequestException("no route"));
		OnlineServiceException ex = await Assert.ThrowsAsync<OnlineServiceException>(() =>
			new VdatumClient(new HttpClient(down)).GetOffsetAsync(39.7, -84.2, CancellationToken.None));
		Assert.Contains("Couldn't reach", ex.Message);
		await Assert.ThrowsAsync<ArgumentException>(() => new VdatumClient(new HttpClient(down)).GetOffsetAsync(95, 0, CancellationToken.None));
		Assert.Equal(OnlineRetry.MaxAttempts, down.Urls.Count);   // the bad position never reached the network
	}
}
