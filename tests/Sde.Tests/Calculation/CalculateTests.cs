using System.Globalization;
using Newtonsoft.Json;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;

namespace Sde.Tests.Calculation;

/// <summary>
/// <see cref="AssessmentCalculator.Calculate"/> against <see cref="AssessmentCalculator.Recalculate"/> on random assessments,
/// and rules FEMA's engine always keeps. Needs no answer key, so it runs on every CI machine.
/// </summary>
public class CalculateTests(TempDatabase db) : IClassFixture<TempDatabase>
{
	private AssessmentCalculator Calc => db.Store.Calculator;

	private AssessmentScenarios Scenarios(int seed) => new AssessmentScenarios(seed, Calc, db.Store.Reference);

	public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 100).Select(seed => new object[] { seed });

	[Fact]
	public void Calculate_GivesWhatRecalculateStores_AndChangesNothing()
	{
		AssessmentScenarios scenarios = Scenarios(0);
		List<string> failures = new();
		Dictionary<Determination, int> outcomes = new();
		for (int n = 0; n < 5000; n++)
		{
			AssessmentFile file = scenarios.Next();
			string before = JsonConvert.SerializeObject(file);
			CalculationResult result = Calc.Calculate(file);
			if (JsonConvert.SerializeObject(file) != before)
			{
				failures.Add($"#{n}: Calculate changed the file");
				continue;
			}
			Calc.Recalculate(file);
			string expected = Stored(file);
			string actual = Describe(result);
			if (expected != actual)
			{
				failures.Add($"#{n}\n  Recalculate: {expected}\n  Calculate:   {actual}");
			}
			if ((result.Determination == Determination.Incomplete) == result.MissingInputs.IsEmpty)
			{
				failures.Add($"#{n}: {result.Determination} with {result.MissingInputs.Length} missing inputs");
			}
			outcomes[result.Determination] = outcomes.GetValueOrDefault(result.Determination) + 1;
		}
		Assert.True(failures.Count == 0, $"{failures.Count} mismatches, first: {failures.FirstOrDefault()}");
		// The random assessments must reach every outcome, not just "Data Entry Incomplete".
		foreach (Determination d in Enum.GetValues<Determination>())
		{
			Assert.True(outcomes.GetValueOrDefault(d) > 150, string.Join(", ", outcomes.Select(kv => $"{kv.Key}={kv.Value}")));
		}
	}

	[Theory]
	[MemberData(nameof(Seeds))]
	public void MoreDamage_NeverLowersThePercent(int seed)
	{
		AssessmentFile file = Scenarios(seed).Next();
		Calc.NormalizeRows(file);
		// Negative adjustments larger than the base cost make every element's damage negative; FEMA's engine allows it.
		if (Calc.Calculate(file).TotalReplacementCost < 0m)
		{
			return;
		}
		foreach (ElementPercentageRecord element in file.ElementPercentages)
		{
			decimal kept = element.UserDamage;
			decimal last = decimal.MinValue;
			foreach (decimal damage in new[] { 0m, 0.01m, 12.5m, 49.99m, 50m, 99.99m, 100m })
			{
				element.UserDamage = damage;
				decimal percent = Calc.Calculate(file).PercentDamage;
				Assert.True(percent >= last, $"seed {seed}, element {element.CalcID} at {damage}%: {percent} after {last}");
				last = percent;
			}
			element.UserDamage = kept;
		}
	}

	[Theory]
	[MemberData(nameof(Seeds))]
	public void Percent_IsCappedAt100(int seed)
	{
		AssessmentFile file = Scenarios(seed).Next();
		Assert.True(Calc.Calculate(file).PercentDamage <= 100m);

		// Everything destroyed in a 90% depreciated building: the damage is about ten times the value, unless FEMA's
		// tables have no element shares for this building selection.
		Calc.NormalizeRows(file);
		file.ElementPercentages.ForEach(e => e.UserDamage = 100m);
		AssessmentRecord a = file.Assessment;
		(a.DepreciationValue, a.ValueOfBuildingID, a.CostOfRepairsID, a.PhysicalDamage) = (90m, LookupIds.ValueComputedAcv, LookupIds.RepairComputedDamages, false);
		CalculationResult result = Calc.Calculate(file);
		if (result.ComputedActualCashValue > 0m && result.ComputedDamages > result.ComputedActualCashValue)
		{
			Assert.Equal((100m, Determination.Substantial), (result.PercentDamage, result.Determination));
		}
	}

	[Theory]
	[MemberData(nameof(Seeds))]
	public void UndeterminedDamage_GivesZero(int seed)
	{
		AssessmentFile file = Scenarios(seed).Next();
		IReadOnlyList<LookupRecord> reasons = db.Store.Reference.OfType(LookupTypes.UndeterminedDamageType);
		LookupRecord reason = reasons[seed % reasons.Count];
		file.Assessment.PhysicalDamage = true;
		file.Assessment.UndeterminedDamageTypeID = reason.LookupID;

		CalculationResult result = Calc.Calculate(file);

		Assert.Equal((Determination.Undetermined, 0m, reason.LookupFieldName), (result.Determination, result.PercentDamage, result.DamageMessage));
	}

	[Theory]
	[MemberData(nameof(Seeds))]
	public void MissingValueBasis_GivesIncomplete(int seed)
	{
		AssessmentFile file = Scenarios(seed).Next();
		file.Assessment.PhysicalDamage = false;
		file.Assessment.ValueOfBuildingID = new int?[] { null, 0, 999 }[seed % 3];

		CalculationResult result = Calc.Calculate(file);

		Assert.Equal((ValueBasis.None, Determination.Incomplete, Determinations.IncompleteMessage, 0m),
			(result.ValueBasis, result.Determination, result.DamageMessage, result.PercentDamage));
	}

	[Fact]
	public void Trace_AddsUpToTheResult_AndExplainsEveryOutcome()
	{
		AssessmentScenarios scenarios = Scenarios(1);
		for (int n = 0; n < 1000; n++)
		{
			AssessmentFile file = scenarios.Next();
			CalculationResult r = Calc.Calculate(file);
			Assert.Equal(TraceStepKind.BaseCost, r.Trace[0].Kind);
			Assert.Equal(TraceStepKind.PercentDamaged, r.Trace[^1].Kind);
			Assert.Equal(r.Elements.Select(e => e.DamagedValue), r.Trace.Where(s => s.Kind == TraceStepKind.Element).Select(s => s.Value.Value));
			Assert.Equal(
				(r.TotalAdjustments, r.TotalReplacementCost, r.ComputedDamages, r.ComputedActualCashValue, r.BuildingValue, r.RepairCost),
				(r.Step(TraceStepKind.TotalAdjustments).Value, r.Step(TraceStepKind.ReplacementCost).Value, r.Step(TraceStepKind.ComputedDamages).Value,
					r.Step(TraceStepKind.ActualCashValue).Value, r.Step(TraceStepKind.BuildingValue).Value, r.Step(TraceStepKind.RepairCost).Value));
			Assert.Equal(r.Determination == Determination.Incomplete ? null : r.PercentDamage, r.Step(TraceStepKind.PercentDamaged).Value);

			IReadOnlyList<string> why = ResultExplainer.Explain(r, file.Assessment, db.Store.Reference);
			Assert.DoesNotContain(why, l => l.Contains('\u2014'));
			Assert.Contains(why, l => r.Determination switch
			{
				Determination.Incomplete => l.StartsWith("There's no percentage yet", StringComparison.Ordinal),
				Determination.Undetermined => l.StartsWith("Damage is marked undetermined", StringComparison.Ordinal),
				_ => l.StartsWith("Percent damaged = ", StringComparison.Ordinal),
			});
		}
	}

	[Fact]
	public void Explanation_UsesTheThresholdItIsGiven()
	{
		AssessmentFile ranch = SampleCases.RanchFlood(db.Store);
		CalculationResult r = Calc.Calculate(ranch);
		Assert.Equal(75.0m, r.PercentDamage);
		Assert.Contains(ResultExplainer.Explain(r, ranch.Assessment, db.Store.Reference), l => l.Contains("at or above the 50% threshold"));
		Assert.Contains(ResultExplainer.Explain(r, ranch.Assessment, db.Store.Reference, 80m), l => l.Contains("below the 80% threshold"));
	}

	[Fact]
	public void Incomplete_ListsWhatTheEngineIsWaitingFor()
	{
		AssessmentFile file = AssessmentFile.CreateNew(new PropertyRecord { StructureTypeID = 1 });
		AssessmentRecord a = file.Assessment;
		string[] Missing() => Calc.Calculate(file).MissingInputs.Select(m => m.Member).ToArray();

		Assert.Equal(new[] { "BaseCost", "SquareFootage", "GeographicAdjustment" }, Missing());
		a.ValueOfBuildingID = LookupIds.ValueMarketAppraisal;
		Assert.Equal(new[] { "MarketAppraisal" }, Missing());
		(a.ValueOfBuildingID, a.TaxAssessedValue) = (LookupIds.ValueAdjustedTax, 150_000m);
		Assert.Equal(new[] { "FactorAdjustment" }, Missing());
		a.ValueOfBuildingID = 999;
		Assert.Equal(new[] { "ValueOfBuildingID" }, Missing());
		(a.ValueOfBuildingID, a.BaseCost, file.Property.SquareFootage, a.GeographicAdjustment, a.DepreciationValue) = (LookupIds.ValueComputedAcv, 120m, 1500m, 1m, 100m);
		Assert.Equal(new[] { "DepreciationValue" }, Missing());

		a.DepreciationValue = 20m;
		CalculationResult result = Calc.Calculate(file);
		Assert.NotEqual(Determination.Incomplete, result.Determination);
		Assert.Empty(result.MissingInputs);

		a.ValueOfBuildingID = null;
		ValidationIssue issue = Calc.Calculate(file).MissingInputs.Single().ToIssue();
		Assert.Equal((IssueSeverity.Required, "Result", "Building value basis", "Assessment"), (issue.Severity, issue.Tab, issue.FieldName, issue.Model));
	}

	/// <summary>What Recalculate stored, in the order <see cref="Describe"/> lists a result.</summary>
	private static string Stored(AssessmentFile f)
	{
		AssessmentRecord a = f.Assessment;
		Assert.Equal(a.TotalReplacementCost, a.ReplacementCost);
		Assert.Equal(a.ComputedDamages, a.TotalEstimatedDamages);
		Determination determination = a.DamageMessage switch
		{
			Determinations.SubstantialMessage => Determination.Substantial,
			Determinations.NotSubstantialMessage => Determination.NotSubstantial,
			Determinations.IncompleteMessage => Determination.Incomplete,
			_ => Determination.Undetermined,
		};
		return Line(
			a.ValueOfBuildingID is 390 or 391 or 392 ? a.ValueOfBuildingID : 0, a.CostOfRepairsID is 393 or 394 or 395 ? a.CostOfRepairsID : 0, determination,
			a.DamageMessage, a.PercentDamage, a.RepairReconstructPercent, a.TotalAdjustments, a.ReplacementCostSqFt, a.TotalReplacementCost,
			a.ComputedActualCashValue, a.ComputedDamages,
			Rows(f.CostAdjustments.Select(c => Line(c.CostAdjustmentLookupID, c.TotalCost))),
			Rows(f.AdditionalAdjustments.Select(x => Line(x.zOrder, x.TotalCost))),
			Rows(f.ElementPercentages.Select(e => Line(e.CalcID, e.ElementName, e.ElementPercentage, e.ItemCost, e.DamageValues))));
	}

	private static string Describe(CalculationResult r) => Line(
		(int)r.ValueBasis, (int)r.RepairBasis, r.Determination,
		r.DamageMessage, r.PercentDamage, r.RepairReconstructPercent, r.TotalAdjustments, r.ReplacementCostSqFt, r.TotalReplacementCost,
		r.ComputedActualCashValue, r.ComputedDamages,
		Rows(r.CostAdjustments.Select(c => Line(c.Id, c.TotalCost))),
		Rows(r.AdditionalAdjustments.Select(x => Line(x.Id, x.TotalCost))),
		Rows(r.Elements.Select(e => Line(e.CalcID, e.Name, e.Percentage, e.ItemCost, e.DamagedValue))));

	// Invariant text keeps each decimal's scale, so 12.5 and 12.50 differ, as stored text would.
	private static string Line(params object[] values) => string.Join(" ", values.Select(v => v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture)));

	private static string Rows(IEnumerable<string> rows) => "[" + string.Join(", ", rows) + "]";
}
