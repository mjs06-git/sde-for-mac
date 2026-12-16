using System.Formats.Asn1;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Sde.Field;

namespace Sde.Field.Tests;

/// <summary>HTTPS mode: the certificate authority, the certificates it signs, the server over TLS and the profile download listener.</summary>
public sealed class HttpsTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "sde-https-" + Guid.NewGuid().ToString("N")[..8]);

	public void Dispose()
	{
		if (Directory.Exists(_folder))
		{
			Directory.Delete(_folder, recursive: true);
		}
	}

	private string CaPath => Path.Combine(_folder, "ca.pem");

	/// <summary>Whether a certificate chains to <paramref name="ca"/> alone (the machine's own roots play no part).</summary>
	private static bool Chains(X509Certificate2 leaf, X509Certificate2 ca)
	{
		using X509Chain chain = new X509Chain();
		chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
		chain.ChainPolicy.CustomTrustStore.Add(ca);
		chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
		return chain.Build(leaf);
	}

	/// <summary>A certificate signed by the authority for one DNS name, which MintLeaf never does.</summary>
	private static X509Certificate2 SignForDnsName(LocalCertificateAuthority ca, string name)
	{
		using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		CertificateRequest request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
		request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, true));
		SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
		san.AddDnsName(name);
		request.CertificateExtensions.Add(san.Build());
		return request.Create(ca.Certificate, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(5), RandomNumberGenerator.GetBytes(16));
	}

	[Fact]
	public void Authority_HasTheSpecifiedExtensions()
	{
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		Assert.True(ca.WasMade);
		X509BasicConstraintsExtension basic = ca.Certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single();
		Assert.True(basic.Critical);
		Assert.True(basic.CertificateAuthority);
		Assert.True(basic.HasPathLengthConstraint);
		Assert.Equal(0, basic.PathLengthConstraint);
		X509KeyUsageExtension usage = ca.Certificate.Extensions.OfType<X509KeyUsageExtension>().Single();
		Assert.True(usage.Critical);
		Assert.Equal(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, usage.KeyUsages);

		X509Extension constraints = ca.Certificate.Extensions["2.5.29.30"];
		Assert.NotNull(constraints);
		Assert.True(constraints.Critical);
		AsnReader reader = new AsnReader(constraints.RawData, AsnEncodingRules.DER).ReadSequence();
		AsnReader permitted = reader.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true));
		Assert.False(reader.HasData); // nothing is excluded: the dummy permitted DNS name keeps other DNS names out
		List<string> ranges = new();
		string dns = null;
		while (permitted.HasData)
		{
			AsnReader subtree = permitted.ReadSequence();
			if (subtree.PeekTag().TagValue == 7)
			{
				byte[] b = subtree.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 7));
				ranges.Add(new IPAddress(b[..4]) + "/" + new IPAddress(b[4..]));
			}
			else
			{
				dns = subtree.ReadCharacterString(UniversalTagNumber.IA5String, new Asn1Tag(TagClass.ContextSpecific, 2));
			}
		}
		Assert.Equal(new[] { "10.0.0.0/255.0.0.0", "172.16.0.0/255.240.0.0", "192.168.0.0/255.255.0.0", "127.0.0.0/255.0.0.0" }, ranges);
		Assert.Equal("sde-none.invalid", dns);
	}

	[Fact]
	public void Leaf_ForAPrivateAddress_Chains_AndOtherNamesDoNot()
	{
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		using X509Certificate2 root = new X509Certificate2(ca.Der);
		using X509Certificate2 lan = ca.MintLeaf(new[] { IPAddress.Parse("192.168.1.20"), IPAddress.Loopback }, TimeSpan.FromDays(2));
		Assert.True(Chains(lan, root));
		Assert.True(lan.HasPrivateKey);
		Assert.True(lan.NotAfter - lan.NotBefore < TimeSpan.FromDays(3));

		// Whether .NET's own chain building enforces Name Constraints (it does on macOS, which this project ships on).
		foreach (string outside in new[] { "8.8.8.8", "172.32.0.5", "11.0.0.1" })
		{
			using X509Certificate2 bad = ca.MintLeaf(new[] { IPAddress.Parse(outside) }, TimeSpan.FromHours(5));
			Assert.False(Chains(bad, root), outside + " should not chain");
		}
		foreach (string name in new[] { "example.com", "localhost" })
		{
			using X509Certificate2 bad = SignForDnsName(ca, name);
			Assert.False(Chains(bad, root), name + " should not chain");
		}
		foreach (string inside in new[] { "10.1.2.3", "172.16.0.9", "172.31.255.1", "127.0.0.1" })
		{
			using X509Certificate2 ok = ca.MintLeaf(new[] { IPAddress.Parse(inside) }, TimeSpan.FromHours(5));
			Assert.True(Chains(ok, root), inside + " should chain");
		}
	}

	[Fact]
	public void AuthorityFile_IsPrivate_IsReused_AndReplacedWhenUnreadable()
	{
		string fingerprint;
		using (LocalCertificateAuthority first = LocalCertificateAuthority.LoadOrCreate(CaPath))
		{
			fingerprint = first.Fingerprint;
			Assert.Matches(@"^([0-9A-F]{2}:){31}[0-9A-F]{2}$", fingerprint);
			Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CaPath));
			Assert.Contains("PRIVATE KEY", File.ReadAllText(CaPath));
			Assert.DoesNotContain("PRIVATE KEY", first.MobileConfig());
		}
		using (LocalCertificateAuthority again = LocalCertificateAuthority.LoadOrCreate(CaPath))
		{
			Assert.False(again.WasMade);
			Assert.Equal(fingerprint, again.Fingerprint);
			using X509Certificate2 leaf = again.MintLeaf(new[] { IPAddress.Loopback }, TimeSpan.FromHours(5));
			Assert.True(Chains(leaf, again.Certificate));
		}
		File.WriteAllText(CaPath, "not a certificate");
		using LocalCertificateAuthority replaced = LocalCertificateAuthority.LoadOrCreate(CaPath);
		Assert.True(replaced.WasMade);
		Assert.NotEqual(fingerprint, replaced.Fingerprint);
		Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CaPath));
	}

	[Fact]
	public void MobileConfig_IsOneRootPayload_AndIsStable()
	{
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		string config = ca.MobileConfig();
		Assert.Equal(config, ca.MobileConfig());
		System.Xml.Linq.XDocument plist = System.Xml.Linq.XDocument.Parse(config, System.Xml.Linq.LoadOptions.None);
		Assert.Single(plist.Descendants("string"), e => e.Value == "com.apple.security.root");
		Assert.Equal(ca.Der, Convert.FromBase64String(plist.Descendants("data").Single().Value.Trim()));
	}

	/// <summary>An HttpClient that trusts the authority and nothing else.</summary>
	private static HttpClient ClientTrusting(LocalCertificateAuthority ca, Uri baseAddress, CookieContainer cookies)
	{
		HttpClientHandler handler = new HttpClientHandler
		{
			CookieContainer = cookies,
			ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert != null && Chains(cert, ca.Certificate),
		};
		return new HttpClient(handler) { BaseAddress = baseAddress };
	}

	[Fact]
	public async Task Server_InHttpsMode_AnswersOverTls_WithASecureCookie_AndTheProfileListenerServesThreePaths()
	{
		using TempDatabase db = new TempDatabase();
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		await using FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		await server.StartAsync(new FieldServerOptions
		{
			BindAddress = IPAddress.Loopback,
			Https = true,
			Authority = ca,
			TempFolder = Path.Combine(db.Folder, "phone-temp"),
		});
		Assert.Equal("https", server.BaseAddress.Scheme);
		Assert.StartsWith("https://127.0.0.1:", server.PairingUrl);
		Assert.Equal("http", server.ProfileAddress.Scheme);
		Assert.NotEqual(server.BaseAddress.Port, server.ProfileAddress.Port);

		CookieContainer cookies = new CookieContainer();
		using HttpClient https = ClientTrusting(ca, server.BaseAddress, cookies);
		Assert.Equal(HttpStatusCode.OK, (await https.GetAsync("/pair", TestContext.Current.CancellationToken)).StatusCode);
		HttpRequestMessage pair = new HttpRequestMessage(HttpMethod.Post, "/api/pair")
		{
			Content = JsonContent.Create(new { token = server.Pairing.Current.Token, name = "Test Inspector" }),
		};
		pair.Headers.Add(FieldServer.CsrfHeader, "1");
		HttpResponseMessage paired = await https.SendAsync(pair, TestContext.Current.CancellationToken);
		Assert.Equal(HttpStatusCode.OK, paired.StatusCode);
		string setCookie = Assert.Single(paired.Headers.GetValues("Set-Cookie"));
		Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
		Assert.Equal(HttpStatusCode.OK, (await https.GetAsync("/api/session", TestContext.Current.CancellationToken)).StatusCode);

		// A client that trusts nothing is refused by TLS itself.
		using HttpClient untrusting = new HttpClient { BaseAddress = server.BaseAddress };
		await Assert.ThrowsAsync<HttpRequestException>(() => untrusting.GetAsync("/pair", TestContext.Current.CancellationToken));

		// The profile listener: three paths, and nothing else.
		using HttpClient profile = new HttpClient { BaseAddress = server.ProfileAddress };
		HttpResponseMessage page = await profile.GetAsync("/", TestContext.Current.CancellationToken);
		Assert.Equal(HttpStatusCode.OK, page.StatusCode);
		string html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
		Assert.Contains(ca.Fingerprint, html);
		Assert.Contains("/sde-ca.mobileconfig", html);
		Assert.DoesNotContain("PRIVATE KEY", html);

		HttpResponseMessage config = await profile.GetAsync("/sde-ca.mobileconfig", TestContext.Current.CancellationToken);
		Assert.Equal("application/x-apple-aspen-config", config.Content.Headers.ContentType.MediaType);
		Assert.Equal(ca.MobileConfig(), await config.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
		HttpResponseMessage cer = await profile.GetAsync("/sde-ca.cer", TestContext.Current.CancellationToken);
		Assert.Equal("application/x-x509-ca-cert", cer.Content.Headers.ContentType.MediaType);
		Assert.Equal(ca.Der, await cer.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));

		foreach (string path in new[] { "/api/session", "/api/pair", "/pair?t=" + server.Pairing.Current.Token, "/app.js", "/sde-ca.pem", "/sde-ca.mobileconfig/", "/SDE-CA.CER", "/ca.key" })
		{
			Assert.Equal(HttpStatusCode.NotFound, (await profile.GetAsync(path, TestContext.Current.CancellationToken)).StatusCode);
		}
		Assert.Equal(HttpStatusCode.NotFound, (await profile.PostAsync("/sde-ca.cer", new StringContent(""), TestContext.Current.CancellationToken)).StatusCode);
		// Another host name is refused here as on the main listener.
		HttpRequestMessage wrongHost = new HttpRequestMessage(HttpMethod.Get, "/sde-ca.cer");
		wrongHost.Headers.Host = "evil.example";
		Assert.Equal(HttpStatusCode.BadRequest, (await profile.SendAsync(wrongHost, TestContext.Current.CancellationToken)).StatusCode);
	}

	[Fact]
	public async Task Server_InHttpMode_IsUnchanged_AndHttpsNeedsAnAuthority()
	{
		using TempDatabase db = new TempDatabase();
		await using FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		await Assert.ThrowsAsync<ArgumentException>(() => server.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, Https = true }));
		await server.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, TempFolder = Path.Combine(db.Folder, "phone-temp") });
		Assert.Equal("http", server.BaseAddress.Scheme);
		Assert.Null(server.ProfileAddress);
		using HttpClient client = new HttpClient { BaseAddress = server.BaseAddress };
		HttpResponseMessage cer = await client.GetAsync("/sde-ca.cer", TestContext.Current.CancellationToken);
		Assert.Equal(HttpStatusCode.Unauthorized, cer.StatusCode); // an unpaired phone gets nothing but the page
	}

	[Fact]
	public async Task FailedProfileBindReleasesTheLeafAndPorts_AndRestartOwnsANewLeaf()
	{
		using TempDatabase db = new TempDatabase();
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		using TcpListener occupied = new TcpListener(IPAddress.Loopback, 0);
		occupied.Start();
		int profilePort = ((IPEndPoint)occupied.LocalEndpoint).Port;
		int mainPort = NetworkAccess.FreePort(IPAddress.Loopback);
		FieldServerOptions options = new FieldServerOptions
		{
			BindAddress = IPAddress.Loopback.MapToIPv6(),
			Https = true,
			Authority = ca,
			Port = mainPort,
			ProfilePort = profilePort,
			TempFolder = Path.Combine(db.Folder, "phone-temp"),
		};
		await using FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		X509Certificate2 leaf = null;
		X509Certificate2 Mint(LocalCertificateAuthority authority, IEnumerable<IPAddress> names, TimeSpan life)
		{
			Assert.Equal(IPAddress.Loopback, Assert.Single(names));
			leaf = authority.MintLeaf(names, life);
			return leaf;
		}

		await Assert.ThrowsAsync<IOException>(() => server.StartAsync(options, Mint));
		Assert.NotNull(leaf);
		Assert.Equal(IntPtr.Zero, leaf.Handle);
		Assert.False(server.IsRunning);
		Assert.Null(server.BaseAddress);
		Assert.Null(server.ProfileAddress);

		occupied.Stop();
		await server.StartAsync(options, Mint);
		Assert.NotEqual(IntPtr.Zero, leaf.Handle);
		Assert.Equal("127.0.0.1", server.BaseAddress.Host);
		Assert.Equal(mainPort, server.BaseAddress.Port);
		Assert.Equal(profilePort, server.ProfileAddress.Port);
		using HttpClient https = ClientTrusting(ca, server.BaseAddress, new CookieContainer());
		using HttpResponseMessage response = await https.GetAsync("/pair", TestContext.Current.CancellationToken);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);

		await server.StopAsync();
		Assert.Equal(IntPtr.Zero, leaf.Handle);
		Assert.False(server.IsRunning);
		Assert.Null(server.BaseAddress);
		Assert.Null(server.ProfileAddress);
		Assert.True(ca.Certificate.HasPrivateKey);  // the authority belongs to the caller
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task NativeIpv6LoopbackIsRejectedBeforeStarting(bool https)
	{
		using TempDatabase db = new TempDatabase();
		using LocalCertificateAuthority ca = https ? LocalCertificateAuthority.LoadOrCreate(CaPath) : null;
		await using FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => server.StartAsync(new FieldServerOptions
		{
			BindAddress = IPAddress.IPv6Loopback,
			Https = https,
			Authority = ca,
		}));
		Assert.Contains("IPv4", ex.Message);
		Assert.False(server.IsRunning);
		Assert.Null(server.BaseAddress);
		Assert.Null(server.ProfileAddress);
	}

	[Fact]
	public async Task PreferredPort_TakenAfterProbe_RetriesWithANewListener()
	{
		using TempDatabase db = new TempDatabase();
		using LocalCertificateAuthority ca = LocalCertificateAuthority.LoadOrCreate(CaPath);
		int wanted = NetworkAccess.FreePort(IPAddress.Loopback);
		using TcpListener competing = new TcpListener(IPAddress.Loopback, wanted);
		await using FieldServer server = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		X509Certificate2 first = null;
		await server.StartAsync(new FieldServerOptions
		{
			BindAddress = IPAddress.Loopback,
			PreferredPort = wanted,
			Https = true,
			Authority = ca,
		}, (authority, names, life) =>
		{
			// Certificate creation occurs after port selection but before Kestrel binds.
			if (first == null)
			{
				competing.Start();
				first = authority.MintLeaf(names, life);
				return first;
			}
			Assert.Equal(IntPtr.Zero, first.Handle);
			return authority.MintLeaf(names, life);
		});

		Assert.NotEqual(wanted, server.BaseAddress.Port);
		Assert.NotEqual(wanted, server.ProfileAddress.Port);
		using HttpClient client = ClientTrusting(ca, server.BaseAddress, new CookieContainer());
		using HttpResponseMessage response = await client.GetAsync("/pair", TestContext.Current.CancellationToken);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	[Fact]
	public async Task PreferredPort_IsUsedWhenFree_AndAFreeOneWhenTaken()
	{
		using TempDatabase db = new TempDatabase();
		int wanted = NetworkAccess.FreePort(IPAddress.Loopback);
		await using FieldServer first = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		await first.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, PreferredPort = wanted, TempFolder = Path.Combine(db.Folder, "t1") });
		Assert.Equal(wanted, first.BaseAddress.Port);
		await using FieldServer second = new FieldServer(() => db.Store, new DirectFieldWriter(() => db.Store));
		await second.StartAsync(new FieldServerOptions { BindAddress = IPAddress.Loopback, PreferredPort = wanted, TempFolder = Path.Combine(db.Folder, "t2") });
		Assert.NotEqual(wanted, second.BaseAddress.Port);
	}
}
