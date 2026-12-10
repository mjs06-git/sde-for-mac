using System.Collections.Immutable;

namespace Sde.Core.Calculation;

/// <summary>The building value the percent damaged divides by (Lookup type 25). None when no basis is chosen, or one FEMA's engine ignores.</summary>
public enum ValueBasis
{
	None = 0,
	ComputedAcv = LookupIds.ValueComputedAcv,
	MarketAppraisal = LookupIds.ValueMarketAppraisal,
	AdjustedTax = LookupIds.ValueAdjustedTax,
}

/// <summary>The repair cost that is divided by the building value (Lookup type 26). None when no basis is chosen, or one FEMA's engine ignores.</summary>
public enum RepairBasis
{
	None = 0,
	ComputedDamages = LookupIds.RepairComputedDamages,
	ContractorEstimate = LookupIds.RepairContractorEstimate,
	CommunityEstimate = LookupIds.RepairCommunityEstimate,
}

/// <summary>FEMA's determination, as its engine's damage message states it. The "close" band is ours, not FEMA's: see <see cref="Assessments.DeterminationClass"/>.</summary>
public enum Determination
{
	/// <summary>"Data Entry Incomplete": no building value to divide by (no basis, or a value of 0 or less).</summary>
	Incomplete,
	/// <summary>The inspector gave a reason the damage can't be determined. The message is that reason and the percent is 0.</summary>
	Undetermined,
	/// <summary>"Not Substantially Damaged": under 50% before rounding.</summary>
	NotSubstantial,
	/// <summary>"Substantially Damaged": 50% or more before rounding.</summary>
	Substantial,
}

/// <summary>One building element: its share of the replacement cost (percent), the % damaged entered, and its cost and damage in dollars, as stored.</summary>
public sealed record ElementResult(int CalcID, string Name, decimal Percentage, decimal PercentDamaged, decimal ItemCost, decimal DamagedValue);

/// <summary>One adjustment line's total, as stored. Id is the cost adjustment's lookup ID, or the additional adjustment's zOrder.</summary>
public sealed record AdjustmentResult(int Id, decimal? TotalCost);

/// <summary>
/// What FEMA's engine gives for an assessment, exactly as <see cref="Assessments.AssessmentCalculator.Recalculate"/> stores it:
/// money to 2 decimals and percentages to 1, both rounded half away from zero. Property names are the stored columns'.
/// </summary>
public sealed record CalculationResult
{
	public ValueBasis ValueBasis { get; init; }
	public RepairBasis RepairBasis { get; init; }
	public Determination Determination { get; init; }

	/// <summary>The engine's message: one of the determinations, or the undetermined-damage reason.</summary>
	public string DamageMessage { get; init; }

	/// <summary>Percent damaged, at most 100. Stored as 0 when Incomplete or Undetermined.</summary>
	public decimal PercentDamage { get; init; }

	public decimal? RepairReconstructPercent { get; init; }
	public decimal? TotalAdjustments { get; init; }
	public decimal? ReplacementCostSqFt { get; init; }
	public decimal TotalReplacementCost { get; init; }
	public decimal? ComputedActualCashValue { get; init; }

	/// <summary>The sum of the elements' damaged values (also stored as TotalEstimatedDamages).</summary>
	public decimal ComputedDamages { get; init; }

	/// <summary>The amount the percentage divides by, for the chosen <see cref="ValueBasis"/>; null with no basis or no amount entered.</summary>
	public decimal? BuildingValue { get; init; }

	/// <summary>The repair cost the percentage uses, for the chosen <see cref="RepairBasis"/>; null with no basis or no amount entered.</summary>
	public decimal? RepairCost { get; init; }

	public ImmutableArray<AdjustmentResult> CostAdjustments { get; init; } = [];
	public ImmutableArray<AdjustmentResult> AdditionalAdjustments { get; init; } = [];
	public ImmutableArray<ElementResult> Elements { get; init; } = [];

	/// <summary>When <see cref="Determination"/> is Incomplete, what the engine is waiting for (never empty then); otherwise empty.</summary>
	public ImmutableArray<MissingInput> MissingInputs { get; init; } = [];

	/// <summary>Every step of the calculation, in the engine's order ("Why this number").</summary>
	public ImmutableArray<TraceStep> Trace { get; init; } = [];

	/// <summary>The trace's first step of a kind (each kind but Adjustment and Element has exactly one).</summary>
	public TraceStep Step(TraceStepKind kind) => Trace.First(s => s.Kind == kind);
}
