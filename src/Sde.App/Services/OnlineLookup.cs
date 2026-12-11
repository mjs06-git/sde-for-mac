using System.Globalization;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop.Online;

namespace Sde.App.Services;

/// <summary>Where a suggested value came from.</summary>
public enum OnlineSource
{
	CensusGeocoder,
	FemaNfhl,
	NoaaVdatum,
}

/// <summary>A suggested value and the service that gave it.</summary>
public sealed record OnlineProposal(ProposedValue Value, OnlineSource Source);

/// <summary>What the online look-up found for one structure. Nothing here has been saved.</summary>
/// <param name="Proposals">Suggested values, coordinates first.</param>
/// <param name="Note">Why something wasn't found (no address match, no mapped flood zone), or null.</param>
/// <param name="RetrievedOn">When the services were asked (UTC).</param>
/// <param name="Review">A tie or non-exact address match held back for the person to accept or skip, or null.</param>
public sealed record OnlineLookupResult(IReadOnlyList<OnlineProposal> Proposals, string Note, DateTime RetrievedOn, GeocodeReview Review = null);

/// <summary>A geocoder match that isn't exact: the address that was sent, what Census matched, and the coordinates it would fill.</summary>
public sealed record GeocodeReview(string InputAddress, GeocodeMatch Match, IReadOnlyList<OnlineProposal> Proposals);

/// <summary>
/// The online auto-fill for a structure: when it has an address but no coordinates, the Census geocoder first, then
/// FEMA's National Flood Hazard Layer at the coordinates. Used by the editor's "Look up online" and by the bulk look-up
/// on Structures. Failures throw <see cref="OnlineServiceException"/> with a plain-English message. Made with a store,
/// every answer from the flood map is kept as the structure's stored flood lookup, whether or not its values are then
/// applied, so the Review checks can compare with it later without going online.
/// </summary>
public sealed class OnlineLookup
{
	private readonly HttpClient _http;
	private readonly ReferenceData _reference;
	private readonly SdeStore _store;

	public OnlineLookup(HttpClient http, ReferenceData reference)
	{
		_http = http;
		_reference = reference;
	}

	/// <summary>A look-up that keeps each flood map answer in <paramref name="store"/> (see <see cref="SdeStore.SaveFloodLookup"/>).</summary>
	public OnlineLookup(HttpClient http, SdeStore store) : this(http, store.Reference)
	{
		_store = store;
	}

	/// <summary>How long to wait for each answer.</summary>
	public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(20);

	public async Task<OnlineLookupResult> LookupAsync(PropertyRecord property, CancellationToken ct)
	{
		List<OnlineProposal> proposals = new List<OnlineProposal>();
		DateTime asked = DateTime.UtcNow;
		double? latitude = property.Latitude is decimal la ? (double)la : null;
		double? longitude = property.Longitude is decimal lo ? (double)lo : null;
		if (latitude == null || longitude == null)
		{
			string address = OneLineAddress(property, _reference);
			if (address == null)
			{
				return new OnlineLookupResult(proposals, "Enter the structure's street address (or its latitude and longitude) first.", asked);
			}
			CensusGeocoder geocoder = new CensusGeocoder(_http) { Timeout = Timeout };
			GeocodeMatch match = await geocoder.GeocodeAsync(address, ct).ConfigureAwait(false);
			if (match == null)
			{
				return new OnlineLookupResult(proposals, $"The Census geocoder didn't find \"{address}\". Check the address, or enter the latitude and longitude.", asked);
			}
			if (!match.IsExact)
			{
				// Held for review: flood data at a guessed location would be misleading, so it waits until the match is accepted.
				GeocodeReview review = new GeocodeReview(address, match, FloodInfoMapper.Propose(match).Select(p => new OnlineProposal(p, OnlineSource.CensusGeocoder)).ToList());
				return new OnlineLookupResult(proposals, "The Census geocoder's match for this address isn't exact. Accept or skip it below; flood data is looked up once the coordinates are saved.", asked, review);
			}
			proposals.AddRange(FloodInfoMapper.Propose(match).Select(p => new OnlineProposal(p, OnlineSource.CensusGeocoder)));
			latitude = match.Latitude;
			longitude = match.Longitude;
		}
		NfhlClient nfhl = new NfhlClient(_http) { Timeout = Timeout };
		FloodInfo flood = await nfhl.LookupAsync(latitude.Value, longitude.Value, ct).ConfigureAwait(false);
		if (flood == null)
		{
			return new OnlineLookupResult(proposals, "FEMA's flood map has no flood zone mapped at this location.", asked);
		}
		_store?.SaveFloodLookup(Stored(property.PropertyID, flood, latitude.Value, longitude.Value));
		proposals.AddRange(FloodInfoMapper.Propose(flood, _reference).Select(p => new OnlineProposal(p, OnlineSource.FemaNfhl)));
		return new OnlineLookupResult(proposals, null, flood.RetrievedOn);
	}

	/// <summary>A flood map answer as a stored flood lookup, made at this latitude and longitude.</summary>
	public static FloodLookupRecord Stored(Guid propertyId, FloodInfo flood, double latitude, double longitude) => new FloodLookupRecord
	{
		PropertyID = propertyId,
		Zone = flood.Zone,
		ZoneSubtype = flood.ZoneSubtype,
		InFloodway = flood.InFloodway,
		Bfe = flood.Bfe,
		BfeDatum = flood.BfeDatum,
		FirmPanel = flood.PanelNumber,
		PanelSuffix = flood.PanelSuffix,
		PanelEffectiveDate = flood.PanelEffectiveDate,
		CommunityId = flood.CommunityId,
		CommunityName = flood.CommunityName,
		Source = FloodLookupRecord.NfhlSource,
		Latitude = latitude,
		Longitude = longitude,
		RetrievedOn = flood.RetrievedOn,
	};

	/// <summary>"123 River Street, Exampleville, OH 43702", or null when there is no street name to search for.</summary>
	public static string OneLineAddress(PropertyRecord p, ReferenceData reference)
	{
		string street = string.Join(" ", new[] { p.StreetNumber, p.StreetName, reference.LookupName(p.StreetSuffixID) }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));
		if (string.IsNullOrWhiteSpace(p.StreetName))
		{
			return null;
		}
		string state = reference.States.FirstOrDefault(s => s.StateID == p.StateID)?.StateAbb;
		string place = string.Join(" ", new[] { state, p.ZipCode }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));
		return string.Join(", ", new[] { street, p.City?.Trim(), place }.Where(s => !string.IsNullOrWhiteSpace(s)));
	}

	/// <summary>The history event recorded when looked-up values are applied (Flag 3: NFHL may differ from the effective FIRM).</summary>
	public static string EventLabel(bool fromNfhl, bool fromGeocoder, DateTime retrievedOn)
	{
		string date = retrievedOn.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
		if (fromNfhl && fromGeocoder)
		{
			return $"Flood data from FEMA NFHL {date}, coordinates from the Census geocoder";
		}
		return fromNfhl ? $"Flood data from FEMA NFHL {date}" : $"Coordinates from the Census geocoder {date}";
	}

	/// <summary>The catalog field a proposal fills (all are structure fields).</summary>
	public static FieldInfo FieldFor(ProposedValue p) => FieldCatalog.Find(FieldModel.Property, p.Member);

	/// <summary>The change that applies a proposal through the editor's rules.</summary>
	public static FieldChange Change(ProposedValue p) => new FieldChange(FieldFor(p)?.Key ?? "Property." + p.Member, p.Value);

	/// <summary>The app's shared client for the online services (one per app, as HttpClient is meant to be used).</summary>
	public static readonly Lazy<HttpClient> SharedClient = new Lazy<HttpClient>(() =>
	{
		HttpClient client = new HttpClient();
		client.DefaultRequestHeaders.UserAgent.ParseAdd(Maps.TileCache.UserAgent); // "SDE-for-Mac/<version> (...)", as the tiles send
		return client;
	});

	/// <summary>True when the saved value is empty (a proposal for it is ticked by default).</summary>
	public static bool IsEmpty(object value) => value == null || value is string { Length: 0 } || (value is string s && string.IsNullOrWhiteSpace(s));

	/// <summary>True when a proposal would leave the field as it is.</summary>
	public static bool IsSame(FieldInfo field, object current, ProposedValue p) =>
		field != null && FieldCatalog.Canonical(current) == FieldCatalog.Canonical(FieldCatalog.Convert(p.Value, field.RecordProperty.PropertyType));
}
