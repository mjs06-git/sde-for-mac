using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>What FEMA's engine gives when a contractor's bid is the repair cost.</summary>
public sealed record BidWhatIf(decimal? Percent, string DamageMessage);

/// <summary>
/// What-ifs on an assessment: FEMA's calculation with one amount changed. Nothing is saved, and the file passed in is
/// not changed.
/// </summary>
public static class AppealMath
{
	/// <summary>The result with the repair cost basis set to the contractor's estimate (394) and the estimate set to <paramref name="bidAmount"/>.</summary>
	public static BidWhatIf WhatIf(AssessmentFile file, decimal bidAmount, AssessmentCalculator calculator)
	{
		ArgumentNullException.ThrowIfNull(file);
		ArgumentNullException.ThrowIfNull(calculator);
		CalculationResult result = WithRepairCost(file, bidAmount, calculator);
		return new BidWhatIf(result.PercentDamage, result.DamageMessage);
	}

	/// <summary>The calculation with <paramref name="repairCost"/> as the repair cost (as a contractor's estimate).</summary>
	public static CalculationResult WithRepairCost(AssessmentFile file, decimal repairCost, AssessmentCalculator calculator) =>
		calculator.Calculate(With(file, a => (a.CostOfRepairsID, a.ContractorEstimate) = (LookupIds.RepairContractorEstimate, repairCost)));

	/// <summary>The calculation with <paramref name="value"/> as the building value (as a professional market appraisal).</summary>
	public static CalculationResult WithBuildingValue(AssessmentFile file, decimal value, AssessmentCalculator calculator) =>
		calculator.Calculate(With(file, a => (a.ValueOfBuildingID, a.MarketAppraisal) = (LookupIds.ValueMarketAppraisal, value)));

	/// <summary>A file with a changed copy of the assessment and the same rows (Calculate copies those before it writes to them).</summary>
	internal static AssessmentFile With(AssessmentFile file, Action<AssessmentRecord> change)
	{
		AssessmentRecord a = file.Assessment.Copy();
		change(a);
		return new AssessmentFile
		{
			Property = file.Property,
			Assessment = a,
			CostAdjustments = file.CostAdjustments,
			AdditionalAdjustments = file.AdditionalAdjustments,
			ElementPercentages = file.ElementPercentages,
		};
	}
}
