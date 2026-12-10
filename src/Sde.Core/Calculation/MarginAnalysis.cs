using System.Collections.Immutable;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>One element: the smallest % damaged at which the result is substantial, everything else unchanged; null when none is.</summary>
public sealed record ElementMargin(int CalcID, string Name, decimal PercentDamaged, decimal? SubstantialFrom);

/// <summary>
/// Where the result crosses the substantial damage threshold, one input at a time with everything else unchanged.
/// The result is substantial with a repair cost of <see cref="RepairCostFrom"/> or more, a building value of
/// <see cref="BuildingValueUpTo"/> or less, or an element damaged <see cref="ElementMargin.SubstantialFrom"/>% or more.
/// </summary>
public sealed record Margin(
	bool IsSubstantial,
	decimal? RepairCost,
	decimal? RepairCostFrom,
	decimal BuildingValue,
	decimal? BuildingValueUpTo,
	ImmutableArray<ElementMargin> Elements);

/// <summary>Margin analysis: bisection over FEMA's calculation (<see cref="AssessmentCalculator.Calculate"/>), so every rounding and cap is the engine's.</summary>
public static class MarginAnalysis
{
	private const decimal Cent = 0.01m;

	/// <summary>
	/// The margins for <paramref name="file"/> against <paramref name="substantialPercent"/>, judged by
	/// <see cref="Determinations.Classify(string, decimal?, decimal, decimal)"/>. Null when there is no percentage
	/// to move (Incomplete or Undetermined). Elements are only analyzed when the repair cost is the computed damages.
	/// </summary>
	public static Margin Analyze(AssessmentFile file, AssessmentCalculator calculator, decimal substantialPercent = Determinations.DefaultSubstantialPercent)
	{
		ArgumentNullException.ThrowIfNull(file);
		ArgumentNullException.ThrowIfNull(calculator);
		CalculationResult now = calculator.Calculate(file);
		if (now.Determination is not (Determination.Substantial or Determination.NotSubstantial) || now.BuildingValue is not decimal value)
		{
			return null;
		}
		bool Substantial(CalculationResult r) => Determinations.Classify(r.DamageMessage, r.PercentDamage, substantialPercent) == DeterminationClass.Substantial;
		decimal repair = now.RepairCost ?? 0m;

		// The percent rises with the repair cost, and is 100% once the repair cost reaches the value.
		decimal? repairFrom = FirstChange(x => Substantial(AppealMath.WithRepairCost(file, x, calculator)), 0m, Math.Max(value, repair), Cent);
		// It falls as the value rises: the first value that isn't substantial, less a cent.
		decimal? valueUpTo = repair <= 0m ? null
			: FirstChange(x => Substantial(AppealMath.WithBuildingValue(file, x, calculator)), Cent, Math.Max(value, repair * 100m / Math.Max(substantialPercent, Cent)) * 2m, Cent) - Cent;

		ImmutableArray<ElementMargin>.Builder elements = ImmutableArray.CreateBuilder<ElementMargin>();
		if (now.RepairBasis == RepairBasis.ComputedDamages)
		{
			AssessmentFile basis = AssessmentCalculator.CopyForCalculation(file);
			calculator.NormalizeRows(basis);
			for (int i = 0; i < basis.ElementPercentages.Count; i++)
			{
				ElementPercentageRecord row = basis.ElementPercentages[i];
				int index = i;
				bool At(decimal damage) => Substantial(calculator.Calculate(WithElement(basis, index, damage)));
				decimal? from = At(0m) ? 0m : FirstChange(At, 0m, 100m, Cent);
				elements.Add(new ElementMargin(row.CalcID, row.ElementName, row.UserDamage, from));
			}
		}
		return new Margin(Substantial(now), now.RepairCost, repairFrom, value, valueUpTo, elements.ToImmutable());
	}

	/// <summary>
	/// For a monotone <paramref name="test"/> that differs at the two ends, the smallest x on the grid from
	/// <paramref name="low"/> in steps of <paramref name="step"/> (and <paramref name="high"/> itself) where it differs
	/// from its value at <paramref name="low"/>. Null when both ends agree.
	/// </summary>
	internal static decimal? FirstChange(Func<decimal, bool> test, decimal low, decimal high, decimal step)
	{
		bool start = test(low);
		if (high <= low || test(high) == start)
		{
			return null;
		}
		long below = 0;
		long above = (long)Math.Ceiling((high - low) / step);
		decimal At(long k) => Math.Min(low + k * step, high);
		while (above - below > 1)
		{
			long middle = below + (above - below) / 2;
			if (test(At(middle)) == start)
			{
				below = middle;
			}
			else
			{
				above = middle;
			}
		}
		return At(above);
	}

	private static AssessmentFile WithElement(AssessmentFile file, int index, decimal damage)
	{
		List<ElementPercentageRecord> rows = new List<ElementPercentageRecord>(file.ElementPercentages);
		ElementPercentageRecord changed = rows[index].Copy();
		changed.UserDamage = damage;
		rows[index] = changed;
		return new AssessmentFile
		{
			Property = file.Property,
			Assessment = file.Assessment,
			CostAdjustments = file.CostAdjustments,
			AdditionalAdjustments = file.AdditionalAdjustments,
			ElementPercentages = rows,
		};
	}
}
