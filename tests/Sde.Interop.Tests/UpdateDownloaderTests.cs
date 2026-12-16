using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Sde.Interop.Online;

namespace Sde.Interop.Tests;

/// <summary>Check for Updates, then Download and Verify: the release's assets and the download, answered by a fake handler.</summary>
public class UpdateDownloaderTests : IDisposable
{
	private const string Base = "https://github.com/mjs06-git/sde-for-mac/releases/download/v3.5.1/";
	private const string ArmName = "SDE-3.5.1-osx-arm64.zip";
	private const string IntelName = "SDE-3.5.1-osx-x64.zip";

	private readonly string _folder = Path.Combine(Path.GetTempPath(), "sde-update-" + Guid.NewGuid().ToString("N"));
	private readonly byte[] _zip = Encoding.ASCII.GetBytes("not really a zip, but the bytes that were published");

	public UpdateDownloaderTests()
	{
		Directory.CreateDirectory(_folder);
	}

	public void Dispose() => Directory.Delete(_folder, true);

	private static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

	private ReleaseInfo Release(string zipName = ArmName, long? size = null) => new ReleaseInfo("3.5.1", "https://github.com/mjs06-git/sde-for-mac/releases/tag/v3.5.1", null, new[]
	{
		new ReleaseAsset(zipName, Base + zipName, size ?? _zip.Length),
		new ReleaseAsset("SHA256SUMS", Base + "SHA256SUMS", 200),
	});

	private UpdateDownloader Make(string sums, byte[] zip = null, Action<HttpResponseMessage> change = null, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> zipAnswer = null)
	{
		FakeHandler handler = new FakeHandler((request, ct) =>
		{
			if (request.RequestUri.AbsolutePath.EndsWith("SHA256SUMS"))
			{
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sums, Encoding.UTF8), RequestMessage = request });
			}
			if (zipAnswer != null)
			{
				return zipAnswer(request, ct);
			}
			HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip ?? _zip), RequestMessage = request };
			change?.Invoke(response);
			return Task.FromResult(response);
		});
		return new UpdateDownloader(new HttpClient(handler), "SDE-for-Mac/3.5.0");
	}

	private string Sums(string zipName = ArmName, byte[] zip = null) =>
		Hex(zip ?? _zip) + "  " + zipName + "\n" + new string('a', 64) + "  SDE-3.5.1-osx-other.zip\n";

	private static void AssertNothingLeft(string folder, params string[] except) =>
		Assert.Equal(except.OrderBy(f => f), Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).OrderBy(f => f));

	[Fact]
	public async Task Match_KeepsTheZip_WithItsName_AndTheQuarantineMark()
	{
		List<double> steps = new List<double>();
		UpdateDownloadResult result = await Make(Sums()).DownloadAsync(Release(), _folder, Architecture.Arm64, new Progress<double>(steps.Add), CancellationToken.None);

		Assert.Equal(UpdateDownloadOutcome.Verified, result.Outcome);
		Assert.Equal(Path.Combine(_folder, ArmName), result.Path);
		Assert.Equal(_zip, File.ReadAllBytes(result.Path));
		AssertNothingLeft(_folder, ArmName);
		if (OperatingSystem.IsMacOS())
		{
			string mark = UpdateDownloader.GetQuarantine(result.Path);
			Assert.NotNull(mark);
			Assert.StartsWith("0081;", mark);
		}
	}

	[Theory]
	[InlineData(Architecture.Arm64, ArmName)]
	[InlineData(Architecture.X64, IntelName)]
	public async Task PicksTheZipForThisMacsProcessor(Architecture architecture, string expected)
	{
		ReleaseInfo release = new ReleaseInfo("3.5.1", null, null, new[]
		{
			new ReleaseAsset(ArmName, Base + ArmName, 10),
			new ReleaseAsset(IntelName, Base + IntelName, 10),
			new ReleaseAsset("SHA256SUMS", Base + "SHA256SUMS", 10),
		});
		List<string> asked = new List<string>();
		UpdateDownloader downloader = new UpdateDownloader(new HttpClient(new FakeHandler((request, ct) =>
		{
			asked.Add(request.RequestUri.AbsolutePath);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
		})), "SDE-for-Mac/3.5.0");
		await downloader.DownloadAsync(release, _folder, architecture, null, CancellationToken.None);
		Assert.Equal("/mjs06-git/sde-for-mac/releases/download/v3.5.1/SHA256SUMS", Assert.Single(asked));
		Assert.Equal(expected, UpdateDownloader.ZipName("3.5.1", architecture));
	}

	[Fact]
	public async Task Checker_ReadsAssets_AndKeepsOnlyOnesInTheRepositorysReleaseDownloads()
	{
		string body = "{\"tag_name\":\"v3.5.1\",\"html_url\":\"https://github.com/mjs06-git/sde-for-mac/releases/tag/v3.5.1\",\"prerelease\":false,\"draft\":false,\"assets\":["
			+ "{\"name\":\"" + ArmName + "\",\"browser_download_url\":\"" + Base + ArmName + "\",\"size\":1234},"
			+ "{\"name\":\"evil.zip\",\"browser_download_url\":\"https://github.com/someone/else/releases/download/v1/evil.zip\",\"size\":1},"
			+ "{\"name\":\"evil2.zip\",\"browser_download_url\":\"https://evil.example/mjs06-git/sde-for-mac/releases/download/v1/evil2.zip\",\"size\":1},"
			+ "{\"name\":\"evil3.zip\",\"browser_download_url\":\"http://github.com/mjs06-git/sde-for-mac/releases/download/v1/evil3.zip\",\"size\":1},"
			+ "{\"name\":\"evil4.zip\",\"browser_download_url\":\"https://github.com/mjs06-git/sde-for-mac/releases/tag/v3.5.1\",\"size\":1}]}";
		UpdateChecker checker = new UpdateChecker(new HttpClient(new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(body)))), "SDE-for-Mac", "3.5.0");
		UpdateCheckResult result = await checker.CheckAsync("3.5.0", CancellationToken.None);

		ReleaseAsset asset = Assert.Single(result.Latest.Assets);
		Assert.Equal(new ReleaseAsset(ArmName, Base + ArmName, 1234), asset);
		Assert.False(UpdateChecker.IsDownloadUrl("https://github.com/mjs06-git/sde-for-mac/releases/download/../../x"));
	}

	[Fact]
	public async Task Mismatch_DeletesThePartialFile()
	{
		UpdateDownloadResult result = await Make(Sums(zip: new byte[] { 1, 2, 3 })).DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);
		Assert.Equal(UpdateDownloadOutcome.HashMismatch, result.Outcome);
		Assert.Null(result.Path);
		AssertNothingLeft(_folder);
	}

	[Fact]
	public async Task MismatchReportsAFileThatCouldNotBeRemoved()
	{
		if (OperatingSystem.IsWindows()) return;
		UnixFileMode original = File.GetUnixFileMode(_folder);
		try
		{
			UpdateDownloader downloader = Make(Sums(zip: new byte[] { 1 }), change: _ =>
			{
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
				}
			});
			UpdateDownloadResult result = await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);
			Assert.Equal(UpdateDownloadOutcome.HashMismatch, result.Outcome);
			Assert.Null(result.Path);
			Assert.DoesNotContain("deleted", result.Message);
			string partial = Assert.Single(Directory.GetFiles(_folder, "*.part"));
			Assert.Contains(Path.GetFileName(partial), result.Message);
			Assert.Contains("Cleanup failed", result.Detail);
		}
		finally
		{
			File.SetUnixFileMode(_folder, original);
		}
	}

	[Fact]
	public async Task NoLineForTheZip_SavesNothing()
	{
		UpdateDownloadResult result = await Make(new string('b', 64) + "  something-else.zip\n").DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);
		Assert.Equal(UpdateDownloadOutcome.MissingChecksum, result.Outcome);
		AssertNothingLeft(_folder);
	}

	[Fact]
	public async Task MissingAsset_SavesNothing_AndAsksForNothing()
	{
		ReleaseInfo noSums = new ReleaseInfo("3.5.1", null, null, new[] { new ReleaseAsset(ArmName, Base + ArmName, 10) });
		ReleaseInfo noZip = new ReleaseInfo("3.5.1", null, null, new[] { new ReleaseAsset("SHA256SUMS", Base + "SHA256SUMS", 10) });
		int asked = 0;
		UpdateDownloader downloader = new UpdateDownloader(new HttpClient(new FakeHandler((_, _) =>
		{
			asked++;
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
		})), "SDE-for-Mac/3.5.0");
		Assert.Equal(UpdateDownloadOutcome.MissingAsset, (await downloader.DownloadAsync(noSums, _folder, Architecture.Arm64, null, CancellationToken.None)).Outcome);
		Assert.Equal(UpdateDownloadOutcome.MissingAsset, (await downloader.DownloadAsync(noZip, _folder, Architecture.Arm64, null, CancellationToken.None)).Outcome);
		Assert.Equal(UpdateDownloadOutcome.MissingAsset, (await downloader.DownloadAsync(Release(), _folder, Architecture.Arm, null, CancellationToken.None)).Outcome);
		Assert.Equal(0, asked);
		AssertNothingLeft(_folder);
	}

	[Fact]
	public async Task Cancel_MidDownload_DeletesThePartialFile()
	{
		using CancellationTokenSource cancel = new CancellationTokenSource();
		UpdateDownloader downloader = Make(Sums(), zipAnswer: (request, ct) =>
		{
			Stream stream = new CancelAfterFirstReadStream(_zip, cancel);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream), RequestMessage = request });
		});
		UpdateDownloadResult result = await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, cancel.Token);
		Assert.Equal(UpdateDownloadOutcome.Cancelled, result.Outcome);
		AssertNothingLeft(_folder);
	}

	[Fact]
	public async Task CancelStillReturnsCancelledWhenTheFolderNoLongerAllowsDeletion()
	{
		if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
		{
			return;
		}
		UnixFileMode original = File.GetUnixFileMode(_folder);
		using CancellationTokenSource cancel = new();
		UpdateDownloader downloader = Make(Sums(), zipAnswer: (request, ct) =>
		{
			// The downloader has already opened its partial file when it asks for the zip.
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			}
			cancel.Cancel();
			return Task.FromCanceled<HttpResponseMessage>(ct);
		});
		try
		{
			UpdateDownloadResult result = await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, cancel.Token);
			Assert.Equal(UpdateDownloadOutcome.Cancelled, result.Outcome);
		}
		finally
		{
			File.SetUnixFileMode(_folder, original);
		}
	}

	[Fact]
	public async Task MoreThanTheReleaseSays_Stops_AndDeletesTheFile()
	{
		byte[] big = new byte[_zip.Length + 1000];
		UpdateDownloadResult streamed = await Make(Sums(zip: big), big, response => response.Content.Headers.ContentLength = null)
			.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);
		Assert.Equal(UpdateDownloadOutcome.Failed, streamed.Outcome);
		AssertNothingLeft(_folder);

		UpdateDownloadResult tooBigToStart = await Make(Sums()).DownloadAsync(Release(size: UpdateDownloader.MaxZipBytes + 1), _folder, Architecture.Arm64, null, CancellationToken.None);
		Assert.Equal(UpdateDownloadOutcome.Failed, tooBigToStart.Outcome);
		AssertNothingLeft(_folder);
	}

	[Fact]
	public async Task SentToAnotherHost_IsRefused()
	{
		UpdateDownloader downloader = Make(Sums(), zipAnswer: (_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new ByteArrayContent(_zip),
				RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example/asset"),
			}));
		Assert.Equal(UpdateDownloadOutcome.Failed, (await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None)).Outcome);

		UpdateDownloader plain = Make(Sums(), zipAnswer: (_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new ByteArrayContent(_zip),
				RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://release-assets.githubusercontent.com/asset"),
			}));
		Assert.Equal(UpdateDownloadOutcome.Failed, (await plain.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None)).Outcome);

		UpdateDownloader good = Make(Sums(), zipAnswer: (_, _) =>
			Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new ByteArrayContent(_zip),
				RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://release-assets.githubusercontent.com/asset?sig=x"),
			}));
		Assert.Equal(UpdateDownloadOutcome.Verified, (await good.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None)).Outcome);
	}

	[Fact]
	public async Task NeverOverwrites_AnExistingFile()
	{
		string existing = Path.Combine(_folder, ArmName);
		File.WriteAllText(existing, "mine");
		UpdateDownloader downloader = Make(Sums());
		UpdateDownloadResult first = await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);
		UpdateDownloadResult second = await downloader.DownloadAsync(Release(), _folder, Architecture.Arm64, null, CancellationToken.None);

		Assert.Equal("mine", File.ReadAllText(existing));
		Assert.Equal(Path.Combine(_folder, "SDE-3.5.1-osx-arm64 2.zip"), first.Path);
		Assert.Equal(Path.Combine(_folder, "SDE-3.5.1-osx-arm64 3.zip"), second.Path);
	}

	[Theory]
	[InlineData("SDE-3.5.1-osx-arm64.zip", true)]
	[InlineData("SDE-3.5.1-osx-arm64.zip.sig", false)]
	public void FindHash_MatchesTheWholeNameInShasumFormat(string name, bool found)
	{
		string hash = new string('c', 64);
		Assert.Equal(found ? hash : null, UpdateDownloader.FindHash(hash.ToUpperInvariant() + "  SDE-3.5.1-osx-arm64.zip\r\n", name));
	}

	/// <summary>Gives the zip's bytes, then cancels the token and fails the next read, as a cancel part-way through does.</summary>
	private sealed class CancelAfterFirstReadStream(byte[] bytes, CancellationTokenSource cancel) : Stream
	{
		private bool _sent;
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => bytes.Length;
		public override long Position { get => 0; set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
		{
			if (_sent)
			{
				cancel.Cancel();
				ct.ThrowIfCancellationRequested();
			}
			_sent = true;
			int n = Math.Min(10, bytes.Length);
			bytes.AsMemory(0, n).CopyTo(buffer);
			return new ValueTask<int>(n);
		}
	}
}
