using System.Net;
using System.Text;
using System.Text.Json;
using Sde.Interop.Online;

namespace Sde.Interop.Tests;

public class OnlineHttpTests
{
	private const int Cap = 16;
	private const string Url = "https://example.invalid/synthetic.json";

	[Theory]
	[InlineData(null, Cap + 1)]
	[InlineData(Cap, Cap + 1)]
	[InlineData(Cap + 1, 0)]
	public async Task OversizedResponseStopsReadingAtTheLimit(int? declaredLength, int bytesRead)
	{
		ChunkedBody body = new(new byte[96]);
		using HttpClient client = ClientFor(body, declaredLength);

		OnlineServiceException failure = await Assert.ThrowsAsync<OnlineServiceException>(() => GetJsonAsync(client));
		Assert.Contains($"answered more than {Cap} bytes", failure.Detail);
		Assert.Equal(bytesRead, body.BytesRead);
		Assert.True(body.Disposed);
	}

	[Fact]
	public async Task JsonAtTheLimitIsAccepted()
	{
		ChunkedBody body = new(Encoding.UTF8.GetBytes("[12345678901234]"));
		using HttpClient client = ClientFor(body, declaredLength: null);

		using JsonDocument doc = await GetJsonAsync(client);
		Assert.Equal(12345678901234L, doc.RootElement[0].GetInt64());
		Assert.Equal(Cap, body.BytesRead);
		Assert.True(body.Disposed);
	}

	[Fact]
	public async Task CallerCancellationStopsTheBodyRead()
	{
		using CancellationTokenSource cancel = new();
		ChunkedBody body = new(Encoding.UTF8.GetBytes("[]"), cancel.Cancel);
		using HttpClient client = ClientFor(body, declaredLength: null);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			OnlineHttp.GetJsonAsync(client, Url, "test service", TimeSpan.FromSeconds(10), cancel.Token, Cap));
		Assert.Equal(0, body.BytesRead);
		Assert.True(body.Disposed);
	}

	private static Task<JsonDocument> GetJsonAsync(HttpClient client) =>
		OnlineHttp.GetJsonAsync(client, Url, "test service", TimeSpan.FromSeconds(10), CancellationToken.None, Cap);

	private static HttpClient ClientFor(ChunkedBody body, int? declaredLength)
	{
		StreamContent content = new(body);
		content.Headers.ContentLength = declaredLength;
		return new HttpClient(new FakeHandler((_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
	}

	private sealed class ChunkedBody(byte[] bytes, Action beforeRead = null) : Stream
	{
		public int BytesRead { get; private set; }
		public bool Disposed { get; private set; }
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override int Read(byte[] buffer, int offset, int count) => ReadChunk(buffer.AsSpan(offset, count));

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
		{
			beforeRead?.Invoke();
			ct.ThrowIfCancellationRequested();
			return ValueTask.FromResult(ReadChunk(buffer.Span));
		}

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}

		private int ReadChunk(Span<byte> buffer)
		{
			int count = Math.Min(Math.Min(buffer.Length, 6), bytes.Length - BytesRead);
			bytes.AsSpan(BytesRead, count).CopyTo(buffer);
			BytesRead += count;
			return count;
		}
	}
}
