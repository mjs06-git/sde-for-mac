using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Sde.Field;

/// <summary>
/// The certificate authority behind the phone form's HTTPS mode, made on this Mac the first time HTTPS is turned on.
/// It can vouch only for private network addresses and this computer (a critical Name Constraints extension), so a phone
/// that trusts it is not exposed to a certificate for any public site if the key leaks. The key lives in one file that
/// only the Mac's user can read, never in a Keychain. Each time the server starts it mints a short-lived certificate for
/// the address it listens on (<see cref="MintLeaf"/>); phones install the authority once, as a profile (<see cref="MobileConfig"/>).
/// </summary>
public sealed class LocalCertificateAuthority : IDisposable
{
	/// <summary>The name phones show for the profile and in Certificate Trust Settings.</summary>
	public const string DisplayName = "SDE phone form";

	/// <summary>
	/// The one DNS name the authority may vouch for. It exists only so that no other DNS name is allowed: Apple's verifier
	/// ignores an empty excluded name, but rejects names outside a permitted list.
	/// </summary>
	internal const string PermittedDnsName = "sde-none.invalid";

	private static readonly (string Address, string Mask)[] PermittedRanges =
	{
		("10.0.0.0", "255.0.0.0"), ("172.16.0.0", "255.240.0.0"), ("192.168.0.0", "255.255.0.0"), ("127.0.0.0", "255.0.0.0"),
	};

	private readonly X509Certificate2 _ca;

	private LocalCertificateAuthority(X509Certificate2 ca, bool wasMade)
	{
		_ca = ca;
		WasMade = wasMade;
	}

	/// <summary>True when this authority was made just now (the first time, or because the file was lost or unreadable), so phones need its profile.</summary>
	public bool WasMade { get; }

	/// <summary>The authority's certificate, with its private key (callers use it for the public parts only).</summary>
	public X509Certificate2 Certificate => _ca;

	/// <summary>The certificate in DER form, as phones install it.</summary>
	public byte[] Der => _ca.RawData;

	/// <summary>The SHA-256 fingerprint as hex pairs separated by colons, for checking on the phone.</summary>
	public string Fingerprint => string.Join(':', SHA256.HashData(_ca.RawData).Select(b => b.ToString("X2")));

	/// <summary>
	/// Reads the authority in <paramref name="path"/> (certificate and private key as PEM). A missing, cut short or
	/// unreadable file makes a new authority and writes it, readable only by the current user.
	/// </summary>
	public static LocalCertificateAuthority LoadOrCreate(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				string pem = File.ReadAllText(path);
				using ECDsa key = ECDsa.Create();
				key.ImportFromPem(pem);
				using X509Certificate2 cert = X509Certificate2.CreateFromPem(pem);
				if (cert.NotAfter > DateTime.Now.AddDays(30))
				{
					using X509Certificate2 withKey = cert.CopyWithPrivateKey(key);
					return new LocalCertificateAuthority(X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx), null), wasMade: false);
				}
			}
		}
		catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
		{
			// Fall through: a new authority replaces the one that can't be read.
		}
		X509Certificate2 made = Create(out string text);
		try
		{
			Save(path, text);
		}
		catch
		{
			made.Dispose();
			throw;
		}
		return new LocalCertificateAuthority(made, wasMade: true);
	}

	/// <summary>A new authority, and the PEM text to keep in its file (certificate, then private key).</summary>
	private static X509Certificate2 Create(out string fileText)
	{
		using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		CertificateRequest request = new CertificateRequest("CN=" + DisplayName + ", O=SDE for Mac", key, HashAlgorithmName.SHA256);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
		request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
		request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
		request.CertificateExtensions.Add(NameConstraints());
		using X509Certificate2 selfSigned = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
		// The key is read out here: once the certificate has gone through a PKCS#12 file (which macOS needs before SslStream
		// accepts it) the key can no longer be exported.
		fileText = selfSigned.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem() + "\n";
		return X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pfx), null);
	}

	/// <summary>The critical Name Constraints extension (RFC 5280 4.2.1.10): permitted private and loopback ranges, and one dummy DNS name.</summary>
	internal static X509Extension NameConstraints()
	{
		AsnWriter w = new AsnWriter(AsnEncodingRules.DER);
		using (w.PushSequence())
		using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true))) // permittedSubtrees
		{
			foreach ((string address, string mask) in PermittedRanges)
			{
				using (w.PushSequence()) // GeneralSubtree
				{
					w.WriteOctetString(IPAddress.Parse(address).GetAddressBytes().Concat(IPAddress.Parse(mask).GetAddressBytes()).ToArray(), new Asn1Tag(TagClass.ContextSpecific, 7));
				}
			}
			using (w.PushSequence())
			{
				w.WriteCharacterString(UniversalTagNumber.IA5String, PermittedDnsName, new Asn1Tag(TagClass.ContextSpecific, 2));
			}
		}
		return new X509Extension(new Oid("2.5.29.30"), w.Encode(), critical: true);
	}

	private static void Save(string path, string text)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		string temp = path + ".tmp";
		FileStreamOptions options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
		if (!OperatingSystem.IsWindows())
		{
			// The key is never readable by anyone else, not even for an instant.
			options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
		}
		using (FileStream stream = new FileStream(temp, options))
		{
			stream.Write(Encoding.ASCII.GetBytes(text));
			stream.Flush(flushToDisk: true);
		}
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite); // in case an old temp file kept its mode
		}
		File.Move(temp, path, overwrite: true);
	}

	/// <summary>
	/// A certificate for the addresses the server listens on: IP address names only, valid for server authentication, signed
	/// by this authority, with the private key attached. Short-lived, so nothing about it is stored.
	/// </summary>
	public X509Certificate2 MintLeaf(IEnumerable<IPAddress> addresses, TimeSpan life)
	{
		List<IPAddress> list = addresses.ToList();
		using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		// Not the address: OpenSSL (Linux, Android) reads a host-name-shaped CN as a DNS name and checks it against the
		// authority's DNS limit, which would refuse it. Names with spaces aren't host names, so only the SAN is checked.
		CertificateRequest request = new CertificateRequest("CN=SDE phone form server", key, HashAlgorithmName.SHA256);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
		request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
		request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, true));
		SubjectAlternativeNameBuilder names = new SubjectAlternativeNameBuilder();
		foreach (IPAddress a in list)
		{
			names.AddIpAddress(a);
		}
		request.CertificateExtensions.Add(names.Build());
		request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(_ca, true, false));
		byte[] serial = RandomNumberGenerator.GetBytes(16);
		serial[0] &= 0x7F;
		using X509Certificate2 signed = request.Create(_ca, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.Add(life), serial);
		using X509Certificate2 withKey = signed.CopyWithPrivateKey(key);
		// macOS: SslStream wants a key that came through a PKCS#12 file.
		return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pfx), null);
	}

	/// <summary>
	/// The Apple configuration profile that installs this authority: one <c>com.apple.security.root</c> payload. The
	/// identifiers come from the certificate, so installing it again replaces the earlier copy.
	/// </summary>
	public string MobileConfig()
	{
		byte[] hash = SHA256.HashData(_ca.RawData);
		string profileId = new Guid(hash.AsSpan(0, 16)).ToString().ToUpperInvariant();
		string payloadId = new Guid(hash.AsSpan(16, 16)).ToString().ToUpperInvariant();
		string data = Convert.ToBase64String(_ca.RawData, Base64FormattingOptions.InsertLineBreaks).Replace("\r\n", "\n");
		return $"""
			<?xml version="1.0" encoding="UTF-8"?>
			<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
			<plist version="1.0">
			<dict>
				<key>PayloadType</key><string>Configuration</string>
				<key>PayloadVersion</key><integer>1</integer>
				<key>PayloadIdentifier</key><string>com.sde.phoneform.ca</string>
				<key>PayloadUUID</key><string>{profileId}</string>
				<key>PayloadDisplayName</key><string>{DisplayName}</string>
				<key>PayloadContent</key>
				<array>
					<dict>
						<key>PayloadType</key><string>com.apple.security.root</string>
						<key>PayloadVersion</key><integer>1</integer>
						<key>PayloadIdentifier</key><string>com.sde.phoneform.ca.root</string>
						<key>PayloadUUID</key><string>{payloadId}</string>
						<key>PayloadDisplayName</key><string>{DisplayName}</string>
						<key>PayloadContent</key>
						<data>
			{data}
						</data>
					</dict>
				</array>
			</dict>
			</plist>
			""";
	}

	public void Dispose() => _ca.Dispose();
}
