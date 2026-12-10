using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>The audit record kept every time an assessment is made Final.</summary>
public class FinalSnapshotTests
{
	[Fact]
	public void MakingFinal_WritesOneSnapshot_AndReopeningAndAgainAddsASecond()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile ranch = SampleCases.RanchFlood(t.Store);
		Guid id = ranch.Assessment.AssessmentID;
		Assert.Empty(t.Store.GetFinalSnapshots(id));

		t.Store.SetStatus(id, AssessmentStatus.Reviewed);
		Assert.Empty(t.Store.GetFinalSnapshots(id));
		t.Store.SetStatus(id, AssessmentStatus.Final);
		FinalSnapshotRecord first = Assert.Single(t.Store.GetFinalSnapshots(id));
		Assert.Equal(SnapshotData.TablesHash, first.TablesHash);
		Assert.False(string.IsNullOrEmpty(first.AppVersion));
		Assert.Contains(t.Store.GetHistory(id), h => h.Label == SdeStore.FinalSnapshotEvent);

		t.Store.SetStatus(id, AssessmentStatus.Final);   // already Final: nothing new
		Assert.Single(t.Store.GetFinalSnapshots(id));

		t.Store.SetStatus(id, AssessmentStatus.Reviewed, "Owner sent an estimate");
		t.Store.SetStatus(id, AssessmentStatus.Final);
		List<FinalSnapshotRecord> both = t.Store.GetFinalSnapshots(id);
		Assert.Equal(2, both.Count);
		Assert.Equal(first.SnapshotID, both[0].SnapshotID);
		Assert.Equal(first.Input, both[0].Input);
	}

	[Fact]
	public void TheStoredInput_Recalculated_GivesTheStoredResult()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile ranch = SampleCases.RanchFlood(t.Store);
		t.Store.SetStatus(ranch.Assessment.AssessmentID, AssessmentStatus.Final);
		FinalSnapshotRecord snapshot = Assert.Single(t.Store.GetFinalSnapshots(ranch.Assessment.AssessmentID));

		CalculationResult again = t.Store.Calculator.Calculate(SnapshotData.ReadInput(snapshot.Input));
		Assert.Equal(snapshot.Result, SnapshotData.ResultJson(again));
		Assert.Equal(75.0m, again.PercentDamage);
		Assert.NotEmpty(again.Trace);
		Assert.True(snapshot.ResultsAgree);
		Assert.Contains("\"PercentDamage\": 75.0", snapshot.StoredResult);
		Assert.Contains("\"elementTablesSha256\": \"" + snapshot.TablesHash + "\"", snapshot.ToAuditJson());
	}

	[Fact]
	public void StaleStoredValues_AreRecordedAsStored_AndFlagged()
	{
		using TempDatabase t = new TempDatabase();
		Guid id = SampleCases.RanchFlood(t.Store).Assessment.AssessmentID;
		t.Database.InTransaction((c, tx) => Dapper.SqlMapper.Execute(c, "UPDATE Assessment SET PercentDamage = 12.3 WHERE AssessmentID = @id", new { id = id.ToString("D") }, tx));
		t.Store.SetStatus(id, AssessmentStatus.Final);

		FinalSnapshotRecord s = Assert.Single(t.Store.GetFinalSnapshots(id));
		Assert.False(s.ResultsAgree);
		Assert.Contains("12.3", s.StoredResult);
		Assert.Equal(75.0m, t.Store.Calculator.Calculate(SnapshotData.ReadInput(s.Input)).PercentDamage);
		Assert.Contains(t.Store.GetHistory(id), h => h.Label == SdeStore.FinalSnapshotStaleEvent);
	}

	[Fact]
	public void TheTablesHash_IsStable()
	{
		string hash = SnapshotData.TablesHash;
		Assert.Matches("^[0-9a-f]{64}$", hash);
		Assert.Equal(hash, SnapshotData.TablesHash);
	}

	[Fact]
	public void Snapshots_StayInRecentlyDeleted()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile ranch = SampleCases.RanchFlood(t.Store);
		Guid id = ranch.Assessment.AssessmentID;
		t.Store.SetStatus(id, AssessmentStatus.Final);
		t.Store.SetStatus(id, AssessmentStatus.Reviewed, "Check the cost data");
		t.Store.TrashAssessment(id);
		Assert.Single(t.Store.GetFinalSnapshots(id));   // in Recently Deleted the assessment's rows stay, as its history does
	}
}
