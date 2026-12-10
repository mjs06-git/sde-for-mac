using System.Data;
using Dapper;
using Sde.Core.Quality;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>An assessment picked for a second review: when, by whom, and when it was reviewed (Mac-only ReviewSample table, never exported).</summary>
[Table("ReviewSample")]
public sealed class ReviewSampleRecord
{
	[Key] public Guid AssessmentID { get; set; }

	public DateTime PickedOn { get; set; }

	public string PickedBy { get; set; }

	/// <summary>Null until the assessment is next marked Reviewed or Final.</summary>
	public DateTime? ReviewedOn { get; set; }

	[NotMapped] public bool IsReviewed => ReviewedOn != null;
}

public sealed partial class SdeStore
{
	/// <summary>Every assessment picked for second review, by assessment.</summary>
	public Dictionary<Guid, ReviewSampleRecord> GetReviewSamples() =>
		Database.Read(c => TableMap<ReviewSampleRecord>.Select(c).ToDictionary(r => r.AssessmentID));

	/// <summary>
	/// The assessments among <paramref name="assessmentIds"/> that a pick may take: not Final or Letter sent (those are
	/// finished), and not picked before, so each pick draws new ones. With the inspector's name, for grouping.
	/// </summary>
	public List<(Guid AssessmentId, string Inspector)> SampleCandidates(IReadOnlyCollection<Guid> assessmentIds) => Database.Read(c =>
	{
		HashSet<Guid> picked = c.Query<Guid>("SELECT AssessmentID FROM ReviewSample").ToHashSet();
		HashSet<Guid> locked = c.Query<Guid>("SELECT AssessmentID FROM AssessmentStatus WHERE Status IN ('Final', 'LetterSent')").ToHashSet();
		List<(Guid, string)> result = new List<(Guid, string)>();
		foreach (Guid[] chunk in assessmentIds.Distinct().Where(id => !picked.Contains(id) && !locked.Contains(id)).Chunk(500))
		{
			foreach (InspectorRow row in c.Query<InspectorRow>(
				"SELECT AssessmentID, InspectorName FROM Assessment WHERE Active = 1 AND AssessmentID IN @chunk", new { chunk = IdText(chunk) }))
			{
				result.Add((row.AssessmentID, row.InspectorName));
			}
		}
		return result;
	});

	/// <summary>
	/// Picks <paramref name="sharePercent"/> of each inspector's assessments among <paramref name="assessmentIds"/> for
	/// a second review (at least 1 each; see <see cref="ReviewSampling"/>), in one transaction and one batch of edit
	/// history. The draw is seeded with <paramref name="eventId"/> and the pick time, so it can be repeated. Returns the new
	/// samples.
	/// </summary>
	public List<ReviewSampleRecord> PickReviewSample(IReadOnlyCollection<Guid> assessmentIds, Guid? eventId, decimal sharePercent, SaveContext context = null, DateTime? pickedOn = null)
	{
		if (sharePercent is <= 0m or > 100m)
		{
			throw new ArgumentException("The share to pick must be more than 0 and at most 100 percent.", nameof(sharePercent));
		}
		SaveContext ctx = (context ?? SaveContext.App).AsBatch();
		DateTime now = pickedOn ?? Clock();
		List<Guid> picks = ReviewSampling.Pick(SampleCandidates(assessmentIds), sharePercent, ReviewSampling.Seed(eventId, now));
		List<ReviewSampleRecord> records = picks.Select(id => new ReviewSampleRecord { AssessmentID = id, PickedOn = now, PickedBy = ctx.User ?? UserName }).ToList();
		Database.InTransaction((c, tx) =>
		{
			foreach (ReviewSampleRecord r in records)
			{
				Guid? propertyId = c.ExecuteScalar<Guid?>("SELECT PropertyID FROM Assessment WHERE AssessmentID = @AssessmentID", new { r.AssessmentID }, tx);
				if (propertyId == null)
				{
					continue;
				}
				TableMap<ReviewSampleRecord>.Upsert(c, r, tx);
				WriteEvent(c, tx, propertyId.Value, r.AssessmentID, "Picked for second review", ctx);
			}
		});
		return records;
	}

	/// <summary>
	/// Marks the sampled assessments among these as reviewed (not those already reviewed). Used when a sampled assessment
	/// is marked Reviewed again, which changes no status. Returns how many were marked.
	/// </summary>
	public int MarkSamplesReviewed(IReadOnlyCollection<Guid> assessmentIds) => Database.InTransaction((c, tx) =>
	{
		int marked = 0;
		foreach (Guid id in assessmentIds)
		{
			marked += MarkSampleReviewed(c, tx, id);
		}
		return marked;
	});

	/// <summary>A sampled assessment became Reviewed or Final: its sample is reviewed (once; a later change doesn't move the date).</summary>
	private int MarkSampleReviewed(IDbConnection c, IDbTransaction tx, Guid assessmentId) =>
		c.Execute("UPDATE ReviewSample SET ReviewedOn = @now WHERE AssessmentID = @assessmentId AND ReviewedOn IS NULL", new { now = Clock(), assessmentId }, tx);

	private sealed class InspectorRow
	{
		public Guid AssessmentID { get; set; }
		public string InspectorName { get; set; }
	}
}
