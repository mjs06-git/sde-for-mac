using Dapper;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Recalculate Event: a preview that saves nothing, then one batch for the assessments that would change.</summary>
public class EventRecalculationTests
{
	/// <summary>Three structures; the first two are given a stale stored percent, as if the cost data had changed since.</summary>
	private static List<Guid> ThreeWithTwoStale(TempDatabase t)
	{
		List<Guid> ids = new List<Guid> { SampleCases.RanchFlood(t.Store).Assessment.AssessmentID };
		foreach (string street in new[] { "Mill Creek", "Elm" })
		{
			PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "9", StreetName = street, StructureTypeID = 1, YearOfConstruction = 1962 });
			AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
			t.Store.SaveAssessment(f);
			ids.Add(f.Assessment.AssessmentID);
		}
		foreach (Guid id in ids.Take(2))
		{
			t.Database.InTransaction((c, tx) => c.Execute("UPDATE Assessment SET PercentDamage = 12.3 WHERE AssessmentID = @id", new { id = id.ToString("D") }, tx));
		}
		return ids;
	}

	[Fact]
	public void Preview_ListsOnlyWhatWouldChange_AndLeavesTheDatabaseAlone()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = ThreeWithTwoStale(t);
		List<AssessmentFile> files = t.Store.LoadAssessments(ids);
		long version = t.Store.GetStamp(ids[0]).Assessment;
		int history = t.Store.GetHistory(ids[0]).Count();

		IReadOnlyList<RecalculationRow> rows = EventRecalculation.Preview(files, t.Store.Calculator, t.Store.Reference);

		Assert.Equal(new[] { ids[0], ids[1] }.Order(), rows.Select(r => r.Stored.Assessment.AssessmentID).Order());
		RecalculationRow ranch = rows.Single(r => r.Stored.Assessment.AssessmentID == ids[0]);
		Assert.Equal(12.3m, ranch.OldPercent);
		Assert.Equal(75.0m, ranch.NewPercent);
		Assert.Equal(DeterminationClass.Substantial, ranch.NewDetermination);
		Assert.Contains(ranch.Changes, d => d.Key == "Calculated.PercentDamage" && d.OldValue == "12.3" && d.NewValue == "75");
		Assert.Equal(12.3m, t.Store.LoadAssessment(ids[0]).Assessment.PercentDamage);
		Assert.Equal(version, t.Store.GetStamp(ids[0]).Assessment);
		Assert.Equal(history, t.Store.GetHistory(ids[0]).Count());
	}

	[Fact]
	public void Apply_ChangesOnlyUnlockedAssessments_InOneBatch()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = ThreeWithTwoStale(t);
		t.Store.SetStatus(ids[1], AssessmentStatus.Final);   // the snapshot is of the stale stored value; fine here
		t.Database.InTransaction((c, tx) => c.Execute("UPDATE Assessment SET PercentDamage = 12.3 WHERE AssessmentID = @id", new { id = ids[1].ToString("D") }, tx));

		BulkResult r = t.Store.ApplyRecalculation(ids, SaveContext.Batch(SaveVia.BulkEdit, "Recalculated the event"));

		Assert.Equal(1, r.Changed);
		Assert.Equal(new[] { ids[1] }, r.Locked);
		Assert.Equal(75.0m, t.Store.LoadAssessment(ids[0]).Assessment.PercentDamage);
		Assert.Equal(12.3m, t.Store.LoadAssessment(ids[1]).Assessment.PercentDamage);
		Assert.Equal(new[] { ids[0] }, t.Store.GetBatch(r.BatchId).Select(h => h.AssessmentID.Value).Distinct());
		Assert.Empty(EventRecalculation.Preview(t.Store.LoadAssessments(new[] { ids[0], ids[2] }), t.Store.Calculator, t.Store.Reference));
	}
}
