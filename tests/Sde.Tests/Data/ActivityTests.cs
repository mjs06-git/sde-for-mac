using Dapper;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>The Activity list: batches of edit history with their kind, counts, whether they were put back, and whether Revert is offered.</summary>
public class ActivityTests
{
	private static List<AssessmentFile> Three(TempDatabase t)
	{
		List<AssessmentFile> files = new List<AssessmentFile>();
		foreach (string street in new[] { "Elm", "Oak", "Ash" })
		{
			PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "9", StreetName = street, StructureTypeID = 1, YearOfConstruction = 1962 });
			AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
			f.Assessment.InspectorName = "Inspector A";
			t.Store.SaveAssessment(f);
			files.Add(f);
		}
		return files;
	}

	private static BulkResult SetInspector(TempDatabase t, IEnumerable<Guid> ids, string name, string via) =>
		t.Store.ApplyChanges(ids.ToList(), new[] { new FieldChange("Assessment.InspectorName", name) }, SaveContext.Batch(via, "Set inspector"));

	[Fact]
	public void ListBatches_GivesKindCountsAndNewestFirst_AndIgnoresSingleEdits()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = Three(t).Select(f => f.Assessment.AssessmentID).ToList();
		BulkResult bulk = SetInspector(t, ids, "Team B", SaveVia.BulkEdit);
		BulkResult import = SetInspector(t, ids.Take(2), "Team C", SaveVia.Import);

		List<EditBatchSummary> list = t.Store.ListBatches();
		Assert.Equal(new[] { import.BatchId, bulk.BatchId }, list.Select(b => b.BatchId));
		Assert.Equal(new[] { SaveVia.Import, SaveVia.BulkEdit }, list.Select(b => b.Via));
		Assert.Equal((2, 2), (list[0].Assessments, list[0].Changes));
		Assert.Equal((3, 3), (list[1].Assessments, list[1].Changes));
		Assert.All(list, b => Assert.True(b.CanRevert && !b.Reverted));
	}

	[Fact]
	public void ListBatches_StopsAtTheCap_KeepingTheNewest_AndUsesTheBatchIndex()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = Three(t).Select(f => f.Assessment.AssessmentID).ToList();
		List<string> batches = new List<string>();
		for (int i = 0; i < 5; i++)
		{
			batches.Add(SetInspector(t, ids.Take(1), "Team " + i, SaveVia.BulkEdit).BatchId);
		}
		Assert.Equal(batches.AsEnumerable().Reverse().Take(2), t.Store.ListBatches(2).Select(b => b.BatchId));
		string plan = string.Join(" ", t.Database.Read(c => c.Query(
			"EXPLAIN QUERY PLAN SELECT BatchId FROM EditHistory WHERE BatchId IS NOT NULL GROUP BY BatchId ORDER BY MAX(HistoryID) DESC LIMIT 2")
			.Select(r => (string)((IDictionary<string, object>)r)["detail"]).ToList()));
		Assert.Contains("IX_EditHistory_Batch", plan);
	}

	[Fact]
	public void Revert_UndoesABulkEditAndAnImport_AndTheListSaysSo()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = Three(t).Select(f => f.Assessment.AssessmentID).ToList();
		BulkResult bulk = SetInspector(t, ids, "Team B", SaveVia.BulkEdit);
		BulkResult import = SetInspector(t, ids.Take(1), "Team C", SaveVia.Import);

		BulkResult back = t.Store.RevertBatch(import.BatchId);
		Assert.Equal(1, back.Changed);
		Assert.Equal("Team B", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		BulkResult backBulk = t.Store.RevertBatch(bulk.BatchId);
		Assert.Equal(3, backBulk.Changed);
		Assert.All(ids, id => Assert.Equal("Inspector A", t.Store.LoadAssessment(id).Assessment.InspectorName));

		List<EditBatchSummary> list = t.Store.ListBatches();
		Assert.Equal(4, list.Count);
		Assert.All(list.Where(b => b.BatchId == bulk.BatchId || b.BatchId == import.BatchId), b => Assert.True(b.Reverted && !b.CanRevert));
		// The two reverts are batches too, kind Undo, and can themselves be put back.
		Assert.All(list.Where(b => b.Via == SaveVia.Undo), b => Assert.True(b.CanRevert));
	}

	[Fact]
	public void Revert_SkipsFinalAndChangedSince_AndStaysOfferedUntilEverythingIsBack()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = Three(t).Select(f => f.Assessment.AssessmentID).ToList();
		BulkResult bulk = SetInspector(t, ids, "Team B", SaveVia.BulkEdit);
		t.Store.SetStatus(ids[0], AssessmentStatus.Final);
		AssessmentFile edited = t.Store.LoadAssessment(ids[1]);
		edited.Assessment.InspectorName = "Someone else";
		t.Store.SaveAssessment(edited);

		BulkResult r = t.Store.RevertBatch(bulk.BatchId);
		Assert.Equal(1, r.Changed);
		Assert.Equal(new[] { ids[0] }, r.Locked);
		Assert.Equal(1, r.ChangedSince);
		Assert.Equal("Team B", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.Equal("Someone else", t.Store.LoadAssessment(ids[1]).Assessment.InspectorName);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(ids[2]).Assessment.InspectorName);
		EditBatchSummary row = t.Store.ListBatches().Single(b => b.BatchId == bulk.BatchId);
		Assert.False(row.Reverted);
		Assert.True(row.CanRevert);
	}

	[Fact]
	public void ABatchWithNothingToPutBack_HasNoRevert_AndSaysWhy()
	{
		using TempDatabase t = new TempDatabase();
		t.Store.WriteBatchRecord("Note", "Made a note", null, SaveContext.Batch(SaveVia.Online));
		EditBatchSummary row = t.Store.ListBatches().First();
		Assert.False(row.CanRevert);
		Assert.Contains("can't be put back", row.Note);
	}
}
