using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Sde.App.Services;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Field;

namespace Sde.App.Tests;

/// <summary>The phone form's card on the Settings page, and phone changes reaching the Mac's editor.</summary>
public class PhoneFormUiTests
{
	[AvaloniaFact]
	public async Task PhoneForm_StartsWithQrAndPin_ListsPhones_AndEveryInputIsNamed()
	{
		using UiSession ui = new UiSession(height: 1600);
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		ui.Main.ShowCommand.Execute(ViewModels.Page.Settings);
		ui.Main.Settings.Show(ViewModels.SettingsCategory.PhoneForm);
		ui.Pump();
		Assert.False(phone.IsRunning);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		await phone.StartCommand.ExecuteAsync(null);
		ui.Pump();
		try
		{
			Assert.True(phone.IsRunning);
			Assert.StartsWith("http://127.0.0.1:", phone.Address);
			Assert.NotNull(phone.QrCode);
			Assert.Matches(@"^\d{3} \d{3}$", phone.Pin);
			Assert.Contains("Stops by itself in 11 h", phone.TimeLeft);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

			PairResult paired = phone.Server.Pairing.PairWithToken(phone.Server.Pairing.Current.Token, "Test Inspector", "127.0.0.1");
			Assert.Equal(PairOutcome.Paired, paired.Outcome);
			ui.Pump();
			PairedPhoneViewModel listed = Assert.Single(phone.Phones);
			Assert.Equal("Revoke Test Inspector", listed.RevokeLabel);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

			listed.RevokeCommand.Execute(null);
			ui.Pump();
			Assert.Empty(phone.Phones);
			Assert.Null(phone.Server.Pairing.FindSession(paired.SessionToken));
		}
		finally
		{
			await phone.StopCommand.ExecuteAsync(null);
			ui.Pump();
		}
		Assert.False(phone.IsRunning);
		Assert.Null(phone.QrCode);
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task PhoneForm_InHttpsMode_ShowsTheProfileAndFingerprint_AndRemembersItsPort(bool dark)
	{
		using UiSession ui = new UiSession(dark ? Avalonia.Styling.ThemeVariant.Dark : null, height: 1600);
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		ui.Main.ShowCommand.Execute(ViewModels.Page.Settings);
		ui.Main.Settings.Show(ViewModels.SettingsCategory.PhoneForm);
		Assert.False(phone.UseHttps);
		phone.UseHttps = true;
		ui.Pump();
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		await phone.StartCommand.ExecuteAsync(null);
		ui.Pump();
		try
		{
			Assert.StartsWith("https://127.0.0.1:", phone.Address);
			Assert.StartsWith("http://127.0.0.1:", phone.ProfileAddress);
			Assert.NotNull(phone.ProfileQrCode);
			Assert.Matches(@"^([0-9A-F]{2}:){31}[0-9A-F]{2}$", phone.Fingerprint);
			Assert.True(phone.HasCertificateNotice); // the first start made the certificate
			Assert.True(File.Exists(phone.AuthorityPath));
			Assert.Equal(new Uri(phone.Address).Port, ui.Services.Settings.PhonePort);
			Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		}
		finally
		{
			await phone.StopCommand.ExecuteAsync(null);
			ui.Pump();
		}
		Assert.Null(phone.ProfileQrCode);
		Assert.Null(phone.Fingerprint);

		// The next start uses the same certificate authority and, with the port free, the same port.
		int port = ui.Services.Settings.PhonePort;
		await phone.StartCommand.ExecuteAsync(null);
		try
		{
			Assert.False(phone.HasCertificateNotice);
			Assert.Equal(port, new Uri(phone.Address).Port);
		}
		finally
		{
			await phone.StopCommand.ExecuteAsync(null);
		}
	}

	[AvaloniaFact]
	public async Task DatabaseSwitchDuringStart_CancelsTheOldListenerBeforePairing()
	{
		using UiSession ui = new UiSession();
		PhoneFormService phone = ui.Services.PhoneForm;
		TaskCompletionSource entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using ManualResetEventSlim release = new ManualResetEventSlim();
		phone.Options = new FieldServerOptions
		{
			BindAddress = IPAddress.Loopback,
			Clock = () =>
			{
				entered.TrySetResult();
				if (!release.Wait(TimeSpan.FromSeconds(15)))
				{
					throw new TimeoutException("The startup gate didn't open.");
				}
				return DateTime.UtcNow;
			},
		};
		Task starting = phone.StartAsync();
		FieldServer old = phone.Server;
		try
		{
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
			Assert.True(phone.IsStarting);
			Assert.True(ui.Services.Open(Path.Combine(ui.Folder, "next.sqlite")));
		}
		finally
		{
			release.Set();
			await starting;
		}

		ui.Pump();
		Assert.Empty(ui.Services.Errors.Shown);
		Assert.False(old.IsRunning);
		Assert.False(phone.IsRunning);
		Assert.False(phone.IsStarting);
		Assert.Null(phone.Address);
		Assert.Null(phone.Pin);
		Assert.Contains("Another database was opened", phone.LastStopped);
		await phone.StartAsync();
		try
		{
			Assert.True(phone.IsRunning);
			Assert.NotSame(old, phone.Server);
			Assert.False(old.IsRunning);
		}
		finally
		{
			await phone.StopAsync();
			await ui.Services.OpeningBackup;
		}
	}

	[AvaloniaFact]
	public async Task HttpsStart_ReleasesTheSigningKeyOnFailedBindAndWhileRunning()
	{
		using UiSession ui = new UiSession();
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.UseHttps = true;
		LocalCertificateAuthority loaded = null;
		phone.LoadAuthority = path => loaded = LocalCertificateAuthority.LoadOrCreate(path);
		using TcpListener occupied = new TcpListener(IPAddress.Loopback, 0);
		occupied.Start();
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback, Port = ((IPEndPoint)occupied.LocalEndpoint).Port };
		await phone.StartAsync();
		Assert.Single(ui.Services.Errors.Shown);
		Assert.False(phone.Server.IsRunning);
		Assert.Null(phone.Address);
		Assert.Equal(IntPtr.Zero, loaded.Certificate.Handle);

		occupied.Stop();
		loaded = null;
		await phone.StartAsync();
		try
		{
			Assert.True(phone.IsRunning);
			Assert.Equal(IntPtr.Zero, loaded.Certificate.Handle);
			using HttpClient client = new HttpClient { BaseAddress = phone.Server.ProfileAddress };
			byte[] profile = await client.GetByteArrayAsync("/sde-ca.cer", TestContext.Current.CancellationToken);
			Assert.NotEmpty(profile);
		}
		finally
		{
			await phone.StopAsync();
		}
		Assert.Equal(IntPtr.Zero, loaded.Certificate.Handle);
	}

	[AvaloniaFact]
	public async Task OpeningAnotherDatabase_StopsThePhoneForm_AndEndsEverySession()
	{
		using UiSession ui = new UiSession();
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		await phone.StartCommand.ExecuteAsync(null);
		PairResult paired = phone.Server.Pairing.PairWithToken(phone.Server.Pairing.Current.Token, "Test Inspector", "127.0.0.1");
		Assert.Equal(PairOutcome.Paired, paired.Outcome);

		ui.Services.Open(Path.Combine(ui.Folder, "another.sqlite"));
		for (int i = 0; i < 100 && phone.IsRunning; i++)
		{
			await Task.Delay(20, TestContext.Current.CancellationToken);
			ui.Pump();
		}

		Assert.False(phone.Server.IsRunning);
		Assert.False(phone.IsRunning);
		Assert.Contains("Another database was opened", phone.LastStopped);
	}

	[AvaloniaFact]
	public async Task CommittedPhoto_SurvivesFailedEditorAndListRefreshAndRetry()
	{
		using UiSession ui = new UiSession();
		AssessmentFile file = SampleCases.RanchFlood(ui.Store);
		Guid id = file.Assessment.AssessmentID;
		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		await phone.StartAsync();
		FailingEditor editor = new FailingEditor(id);
		int notifications = 0;
		void FailRefresh()
		{
			notifications++;
			throw new InvalidOperationException("List refresh failed");
		}
		ui.Services.Writes.Attach(editor);
		ui.Services.DataChanged += FailRefresh;
		try
		{
			using HttpClient client = new HttpClient { BaseAddress = phone.Server.BaseAddress };
			client.DefaultRequestHeaders.Add(FieldServer.CsrfHeader, "1");
			CancellationToken token = TestContext.Current.CancellationToken;
			using HttpResponseMessage pairing = await client.PostAsJsonAsync("/api/pair",
				new { token = phone.Server.Pairing.Current.Token, name = "Test Inspector" }, token);
			Assert.Equal(HttpStatusCode.OK, pairing.StatusCode);
			byte[] jpeg = FieldPhotos.Jpeg(SKColors.SteelBlue);
			for (int attempt = 0; attempt < 2; attempt++)
			{
				using MultipartFormDataContent upload = new MultipartFormDataContent();
				upload.Add(new ByteArrayContent(jpeg), "photo", "front.jpg");
				upload.Add(new StringContent("test-photo-retry"), "uploadId");
				using HttpResponseMessage response = await client.PostAsync($"/api/assessments/{id}/photos", upload, token);
				Assert.Equal(HttpStatusCode.OK, response.StatusCode);
				AttachmentRecord photo = Assert.Single(ui.Store.LoadAssessment(id).Attachments);
				Assert.Equal(jpeg, await File.ReadAllBytesAsync(ui.Store.PhotoPath(photo), token));
			}
			Assert.Equal(1, editor.Refreshes);
			Assert.Equal(1, notifications);
		}
		finally
		{
			ui.Services.DataChanged -= FailRefresh;
			ui.Services.Writes.Attach(ui.Main);
			await phone.StopAsync();
		}
	}

	private sealed class FailingEditor(Guid id) : IEditorHost
	{
		public Guid? OpenAssessmentId => id;
		public Guid? OpenPropertyId => null;
		public int Refreshes { get; private set; }
		public void FlushEditor() { }

		public void ReloadEditor()
		{
			Refreshes++;
			throw new InvalidOperationException("Editor refresh failed");
		}
	}

	[AvaloniaFact]
	public async Task PhoneChange_GoesThroughTheCoordinator_IntoTheOpenEditor()
	{
		using UiSession ui = new UiSession();
		PropertyRecord p = ui.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "7", StreetName = "Sample Lane", City = "Testville" });
		AssessmentFile f = ui.Store.CreateAssessment(p.PropertyID, applyDefaults: false);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();

		PhoneFormService phone = ui.Services.PhoneForm;
		phone.Options = new FieldServerOptions { BindAddress = IPAddress.Loopback };
		await phone.StartCommand.ExecuteAsync(null);
		try
		{
			CookieContainer cookies = new CookieContainer();
			using HttpClient client = new HttpClient(new HttpClientHandler { CookieContainer = cookies }) { BaseAddress = phone.Server.BaseAddress };
			HttpRequestMessage pair = new HttpRequestMessage(HttpMethod.Post, "/api/pair")
			{
				Content = JsonContent.Create(new { token = phone.Server.Pairing.Current.Token, name = "Test Inspector" }),
			};
			pair.Headers.Add(FieldServer.CsrfHeader, "1");
			Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(pair, TestContext.Current.CancellationToken)).StatusCode);

			HttpRequestMessage change = new HttpRequestMessage(HttpMethod.Post, $"/api/assessments/{f.Assessment.AssessmentID}/changes")
			{
				Content = JsonContent.Create(new { changes = new[] { new { key = "Property.City", value = "Elsewhere" } } }),
			};
			change.Headers.Add(FieldServer.CsrfHeader, "1");
			HttpResponseMessage res = await client.SendAsync(change, TestContext.Current.CancellationToken);
			Assert.Equal(HttpStatusCode.OK, res.StatusCode);
			ui.Pump();

			Assert.Equal("Elsewhere", ui.Main.Editor.Property.City);
			EditHistoryRecord h = ui.Store.GetHistory(f.Assessment.AssessmentID).First(x => x.Field == "Property.City");
			Assert.Equal(SaveVia.Phone, h.Via);
			Assert.Equal("Test Inspector", h.ChangedBy);
		}
		finally
		{
			await phone.StopCommand.ExecuteAsync(null);
		}
	}
}
