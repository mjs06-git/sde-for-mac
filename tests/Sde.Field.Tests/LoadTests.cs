using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Field.Tests;

/// <summary>
/// The phone form with a full team: as many phones as can pair, each saving fields and photos on its own assessment at
/// the same time. Checks that nothing is lost or lands on the wrong assessment. It is not a benchmark.
/// </summary>
public class LoadTests
{
	private const int PhotosEach = 3;
	private const int PhotoBytes = 1024 * 1024;

	[Fact]
	public async Task EveryPhoneThatCanPair_SavesFieldsAndPhotosAtOnce_AndNothingIsLostOrMixedUp()
	{
		await using PhoneSession s = new PhoneSession();
		int phones = PairingManager.MaxPhones;
		List<(HttpClient Client, Guid AssessmentId, Guid PropertyId)> team = new();
		try
		{
			for (int i = 0; i < phones; i++)
			{
				PropertyRecord p = s.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = (200 + i).ToString(), StreetName = "Load Street", City = "Before" });
				AssessmentFile a = s.Store.CreateAssessment(p.PropertyID, applyDefaults: false);
				HttpClient client = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true }) { BaseAddress = s.Server.BaseAddress };
				team.Add((client, a.Assessment.AssessmentID, p.PropertyID));
				// Each pairing uses up the code, so the phones pair one after another, as they would at a briefing.
				HttpResponseMessage paired = await Send(client, HttpMethod.Post, "/api/pair", JsonContent.Create(new { token = s.Server.Pairing.Current.Token, name = "Inspector " + i }), TestContext.Current.CancellationToken);
				Assert.Equal(HttpStatusCode.OK, paired.StatusCode);
			}

			using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
			limit.CancelAfter(TimeSpan.FromMinutes(2));
			await Task.WhenAll(team.Select((phone, i) => Task.Run(async () =>
			{
				string changes = $"/api/assessments/{phone.AssessmentId}/changes";
				Assert.Equal(HttpStatusCode.OK, (await Send(phone.Client, HttpMethod.Post, changes, JsonContent.Create(new { changes = new[] { new { key = "Property.City", value = "Town " + i } } }), limit.Token)).StatusCode);
				for (int n = 0; n < PhotosEach; n++)
				{
					MultipartFormDataContent form = new MultipartFormDataContent();
					ByteArrayContent file = new ByteArrayContent(PhoneSession.Jpeg(PhotoBytes));
					file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
					form.Add(file, "photo", $"IMG_{i:00}{n}.JPG");
					form.Add(new StringContent($"Phone {i} photo {n}"), "description");
					HttpResponseMessage up = await Send(phone.Client, HttpMethod.Post, $"/api/assessments/{phone.AssessmentId}/photos", form, limit.Token);
					Assert.Equal(HttpStatusCode.OK, up.StatusCode);
				}
				Assert.Equal(HttpStatusCode.OK, (await Send(phone.Client, HttpMethod.Post, changes, JsonContent.Create(new { changes = new[] { new { key = "Property.YearOfConstruction", value = (1950 + i).ToString() } } }), limit.Token)).StatusCode);
			}, limit.Token)));

			for (int i = 0; i < phones; i++)
			{
				AssessmentFile saved = s.Store.LoadAssessment(team[i].AssessmentId);
				Assert.Equal("Town " + i, saved.Property.City);
				Assert.Equal(1950 + i, saved.Property.YearOfConstruction);
				List<AttachmentRecord> photos = saved.Attachments.Where(x => x.Active).OrderBy(x => x.Description).ToList();
				Assert.Equal(Enumerable.Range(0, PhotosEach).Select(n => $"Phone {i} photo {n}"), photos.Select(x => x.Description));
				Assert.All(photos, x => Assert.Equal(PhotoBytes, new FileInfo(s.Store.PhotoPath(x)).Length));
				Assert.Contains(s.Store.GetHistory(team[i].AssessmentId), h => h.Via == SaveVia.Phone);
			}
		}
		finally
		{
			foreach ((HttpClient client, _, _) in team)
			{
				client.Dispose();
			}
		}
	}

	private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, HttpContent content, CancellationToken ct)
	{
		HttpRequestMessage req = new HttpRequestMessage(method, path) { Content = content };
		req.Headers.Add(FieldServer.CsrfHeader, "1");
		return client.SendAsync(req, ct);
	}
}
