using Sde.Core.Assessments;

namespace Sde.Core.Calculation;

/// <summary>What a scenario changes on every assessment.</summary>
public enum ScenarioChangeKind
{
	/// <summary>Use <see cref="ScenarioChange.Amount"/> as the geographic adjustment.</summary>
	GeographicAdjustment,
	/// <summary>Use the depreciation rating whose lookup ID is <see cref="ScenarioChange.Amount"/>, with FEMA's table percentage for it.</summary>
	DepreciationRating,
	/// <summary>Raise each building value by <see cref="ScenarioChange.Amount"/> percent (lower it when negative).</summary>
	BuildingValuePercent,
}

/// <summary>A hypothetical change to apply to every assessment.</summary>
public sealed record ScenarioChange(ScenarioChangeKind Kind, decimal Amount);

/// <summary>One assessment before and after the change, each a fresh calculation, and whether each is substantial.</summary>
public sealed record ScenarioRow(AssessmentFile File, CalculationResult Before, CalculationResult After, bool WasSubstantial, bool IsSubstantial)
{
	/// <summary>True when the change moves the assessment across the threshold, either way.</summary>
	public bool Flips => WasSubstantial != IsSubstantial;
}

/// <summary>Event-wide what-ifs: a change applied in memory to many assessments. Nothing is saved and no file is changed.</summary>
public static class EventScenario
{
	public static IReadOnlyList<ScenarioRow> Run(IEnumerable<AssessmentFile> files, ScenarioChange change, AssessmentCalculator calculator,
		decimal substantialPercent = Determinations.DefaultSubstantialPercent)
	{
		ArgumentNullException.ThrowIfNull(files);
		ArgumentNullException.ThrowIfNull(change);
		ArgumentNullException.ThrowIfNull(calculator);
		bool Substantial(CalculationResult r) => Determinations.Classify(r.DamageMessage, r.PercentDamage, substantialPercent) == DeterminationClass.Substantial;
		List<ScenarioRow> rows = new List<ScenarioRow>();
		foreach (AssessmentFile file in files)
		{
			CalculationResult before = calculator.Calculate(file);
			CalculationResult after = After(file, change, before, calculator);
			rows.Add(new ScenarioRow(file, before, after, Substantial(before), Substantial(after)));
		}
		return rows;
	}

	private static CalculationResult After(AssessmentFile file, ScenarioChange change, CalculationResult before, AssessmentCalculator calculator)
	{
		switch (change.Kind)
		{
			case ScenarioChangeKind.GeographicAdjustment:
				return calculator.Calculate(AppealMath.With(file, a => a.GeographicAdjustment = change.Amount));
			case ScenarioChangeKind.DepreciationRating:
				AssessmentFile rated = AppealMath.With(file, _ => { });
				calculator.ApplyDepreciationRating(rated, (int)change.Amount);
				return calculator.Calculate(rated);
			case ScenarioChangeKind.BuildingValuePercent:
				// The value itself moves, whatever its basis; the repair cost stays as it is.
				return before.BuildingValue is decimal value
					? AppealMath.WithBuildingValue(file, AssessmentCalculator.Money(value * (1m + change.Amount / 100m)).Value, calculator)
					: before;
			default:
				throw new ArgumentOutOfRangeException(nameof(change), change.Kind, "Unknown scenario change");
		}
	}
}
