using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Quality;

/// <summary>How much a quality finding matters.</summary>
public enum QaSeverity
{
	/// <summary>Worth a look; nothing is wrong as such.</summary>
	Info,

	/// <summary>Probably a mistake; check it.</summary>
	Warning,

	/// <summary>Wrong or blocking; fix it.</summary>
	Error,
}

/// <summary>
/// One thing a quality check found. <see cref="RuleId"/>, <see cref="ObjectId"/> and <see cref="Detail"/> together
/// identify it, and are what a dismissal (QaDismissal) records: the detail names the exact finding (the other
/// structure, the value checked), so dismissing one doesn't hide a new one about something else.
/// </summary>
public sealed record QaFinding
{
	/// <summary>The check that found it (a <see cref="QaRuleIds"/> constant).</summary>
	public string RuleId { get; init; }

	public QaSeverity Severity { get; init; }

	/// <summary>What it is about: an assessment, a structure (PropertyID) or an event, as the rule says.</summary>
	public Guid ObjectId { get; init; }

	/// <summary>The assessment to open for it (for a structure finding, the newest assessment checked); null for an event finding.</summary>
	public Guid? AssessmentId { get; init; }

	/// <summary>The structure it is about; null for an event finding.</summary>
	public Guid? PropertyId { get; init; }

	/// <summary>Which finding exactly, as stable text ("" when the rule finds at most one thing per object).</summary>
	public string Detail { get; init; } = "";

	/// <summary>What was found, in plain English.</summary>
	public string Message { get; init; }

	/// <summary>The field to jump to (a <see cref="FieldCatalog"/> key), or null.</summary>
	public string FieldKey { get; init; }

	/// <summary>The dismissal that sets this finding aside, or null while it is open.</summary>
	public QaDismissalRecord Dismissal { get; init; }

	public bool IsDismissed => Dismissal != null;
}

/// <summary>
/// A quality finding someone looked at and set aside, with their reason (Mac-only QaDismissal table, never exported).
/// The key is the finding's rule, object and detail.
/// </summary>
[Table("QaDismissal")]
public sealed class QaDismissalRecord
{
	[Key] public string RuleId { get; set; }

	/// <summary>The finding's <see cref="QaFinding.ObjectId"/>.</summary>
	[Key] public Guid ObjectID { get; set; }

	/// <summary>The finding's <see cref="QaFinding.Detail"/>.</summary>
	[Key] public string Detail { get; set; } = "";

	public string Reason { get; set; }

	public DateTime? DismissedOn { get; set; }

	public string DismissedBy { get; set; }
}

/// <summary>A quality check: its ID, name, usual severity, whether a finding can be set aside, and what it looks for.</summary>
public sealed record QaRuleInfo(string Id, string Title, QaSeverity Severity, bool CanDismiss, string Description)
{
	/// <summary>
	/// True for checks that compare two structures: a finding is reported on each of them, and setting one side aside
	/// sets the other side aside too.
	/// </summary>
	public bool Pairwise { get; init; }
}

/// <summary>The IDs of the quality checks, as stored in QaDismissal.RuleId.</summary>
public static class QaRuleIds
{
	public const string DuplicateParcel = "DuplicateParcel";
	public const string DuplicateAddress = "DuplicateAddress";
	public const string DuplicateLocation = "DuplicateLocation";
	public const string MissingCoordinates = "MissingCoordinates";
	public const string MissingPhotos = "MissingPhotos";
	public const string MissingDamageDate = "MissingDamageDate";
	public const string MissingMailingAddress = "MissingMailingAddress";
	public const string ValuePerSqFt = "ValuePerSqFt";
	public const string DepthVsNeighbours = "DepthVsNeighbours";
	public const string DepthVsHighWaterMarks = "DepthVsHighWaterMarks";
	public const string NearThreshold = "NearThreshold";
	public const string UnacceptedSuggestions = "UnacceptedSuggestions";
	public const string InspectedBeforeDamage = "InspectedBeforeDamage";
	public const string ZoneDiffersFromNfhl = "ZoneDiffersFromNfhl";
	public const string SeveralDamageDates = "SeveralDamageDates";
	public const string MissingOwner = "MissingOwner";
	public const string UnlikelyYearBuilt = "UnlikelyYearBuilt";
	public const string DuplicatePhoto = "DuplicatePhoto";
	public const string RepairAboveReplacement = "RepairAboveReplacement";
	public const string SameElementPercent = "SameElementPercent";
	public const string OldCostData = "OldCostData";
	public const string PhotoBeforeDamage = "PhotoBeforeDamage";
	public const string SquareFootageUnusual = "SquareFootageUnusual";
	public const string AdjustedTaxNoFactor = "AdjustedTaxNoFactor";
	public const string RoundedToThreshold = "RoundedToThreshold";
	public const string PhotoFarFromStructure = "PhotoFarFromStructure";
}

/// <summary>Why a check could not run.</summary>
public enum QaNotCheckedReason
{
	/// <summary>The flood map check needs the zone FEMA's map shows at a structure, and no earlier lookup of it is stored.</summary>
	NoStoredFloodLookup,

	/// <summary>The high-water mark check needs an estimate from marks, and no marks are stored for the assessment's event.</summary>
	NoHighWaterMarks,

	/// <summary>Some other input the check needs was not given.</summary>
	InputNotSupplied,

	/// <summary>
	/// A flood lookup is stored, but the structure has moved since it was made, so the zone it found may not be the zone
	/// where the structure is now.
	/// </summary>
	StaleFloodLookup,

	/// <summary>The photo position check needs the GPS position stored when a photo was attached, and some photos have none.</summary>
	NoPhotoPosition,
}

/// <summary>
/// A check that did not run, or ran only for some structures, because the data it compares with is not already
/// available. The quality checks never go online to fetch it. The Review page can show <see cref="Message"/> and, when
/// <see cref="CanCheckOnline"/> is true, offer a "Check Online" action.
/// </summary>
/// <param name="RuleId">The check (a <see cref="QaRuleIds"/> constant).</param>
/// <param name="Title">The check's name.</param>
/// <param name="Reason">Why it was not checked.</param>
/// <param name="Message">Plain English, such as "Not checked: no stored flood lookup."</param>
/// <param name="CanCheckOnline">A lookup from an online service could supply the missing data.</param>
/// <param name="Count">For a check that ran for some structures only: how many were not checked. 0 when the whole check did not run.</param>
public sealed record QaNotChecked(string RuleId, string Title, QaNotCheckedReason Reason, string Message, bool CanCheckOnline, int Count = 0);

/// <summary>What the quality checks found, and which checks could not run for lack of data.</summary>
public sealed record QaResult(IReadOnlyList<QaFinding> Findings, IReadOnlyList<QaNotChecked> NotChecked);

/// <summary>What a photo's embedded data said when it was attached: the date it was taken and its GPS position (either may be null).</summary>
public sealed record PhotoPlace(DateTime? TakenOn, double? Latitude, double? Longitude);

/// <summary>An event's ID and name, for the checks that look at an event as a whole.</summary>
public sealed record QaEvent(Guid EventId, string Name);

/// <summary>Thresholds for the quality checks. The defaults suit most events.</summary>
public sealed class QaOptions
{
	/// <summary>Two structures closer than this are probably the same building.</summary>
	public double DuplicateDistanceMeters { get; init; } = 5;

	/// <summary>The value per square foot check needs at least this many comparable assessments.</summary>
	public int MinimumForValueCheck { get; init; } = 8;

	/// <summary>Values farther than this many (scaled) median absolute deviations from the median are flagged.</summary>
	public double MadLimit { get; init; } = 3;

	/// <summary>Neighbours within this distance are compared for the flood elevation check.</summary>
	public double NeighbourRadiusMeters { get; init; } = 300;

	/// <summary>The flood elevation check needs at least this many neighbours with a flood elevation.</summary>
	public int MinimumNeighbours { get; init; } = 3;

	/// <summary>A flood elevation more than this many feet from its neighbours' median is flagged.</summary>
	public decimal NeighbourToleranceFt { get; init; } = 2.0m;

	/// <summary>A flood elevation more than this many feet from the high-water mark estimate is flagged.</summary>
	public decimal HighWaterMarkToleranceFt { get; init; } = 1.0m;

	/// <summary>A stored flood lookup made farther than this from where the structure is now is stale, and isn't used.</summary>
	public double FloodLookupMoveMeters { get; init; } = 25;

	/// <summary>"Close to the threshold" means within this many points of the substantial threshold, either side (inclusive).</summary>
	public decimal NearThresholdMargin { get; init; } = 5m;

	/// <summary>Cost data dated more than this many years before the damage date is flagged as out of date.</summary>
	public int CostDataMaxAgeYears { get; init; } = 3;

	/// <summary>A photo taken farther than this from its structure is flagged (it may belong to another structure).</summary>
	public double PhotoDistanceMeters { get; init; } = 200;
}

/// <summary>
/// Everything the quality checks look at. Only <see cref="Assessments"/> and <see cref="Reference"/> are needed; each
/// optional input turns on the checks that use it.
/// </summary>
public sealed record QaInput
{
	/// <summary>The substantial-damage threshold the "close to the threshold" check looks around (the database's own).</summary>
	public decimal SubstantialPercent { get; init; } = Determinations.DefaultSubstantialPercent;

	/// <summary>The assessments to check (each with its structure). Structure checks look at the structures among them.</summary>
	public IReadOnlyList<AssessmentFile> Assessments { get; init; } = Array.Empty<AssessmentFile>();

	/// <summary>FEMA's lookups: street suffixes for comparing addresses, FIRM zone names.</summary>
	public ReferenceData Reference { get; init; }

	/// <summary>Depth-table suggestions nobody has accepted yet, counted by assessment.</summary>
	public IReadOnlyDictionary<Guid, int> SuggestionCounts { get; init; }

	/// <summary>Which event each assessment belongs to (assessments in no event are left out).</summary>
	public IReadOnlyDictionary<Guid, Guid> EventOf { get; init; }

	/// <summary>The events, by ID, for their names.</summary>
	public IReadOnlyDictionary<Guid, QaEvent> Events { get; init; }

	/// <summary>
	/// The flood zone FEMA's flood map (NFHL) shows at each structure, by PropertyID, e.g. "AE", from a lookup that was
	/// already done. Missing structures are not checked, and <see cref="QaRules.NotChecked"/> says so.
	/// </summary>
	public IReadOnlyDictionary<Guid, string> NfhlZones { get; init; }

	/// <summary>
	/// Structures (PropertyID) whose stored flood lookup was made somewhere else: they have moved since. They are left out
	/// of <see cref="NfhlZones"/>, and <see cref="QaRules.NotChecked"/> says why.
	/// </summary>
	public IReadOnlyCollection<Guid> StaleFloodLookups { get; init; }

	/// <summary>
	/// The flood elevation the high-water marks suggest for each assessment, in feet in the structure's datum, from
	/// marks already loaded. Null: the check does not run, and <see cref="QaRules.NotChecked"/> says so.
	/// </summary>
	public IReadOnlyDictionary<Guid, decimal> HighWaterMarkEstimates { get; init; }

	/// <summary>
	/// Assessments with no high-water marks stored for their event, when marks are stored for others. They have no
	/// estimate, and <see cref="QaRules.NotChecked"/> counts them.
	/// </summary>
	public IReadOnlyCollection<Guid> AssessmentsWithoutMarks { get; init; }

	/// <summary>
	/// The SHA-256 of photo files, by AttachmentID, so identical photos can be found. Photos missing from it are not
	/// compared. Null: the duplicate photo check does not run.
	/// </summary>
	public IReadOnlyDictionary<int, string> PhotoHashes { get; init; }

	/// <summary>
	/// When and where each photo was taken, by AttachmentID, from the details stored when it was attached. A photo
	/// missing from it, or with no date, isn't checked against the damage date.
	/// </summary>
	public IReadOnlyDictionary<int, PhotoPlace> PhotoDetails { get; init; }

	/// <summary>Findings set aside earlier; matching findings come back with <see cref="QaFinding.Dismissal"/> set.</summary>
	public IReadOnlyList<QaDismissalRecord> Dismissals { get; init; }

	public QaOptions Options { get; init; } = new QaOptions();
}
