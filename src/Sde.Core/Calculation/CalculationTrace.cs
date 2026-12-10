using System.Collections.Immutable;
using Sde.Calculation.Models;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>What a trace step works out, so a reader can find a step without matching its label.</summary>
public enum TraceStepKind
{
	BaseCost,
	/// <summary>One cost adjustment or additional adjustment line with a quantity or a unit cost.</summary>
	Adjustment,
	TotalAdjustments,
	ReplacementCost,
	ReplacementCostPerSqFt,
	/// <summary>One building element's damaged value.</summary>
	Element,
	ComputedDamages,
	ActualCashValue,
	AdjustedTaxValue,
	BuildingValue,
	RepairCost,
	PercentDamaged,
}

/// <summary>One named number a step uses, as entered or as an earlier step gave it.</summary>
public sealed record TraceInput(string Name, decimal? Value);

/// <summary>
/// One step of FEMA's calculation: what it is, how it is worked out, from what, and its value (money to the cent and
/// percentages to 0.1, as stored). Steps come in the engine's order.
/// </summary>
public sealed record TraceStep(TraceStepKind Kind, string Label, string Formula, ImmutableArray<TraceInput> Inputs, decimal? Value);

/// <summary>Builds the trace from a calculated copy and the engine's own figures.</summary>
internal static class CalculationTrace
{
	public static ImmutableArray<TraceStep> Build(AssessmentFile file, DataInputOutputModel raw, CalculationResult result, ReferenceData reference)
	{
		AssessmentRecord a = file.Assessment;
		decimal? baseCost = AssessmentCalculator.Money(raw.Cost);
		ImmutableArray<TraceStep>.Builder steps = ImmutableArray.CreateBuilder<TraceStep>();
		steps.Add(Step(TraceStepKind.BaseCost, "Base replacement cost", "base cost per sq ft × square feet × geographic adjustment", baseCost,
			("Base cost per sq ft", a.BaseCost), ("Square feet", file.Property.SquareFootage), ("Geographic adjustment", a.GeographicAdjustment)));
		foreach (CostAdjustmentResultRecord c in file.CostAdjustments.Where(c => (c.Quantity ?? 0m) != 0m || (c.UnitCost ?? 0m) != 0m))
		{
			steps.Add(Line(reference.LookupName(c.CostAdjustmentLookupID) ?? "Adjustment", c.Quantity, c.UnitCost, c.TotalCost));
		}
		foreach (AdditionalAdjustmentRecord x in file.AdditionalAdjustments.Where(x => (x.Quantity ?? 0m) != 0m || (x.UnitCost ?? 0m) != 0m))
		{
			steps.Add(Line(string.IsNullOrWhiteSpace(x.AdjustmentName) ? "Other adjustment" : x.AdjustmentName.Trim(), x.Quantity, x.UnitCost, x.TotalCost));
		}
		steps.Add(Step(TraceStepKind.TotalAdjustments, "Total adjustments", "the sum of the adjustment lines", result.TotalAdjustments));
		steps.Add(Step(TraceStepKind.ReplacementCost, "Total replacement cost", "base replacement cost + total adjustments", result.TotalReplacementCost,
			("Base replacement cost", baseCost), ("Total adjustments", result.TotalAdjustments)));
		steps.Add(Step(TraceStepKind.ReplacementCostPerSqFt, "Replacement cost per sq ft", "total replacement cost ÷ square feet", result.ReplacementCostSqFt,
			("Total replacement cost", result.TotalReplacementCost), ("Square feet", file.Property.SquareFootage)));
		for (int i = 0; i < result.Elements.Length; i++)
		{
			ElementResult e = result.Elements[i];
			steps.Add(Step(TraceStepKind.Element, e.Name, "share of the replacement cost × total replacement cost × % damaged", e.DamagedValue,
				("Share of the replacement cost", e.Percentage), ("Total replacement cost", result.TotalReplacementCost), ("% damaged", e.PercentDamaged)));
		}
		steps.Add(Step(TraceStepKind.ComputedDamages, "Computed damages", "the sum of the elements' damaged values", result.ComputedDamages));
		steps.Add(Step(TraceStepKind.ActualCashValue, "Actual cash value", "total replacement cost × (100% - depreciation)", result.ComputedActualCashValue,
			("Total replacement cost", result.TotalReplacementCost), ("Depreciation", a.DepreciationValue)));
		steps.Add(Step(TraceStepKind.AdjustedTaxValue, "Adjusted tax assessed value", "tax assessed value × factor adjustment", AssessmentCalculator.Money(raw.AdjTaxAssessedValue),
			("Tax assessed value", a.TaxAssessedValue), ("Factor adjustment", a.FactorAdjustment)));
		steps.Add(Step(TraceStepKind.BuildingValue, "Building value", reference.LookupName(a.ValueOfBuildingID) ?? "no building value basis chosen", result.BuildingValue));
		steps.Add(Step(TraceStepKind.RepairCost, "Repair cost", reference.LookupName(a.CostOfRepairsID) ?? "no repair cost basis chosen", result.RepairCost));
		steps.Add(Step(TraceStepKind.PercentDamaged, "Percent damaged", "repair cost ÷ building value, at most 100%",
			result.Determination == Determination.Incomplete ? null : result.PercentDamage,
			("Repair cost", result.RepairCost), ("Building value", result.BuildingValue)));
		return steps.ToImmutable();
	}

	/// <summary>The building value the percentage divides by, as the engine takes it for the chosen basis; null with no basis.</summary>
	public static decimal? BuildingValue(AssessmentRecord a, DataInputOutputModel raw) => a.ValueOfBuildingID switch
	{
		LookupIds.ValueComputedAcv => a.ComputedActualCashValue,
		LookupIds.ValueMarketAppraisal => a.MarketAppraisal,
		LookupIds.ValueAdjustedTax => AssessmentCalculator.Money(raw.AdjTaxAssessedValue),
		_ => null,
	};

	/// <summary>The repair cost the percentage uses for the chosen basis; null with no basis.</summary>
	public static decimal? RepairCost(AssessmentRecord a) => a.CostOfRepairsID switch
	{
		LookupIds.RepairComputedDamages => a.ComputedDamages,
		LookupIds.RepairContractorEstimate => a.ContractorEstimate,
		LookupIds.RepairCommunityEstimate => a.CommunityEstimate,
		_ => null,
	};

	private static TraceStep Line(string name, decimal? quantity, decimal? unitCost, decimal? total) =>
		Step(TraceStepKind.Adjustment, name, "quantity × unit cost", total, ("Quantity", quantity), ("Unit cost", unitCost));

	private static TraceStep Step(TraceStepKind kind, string label, string formula, decimal? value, params (string Name, decimal? Value)[] inputs) =>
		new TraceStep(kind, label, formula, inputs.Select(i => new TraceInput(i.Name, i.Value)).ToImmutableArray(), value);
}
