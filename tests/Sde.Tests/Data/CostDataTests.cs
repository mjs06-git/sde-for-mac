using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Core.Records;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.Tests.Data;

/// <summary>Cost data sets: the CSV import's checks, finding a row for a structure, previewing and applying a set.</summary>
public class CostDataTests
{
	private static string Csv(SdeStore store, params string[] lines) =>
		string.Join("\n", new[] { "Structure type,Residence type,Stories,Structure use,Cost per sq ft" }.Concat(lines)).Replace("{res}", store.Reference.LookupName(92));

	private static CostDataSetRecord Save(SdeStore store, decimal ranchCost = 300m, decimal? factor = 1.1m, string name = "County 2026") =>
		store.SaveCostDataSet(name, 2026, "County schedule", factor, new[]
		{
			new CostDataRowRecord { StructureTypeID = 1, ResidenceTypeID = 92, CostPerSqFt = ranchCost },
			new CostDataRowRecord { StructureTypeID = 2, CostPerSqFt = 150m },
		});

	/// <summary>The ranch case valued by a market appraisal, so its percent damaged moves when the base cost does.</summary>
	private static AssessmentFile Ranch(SdeStore store) => store.Apply(SampleCases.RanchFlood(store).Assessment.AssessmentID, x =>
	{
		x.Assessment.ValueOfBuildingID = Sde.Core.LookupIds.ValueMarketAppraisal;
		x.Assessment.MarketAppraisal = 200000m;
	});

	// ───────────── CSV import ─────────────

	[Fact]
	public void Csv_ReadsRowsByHeader_InAnyColumnOrder()
	{
		using TempDatabase t = new TempDatabase();
		CostDataFile file = CostDataCsv.ReadCsv($"cost per sq ft;Structure Type;Residence Type\n$1,250.50;residential;{t.Store.Reference.LookupName(92)}\n99;Non-Residential;", t.Store.Reference);
		Assert.True(file.IsValid, string.Join("; ", file.Problems));
		Assert.Equal(2, file.Rows.Count);
		Assert.Equal((1, 92, 1250.50m), (file.Rows[0].StructureTypeID, file.Rows[0].ResidenceTypeID, file.Rows[0].CostPerSqFt));
		Assert.Equal((2, 0, 99m), (file.Rows[1].StructureTypeID, file.Rows[1].ResidenceTypeID, file.Rows[1].CostPerSqFt));
	}

	[Fact]
	public void Csv_ReportsEachBadRowWithItsNumber()
	{
		using TempDatabase t = new TempDatabase();
		CostDataFile file = CostDataCsv.ReadCsv(Csv(t.Store,
			"Residential,{res},,,120",           // row 2: fine
			"Garage,,,,120",                      // row 3: unknown building type
			"Residential,Castle,,,120",           // row 4: unknown residence type
			"Residential,{res},,,0",              // row 5: not above zero
			"Residential,{res},,,-5",             // row 6: negative
			"Residential,{res},,,abc",            // row 7: not a number
			"Non-Residential,{res},,,100",        // row 8: residence type on a non-residential row
			"Residential,{res},,,130"),           // row 9: same key as row 2
			t.Store.Reference);
		Assert.False(file.IsValid);
		Assert.Single(file.Rows);
		Assert.Equal(7, file.ProblemCount);
		Assert.StartsWith("Row 3:", file.Problems[0]);
		Assert.Contains("isn't a structure type", file.Problems[0]);
		Assert.StartsWith("Row 4:", file.Problems[1]);
		Assert.Contains("more than zero", file.Problems[2]);
		Assert.Contains("more than zero", file.Problems[3]);
		Assert.Contains("isn't a cost", file.Problems[4]);
		Assert.Contains("only applies to residential", file.Problems[5]);
		Assert.StartsWith("Row 9:", file.Problems[6]);
	}

	[Theory]
	[InlineData("Residential", "1 Story", "One Story (Standard)", 104)]
	[InlineData("Non-Residential", "One Story (Standard)", "1 Story", 101)]
	public void Csv_StoriesMustMatchTheStructureType(string structureType, string wrong, string correct, int storiesId)
	{
		using TempDatabase t = new TempDatabase();
		CostDataFile rejected = CostDataCsv.ReadCsv(Csv(t.Store, $"{structureType},,{wrong},,120"), t.Store.Reference);
		Assert.Empty(rejected.Rows);
		string problem = Assert.Single(rejected.Problems);
		Assert.StartsWith("Row 2:", problem);
		Assert.Contains($"\"{wrong}\"", problem);
		Assert.Contains(correct, problem);

		CostDataFile accepted = CostDataCsv.ReadCsv(Csv(t.Store, $"{structureType},,{correct},,120", $"{structureType},,Any,,130"), t.Store.Reference);
		Assert.True(accepted.IsValid, string.Join("\n", accepted.Problems));
		Assert.Equal(new[] { storiesId, 0 }, accepted.Rows.Select(row => row.StoriesID));
	}

	[Theory]
	[InlineData("1,250", 1250)]
	[InlineData("1,250.75", 1250.75)]
	[InlineData("12,50", 0)]
	[InlineData("1,25", 0)]
	public void Csv_CommasAreOnlyUsThousandsSeparators(string cost, double expected)
	{
		using TempDatabase t = new TempDatabase();
		CostDataFile file = CostDataCsv.ReadCsv($"Structure type,Cost per sq ft\nResidential,\"{cost}\"\n", t.Store.Reference);
		if (expected == 0)
		{
			Assert.Empty(file.Rows);
			Assert.Contains("use a decimal point", Assert.Single(file.Problems));
		}
		else
		{
			Assert.Equal((decimal)expected, Assert.Single(file.Rows).CostPerSqFt);
		}
	}

	[Fact]
	public void Csv_RefusesAFileWithoutTheRequiredColumnsOrRows()
	{
		using TempDatabase t = new TempDatabase();
		Assert.Contains("name the columns", Assert.Single(CostDataCsv.ReadCsv("Stories,Cost per sq ft\n1,100", t.Store.Reference).Problems));
		Assert.Contains("empty", Assert.Single(CostDataCsv.ReadCsv("", t.Store.Reference).Problems));
		Assert.False(CostDataCsv.ReadCsv(Csv(t.Store), t.Store.Reference).IsValid);
	}

	// ───────────── Lookup by building characteristics ─────────────

	[Fact]
	public void Find_PicksTheMostSpecificRowThatFits()
	{
		PropertyRecord ranch = new PropertyRecord { StructureTypeID = 1, ResidenceTypeID = 92, StoryTypeID = 104 };
		CostDataRowRecord any = new CostDataRowRecord { StructureTypeID = 1, CostPerSqFt = 100m };
		CostDataRowRecord stories = new CostDataRowRecord { StructureTypeID = 1, StoriesID = 104, CostPerSqFt = 110m };
		CostDataRowRecord residence = new CostDataRowRecord { StructureTypeID = 1, ResidenceTypeID = 92, CostPerSqFt = 120m };
		CostDataRowRecord both = new CostDataRowRecord { StructureTypeID = 1, ResidenceTypeID = 92, StoriesID = 104, CostPerSqFt = 130m };
		CostDataRowRecord other = new CostDataRowRecord { StructureTypeID = 1, ResidenceTypeID = 93, CostPerSqFt = 999m };
		CostDataRowRecord nonRes = new CostDataRowRecord { StructureTypeID = 2, CostPerSqFt = 999m };

		Assert.Same(both, CostDataRowRecord.Find(new[] { any, stories, residence, both, other, nonRes }, ranch));
		Assert.Same(residence, CostDataRowRecord.Find(new[] { any, stories, residence, other }, ranch));
		Assert.Same(stories, CostDataRowRecord.Find(new[] { any, stories, other, nonRes }, ranch));
		Assert.Same(any, CostDataRowRecord.Find(new[] { any, other, nonRes }, ranch));
		Assert.Null(CostDataRowRecord.Find(new[] { other, nonRes }, ranch));
	}

	[Fact]
	public void Find_ForNonResidential_UsesTheStructureUse()
	{
		PropertyRecord shop = new PropertyRecord { StructureTypeID = 2, StructureUseID = 7, ResidenceTypeID = 92 };
		CostDataRowRecord any = new CostDataRowRecord { StructureTypeID = 2, CostPerSqFt = 100m };
		CostDataRowRecord use = new CostDataRowRecord { StructureTypeID = 2, StructureUseID = 7, CostPerSqFt = 140m };
		CostDataRowRecord elsewhere = new CostDataRowRecord { StructureTypeID = 2, StructureUseID = 8, CostPerSqFt = 999m };
		Assert.Same(use, CostDataRowRecord.Find(new[] { any, use, elsewhere }, shop));
		Assert.Same(any, CostDataRowRecord.Find(new[] { any, elsewhere }, shop));
	}

	[Fact]
	public void SavedSet_ComesBackWithItsRows_AndNamesAreUnique()
	{
		using TempDatabase t = new TempDatabase();
		CostDataSetRecord set = Save(t.Store);
		StoredCostData stored = t.Store.GetCostDataSet(set.SetID);
		Assert.Equal(("County 2026", 2026, 2, 1.1m), (stored.Set.Name, stored.Set.Year, stored.Rows.Count, stored.Set.GeographicFactor));
		Assert.Equal(300m, stored.Rows.Single(r => r.StructureTypeID == 1).CostPerSqFt);
		Assert.Throws<ArgumentException>(() => Save(t.Store, name: "county 2026"));
		Assert.True(t.Store.DeleteCostDataSet(set.SetID));
		Assert.Null(t.Store.GetCostDataSet(set.SetID));
		Assert.Empty(t.Store.GetCostDataSets());
	}

	// ───────────── Preview and apply ─────────────

	[Fact]
	public void Preview_ShowsOldAndNew_AndLeavesTheDatabaseAlone()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = Ranch(t.Store);
		Guid id = f.Assessment.AssessmentID;
		AssessmentFile before = t.Store.LoadAssessment(id);
		int historyBefore = t.Store.GetHistory(id).Count;
		CostDataSetRecord set = Save(t.Store);

		CostDataPreview preview = t.Store.PreviewCostData(new[] { id }, set.SetID);

		CostDataPreviewRow row = Assert.Single(preview.Rows);
		Assert.Equal(CostApplyOutcome.Change, row.Outcome);
		Assert.Equal((118.75m, 300m), (row.OldBaseCost, row.NewBaseCost));
		Assert.Equal(before.Assessment.PercentDamage, row.OldPercent);
		Assert.NotEqual(row.OldPercent, row.NewPercent);
		AssessmentFile after = t.Store.LoadAssessment(id);
		Assert.Equal(before.Assessment.BaseCost, after.Assessment.BaseCost);
		Assert.Equal(before.Assessment.PercentDamage, after.Assessment.PercentDamage);
		Assert.Equal(before.Assessment.CostData, after.Assessment.CostData);
		Assert.Equal(historyBefore, t.Store.GetHistory(id).Count);
	}

	[Fact]
	public void Apply_ChangesOnlyUnlockedAssessments_InOneBatch_AndRecalculates()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile a = Ranch(t.Store);
		AssessmentFile b = Ranch(t.Store);
		AssessmentFile final = Ranch(t.Store);
		t.Store.SetStatus(final.Assessment.AssessmentID, AssessmentStatus.Final);
		Guid[] ids = { a.Assessment.AssessmentID, b.Assessment.AssessmentID, final.Assessment.AssessmentID };
		CostDataSetRecord set = Save(t.Store);
		CostDataPreview preview = t.Store.PreviewCostData(ids, set.SetID);
		Assert.Equal((2, 1), (preview.Changing, preview.Locked));
		CostDataPreviewRow first = preview.Rows.Single(r => r.AssessmentID == a.Assessment.AssessmentID);

		BulkResult result = t.Store.ApplyCostData(ids, set.SetID);

		Assert.Equal(2, result.Changed);
		Assert.Equal(final.Assessment.AssessmentID, Assert.Single(result.Locked));
		AssessmentRecord saved = t.Store.LoadAssessment(a.Assessment.AssessmentID).Assessment;
		Assert.Equal((300m, 1.1m, "County 2026"), (saved.BaseCost, saved.GeographicAdjustment, saved.CostData));
		Assert.Equal(set.ImportedOn.Date, saved.CostDataDate);
		Assert.Equal(first.NewPercent, saved.PercentDamage);
		Assert.NotEqual(first.OldPercent, saved.PercentDamage);
		Assert.Equal(118.75m, t.Store.LoadAssessment(final.Assessment.AssessmentID).Assessment.BaseCost);
		string batch = Assert.Single(t.Store.GetHistory(a.Assessment.AssessmentID), h => h.Via == SaveVia.CostData && h.Field == "Assessment.BaseCost").BatchId;
		Assert.Equal(batch, Assert.Single(t.Store.GetHistory(b.Assessment.AssessmentID), h => h.Via == SaveVia.CostData && h.Field == "Assessment.BaseCost").BatchId);
		Assert.DoesNotContain(t.Store.GetHistory(final.Assessment.AssessmentID), h => h.Via == SaveVia.CostData);
	}

	[Fact]
	public void Apply_LeavesAlone_AStructureTheSetHasNoRowFor()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = Ranch(t.Store);
		CostDataSetRecord set = t.Store.SaveCostDataSet("Commercial only", null, null, null, new[] { new CostDataRowRecord { StructureTypeID = 2, CostPerSqFt = 150m } });
		Guid[] ids = { f.Assessment.AssessmentID };
		Assert.Equal(1, t.Store.PreviewCostData(ids, set.SetID).NoMatch);
		BulkResult result = t.Store.ApplyCostData(ids, set.SetID);
		Assert.Equal(0, result.Changed);
		Assert.Equal(118.75m, t.Store.LoadAssessment(f.Assessment.AssessmentID).Assessment.BaseCost);
	}

	[Fact]
	public void Preview_CountsCrossings_OfTheDatabasesThreshold()
	{
		using TempDatabase t = new TempDatabase();
		Guid[] ids = { Ranch(t.Store).Assessment.AssessmentID };
		CostDataSetRecord set = Save(t.Store, ranchCost: 90m);   // 48.5% before, 43.7% after
		CostDataPreview fema = t.Store.PreviewCostData(ids, set.SetID);
		Assert.Equal((50m, 0), (fema.SubstantialPercent, fema.Crossing));

		t.Store.SetMethods(new Sde.Core.MethodsSettings { SubstantialPercent = 45m, ClosePercent = 35m });
		CostDataPreview community = t.Store.PreviewCostData(ids, set.SetID);

		Assert.Equal((45m, 1), (community.SubstantialPercent, community.Crossing));
		CostDataPreviewRow row = Assert.Single(community.Rows);
		Assert.Equal((DeterminationClass.Substantial, DeterminationClass.Close), (row.OldClass, row.NewClass));
	}
}
