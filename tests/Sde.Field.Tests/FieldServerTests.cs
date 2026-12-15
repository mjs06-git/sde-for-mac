using Dapper;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Photos;
using Sde.Core.Records;
using Sde.Data;
using Sde.Field;

namespace Sde.Field.Tests;

/// <summary>Converts "HEIC" by writing a small JPEG next to it, and remembers what it was asked to convert.</summary>
internal sealed class RecordingConverter : IPhotoConverter
{
	public List<string> Converted { get; } = new();

	/// <summary>What the "camera data" of every upload says (null: nothing readable).</summary>
	public Sde.Core.Quality.PhotoPlace Details { get; set; }

	/// <summary>When true, reading a photo's camera data fails, as a damaged file can make it.</summary>
	public bool FailDetails { get; set; }

	public Sde.Core.Quality.PhotoPlace ReadDetails(string path) => FailDetails ? throw new InvalidOperationException("unreadable") : Details;

	public string ToCompatible(string path, string tempFolder)
	{
		if (Path.GetExtension(path) != ".heic")
		{
			return path;
		}
		Converted.Add(path);
		string jpeg = Path.Combine(tempFolder, Path.GetFileNameWithoutExtension(path) + "-converted.jpg");
		File.WriteAllBytes(jpeg, PhoneSession.Jpeg(64));
		return jpeg;
	}
}

/// <summary>A database with one structure, the phone form running on 127.0.0.1, and a "phone" (an HttpClient with cookies).</summary>
internal sealed class PhoneSession : IAsyncDisposable
{
	public PhoneSession(TimeSpan? lifetime = null, Func<IFieldWriter, IFieldWriter> writer = null)
	{
		Db = new TempDatabase();
		PropertyRecord p = Db.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "101", StreetName = "Sample Road", City = "Testville", ParcelNumber = "P-0001" });
		Assessment = Db.Store.CreateAssessment(p.PropertyID, applyDefaults: false);
		IFieldWriter direct = new DirectFieldWriter(() => Db.Store);
		Server = new FieldServer(() => Db.Store, writer?.Invoke(direct) ?? direct, Converter);
		Server.Start(new FieldServerOptions
		{
			BindAddress = IPAddress.Loopback,
			Clock = () => Now,
			Lifetime = lifetime ?? TimeSpan.FromHours(12),
			TempFolder = TempFolder,
		});
		Cookies = new CookieContainer();
		Client = new HttpClient(new HttpClientHandler { CookieContainer = Cookies, UseCookies = true }) { BaseAddress = Server.BaseAddress };
	}

	public TempDatabase Db { get; }
	public string TempFolder => Path.Combine(Db.Folder, "phone-temp");
	public SdeStore Store => Db.Store;
	public AssessmentFile Assessment { get; }
	public Guid AssessmentId => Assessment.Assessment.AssessmentID;
	public FieldServer Server { get; }
	public RecordingConverter Converter { get; } = new RecordingConverter();
	public CookieContainer Cookies { get; }
	public HttpClient Client { get; }
	public DateTime Now { get; set; } = DateTime.UtcNow;

	public async Task<HttpResponseMessage> PairAsync(string name = "Test Inspector")
	{
		HttpResponseMessage res = await Post("/api/pair", new { token = Server.Pairing.Current.Token, name });
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		return res;
	}

	public Task<HttpResponseMessage> Post(string path, object body, bool csrf = true)
	{
		HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
		if (csrf)
		{
			req.Headers.Add(FieldServer.CsrfHeader, "1");
		}
		return Client.SendAsync(req, TestContext.Current.CancellationToken);
	}

	public Task<HttpResponseMessage> Change(string key, string value) => Change(AssessmentId, key, value);

	public Task<HttpResponseMessage> Change(Guid assessmentId, string key, string value) =>
		Post($"/api/assessments/{assessmentId}/changes", new { changes = new[] { new { key, value } } });

	public Task<HttpResponseMessage> Upload(byte[] bytes, string fileName, string contentType, bool csrf = true, string uploadId = null, string markup = null, Guid? id = null)
	{
		MultipartFormDataContent form = new MultipartFormDataContent();
		ByteArrayContent file = new ByteArrayContent(bytes);
		if (contentType != null)
		{
			file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
		}
		form.Add(file, "photo", fileName);
		form.Add(new StringContent("Front of house"), "description");
		if (uploadId != null)
		{
			form.Add(new StringContent(uploadId), "uploadId");
		}
		if (markup != null)
		{
			form.Add(new StringContent(markup), "markup");
		}
		HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, $"/api/assessments/{id ?? AssessmentId}/photos") { Content = form };
		if (csrf)
		{
			req.Headers.Add(FieldServer.CsrfHeader, "1");
		}
		return Client.SendAsync(req, TestContext.Current.CancellationToken);
	}

	public static async Task<JsonElement> Json(HttpResponseMessage res) =>
		await res.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

	public static async Task<string> Error(HttpResponseMessage res) => (await Json(res)).GetProperty("error").GetString();

	/// <summary>
	/// A file with a JPEG's headers (start of image, JFIF, a 1×1 frame header) and then padding: enough for the phone
	/// form's check, which reads the structure up to the frame header.
	/// </summary>
	public static byte[] Jpeg(int size)
	{
		byte[] header =
		{
			0xFF, 0xD8,
			0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
			0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00,
		};
		byte[] b = new byte[size];
		header.AsSpan(0, Math.Min(size, header.Length)).CopyTo(b);
		return b;
	}

	/// <summary>A file that starts like an iPhone HEIC photo.</summary>
	public static byte[] Heic(int size)
	{
		byte[] b = new byte[size];
		b[3] = 0x18;
		Encoding.ASCII.GetBytes("ftypheic").CopyTo(b, 4);
		return b;
	}

	public async ValueTask DisposeAsync()
	{
		Client.Dispose();
		await Server.StopAsync();
		Db.Dispose();
	}
}

/// <summary>The phone form over real HTTP: who gets in, what is saved and how, and what is refused.</summary>
public class FieldServerTests
{
	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	[Fact]
	public async Task Page_IsServed_AndSaysTrafficIsNotEncrypted()
	{
		await using PhoneSession s = new PhoneSession();
		HttpResponseMessage res = await s.Client.GetAsync("/", Ct);
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		string html = await res.Content.ReadAsStringAsync(Ct);
		Assert.Contains("not encrypted", html);
		Assert.Contains("capture=\"environment\"", html);
		Assert.Contains("default-src 'self'", res.Headers.GetValues("Content-Security-Policy").Single());
		Assert.Equal(HttpStatusCode.OK, (await s.Client.GetAsync("/app.js", Ct)).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await s.Client.GetAsync("/pair?t=x", Ct)).StatusCode);
		Assert.DoesNotContain("—", html);
	}

	[Fact]
	public async Task Api_NeedsThePairingCookie()
	{
		await using PhoneSession s = new PhoneSession();
		Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.GetAsync("/api/session", Ct)).StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.GetAsync("/api/structures?q=", Ct)).StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, (await s.Change("Property.City", "Elsewhere")).StatusCode);
		// A made-up cookie doesn't help.
		s.Cookies.Add(s.Server.BaseAddress, new Cookie(FieldServer.CookieName, "made-up"));
		Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.GetAsync("/api/lookups", Ct)).StatusCode);
	}

	[Fact]
	public async Task Pairing_ByToken_SetsAStrictHttpOnlyCookie_AndTheTokenWorksOnce()
	{
		await using PhoneSession s = new PhoneSession();
		string token = s.Server.Pairing.Current.Token;
		Assert.Contains("/pair?t=" + token, s.Server.PairingUrl);
		HttpResponseMessage res = await s.Post("/api/pair", new { token, name = "Test Inspector" });
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		string cookie = res.Headers.GetValues("Set-Cookie").Single();
		Assert.StartsWith(FieldServer.CookieName + "=", cookie);
		Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
		// The cookie value is 256 bits (43 base64url characters).
		Assert.Equal(43, cookie.Split(';')[0].Length - FieldServer.CookieName.Length - 1);

		JsonElement session = await PhoneSession.Json(await s.Client.GetAsync("/api/session", Ct));
		Assert.Equal("Test Inspector", session.GetProperty("name").GetString());

		using HttpClient other = new HttpClient { BaseAddress = s.Server.BaseAddress };
		HttpRequestMessage again = new HttpRequestMessage(HttpMethod.Post, "/api/pair") { Content = JsonContent.Create(new { token, name = "Other" }) };
		again.Headers.Add(FieldServer.CsrfHeader, "1");
		Assert.Equal(HttpStatusCode.Forbidden, (await other.SendAsync(again, Ct)).StatusCode);
		Assert.Single(s.Server.Pairing.Phones);
	}

	[Fact]
	public async Task Pairing_ByToken_Expires()
	{
		await using PhoneSession s = new PhoneSession();
		string token = s.Server.Pairing.Current.Token;
		s.Now += TimeSpan.FromMinutes(11);
		HttpResponseMessage res = await s.Post("/api/pair", new { token, name = "Test Inspector" });
		Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
		Assert.Contains("expired", await PhoneSession.Error(res));
	}

	[Fact]
	public async Task Pairing_ByPin_LocksAfterFiveWrongTries()
	{
		await using PhoneSession s = new PhoneSession();
		string pin = s.Server.Pairing.Current.Pin;
		string wrong = pin == "123456" ? "654321" : "123456";
		for (int i = 0; i < 4; i++)
		{
			Assert.Equal(HttpStatusCode.Forbidden, (await s.Post("/api/pair", new { pin = wrong, name = "Test Inspector" })).StatusCode);
		}
		Assert.Equal(HttpStatusCode.TooManyRequests, (await s.Post("/api/pair", new { pin = wrong, name = "Test Inspector" })).StatusCode);
		Assert.Equal(HttpStatusCode.TooManyRequests, (await s.Post("/api/pair", new { pin, name = "Test Inspector" })).StatusCode);
		s.Now += TimeSpan.FromMinutes(10);
		Assert.Equal(HttpStatusCode.OK, (await s.Post("/api/pair", new { pin = s.Server.Pairing.Current.Pin, name = "Test Inspector" })).StatusCode);
	}

	[Fact]
	public async Task Changes_NeedTheCsrfHeader()
	{
		await using PhoneSession s = new PhoneSession();
		// Even pairing needs it.
		Assert.Equal(HttpStatusCode.Forbidden, (await s.Post("/api/pair", new { token = s.Server.Pairing.Current.Token, name = "X" }, csrf: false)).StatusCode);
		await s.PairAsync();
		HttpResponseMessage res = await s.Post($"/api/assessments/{s.AssessmentId}/changes",
			new { changes = new[] { new { key = "Property.City", value = "Elsewhere" } } }, csrf: false);
		Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
		Assert.Equal(HttpStatusCode.Forbidden, (await s.Upload(PhoneSession.Jpeg(100), "a.jpg", "image/jpeg", csrf: false)).StatusCode);
		Assert.Equal("Testville", s.Store.GetProperty(s.Assessment.Property.PropertyID).City);
	}

	[Fact]
	public async Task OtherHostNames_AreRefused()
	{
		await using PhoneSession s = new PhoneSession();
		HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "/");
		req.Headers.Host = "rebind.example.com";
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.SendAsync(req, Ct)).StatusCode);
	}

	[Fact]
	public async Task FieldChanges_AreSaved_WithPhoneInHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		HttpResponseMessage res = await s.Post($"/api/assessments/{s.AssessmentId}/changes", new
		{
			changes = new[]
			{
				new { key = "Assessment.CauseofDamageID", value = LookupIds.CauseFlood.ToString() },
				new { key = "Assessment.DepthOfFloodAboveFFE", value = "2.5" },
				new { key = "Property.City", value = "Elsewhere" },
			},
		});
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		JsonElement view = await PhoneSession.Json(res);
		List<string> keys = view.GetProperty("steps").EnumerateArray().SelectMany(st => st.GetProperty("fields").EnumerateArray())
			.Select(f => f.GetProperty("key").GetString()).ToList();
		Assert.Contains("Assessment.DepthOfFloodAboveFFE", keys);   // applies now that the cause is flood

		AssessmentFile saved = s.Store.LoadAssessment(s.AssessmentId);
		Assert.Equal(2.5m, saved.Assessment.DepthOfFloodAboveFFE);
		Assert.Equal("Elsewhere", saved.Property.City);
		List<EditHistoryRecord> history = s.Store.GetHistory(s.AssessmentId).Where(h => !h.IsEvent).ToList();
		EditHistoryRecord city = history.Single(h => h.Field == "Property.City");
		Assert.Equal(SaveVia.Phone, city.Via);
		Assert.Equal("Test Inspector", city.ChangedBy);
		Assert.Equal("Elsewhere", city.NewValue);
	}

	[Fact]
	public async Task BadValues_AreRefused_InPlainEnglish_AndNothingIsSaved()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		HttpResponseMessage res = await s.Change("Property.YearOfConstruction", "nineteen fifty");
		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.Equal("Year built: type a number.", await PhoneSession.Error(res));
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Change("Property.FoundationTypeID", "999999")).StatusCode);
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Change("Property.Nonexistent", "1")).StatusCode);
		// Doesn't apply: flood depth when the cause isn't flood.
		HttpResponseMessage na = await s.Change("Assessment.DepthOfFloodAboveFFE", "3");
		Assert.Equal(HttpStatusCode.BadRequest, na.StatusCode);
		Assert.Contains("doesn't apply", await PhoneSession.Error(na));
		Assert.Null(s.Store.LoadAssessment(s.AssessmentId).Property.YearOfConstruction);
	}

	[Fact]
	public async Task LockedAssessment_Returns409_WithThePlainEnglishMessage()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		s.Store.SetStatus(s.AssessmentId, AssessmentStatus.Final);
		HttpResponseMessage res = await s.Change("Property.City", "Elsewhere");
		Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
		string error = await PhoneSession.Error(res);
		Assert.Contains("Final", error);
		Assert.Contains("Reopen it first", error);
		Assert.Equal(HttpStatusCode.Conflict, (await s.Upload(PhoneSession.Jpeg(100), "a.jpg", "image/jpeg")).StatusCode);
		JsonElement view = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.True(view.GetProperty("locked").GetBoolean());
		Assert.Equal("Testville", s.Store.GetProperty(s.Assessment.Property.PropertyID).City);
	}

	[Theory]
	[InlineData(5)]
	[InlineData(6)]
	public async Task BusyOrLockedDatabase_AsksThePhoneToRetry(int errorCode)
	{
		await using PhoneSession s = new PhoneSession(writer: _ => new DirectFieldWriter(() =>
			throw new Microsoft.Data.Sqlite.SqliteException("Database in use", errorCode)));
		await s.PairAsync();
		using HttpResponseMessage refusal = await s.Change("Property.City", "Elsewhere");
		Assert.Equal(HttpStatusCode.ServiceUnavailable, refusal.StatusCode);
		Assert.Equal("Testville", s.Store.LoadAssessment(s.AssessmentId).Property.City);
	}

	[Fact]
	public async Task Photo_IsAdded_WithHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		HttpResponseMessage res = await s.Upload(PhoneSession.Jpeg(4096), "IMG_0001.JPG", "image/jpeg");
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal(1, (await PhoneSession.Json(res)).GetProperty("photoCount").GetInt32());
		AttachmentRecord a = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.EndsWith(".jpg", a.FileName);
		Assert.Equal("Front of house", a.Description);
		Assert.Equal(4096, new FileInfo(s.Store.PhotoPath(a)).Length);
		Assert.Contains(s.Store.GetHistory(s.AssessmentId), h => h.Via == SaveVia.Phone && h.Field == AssessmentDiff.PhotoKey);
		Assert.Empty(s.Converter.Converted);
	}

	[Fact]
	public async Task Photo_KeepsItsDateAndPosition_WhenTheConverterReadsThem()
	{
		await using PhoneSession s = new PhoneSession();
		s.Converter.Details = new Sde.Core.Quality.PhotoPlace(new DateTime(2026, 9, 15, 10, 30, 0), 39.1, -84.5);
		await s.PairAsync();
		Assert.Equal(HttpStatusCode.OK, (await s.Upload(PhoneSession.Jpeg(512), "IMG_0003.JPG", "image/jpeg")).StatusCode);
		AttachmentRecord a = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		PhotoInfoRecord info = s.Store.GetPhotoInfo(a.FileName);
		Assert.Equal((39.1, -84.5, new DateTime(2026, 9, 15, 10, 30, 0)), (info.Latitude, info.Longitude, info.TakenOn));
		Assert.Equal(s.AssessmentId, info.AssessmentID);
	}

	[Fact]
	public async Task Photo_SentTwiceWithOneUploadId_IsAddedOnce()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		string id = "3f2c9a10-aaaa-4bbb-8ccc-0123456789ab";
		Assert.Equal(1, (await PhoneSession.Json(await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", uploadId: id))).GetProperty("photoCount").GetInt32());
		HttpResponseMessage again = await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", uploadId: id);
		Assert.Equal(HttpStatusCode.OK, again.StatusCode);
		Assert.Equal(1, (await PhoneSession.Json(again)).GetProperty("photoCount").GetInt32());
		Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		// A different id is a different photo.
		Assert.Equal(2, (await PhoneSession.Json(await s.Upload(PhoneSession.Jpeg(512), "b.jpg", "image/jpeg", uploadId: "3f2c9a10-aaaa-4bbb-8ccc-0123456789ac"))).GetProperty("photoCount").GetInt32());
	}

	[Fact]
	public async Task Photo_LostReplyAfterRestartAndPairing_ReusesTheReceiptOnlyForThatAssessment()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		const string uploadId = "earlier-run-photo";
		byte[] jpeg = PhoneSession.Jpeg(512);
		using HttpResponseMessage first = await s.Upload(jpeg, "front.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, first.StatusCode);
		string original = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments).FileName;
		int port = s.Server.BaseAddress.Port;
		await s.Server.StopAsync();

		SdeStore reopened = new SdeStore(SdeDatabase.Open(s.Db.Database.FilePath));
		Assert.True(reopened.HasPhonePhotoReceipt(s.AssessmentId, uploadId));
		await s.Server.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, Port = port });
		await s.PairAsync();
		using HttpResponseMessage retry = await s.Upload(jpeg, "front.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
		Assert.Equal(1, (await PhoneSession.Json(retry)).GetProperty("photoCount").GetInt32());
		Assert.Equal(original, Assert.Single(reopened.LoadAssessment(s.AssessmentId).Attachments).FileName);
		Assert.Single(Directory.GetFiles(reopened.AttachmentsFolder));

		Guid other = reopened.CreateAssessment(s.Assessment.Property.PropertyID, applyDefaults: false).Assessment.AssessmentID;
		using HttpResponseMessage next = await s.Upload(jpeg, "front.jpg", "image/jpeg", uploadId: uploadId, id: other);
		Assert.Equal(HttpStatusCode.OK, next.StatusCode);
		Assert.Single(reopened.LoadAssessment(other).Attachments);
	}

	[Fact]
	public async Task Photo_OverlappingPairingsCommitOneAttachmentAndRemoveTheUnusedCopy()
	{
		TaskCompletionSource release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		GatedWriter gate = null;
		await using PhoneSession s = new PhoneSession(writer: inner => gate = new GatedWriter(inner, release.Task));
		const string uploadId = "simultaneous-photo";
		Task<HttpResponseMessage> Send() => s.Upload(PhoneSession.Jpeg(512), "front.jpg", "image/jpeg", uploadId: uploadId);
		await s.PairAsync();
		Task<HttpResponseMessage> first = Send();
		Task<HttpResponseMessage> replay;
		try
		{
			await gate.FirstWaiting.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
			await s.PairAsync("Second Inspector");
			replay = Send();
			await gate.BothWaiting.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
		}
		finally
		{
			release.TrySetResult();
		}
		foreach (HttpResponseMessage response in await Task.WhenAll(first, replay))
		{
			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			Assert.Equal(1, (await PhoneSession.Json(response)).GetProperty("photoCount").GetInt32());
		}
		Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.Single(Directory.GetFiles(s.Store.AttachmentsFolder));
	}

	[Fact]
	public async Task Photo_StaysOnDiskAndDeduplicates_WhenMarkingVisitedAndReportingTheFailureThrow()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		AssignmentRecord assignment = Assign(s, "Test Team");
		s.Db.Database.InTransaction((c, tx) => c.Execute("""
			CREATE TRIGGER FailVisit BEFORE UPDATE OF Status ON Assignment
			BEGIN SELECT RAISE(ABORT, 'Test visit failure'); END;
			""", transaction: tx));
		List<Exception> failures = new();
		s.Server.Failed += ex =>
		{
			failures.Add(ex);
			throw new InvalidOperationException("Test error reporting failure");
		};

		const string uploadId = "test-post-commit";
		byte[] jpeg = PhoneSession.Jpeg(512);
		using HttpResponseMessage response = await s.Upload(jpeg, "example.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.Equal(1, (await PhoneSession.Json(response)).GetProperty("photoCount").GetInt32());
		Assert.Equal(AssignmentStatuses.Assigned, StopStatus(s, assignment.AssignmentID));
		Assert.Contains("Test visit failure", Assert.Single(failures).Message);
		AttachmentRecord attachment = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.Equal(jpeg, await File.ReadAllBytesAsync(s.Store.PhotoPath(attachment), Ct));

		using HttpResponseMessage retry = await s.Upload(jpeg, "example.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
		Assert.Equal(1, (await PhoneSession.Json(retry)).GetProperty("photoCount").GetInt32());
		Assert.Equal(attachment.FileName, Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments).FileName);
		Assert.Single(failures);
	}

	[Fact]
	public async Task Photo_WhenAWriterThrowsAfterCommit_NeverDeletesReferencedBytes()
	{
		await using PhoneSession s = new PhoneSession(writer: inner => new AfterSaveWriter(inner,
			() => throw new InvalidOperationException("Failure after commit")));
		await s.PairAsync();
		byte[] jpeg = PhoneSession.Jpeg(512);
		using HttpResponseMessage response = await s.Upload(jpeg, "example.jpg", "image/jpeg");
		Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
		AttachmentRecord photo = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.Equal(jpeg, await File.ReadAllBytesAsync(s.Store.PhotoPath(photo), Ct));
	}

	[Fact]
	public async Task Photo_FailedAttachmentSaveRemovesTheCopyAndLetsTheUploadRetry()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		s.Db.Database.InTransaction((c, tx) => c.Execute("""
			CREATE TRIGGER FailPhoto BEFORE INSERT ON Attachment
			BEGIN SELECT RAISE(ABORT, 'Test attachment failure'); END;
			""", transaction: tx));

		const string uploadId = "test-pre-commit";
		byte[] jpeg = PhoneSession.Jpeg(512);
		using HttpResponseMessage response = await s.Upload(jpeg, "example.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
		Assert.Empty(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.False(s.Store.HasPhonePhotoReceipt(s.AssessmentId, uploadId));
		Assert.Empty(Directory.EnumerateFiles(s.Store.AttachmentsFolder));
		Assert.Empty(Directory.EnumerateFiles(s.TempFolder));

		s.Db.Database.InTransaction((c, tx) => c.Execute("DROP TRIGGER FailPhoto", transaction: tx));
		using HttpResponseMessage retry = await s.Upload(jpeg, "example.jpg", "image/jpeg", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
		Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
	}

	[Theory]
	[InlineData("application/octet-stream")]
	[InlineData(null)]
	public async Task Photo_WithNoBrowserImageType_IsCheckedByContent(string contentType)
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		using HttpResponseMessage invalid = await s.Upload("synthetic text"u8.ToArray(), "example.jpg", contentType);
		Assert.Equal(HttpStatusCode.UnsupportedMediaType, invalid.StatusCode);
		using HttpResponseMessage jpeg = await s.Upload(PhoneSession.Jpeg(512), "example.jpg", contentType);
		Assert.Equal(HttpStatusCode.OK, jpeg.StatusCode);
		using HttpResponseMessage heic = await s.Upload(PhoneSession.Heic(512), "example.heic", contentType);
		Assert.Equal(HttpStatusCode.OK, heic.StatusCode);
		Assert.Single(s.Converter.Converted);
		Assert.Equal(2, s.Store.LoadAssessment(s.AssessmentId).Attachments.Count);
	}

	[Fact]
	public async Task Photo_CleanupToleratesTheTempFolderHavingBeenRemoved()
	{
		string tempFolder = null;
		await using PhoneSession s = new PhoneSession(writer: inner => new AfterSaveWriter(inner,
			() => Directory.Delete(tempFolder, recursive: true)));
		tempFolder = s.TempFolder;
		await s.PairAsync();

		const string uploadId = "test-temp-cleanup";
		using HttpResponseMessage response = await s.Upload(PhoneSession.Heic(512), "example.heic", "image/heic", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		Assert.False(Directory.Exists(tempFolder));
		AttachmentRecord attached = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.True(File.Exists(s.Store.PhotoPath(attached)));
		using HttpResponseMessage retry = await s.Upload(PhoneSession.Heic(512), "example.heic", "image/heic", uploadId: uploadId);
		Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
		Assert.Single(s.Converter.Converted);
	}

	private sealed class AfterSaveWriter(IFieldWriter inner, Action afterSave) : IFieldWriter
	{
		public async Task<AssessmentFile> ApplyAsync(Guid assessmentId, Action<AssessmentFile> change, SaveContext context)
		{
			AssessmentFile saved = await inner.ApplyAsync(assessmentId, change, context);
			afterSave();
			return saved;
		}

		public Task<AssessmentFile> AddAsync(AssessmentFile file, SaveContext context) => inner.AddAsync(file, context);
	}

	private const string Line = "{\"Version\":1,\"Shapes\":[{\"Kind\":\"WaterLine\",\"X1\":0.1,\"Y1\":0.6,\"X2\":0.9,\"Y2\":0.55,\"Text\":\"Water line 3 ft 2 in\",\"Color\":\"#1565C0\",\"Width\":0.006}]}";

	[Fact]
	public async Task Photo_WithAWaterLine_SavesItAsPhoneMarkup_AndOnlyWaterLines()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		string both = "{\"Shapes\":[{\"Kind\":\"Arrow\",\"X1\":0,\"Y1\":0,\"X2\":1,\"Y2\":1},{\"Kind\":\"WaterLine\",\"X1\":2,\"Y1\":0.5,\"X2\":0.9,\"Y2\":0.5}]}";
		Assert.Equal(HttpStatusCode.OK, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", markup: both)).StatusCode);
		AttachmentRecord a = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		PhotoMarkup saved = PhotoMarkup.Parse(s.Store.GetPhotoMarkup(a.FileName));
		MarkupShape line = Assert.Single(saved.Shapes);
		Assert.Equal((MarkupKinds.WaterLine, 1.0, 0.5, 0.9, "#1565C0"), (line.Kind, line.X1, line.Y1, line.X2, line.Color));
		// The markup table keeps who saved it (the inspector's name); it is not part of the assessment's edit history.
		Assert.Equal("Test Inspector", s.Store.Database.Read(c => Dapper.SqlMapper.QuerySingle<string>(c, "SELECT UpdatedBy FROM PhotoMarkup WHERE FileName = @n", new { n = a.FileName })));
	}

	[Fact]
	public async Task Photo_WithOnlyOtherMarks_SavesNoMarkup()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		Assert.Equal(HttpStatusCode.OK, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", markup: "{\"Shapes\":[{\"Kind\":\"Box\",\"X1\":0,\"Y1\":0,\"X2\":1,\"Y2\":1}]}")).StatusCode);
		Assert.Null(s.Store.GetPhotoMarkup(Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments).FileName));
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("[1,2]")]
	public async Task Photo_WithUnreadableMarkup_IsRefused_AndAddsNothing(string bad)
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", markup: bad)).StatusCode);
		Assert.Empty(s.Store.LoadAssessment(s.AssessmentId).Attachments);
	}

	[Fact]
	public async Task Photo_WithTooMuchMarkup_IsRefused_AndAddsNothing()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		string big = Line.Replace("Water line 3 ft 2 in", new string('x', 3000));
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", markup: big)).StatusCode);
		Assert.Empty(s.Store.LoadAssessment(s.AssessmentId).Attachments);
	}

	[Fact]
	public async Task Photo_RetriedWithAWaterLine_IsAddedAndMarkedOnce()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		string id = "3f2c9a10-aaaa-4bbb-8ccc-0123456789ab";
		await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", uploadId: id, markup: Line);
		Assert.Equal(HttpStatusCode.OK, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", uploadId: id, markup: Line)).StatusCode);
		AttachmentRecord a = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.Single(PhotoMarkup.Parse(s.Store.GetPhotoMarkup(a.FileName)).Shapes);
		Assert.Equal(1, s.Store.Database.Read(c => Dapper.SqlMapper.QuerySingle<int>(c, "SELECT COUNT(*) FROM PhotoMarkup")));
	}

	[Theory]
	[InlineData("short")]
	[InlineData("has spaces in it 123456")]
	[InlineData("../../etc/passwd-0000000")]
	public async Task Photo_WithABadUploadId_IsRefused(string badId)
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		Assert.Equal(HttpStatusCode.BadRequest, (await s.Upload(PhoneSession.Jpeg(512), "a.jpg", "image/jpeg", uploadId: badId)).StatusCode);
		Assert.Empty(s.Store.LoadAssessment(s.AssessmentId).Attachments);
	}

	[Fact]
	public async Task Heic_GoesThroughTheConverter()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		HttpResponseMessage res = await s.Upload(PhoneSession.Heic(2048), "IMG_0002.HEIC", "image/heic");
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Single(s.Converter.Converted);
		AttachmentRecord a = Assert.Single(s.Store.LoadAssessment(s.AssessmentId).Attachments);
		Assert.EndsWith(".jpg", a.FileName);
		// The upload and the converted copy are cleaned up.
		Assert.Empty(Directory.GetFiles(Path.Combine(s.Db.Folder, "phone-temp")));
	}

	[Fact]
	public async Task Upload_OnlyTakesPhotos_UpTo25MB()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		HttpResponseMessage tooBig = await s.Upload(PhoneSession.Jpeg((int)PhotoUpload.MaxBytes + 1), "big.jpg", "image/jpeg");
		Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
		Assert.Contains("25 MB", await PhoneSession.Error(tooBig));

		// Says it's an image but isn't one.
		HttpResponseMessage fake = await s.Upload(Encoding.UTF8.GetBytes("<script>alert(1)</script>"), "x.jpg", "image/jpeg");
		Assert.Equal(HttpStatusCode.UnsupportedMediaType, fake.StatusCode);
		// A real JPEG sent as something else.
		Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await s.Upload(PhoneSession.Jpeg(100), "x.pdf", "application/pdf")).StatusCode);
		Assert.Empty(s.Store.LoadAssessment(s.AssessmentId).Attachments);
	}

	[Fact]
	public async Task Lookups_HaveEveryField_WithLabelsKindsAndChoices()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		JsonElement lookups = await PhoneSession.Json(await s.Client.GetAsync("/api/lookups", Ct));
		Assert.Equal(8, lookups.GetProperty("steps").GetArrayLength());
		List<JsonElement> fields = lookups.GetProperty("fields").EnumerateArray().ToList();
		Assert.Equal(FieldCatalog.All.Count, fields.Count);
		JsonElement cause = fields.Single(f => f.GetProperty("key").GetString() == "Assessment.CauseofDamageID");
		Assert.Equal("Cause of damage", cause.GetProperty("label").GetString());
		Assert.Equal("lookup", cause.GetProperty("kind").GetString());
		Assert.Contains(cause.GetProperty("options").EnumerateArray(), o => o.GetProperty("id").GetString() == LookupIds.CauseFlood.ToString());
		JsonElement year = fields.Single(f => f.GetProperty("key").GetString() == "Property.YearOfConstruction");
		Assert.Equal("number", year.GetProperty("kind").GetString());
		Assert.Equal(0, year.GetProperty("options").GetArrayLength());
		JsonElement type = fields.Single(f => f.GetProperty("key").GetString() == "Property.StructureTypeID");
		Assert.Equal(2, type.GetProperty("options").GetArrayLength());
	}

	[Fact]
	public async Task Assessment_ShowsOnlyFieldsThatApply()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		JsonElement view = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal("101 Sample Road", view.GetProperty("address").GetString());
		List<string> keys = view.GetProperty("steps").EnumerateArray().SelectMany(st => st.GetProperty("fields").EnumerateArray())
			.Select(f => f.GetProperty("key").GetString()).ToList();
		Assert.Contains("Property.FoundationTypeID", keys);          // residential
		Assert.DoesNotContain("Property.StructureUseID", keys);      // non-residential only
		Assert.DoesNotContain("Assessment.DepthOfFlood", keys);      // flood only
		Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync($"/api/assessments/{Guid.NewGuid()}", Ct)).StatusCode);
	}

	[Fact]
	public async Task Assessment_CarriesThePercentDamaged_ForTheGauge()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		// Nothing entered yet: no percentage for the gauge, only the result line.
		JsonElement fresh = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal("Data Entry Incomplete", fresh.GetProperty("damageMessage").GetString());
		Assert.Equal(JsonValueKind.Null, fresh.GetProperty("percentDamage").ValueKind);
		Assert.Contains("Data Entry Incomplete", fresh.GetProperty("result").GetString());

		AssessmentFile worked = SampleCases.RanchFlood(s.Store);
		decimal percent = Assert.IsType<decimal>(worked.Assessment.PercentDamage);
		JsonElement view = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{worked.Assessment.AssessmentID}", Ct));
		Assert.Equal(percent, view.GetProperty("percentDamage").GetDecimal());
		Assert.Equal(worked.Assessment.DamageMessage, view.GetProperty("damageMessage").GetString());
		Assert.StartsWith(percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%", view.GetProperty("result").GetString());
	}

	[Fact]
	public async Task Search_AndAddStructure()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		JsonElement found = await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=p-0001", Ct));
		Assert.Equal(s.AssessmentId.ToString(), Assert.Single(found.EnumerateArray()).GetProperty("assessmentId").GetString());
		Assert.Empty((await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=nowhere", Ct))).EnumerateArray());

		HttpResponseMessage res = await s.Post("/api/structures", new
		{
			structureType = 2,
			changes = new[]
			{
				new { key = "Property.StreetNumber", value = "202" },
				new { key = "Property.StreetName", value = "Example Avenue" },
			},
		});
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		JsonElement view = await PhoneSession.Json(res);
		Assert.Equal("Non-residential", view.GetProperty("structureType").GetString());
		Guid id = Guid.Parse(view.GetProperty("assessmentId").GetString());
		AssessmentFile added = s.Store.LoadAssessment(id);
		Assert.Equal("Example Avenue", added.Property.StreetName);
		EditHistoryRecord created = Assert.Single(s.Store.GetHistory(id), h => h.IsEvent);
		Assert.Equal(SaveVia.Phone, created.Via);
		Assert.Equal("Test Inspector", created.ChangedBy);
		Assert.Single((await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=example", Ct))).EnumerateArray());

		Assert.Equal(HttpStatusCode.BadRequest, (await s.Post("/api/structures", new { structureType = 3 })).StatusCode);
	}

	[Fact]
	public async Task MyAssignments_ListATeamsRoute_AndAWorksheetCodeFindsItsStructure()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		Guid propertyId = s.Store.LoadAssessment(s.AssessmentId).Property.PropertyID;
		TeamRecord team = s.Store.SaveTeam(new TeamRecord { Name = "Team 1", Members = "Pat Sample 555-0100" });
		AssignmentRecord a = Assert.Single(s.Store.AssignToTeam(new[] { propertyId }, team.TeamID, dueDate: new DateTime(2026, 10, 30)));
		s.Store.SaveRouteOrder(new[] { a.AssignmentID });

		string teams = await s.Client.GetStringAsync("/api/teams", Ct);
		Assert.Contains("Team 1", teams);
		Assert.DoesNotContain("555-0100", teams);   // members' names and numbers stay on the Mac
		JsonElement mine = Assert.Single((await PhoneSession.Json(await s.Client.GetAsync($"/api/teams/{team.TeamID}/assignments", Ct))).EnumerateArray());
		Assert.Equal(a.ShortCode, mine.GetProperty("shortCode").GetString());
		Assert.Equal(1, mine.GetProperty("routeOrder").GetInt32());
		Assert.Equal("2026-10-30", mine.GetProperty("dueDate").GetString());
		Assert.Equal(s.AssessmentId.ToString(), mine.GetProperty("structure").GetProperty("assessmentId").GetString());
		Assert.Empty((await PhoneSession.Json(await s.Client.GetAsync($"/api/teams/{Guid.NewGuid()}/assignments", Ct))).EnumerateArray());

		string typed = a.ShortCode.ToLowerInvariant().Insert(2, " ");
		JsonElement found = await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=" + Uri.EscapeDataString(typed), Ct));
		Assert.Equal(s.AssessmentId.ToString(), found.EnumerateArray().First().GetProperty("assessmentId").GetString());
	}

	[Fact]
	public async Task Structures_CarryAPosition_OnlyWhenItIsUsable()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		JsonElement none = (await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=sample", Ct))).EnumerateArray().Single();
		Assert.Equal(JsonValueKind.Null, none.GetProperty("latitude").ValueKind);
		Assert.Equal(JsonValueKind.Null, none.GetProperty("longitude").ValueKind);

		PropertyRecord p = s.Store.LoadAssessment(s.AssessmentId).Property;
		p.Latitude = 39.1031m;
		p.Longitude = -84.512m;
		s.Store.SaveProperty(p);
		JsonElement there = (await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=sample", Ct))).EnumerateArray().Single();
		Assert.Equal(39.1031, there.GetProperty("latitude").GetDouble(), 4);
		Assert.Equal(-84.512, there.GetProperty("longitude").GetDouble(), 3);

		p.Latitude = 0m;
		p.Longitude = 0m;
		s.Store.SaveProperty(p);
		Assert.Equal(JsonValueKind.Null, (await PhoneSession.Json(await s.Client.GetAsync("/api/structures?q=sample", Ct))).EnumerateArray().Single().GetProperty("latitude").ValueKind);
	}

	private static string StopStatus(PhoneSession s, Guid assignmentId) => s.Store.GetAssignment(assignmentId).Status;

	private static AssignmentRecord Assign(PhoneSession s, string team, Guid? eventId = null) =>
		Assert.Single(s.Store.AssignToTeam(new[] { s.Store.LoadAssessment(s.AssessmentId).Property.PropertyID },
			s.Store.SaveTeam(new TeamRecord { Name = team }).TeamID, eventId));

	[Fact]
	public async Task PhoneSave_MarksAnAssignedStopVisited_OnceAndInHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		AssignmentRecord a = Assign(s, "Team 1");
		Assert.Equal(AssignmentStatuses.Assigned, StopStatus(s, a.AssignmentID));

		Assert.Equal(HttpStatusCode.OK, (await s.Change("Property.OwnerLastName", "Rivera")).StatusCode);
		Assert.Equal(AssignmentStatuses.Visited, StopStatus(s, a.AssignmentID));
		EditHistoryRecord visited = Assert.Single(s.Store.GetHistory(s.AssessmentId), h => h.Label == "Visited from the phone");
		Assert.Equal(SaveVia.Phone, visited.Via);
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Property.OwnerLastName", "Rivera Jr")).StatusCode);
		Assert.Single(s.Store.GetHistory(s.AssessmentId), h => h.Label == "Visited from the phone");
	}

	[Theory]
	[InlineData("status")]
	[InlineData("photo")]
	public async Task PhoneSave_ByAnyRoute_MarksVisited(string route)
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		AssignmentRecord a = Assign(s, "Team 1");
		HttpResponseMessage res = route == "status"
			? await s.Post($"/api/assessments/{s.AssessmentId}/status", new { status = "Reviewed" })
			: await s.Upload(PhoneSession.Jpeg(100), "a.jpg", "image/jpeg");
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal(AssignmentStatuses.Visited, StopStatus(s, a.AssignmentID));
	}

	[Theory]
	[InlineData("Done")]
	[InlineData("Skipped")]
	public async Task PhoneSave_LeavesDoneAndSkippedAlone(string status)
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		AssignmentRecord a = Assign(s, "Team 1");
		s.Store.SetAssignmentStatus(a.AssignmentID, status);
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Property.OwnerLastName", "Rivera")).StatusCode);
		Assert.Equal(status, StopStatus(s, a.AssignmentID));
	}

	[Fact]
	public async Task PhoneSave_DoesNotTouchOtherStructures_OrAnAmbiguousStop()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		// Another structure on the same team's list, and no list for the one being saved.
		PropertyRecord other = s.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "7", StreetName = "Other Road" });
		AssignmentRecord elsewhere = Assert.Single(s.Store.AssignToTeam(new[] { other.PropertyID }, s.Store.SaveTeam(new TeamRecord { Name = "Team 2" }).TeamID));
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Property.OwnerLastName", "Rivera")).StatusCode);
		Assert.Equal(AssignmentStatuses.Assigned, StopStatus(s, elsewhere.AssignmentID));
		Assert.Empty(s.Store.GetHistory(s.AssessmentId).Where(h => h.Label == "Visited from the phone"));

		// On two teams' lists at once (two events), the phone can't tell whose it is: neither moves.
		Guid eventId = s.Store.SaveEvent(new EventRecord { Name = "Spring flood" }).EventID;
		AssignmentRecord first = Assign(s, "Team 3");
		AssignmentRecord second = Assign(s, "Team 4", eventId);
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Property.OwnerLastName", "Rivera Jr")).StatusCode);
		Assert.Equal(AssignmentStatuses.Assigned, StopStatus(s, first.AssignmentID));
		Assert.Equal(AssignmentStatuses.Assigned, StopStatus(s, second.AssignmentID));
	}

	[Fact]
	public async Task Revoked_Phone_IsLockedOut()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		Assert.Equal(HttpStatusCode.OK, (await s.Client.GetAsync("/api/session", Ct)).StatusCode);
		s.Server.Pairing.Revoke(s.Server.Pairing.Phones.Single().Id);
		Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.GetAsync("/api/session", Ct)).StatusCode);
	}

	[Fact]
	public async Task Server_StopsItself_WhenItsTimeIsUp()
	{
		await using PhoneSession s = new PhoneSession(lifetime: TimeSpan.FromMilliseconds(300));
		TaskCompletionSource<string> stopped = new TaskCompletionSource<string>();
		s.Server.Stopped += r => stopped.TrySetResult(r);
		string reason = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
		Assert.Contains("12 hours", reason);
		Assert.False(s.Server.IsRunning);
	}

	[Fact]
	public async Task Server_RefusesEveryRequestPastItsTime_EvenIfTheTimerIsLate()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		TaskCompletionSource<string> stopped = new TaskCompletionSource<string>();
		s.Server.Stopped += r => stopped.TrySetResult(r);
		// The Mac slept through the timer: the clock is past the stop time, the timer hasn't fired.
		s.Now += TimeSpan.FromHours(13);

		HttpResponseMessage late = await s.Client.GetAsync("/api/session", Ct);

		Assert.Equal(HttpStatusCode.ServiceUnavailable, late.StatusCode);
		Assert.Contains("12 hours", await stopped.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct));
		Assert.False(s.Server.IsRunning);
	}

	[Fact]
	public async Task OnePhone_CantQueueMoreChangesThanThePageSends()
	{
		TaskCompletionSource release = new TaskCompletionSource();
		GatedWriter gated = null;
		await using PhoneSession s = new PhoneSession(writer: inner => gated = new GatedWriter(inner, release.Task));
		await s.PairAsync();

		Task<HttpResponseMessage> first = s.Change("Assessment.InspectorName", "One");
		Task<HttpResponseMessage> second = s.Change("Assessment.InspectorName", "Two");
		await gated.BothWaiting.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
		HttpResponseMessage third = await s.Change("Assessment.InspectorName", "Three");
		release.SetResult();

		Assert.Equal((HttpStatusCode)429, third.StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await second).StatusCode);
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Assessment.InspectorName", "Four")).StatusCode);
	}

	/// <summary>Holds every change until released, and says when two are waiting.</summary>
	[Fact]
	public async Task StatusChange_ForAnAssessmentDeletedMeanwhile_Is404()
	{
		PhoneSession s = null;
		await using PhoneSession session = s = new PhoneSession(writer: inner => new DeletingWriter(inner, () => s.Store));
		await s.PairAsync();
		HttpResponseMessage res = await s.Post($"/api/assessments/{s.AssessmentId}/status", new { status = "Reviewed" });
		Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
	}

	/// <summary>Moves the assessment to Recently deleted just after its status is set, as the Mac could at that moment.</summary>
	private sealed class DeletingWriter(IFieldWriter inner, Func<SdeStore> store) : IFieldWriter
	{
		public Task<AssessmentFile> ApplyAsync(Guid assessmentId, Action<AssessmentFile> change, SaveContext context) => inner.ApplyAsync(assessmentId, change, context);

		public Task<AssessmentFile> AddAsync(AssessmentFile file, SaveContext context) => inner.AddAsync(file, context);

		public async Task SetStatusAsync(Guid assessmentId, Action setStatus, SaveContext context)
		{
			await inner.SetStatusAsync(assessmentId, setStatus, context);
			store().TrashAssessment(assessmentId);
		}
	}

	[Fact]
	public async Task APhotoWhoseDetailsCantBeRead_FreesItsConversionSlot()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		s.Converter.FailDetails = true;
		// More failures than there are conversion slots: each must give its slot back.
		for (int i = 0; i < 3; i++)
		{
			Assert.Equal(HttpStatusCode.InternalServerError, (await s.Upload(PhoneSession.Jpeg(256), "IMG_000" + i + ".JPG", "image/jpeg")).StatusCode);
		}
		s.Converter.FailDetails = false;
		using CancellationTokenSource soon = CancellationTokenSource.CreateLinkedTokenSource(Ct);
		soon.CancelAfter(TimeSpan.FromSeconds(20));
		Task<HttpResponseMessage> upload = s.Upload(PhoneSession.Jpeg(256), "IMG_0009.JPG", "image/jpeg");
		Assert.Same(upload, await Task.WhenAny(upload, Task.Delay(Timeout.Infinite, soon.Token)));
		Assert.Equal(HttpStatusCode.OK, (await upload).StatusCode);
	}

	private sealed class GatedWriter(IFieldWriter inner, Task release) : IFieldWriter
	{
		private int _waiting;

		public TaskCompletionSource FirstWaiting { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource BothWaiting { get; } = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		public async Task<AssessmentFile> ApplyAsync(Guid assessmentId, Action<AssessmentFile> change, SaveContext context)
		{
			FirstWaiting.TrySetResult();
			if (Interlocked.Increment(ref _waiting) == FieldServer.MaxChangesPerPhone)
			{
				BothWaiting.TrySetResult();
			}
			await release;
			return await inner.ApplyAsync(assessmentId, change, context);
		}

		public Task<AssessmentFile> AddAsync(AssessmentFile file, SaveContext context) => inner.AddAsync(file, context);
	}

	[Fact]
	public void APhotoDeclaringAHugePicture_IsRefused()
	{
		// A 1×1 JPEG frame header, then the same file declaring 60000×60000 (3.6 billion pixels).
		byte[] small = PhoneSession.Jpeg(256);
		using MemoryStream ok = new MemoryStream(small);
		Assert.Equal(".jpg", PhotoUpload.Detect(ok));
		byte[] huge = (byte[])small.Clone();
		const int sof = 25;   // the frame header's height and width, after FF C0, its length and the precision
		huge[sof] = 0xEA; huge[sof + 1] = 0x60; huge[sof + 2] = 0xEA; huge[sof + 3] = 0x60;
		using MemoryStream bad = new MemoryStream(huge);
		Assert.Null(PhotoUpload.Detect(bad));

		byte[] png = new byte[64];
		new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 1, 0, 0, 0, 1, 0, 0 }.CopyTo(png, 0);
		using MemoryStream bigPng = new MemoryStream(png);
		Assert.Null(PhotoUpload.Detect(bigPng));   // 65536×65536
	}

	// ───────────────────────── Damage by element ─────────────────────────

	[Fact]
	public async Task ElementDamage_RoundTrips_AndTheResultIsTheEnginesWithHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		AssessmentFile ranch = SampleCases.RanchFlood(s.Store);
		Guid id = ranch.Assessment.AssessmentID;
		ElementPercentageRecord foundation = s.Store.LoadAssessment(id).ElementPercentages.First();
		decimal before = s.Store.LoadAssessment(id).Assessment.PercentDamage.Value;

		HttpResponseMessage res = await s.Post($"/api/assessments/{id}/elements", new { elements = new[] { new { id = foundation.CalcID, damaged = 85.5m } } });
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		JsonElement view = await PhoneSession.Json(res);

		// What the Mac's engine says for the same edit.
		AssessmentFile expected = s.Store.LoadAssessment(id);
		expected.ElementPercentages.Single(e => e.CalcID == foundation.CalcID).UserDamage = 85.5m;
		s.Store.Calculator.Recalculate(expected);

		AssessmentFile saved = s.Store.LoadAssessment(id);
		Assert.Equal(85.5m, saved.ElementPercentages.Single(e => e.CalcID == foundation.CalcID).UserDamage);
		Assert.Equal(expected.Assessment.PercentDamage, saved.Assessment.PercentDamage);
		Assert.Equal(expected.Assessment.ComputedDamages, saved.Assessment.ComputedDamages);
		Assert.NotEqual(before, saved.Assessment.PercentDamage);
		Assert.Equal(saved.Assessment.PercentDamage, view.GetProperty("percentDamage").GetDecimal());
		JsonElement row = view.GetProperty("elements").EnumerateArray().Single(e => e.GetProperty("id").GetInt32() == foundation.CalcID);
		Assert.Equal(85.5m, row.GetProperty("damaged").GetDecimal());
		Assert.Equal(decimal.Parse(expected.ElementPercentages.Single(e => e.CalcID == foundation.CalcID).DamageValues, System.Globalization.CultureInfo.InvariantCulture),
			row.GetProperty("damageValue").GetDecimal());
		Assert.Equal(expected.Assessment.ComputedDamages, view.GetProperty("totals").GetProperty("computedDamages").GetDecimal());

		EditHistoryRecord h = Assert.Single(s.Store.GetHistory(id), x => x.Field == FieldCatalog.ElementKey(foundation.ElementName) && x.Via == SaveVia.Phone);
		Assert.Equal(SaveVia.Phone, h.Via);
		Assert.Equal("Test Inspector", h.ChangedBy);
		Assert.Equal("85.5", h.NewValue);
	}

	[Fact]
	public async Task Elements_AreTheOnesTheStructureTypeShows()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		JsonElement view = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal(AssessmentCalculator.ResidentialElements, view.GetProperty("elements").EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToArray());
		Assert.Contains(view.GetProperty("steps").EnumerateArray(), st => st.GetProperty("step").GetInt32() == FieldCatalog.DamageStep);

		JsonElement nonRes = await PhoneSession.Json(await s.Change("Property.StructureTypeID", "2"));
		Assert.Equal(AssessmentCalculator.NonResidentialElements, nonRes.GetProperty("elements").EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToArray());
		Assert.Equal(s.Store.Reference.LookupName(AssessmentCalculator.NonResidentialElements[0]),
			nonRes.GetProperty("elements")[0].GetProperty("name").GetString());

		// An element only residential structures have is refused now.
		int residentialOnly = AssessmentCalculator.ResidentialElements.Except(AssessmentCalculator.NonResidentialElements).First();
		HttpResponseMessage res = await s.Post($"/api/assessments/{s.AssessmentId}/elements", new { elements = new[] { new { id = residentialOnly, damaged = 50 } } });
		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
		Assert.DoesNotContain(s.Store.LoadAssessment(s.AssessmentId).ElementPercentages, e => e.CalcID == residentialOnly);
	}

	// ───────────────────────── Cost adjustments ─────────────────────────

	[Fact]
	public async Task CostAdjustments_RoundTrip_AndTheResultIsTheEnginesWithHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		AssessmentFile ranch = SampleCases.RanchFlood(s.Store);
		Guid id = ranch.Assessment.AssessmentID;
		int garage = ranch.CostAdjustments.Single(c => s.Store.Reference.LookupName(c.CostAdjustmentLookupID) == "Garage").CostAdjustmentLookupID;

		JsonElement offered = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{id}", Ct));
		Assert.Equal(s.Store.Reference.CostAdjustmentsFor(ranch.Property.StructureTypeID, ranch.Property.ResidenceTypeID).Select(l => l.LookupID),
			offered.GetProperty("costAdjustments").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()));
		Assert.Equal(AssessmentCalculator.AdditionalAdjustmentRows, offered.GetProperty("additionalAdjustments").GetArrayLength());
		Assert.Equal("Shed", offered.GetProperty("additionalAdjustments")[0].GetProperty("name").GetString());

		HttpResponseMessage res = await s.Post($"/api/assessments/{id}/costs", new
		{
			adjustments = new[] { new { id = garage, quantity = (decimal?)400m, unitCost = (decimal?)40m } },
			additional = new[] { new { line = 2, name = "  Deck ", quantity = (decimal?)1m, unitCost = (decimal?)-500m } },
		});
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		JsonElement view = await PhoneSession.Json(res);

		AssessmentFile expected = s.Store.LoadAssessment(id);
		CostAdjustmentResultRecord g = expected.CostAdjustments.Single(c => c.CostAdjustmentLookupID == garage);
		g.Quantity = 400m;
		g.UnitCost = 40m;
		AdditionalAdjustmentRecord deck = expected.AdditionalAdjustments.Single(x => x.zOrder == 2);
		deck.AdjustmentName = "Deck";
		deck.Quantity = 1m;
		deck.UnitCost = -500m;
		s.Store.Calculator.Recalculate(expected);

		AssessmentFile saved = s.Store.LoadAssessment(id);
		Assert.Equal(400m, saved.CostAdjustments.Single(c => c.CostAdjustmentLookupID == garage).Quantity);
		Assert.Equal("Deck", saved.AdditionalAdjustments.Single(x => x.zOrder == 2).AdjustmentName);
		Assert.Equal(expected.Assessment.TotalAdjustments, saved.Assessment.TotalAdjustments);
		Assert.Equal(expected.Assessment.TotalReplacementCost, saved.Assessment.TotalReplacementCost);
		Assert.Equal(expected.Assessment.PercentDamage, saved.Assessment.PercentDamage);
		Assert.NotEqual(ranch.Assessment.TotalAdjustments, saved.Assessment.TotalAdjustments);
		Assert.Equal(expected.Assessment.TotalAdjustments, view.GetProperty("totals").GetProperty("totalAdjustments").GetDecimal());
		Assert.Equal(expected.CostAdjustments.Single(c => c.CostAdjustmentLookupID == garage).TotalCost,
			view.GetProperty("costAdjustments").EnumerateArray().Single(c => c.GetProperty("id").GetInt32() == garage).GetProperty("totalCost").GetDecimal());

		List<EditHistoryRecord> history = s.Store.GetHistory(id).Where(h => !h.IsEvent).ToList();
		Assert.Contains(history, h => h.Field == $"CostAdjustment.{garage}.Quantity" && h.NewValue == "400" && h.Via == SaveVia.Phone && h.ChangedBy == "Test Inspector");
		Assert.Contains(history, h => h.Field == "Additional.2.Name" && h.NewValue == "Deck" && h.ChangedBy == "Test Inspector");

		// Clearing a line: nulls are kept as empty, as an empty box on the Mac.
		Assert.Equal(HttpStatusCode.OK, (await s.Post($"/api/assessments/{id}/costs", new
		{
			additional = new[] { new { line = 2, name = "", quantity = (decimal?)null, unitCost = (decimal?)null } },
		})).StatusCode);
		AdditionalAdjustmentRecord cleared = s.Store.LoadAssessment(id).AdditionalAdjustments.Single(x => x.zOrder == 2);
		Assert.Null(cleared.AdjustmentName);
		Assert.Null(cleared.Quantity);
	}

	// ───────────────────────── Status ─────────────────────────

	[Fact]
	public async Task Status_MovesBetweenDraftAndReviewed_WithTheInspectorInHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		JsonElement draft = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal("Draft", draft.GetProperty("statusValue").GetString());
		Assert.Equal(new[] { "Draft", "Reviewed" }, draft.GetProperty("statusChoices").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToArray());

		HttpResponseMessage res = await s.Post($"/api/assessments/{s.AssessmentId}/status", new { status = "Reviewed" });
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		Assert.Equal("Reviewed", (await PhoneSession.Json(res)).GetProperty("statusValue").GetString());
		AssessmentStatusRecord status = s.Store.GetStatus(s.AssessmentId);
		Assert.Equal(AssessmentStatus.Reviewed, status.Value);
		Assert.Equal("Test Inspector", status.ChangedBy);
		EditHistoryRecord h = Assert.Single(s.Store.GetHistory(s.AssessmentId), x => x.Field == "Status");
		Assert.Equal(SaveVia.Phone, h.Via);
		Assert.Equal("Test Inspector", h.ChangedBy);
		Assert.Equal("Reviewed", h.NewValue);

		Assert.Equal(HttpStatusCode.OK, (await s.Post($"/api/assessments/{s.AssessmentId}/status", new { status = "Draft" })).StatusCode);
		Assert.Equal(AssessmentStatus.Draft, s.Store.GetStatus(s.AssessmentId).Value);
	}

	[Fact]
	public async Task Status_ThroughAWriterWithoutItsOwnStatusMethod_StillSavesAndCatchesTheEditorUp()
	{
		await using PhoneSession s = new PhoneSession();
		PlainWriter writer = new PlainWriter(new DirectFieldWriter(() => s.Store));
		FieldServer server = new FieldServer(() => s.Store, writer);
		await server.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, TempFolder = Path.Combine(s.Db.Folder, "phone-temp3") });
		try
		{
			using HttpClient phone = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = server.BaseAddress };
			HttpRequestMessage pair = new HttpRequestMessage(HttpMethod.Post, "/api/pair") { Content = JsonContent.Create(new { token = server.Pairing.Current.Token, name = "Test Inspector" }) };
			pair.Headers.Add(FieldServer.CsrfHeader, "1");
			Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(pair, Ct)).StatusCode);
			HttpRequestMessage set = new HttpRequestMessage(HttpMethod.Post, $"/api/assessments/{s.AssessmentId}/status") { Content = JsonContent.Create(new { status = "Reviewed" }) };
			set.Headers.Add(FieldServer.CsrfHeader, "1");
			Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(set, Ct)).StatusCode);
			Assert.Equal(AssessmentStatus.Reviewed, s.Store.GetStatus(s.AssessmentId).Value);
			// Once before (to save an open editor) and once after (to catch it up), neither writing anything.
			Assert.Equal(2, writer.Applied);
			Assert.DoesNotContain(s.Store.GetHistory(s.AssessmentId), x => !x.IsEvent && x.Field != "Status");
		}
		finally
		{
			await server.StopAsync();
		}
	}

	/// <summary>A writer with only the two required methods, so the interface's own status method runs.</summary>
	private sealed class PlainWriter(IFieldWriter inner) : IFieldWriter
	{
		public int Applied { get; private set; }

		public Task<AssessmentFile> ApplyAsync(Guid assessmentId, Action<AssessmentFile> change, SaveContext context)
		{
			Applied++;
			return inner.ApplyAsync(assessmentId, change, context);
		}

		public Task<AssessmentFile> AddAsync(AssessmentFile file, SaveContext context) => inner.AddAsync(file, context);
	}

	[Fact]
	public async Task Status_OutsideDraftAndReviewed_IsShownButNotOffered()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync();
		s.Store.SetStatus(s.AssessmentId, AssessmentStatus.Appeal);
		JsonElement view = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal("Appeal", view.GetProperty("status").GetString());
		Assert.Equal(0, view.GetProperty("statusChoices").GetArrayLength());
		Assert.Contains("changed on the Mac", view.GetProperty("statusNote").GetString());
		s.Store.SetStatus(s.AssessmentId, AssessmentStatus.Final);
		JsonElement final = await PhoneSession.Json(await s.Client.GetAsync($"/api/assessments/{s.AssessmentId}", Ct));
		Assert.Equal(0, final.GetProperty("statusChoices").GetArrayLength());
	}

	// ───────────────────────── A second assessment ─────────────────────────

	[Fact]
	public async Task AnotherAssessment_IsStarted_ForAReinspection_WithHistory()
	{
		await using PhoneSession s = new PhoneSession();
		await s.PairAsync("Test Inspector");
		Guid propertyId = s.Assessment.Property.PropertyID;
		Assert.Equal(HttpStatusCode.OK, (await s.Change("Assessment.InspectorName", "First Inspector")).StatusCode);
		// The first one is Final: a re-inspection is how the structure is looked at again, as on the Mac.
		s.Store.SetStatus(s.AssessmentId, AssessmentStatus.Final);

		HttpResponseMessage res = await s.Post($"/api/properties/{propertyId}/assessments", new { another = true });
		Assert.Equal(HttpStatusCode.OK, res.StatusCode);
		JsonElement view = await PhoneSession.Json(res);
		Guid second = Guid.Parse(view.GetProperty("assessmentId").GetString());
		Assert.NotEqual(s.AssessmentId, second);
		Assert.False(view.GetProperty("locked").GetBoolean());
		Assert.Equal("Draft", view.GetProperty("statusValue").GetString());
		Assert.Equal(2, view.GetProperty("assessments").GetArrayLength());
		Assert.True(view.GetProperty("assessments").EnumerateArray().Single(a => a.GetProperty("assessmentId").GetString() == second.ToString()).GetProperty("current").GetBoolean());

		List<AssessmentRecord> all = s.Store.GetAssessmentsForProperty(propertyId);
		Assert.Equal(2, all.Count);
		AssessmentFile added = s.Store.LoadAssessment(second);
		Assert.Equal(propertyId, added.Property.PropertyID);
		Assert.Null(added.Assessment.InspectorName);     // its own fields start blank
		Assert.Equal("Sample Road", added.Property.StreetName);   // the structure's are shared
		EditHistoryRecord created = Assert.Single(s.Store.GetHistory(second), h => h.IsEvent && h.AssessmentID == second);
		Assert.Equal(SdeStore.CreatedEvent, created.Label);
		Assert.Equal(SaveVia.Phone, created.Via);
		Assert.Equal("Test Inspector", created.ChangedBy);
		// The Final one is untouched, and the new one's own fields can be filled in.
		Assert.Equal(AssessmentStatus.Final, s.Store.GetStatus(s.AssessmentId).Value);
		Assert.Equal(HttpStatusCode.OK, (await s.Change(second, "Assessment.InspectorName", "Second Inspector")).StatusCode);
		Assert.Equal("First Inspector", s.Store.LoadAssessment(s.AssessmentId).Assessment.InspectorName);
	}

	[Fact]
	public void Server_NeverListensOnEveryAddress_OrAPublicOne()
	{
		using TempDatabase db = new TempDatabase();
		FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		Assert.Throws<ArgumentException>(() => server.Start(new FieldServerOptions { BindAddress = IPAddress.Any }));
		Assert.Throws<ArgumentException>(() => server.Start(new FieldServerOptions { BindAddress = IPAddress.Parse("8.8.8.8") }));
		Assert.False(server.IsRunning);
	}
}
