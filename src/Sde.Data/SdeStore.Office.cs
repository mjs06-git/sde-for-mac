using Dapper;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>
/// Reads for the office pages (Review and Compliance) and their sidebar counts: small, quick queries, so the counts
/// can be read again whenever the sidebar refreshes.
/// </summary>
public sealed partial class SdeStore
{
	/// <summary>
	/// The review status of every active assessment of an active structure, by assessment ID. One with no status row is
	/// a Draft.
	/// </summary>
	public Dictionary<Guid, AssessmentStatus> ActiveAssessmentStatuses() => Database.Read(c => c.Query<ActiveStatusRow>("""
		SELECT a.AssessmentID, s.Status FROM Assessment a
		JOIN Property p ON p.PropertyID = a.PropertyID AND p.Active = 1
		LEFT JOIN AssessmentStatus s ON s.AssessmentID = a.AssessmentID
		WHERE a.Active = 1
		""").ToDictionary(r => r.AssessmentID, r => AssessmentStatuses.Parse(r.Status)));

	/// <summary>
	/// How many of <see cref="ActiveAssessmentStatuses"/> are Draft or Reviewed. SQLite does the counting, so nothing is
	/// read into memory for each assessment.
	/// </summary>
	public int CountAssessmentsWaiting() => Database.Read(c => c.Query<(string Status, int Count)>("""
		SELECT s.Status, COUNT(*) FROM Assessment a
		JOIN Property p ON p.PropertyID = a.PropertyID AND p.Active = 1
		LEFT JOIN AssessmentStatus s ON s.AssessmentID = a.AssessmentID
		WHERE a.Active = 1
		GROUP BY s.Status
		""").Where(r => AssessmentStatuses.Parse(r.Status) is AssessmentStatus.Draft or AssessmentStatus.Reviewed).Sum(r => r.Count));

	/// <summary>The structures that have at least one active assessment in an event.</summary>
	public HashSet<Guid> PropertiesInEvent(Guid eventId) => Database.Read(c => PropertiesInEvent(c, eventId));

	internal static HashSet<Guid> PropertiesInEvent(System.Data.IDbConnection c, Guid eventId) => c.Query<Guid>("""
		SELECT DISTINCT a.PropertyID FROM EventAssessment e
		JOIN Assessment a ON a.AssessmentID = e.AssessmentID AND a.Active = 1
		WHERE e.EventID = @eventId
		""", new { eventId }).ToHashSet();

	/// <summary>
	/// The compliance cases of structures that are not in Recently deleted (and, for a substantial damage case, whose
	/// assessment isn't either), open ones first, then by deadline. A deleted structure's case comes back with it.
	/// </summary>
	public List<ComplianceCaseRecord> GetActiveComplianceCases() => Database.Read(c => GetActiveComplianceCases(c));

	internal static List<ComplianceCaseRecord> GetActiveComplianceCases(System.Data.IDbConnection c) => TableMap<ComplianceCaseRecord>.Select(c,
		// EXISTS looks up each case's own rows; IN would first list every structure and assessment in the database.
		"EXISTS (SELECT 1 FROM Property p WHERE p.PropertyID = ComplianceCase.PropertyID AND p.Active = 1) AND (AssessmentID IS NULL OR EXISTS (SELECT 1 FROM Assessment a WHERE a.AssessmentID = ComplianceCase.AssessmentID AND a.Active = 1))",
		orderBy: "CASE WHEN Status = 'Closed' THEN 1 ELSE 0 END, COALESCE(Deadline, '9999-12-31'), CreatedOn").ToList();

	/// <summary>
	/// The compliance cases the sidebar and the Compliance page count: those of <see cref="GetActiveComplianceCases()"/>,
	/// and with an event, a substantial damage case whose assessment is in it or a substantial improvement case whose
	/// structure has an assessment in it (the app's ComplianceViewModel.CasesInScope).
	/// </summary>
	public List<ComplianceCaseRecord> GetComplianceCasesInScope(Guid? eventId) => Database.Read(c => GetComplianceCasesInScope(c, eventId));

	internal static List<ComplianceCaseRecord> GetComplianceCasesInScope(System.Data.IDbConnection c, Guid? eventId)
	{
		List<ComplianceCaseRecord> cases = GetActiveComplianceCases(c);
		if (eventId is not Guid id)
		{
			return cases;
		}
		HashSet<Guid> members = AssessmentsInEvent(c, id);
		HashSet<Guid> structures = PropertiesInEvent(c, id);
		return cases.Where(x => x.AssessmentID is Guid a ? members.Contains(a) : structures.Contains(x.PropertyID)).ToList();
	}

	/// <summary>The compliance case for a substantial improvement determination, or null.</summary>
	public ComplianceCaseRecord GetComplianceCaseForImprovement(Guid determinationId) =>
		Database.Read(c => TableMap<ComplianceCaseRecord>.Select(c, "DeterminationID = @determinationId", new { determinationId }).FirstOrDefault());

	/// <summary>True when a compliance case belongs to an active structure (and, for an SD case, an active assessment).</summary>
	public bool IsComplianceCaseActive(Guid caseId) => Database.Read(c => c.ExecuteScalar<int>("""
		SELECT EXISTS(
			SELECT 1 FROM ComplianceCase cc
			JOIN Property p ON p.PropertyID = cc.PropertyID AND p.Active = 1
			WHERE cc.CaseID = @caseId
			  AND (cc.AssessmentID IS NULL OR EXISTS (SELECT 1 FROM Assessment a WHERE a.AssessmentID = cc.AssessmentID AND a.Active = 1))
		)
		""", new { caseId }) != 0);

	/// <summary>All compliance cases for one structure.</summary>
	public List<ComplianceCaseRecord> GetComplianceCasesForProperty(Guid propertyId) =>
		Database.Read(c => TableMap<ComplianceCaseRecord>.Select(c, "PropertyID = @propertyId", new { propertyId }).ToList());

	private sealed class ActiveStatusRow
	{
		public Guid AssessmentID { get; set; }

		public string Status { get; set; }
	}
}
