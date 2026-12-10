using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Set Tax Factors: the factor by damage year, the preview, and the one-batch bulk save.</summary>
public class TaxFactorTests
{
	private static Guid Make(TempDatabase t, string street, DateTime? damaged, int basis, decimal? factor)
	{
		PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "7", StreetName = street, StructureTypeID = 1, SquareFootage = 1200m, YearOfConstruction = 1980 });
		AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
		f.Assessment.DateDamageOccurred = damaged;
		f.Assessment.ValueOfBuildingID = basis;
		f.Assessment.TaxAssessedValue = 90000m;
		f.Assessment.FactorAdjustment = factor;
		t.Store.SaveAssessment(f);
		return f.Assessment.AssessmentID;
	}

	[Fact]
	public void Factors_AreStoredByYear_AndBadOnesAreLeftOut()
	{
		using TempDatabase t = new TempDatabase();
		Assert.Empty(t.Store.GetTaxFactors());
		t.Store.SetTaxFactors(new Dictionary<int, decimal> { [2025] = 1.256m, [2024] = 1.1m, [2023] = 0m, [1800] = 1m });
		Dictionary<int, decimal> stored = t.Store.GetTaxFactors();
		Assert.Equal(new[] { 2024, 2025 }, stored.Keys.Order());
		Assert.Equal(1.26m, stored[2025]);
		t.Store.SetTaxFactors(null);
		Assert.Empty(t.Store.GetTaxFactors());
	}

	[Fact]
	public void Plan_ListsOnlyBlankFactorsOnTheTaxBasis_WithAYearFactor_AndChangesNothing()
	{
		using TempDatabase t = new TempDatabase();
		Guid a = Make(t, "Elm", new DateTime(2025, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid b = Make(t, "Oak", new DateTime(2024, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid noYear = Make(t, "Ash", new DateTime(2023, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid noDate = Make(t, "Fir", null, LookupIds.ValueAdjustedTax, null);
		Guid filled = Make(t, "Pine", new DateTime(2025, 6, 1), LookupIds.ValueAdjustedTax, 1.5m);
		Guid acv = Make(t, "Birch", new DateTime(2025, 6, 1), LookupIds.ValueComputedAcv, null);
		Guid[] all = { a, b, noYear, noDate, filled, acv };
		Dictionary<int, decimal> factors = new() { [2025] = 1.2m, [2024] = 1.1m };

		TaxFactorPlan plan = t.Store.PlanTaxFactors(all, factors);
		Assert.Equal(new[] { (a, 2025, 1.2m), (b, 2024, 1.1m) }, plan.Changes.Select(c => (c.AssessmentID, c.Year, c.Factor)).OrderByDescending(c => c.Year));
		Assert.Equal((1, 1, 2), (plan.NoFactorForYear, plan.NoDamageDate, plan.NotApplicable));
		Assert.Contains("7 Elm", plan.Changes.Single(c => c.AssessmentID == a).Address);
		Assert.Null(t.Store.LoadAssessment(a).Assessment.FactorAdjustment);
	}

	[Fact]
	public void Apply_FillsTheFactors_InOneBatch_SkipsFinal_AndRevertsAsOne()
	{
		using TempDatabase t = new TempDatabase();
		Guid a = Make(t, "Elm", new DateTime(2025, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid b = Make(t, "Oak", new DateTime(2024, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid locked = Make(t, "Ash", new DateTime(2025, 6, 1), LookupIds.ValueAdjustedTax, null);
		Guid filled = Make(t, "Pine", new DateTime(2025, 6, 1), LookupIds.ValueAdjustedTax, 1.5m);
		t.Store.SetStatus(locked, AssessmentStatus.Final);
		Guid[] all = { a, b, locked, filled };
		Dictionary<int, decimal> factors = new() { [2025] = 1.2m, [2024] = 1.1m };

		Assert.Equal(1, t.Store.PlanTaxFactors(all, factors).Locked);
		BulkResult r = t.Store.ApplyTaxFactors(all, factors, SaveContext.Batch(SaveVia.BulkEdit, "Set tax factors"));
		Assert.Equal(2, r.Changed);
		Assert.Equal(new[] { locked }, r.Locked);
		Assert.Equal(1.2m, t.Store.LoadAssessment(a).Assessment.FactorAdjustment);
		Assert.Equal(1.1m, t.Store.LoadAssessment(b).Assessment.FactorAdjustment);
		Assert.Null(t.Store.LoadAssessment(locked).Assessment.FactorAdjustment);
		Assert.Equal(1.5m, t.Store.LoadAssessment(filled).Assessment.FactorAdjustment);
		// The value now follows from the factor, and the factors are kept for next time.
		Assert.Equal(108000m, t.Store.LoadAssessment(a).Assessment.TaxAssessedValue * 1.2m);
		Assert.Equal(1.2m, t.Store.GetTaxFactors()[2025]);
		Assert.Equal(2, t.Store.GetBatch(r.BatchId).Count(h => h.Field == "Assessment.FactorAdjustment"));

		BulkResult back = t.Store.RevertBatch(r.BatchId);
		Assert.Equal(2, back.Changed);
		Assert.Null(t.Store.LoadAssessment(a).Assessment.FactorAdjustment);
	}
}
