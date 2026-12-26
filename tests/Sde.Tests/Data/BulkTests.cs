using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Changing many assessments at once: bulk edit, revert, and FEMA's Search and Replace.</summary>
public class BulkTests
{
	private static List<AssessmentFile> Three(TempDatabase t)
	{
		List<AssessmentFile> files = new List<AssessmentFile> { SampleCases.RanchFlood(t.Store) };
		foreach (string street in new[] { "Mill Creek", "Elm" })
		{
			PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "9", StreetName = street, StructureTypeID = 1, YearOfConstruction = 1962 });
			AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
			f.Assessment.CauseofDamageID = LookupIds.CauseFlood;
			f.Assessment.DurationOfFlood = 3;
			t.Store.SaveAssessment(f);
			files.Add(f);
		}
		return files;
	}

	[Fact]
	public void ApplyChanges_SetsAField_SkipsFinal_AndIsOneBatch()
	{
		using TempDatabase t = new TempDatabase();
		List<AssessmentFile> files = Three(t);
		t.Store.SetStatus(files[0].Assessment.AssessmentID, AssessmentStatus.Final);
		List<Guid> ids = files.Select(f => f.Assessment.AssessmentID).ToList();

		BulkResult r = t.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, SaveContext.Batch(SaveVia.BulkEdit));
		Assert.Equal(2, r.Changed);
		Assert.Equal(new[] { ids[0] }, r.Locked);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.All(ids.Skip(1), id => Assert.Equal("Team B", t.Store.LoadAssessment(id).Assessment.InspectorName));
		Assert.Equal(2, t.Store.GetBatch(r.BatchId).Count(h => h.Field == "Assessment.InspectorName"));
	}

	[Fact]
	public void ApplyChanges_FollowsTheEditorsRules()
	{
		using TempDatabase t = new TempDatabase();
		List<AssessmentFile> files = Three(t);
		Guid id = files[1].Assessment.AssessmentID;
		t.Store.ApplyChanges(new[] { id }, new[] { new FieldChange("Assessment.CauseofDamageID", 22) }, SaveContext.Batch(SaveVia.BulkEdit));
		// A cause other than flood clears the flood details, as in the editor.
		Assert.Null(t.Store.LoadAssessment(id).Assessment.DurationOfFlood);
	}

	[Fact]
	public void ASave_RewritesOnlyTheChildTablesItChanges()
	{
		using TempDatabase t = new TempDatabase();
		Guid id = Three(t)[0].Assessment.AssessmentID;
		// A row written again gets a new rowid, because later assessments' rows come after it.
		List<long> RowIds(string table) => t.Database.Read(c => c.Query<long>($"SELECT rowid FROM {table} WHERE AssessmentID = @id ORDER BY rowid", new { id = id.ToString("D") }).ToList());
		List<long> elements = RowIds("ElementPercentage");
		List<long> costs = RowIds("CostAdjustmentResult");
		List<long> extras = RowIds("AdditionalAdjustment");

		t.Store.ApplyChanges(new[] { id }, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, SaveContext.Batch(SaveVia.BulkEdit));
		Assert.Equal(elements, RowIds("ElementPercentage"));
		Assert.Equal(costs, RowIds("CostAdjustmentResult"));
		Assert.Equal(extras, RowIds("AdditionalAdjustment"));

		// Only a name that goes from none to empty text: the row is written as given, along with another change.
		AssessmentFile file = t.Store.LoadAssessment(id);
		file.Assessment.InspectorName = "Team C";
		file.AdditionalAdjustments[2].AdjustmentName = "";
		t.Store.SaveAssessments(new[] { file }, SaveContext.Batch(SaveVia.BulkEdit));
		Assert.Equal("", t.Store.LoadAssessment(id).AdditionalAdjustments[2].AdjustmentName);
		Assert.Empty(extras.Intersect(RowIds("AdditionalAdjustment")));
		Assert.Equal(elements, RowIds("ElementPercentage"));
	}

	[Fact]
	public void RevertBatch_PutsValuesBack_ButNotOnesChangedSince()
	{
		using TempDatabase t = new TempDatabase();
		List<AssessmentFile> files = Three(t);
		List<Guid> ids = files.Select(f => f.Assessment.AssessmentID).ToList();
		BulkResult r = t.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, SaveContext.Batch(SaveVia.BulkEdit));
		AssessmentFile edited = t.Store.LoadAssessment(ids[2]);
		edited.Assessment.InspectorName = "Kim";
		t.Store.SaveAssessment(edited);

		BulkResult back = t.Store.RevertBatch(r.BatchId);
		Assert.Equal(2, back.Changed);
		Assert.Equal(1, back.ChangedSince);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.Null(t.Store.LoadAssessment(ids[1]).Assessment.InspectorName);
		Assert.Equal("Kim", t.Store.LoadAssessment(ids[2]).Assessment.InspectorName);
	}

	[Fact]
	public void ApplyChanges_ToTwoAssessmentsOfOneStructure_WritesTheStructureFieldOnce_AndRevertPutsItBack()
	{
		using TempDatabase t = new TempDatabase();
		PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "9", StreetName = "Elm", StructureTypeID = 1 });
		List<Guid> ids = new List<Guid>();
		for (int i = 0; i < 2; i++)
		{
			AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
			t.Store.SaveAssessment(f);
			ids.Add(f.Assessment.AssessmentID);
		}
		int ae = t.Store.Reference.OfType(LookupTypes.FirmZone).Single(l => l.LookupFieldName == "AE").LookupID;

		BulkResult r = t.Store.ApplyChanges(ids, new[] { new FieldChange("Property.FIRMZone", ae) }, SaveContext.Batch(SaveVia.BulkEdit));

		Assert.Equal(ae, t.Store.LoadAssessment(ids[0]).Property.FIRMZone);
		Assert.Single(t.Store.GetBatch(r.BatchId), h => h.Field == "Property.FIRMZone");
		t.Store.RevertBatch(r.BatchId);
		Assert.Null(t.Store.LoadAssessment(ids[0]).Property.FIRMZone);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RevertBatch_SharedStructureRecalculatesBothAssessments(bool reverse)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = t.Store.CreateAssessment(first.Property.PropertyID, false);
		second.Assessment.BaseCost = 100m;
		t.Store.SaveAssessment(second);
		Guid[] ids = { first.Assessment.AssessmentID, second.Assessment.AssessmentID };
		decimal?[] costs = ids.Select(id => t.Store.LoadAssessment(id).Assessment.TotalReplacementCost).ToArray();
		decimal?[] damage = ids.Select(id => t.Store.LoadAssessment(id).Assessment.PercentDamage).ToArray();
		string[] messages = ids.Select(id => t.Store.LoadAssessment(id).Assessment.DamageMessage).ToArray();
		int foundation = t.Store.Reference.OfType(LookupTypes.Foundation).First(l => l.LookupID != 45).LookupID;
		SaveContext edit = SaveContext.Batch(SaveVia.BulkEdit);
		first = t.Store.LoadAssessment(ids[reverse ? 1 : 0]);
		first.Assessment.BaseCost = 150m;
		t.Store.SaveAssessment(first, edit);
		second = t.Store.LoadAssessment(ids[reverse ? 0 : 1]);
		second.Property.FoundationTypeID = foundation;
		second.Assessment.BaseCost = 150m;
		t.Store.SaveAssessment(second, edit);
		BulkResult undo = t.Store.RevertBatch(edit.BatchId);
		Assert.Equal(2, undo.Changed);
		Assert.All(ids, id => Assert.Equal(45, t.Store.LoadAssessment(id).Property.FoundationTypeID));
		Assert.Equal(costs, ids.Select(id => t.Store.LoadAssessment(id).Assessment.TotalReplacementCost).ToArray());
		Assert.Equal(damage, ids.Select(id => t.Store.LoadAssessment(id).Assessment.PercentDamage).ToArray());
		Assert.Equal(messages, ids.Select(id => t.Store.LoadAssessment(id).Assessment.DamageMessage).ToArray());
		Assert.Single(t.Store.GetBatch(undo.BatchId), h => h.Field == "Property.FoundationTypeID");
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void PropertyOnlyRevert_RecalculatesEverySiblingAfterAnyLocksAreReleased(bool reverse, bool lockSibling)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = t.Store.CreateAssessment(first.Property.PropertyID, false);
		second.Assessment.BaseCost = 130m;
		second.Assessment.GeographicAdjustment = 1m;
		t.Store.Calculator.ApplyDepreciationRating(second, 386);
		foreach (ElementPercentageRecord e in second.ElementPercentages)
		{
			e.UserDamage = e.ElementName == "Foundation" ? 100 : 25;
		}
		t.Store.SaveAssessment(second);
		Guid[] ids = { first.Assessment.AssessmentID, second.Assessment.AssessmentID };
		if (reverse)
		{
			Array.Reverse(ids);
		}
		List<AssessmentFile> originals = t.Store.LoadAssessments(ids);
		BulkResult edit = t.Store.ApplyChanges(ids, new[] { new FieldChange("Property.FoundationTypeID", 47) }, SaveContext.Batch(SaveVia.BulkEdit));
		Assert.Single(t.Store.GetBatch(edit.BatchId), h => FieldCatalog.Get(h.Field) != null);
		foreach (AssessmentFile before in originals)
		{
			Assert.NotEqual(before.Assessment.PercentDamage, t.Store.LoadAssessment(before.Assessment.AssessmentID).Assessment.PercentDamage);
		}
		if (lockSibling)
		{
			t.Store.SetStatus(ids[1], AssessmentStatus.Final);
			BulkResult blocked = t.Store.RevertBatch(edit.BatchId);
			Assert.Equal(ids[1], Assert.Single(blocked.Locked));
			Assert.Equal(0, blocked.Changed);
			Assert.Equal(47, t.Store.GetProperty(first.Property.PropertyID).FoundationTypeID);
			Assert.False(t.Store.ListBatches().Single(b => b.BatchId == edit.BatchId).Reverted);
			t.Store.SetStatus(ids[1], AssessmentStatus.Reviewed, "Continue editing");
		}

		BulkResult undo = t.Store.RevertBatch(edit.BatchId);
		Assert.Equal(2, undo.Changed);
		Assert.Equal(0, undo.ChangedSince);
		Assert.True(t.Store.ListBatches().Single(b => b.BatchId == edit.BatchId).Reverted);
		foreach (AssessmentFile original in originals)
		{
			AssessmentFile saved = t.Store.LoadAssessment(original.Assessment.AssessmentID);
			Assert.Equal(45, saved.Property.FoundationTypeID);
			Assert.Equal(original.Assessment.PercentDamage, saved.Assessment.PercentDamage);
			Assert.Empty(EventRecalculation.Preview(new[] { saved }, t.Store.Calculator, t.Store.Reference));
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PartialRevert_RecognizesCompletedChainsButPreservesLaterEdits(bool changedAgain)
	{
		using TempDatabase t = new TempDatabase();
		Guid[] ids = Three(t).Take(2).Select(f => f.Assessment.AssessmentID).ToArray();
		SaveContext batch = SaveContext.Batch(SaveVia.BulkEdit);
		t.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team B") }, batch);
		t.Store.ApplyChanges(ids, new[] { new FieldChange("Assessment.InspectorName", "Team C") }, batch);
		t.Store.SetStatus(ids[1], AssessmentStatus.Final);
		BulkResult first = t.Store.RevertBatch(batch.BatchId);
		Assert.Equal(1, first.Changed);
		Assert.Equal(ids[1], Assert.Single(first.Locked));
		Assert.Equal("Inspector A", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.False(t.Store.ListBatches().Single(b => b.BatchId == batch.BatchId).Reverted);
		if (changedAgain)
		{
			t.Store.Apply(ids[0], f => f.Assessment.InspectorName = "A newer edit");
		}
		t.Store.SetStatus(ids[1], AssessmentStatus.Reviewed, "Reopen");

		BulkResult retry = t.Store.RevertBatch(batch.BatchId);
		Assert.Equal(1, retry.Changed);
		Assert.Equal(changedAgain ? 1 : 0, retry.ChangedSince);
		Assert.Empty(retry.Locked);
		Assert.Equal(changedAgain ? "A newer edit" : "Inspector A", t.Store.LoadAssessment(ids[0]).Assessment.InspectorName);
		Assert.Null(t.Store.LoadAssessment(ids[1]).Assessment.InspectorName);
		EditBatchSummary entry = t.Store.ListBatches().Single(b => b.BatchId == batch.BatchId);
		Assert.Equal(!changedAgain, entry.Reverted);
		Assert.Equal(changedAgain, entry.CanRevert);
	}

	[Fact]
	public void RevertBatch_DoesNotApplyALockedAssessmentsStructureEditThroughAnotherAssessment()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile first = SampleCases.RanchFlood(t.Store);
		AssessmentFile second = t.Store.CreateAssessment(first.Property.PropertyID, false);
		SaveContext edit = SaveContext.Batch(SaveVia.BulkEdit);
		first.Property.City = "Changed";
		first.Assessment.InspectorName = "First";
		t.Store.SaveAssessment(first, edit);
		second = t.Store.LoadAssessment(second.Assessment.AssessmentID);
		second.Assessment.InspectorName = "Second";
		t.Store.SaveAssessment(second, edit);
		t.Store.SetStatus(first.Assessment.AssessmentID, AssessmentStatus.Final);
		BulkResult undo = t.Store.RevertBatch(edit.BatchId);
		Assert.Contains(first.Assessment.AssessmentID, undo.Locked);
		Assert.Equal("Changed", t.Store.GetProperty(first.Property.PropertyID).City);
		Assert.Null(t.Store.LoadAssessment(second.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.False(t.Store.ListBatches().Single(b => b.BatchId == edit.BatchId).Reverted);
	}

	[Fact]
	public void RevertBatch_CombinesAssessmentAndStandaloneHistoryForTheSameStructure()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		SaveContext edit = SaveContext.Batch(SaveVia.BulkEdit);
		file.Property.City = "First";
		file.Assessment.InspectorName = "Edited";
		t.Store.SaveAssessment(file, edit);
		PropertyRecord property = t.Store.GetProperty(file.Property.PropertyID);
		property.City = "Second";
		t.Store.SaveProperty(property, edit);
		BulkResult undo = t.Store.RevertBatch(edit.BatchId);
		Assert.Equal(0, undo.ChangedSince);
		Assert.Equal("Exampleville", t.Store.GetProperty(property.PropertyID).City);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(file.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.True(t.Store.ListBatches().Single(b => b.BatchId == edit.BatchId).Reverted);
	}

	[Fact]
	public void RevertBatch_RollsBackAssessmentsWhenAStandalonePropertySaveFails()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile file = SampleCases.RanchFlood(t.Store);
		PropertyRecord other = t.Store.SaveProperty(new PropertyRecord { StreetName = "Other", StructureTypeID = 1 });
		SaveContext edit = SaveContext.Batch(SaveVia.BulkEdit);
		file.Assessment.InspectorName = "Edited";
		t.Store.SaveAssessment(file, edit);
		other.StreetName = "Changed";
		t.Store.SaveProperty(other, edit);
		using (SqliteConnection c = t.Database.Connect())
		{
			c.Execute($"CREATE TRIGGER fail_revert BEFORE UPDATE ON Property WHEN OLD.PropertyID = '{other.PropertyID:D}' BEGIN SELECT RAISE(ABORT, 'test failure'); END");
		}
		Assert.Throws<SqliteException>(() => t.Store.RevertBatch(edit.BatchId));
		Assert.Equal("Edited", t.Store.LoadAssessment(file.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.Equal("Changed", t.Store.GetProperty(other.PropertyID).StreetName);
		Assert.False(t.Store.ListBatches().Single(b => b.BatchId == edit.BatchId).Reverted);
	}

	[Fact]
	public void SearchFields_AreFemasList()
	{
		using TempDatabase t = new TempDatabase();
		List<SearchField> fields = t.Store.SearchFields();
		Assert.Equal(t.Store.Reference.OfType(LookupTypes.SearchAndReplaceField).Count(), fields.Count);
		Assert.Contains(fields, f => f.Label == "Street Name" && f.IsText);
		Assert.Contains(fields, f => f.Label == "Assessment Date" && !f.IsText);
	}

	[Fact]
	public void Replace_ChangesOnlyTheMatch_KeepingCapitals()
	{
		using TempDatabase t = new TempDatabase();
		List<AssessmentFile> files = Three(t);
		t.Store.CreateAssessment(files[1].Property.PropertyID, false);   // a second assessment of Mill Creek: listed once
		SearchField street = t.Store.SearchFields().Single(f => f.Field.Member == nameof(PropertyRecord.StreetName));

		List<SearchMatch> preview = t.Store.PreviewReplace(street, "creek", "Brook");
		SearchMatch m = Assert.Single(preview);
		Assert.Equal("Mill Creek", m.Before);
		Assert.Equal("Mill Brook", m.After);      // FEMA's version gave "mill Brook"

		BulkResult r = t.Store.Replace(street, "creek", "Brook");
		Assert.Equal(1, r.Changed);
		Assert.Equal("Mill Brook", t.Store.GetProperty(files[1].Property.PropertyID).StreetName);
	}

	[Fact]
	public void Replace_NumbersAndDates_MatchTheWholeValue()
	{
		using TempDatabase t = new TempDatabase();
		Three(t);
		SearchField year = t.Store.SearchFields().Single(f => f.Field.Member == nameof(PropertyRecord.YearOfConstruction));
		Assert.Equal(3, t.Store.PreviewReplace(year, "1962", "1963").Count);
		Assert.Empty(t.Store.PreviewReplace(year, "196", "1963"));
		t.Store.Replace(year, "1962", "1963");
		Assert.All(t.Store.GetProperties(), p => Assert.Equal(1963, p.YearOfConstruction));
	}

	[Fact]
	public void Replace_ANumberTooLongForTheField_MatchesNothing()
	{
		using TempDatabase t = new TempDatabase();
		Three(t);
		SearchField year = t.Store.SearchFields().Single(f => f.Field.Member == nameof(PropertyRecord.YearOfConstruction));
		Assert.Empty(t.Store.PreviewReplace(year, "5135551234", "1963"));
		Assert.Empty(t.Store.PreviewReplace(year, "1962", "99999999999"));
	}
}
