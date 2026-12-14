using System.Globalization;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>
/// "Why this number": how an assessment's percent damaged and its result were worked out, in plain English, one line
/// per step. Every number comes from the calculation's trace, so nothing here repeats the calculation; it only puts
/// the engine's own figures in order and says what they mean. Used by the editor, the Detail report and explain_result.
/// </summary>
public static class ResultExplainer
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	/// <param name="result">A calculation of the assessment whose record is <paramref name="a"/>.</param>
	/// <param name="a">The assessment, for the names of the chosen bases and the depreciation rating.</param>
	/// <param name="substantialPercent">The database's substantial damage threshold (Settings, Methods).</param>
	/// <param name="closePercent">The database's Close line, where a result starts to count as close to the threshold.</param>
	public static IReadOnlyList<string> Explain(CalculationResult result, AssessmentRecord a, ReferenceData reference,
		decimal substantialPercent = Determinations.DefaultSubstantialPercent, decimal closePercent = Determinations.DefaultClosePercent)
	{
		List<string> steps = new List<string>();

		// 1. Replacement cost.
		TraceStep baseCost = result.Step(TraceStepKind.BaseCost);
		(decimal? perSqFt, decimal? squareFeet, decimal? geographic) = (baseCost.Inputs[0].Value, baseCost.Inputs[1].Value, baseCost.Inputs[2].Value);
		if (baseCost.Value is decimal bc && bc != 0m)
		{
			steps.Add($"Base replacement cost: {Money(perSqFt)} per sq ft × {Number(squareFeet)} sq ft × geographic adjustment {Number(geographic, "0.###")} = {Money(bc)}.");
		}
		else
		{
			steps.Add($"Base replacement cost is {Money(baseCost.Value ?? 0m)}: the base cost per sq ft ({Money(perSqFt)}), the square footage ({Number(squareFeet)}) or the geographic adjustment ({Number(geographic, "0.###")}) is missing or zero.");
		}
		List<TraceStep> lines = result.Trace.Where(s => s.Kind == TraceStepKind.Adjustment).ToList();
		if (lines.Count > 0)
		{
			string each = string.Join("; ", lines.Select(x => $"{Shorten(x.Label, 60)} {Number(x.Inputs[0].Value)} × {Money(x.Inputs[1].Value)} = {Money(x.Value)}"));
			steps.Add($"Adjustments: {each}. Total adjustments: {Money(result.TotalAdjustments)}.");
		}
		steps.Add($"Total replacement cost: {Money(baseCost.Value ?? 0m)} + {Money(result.TotalAdjustments ?? 0m)} = {Money(result.TotalReplacementCost)}.");

		// 2. Depreciation and actual cash value.
		if (result.Step(TraceStepKind.ActualCashValue).Inputs[1].Value is decimal dep && dep != 0m)
		{
			string why = a.DepreciationRatingID == LookupIds.DepreciationOther
				? $"the inspector entered {Percent(dep)} (\"Other\" condition)"
				: $"condition rating \"{reference.LookupName(a.DepreciationRatingID)}\" gives {Percent(dep)} (FEMA's depreciation table)";
			steps.Add($"Depreciation: {why}, so the actual cash value is {Money(result.TotalReplacementCost)} × (100% - {Percent(dep)}) = {Money(result.ComputedActualCashValue)}.");
		}
		else
		{
			steps.Add($"No depreciation is entered, so the actual cash value equals the replacement cost: {Money(result.ComputedActualCashValue)}.");
		}

		// 3. Damage by element.
		int damaged = result.Elements.Count(e => e.PercentDamaged != 0m);
		steps.Add($"Damage by element: each element is a fixed share of the replacement cost (FEMA's tables for this kind of building), times the % damaged the inspector entered. {damaged} of {result.Elements.Length} elements have damage; total estimated damage: {Money(result.ComputedDamages)}.");

		// 4. The two amounts and the percentage.
		string valueBasis = reference.LookupName(a.ValueOfBuildingID) ?? "No building value basis chosen";
		string repairBasis = reference.LookupName(a.CostOfRepairsID) ?? "No repair cost basis chosen";
		TraceStep tax = result.Step(TraceStepKind.AdjustedTaxValue);
		steps.Add(result.BuildingValue is decimal
			? $"Building value basis: {valueBasis}, {Money(result.BuildingValue)}" + (result.ValueBasis == ValueBasis.AdjustedTax
				? $" (tax assessed value {Money(tax.Inputs[0].Value)} × factor {Number(tax.Inputs[1].Value, "0.##")})."
				: ".")
			: $"Building value basis: {valueBasis}, with no amount entered.");
		steps.Add(result.RepairCost is decimal
			? $"Repair cost basis: {repairBasis}, {Money(result.RepairCost)}."
			: $"Repair cost basis: {repairBasis}, with no amount entered.");

		DeterminationClass state = Determinations.Classify(result.DamageMessage, result.PercentDamage, substantialPercent, closePercent);
		string percent = Percent(result.PercentDamage);
		switch (state)
		{
			case DeterminationClass.Undetermined:
				steps.Add($"Damage is marked undetermined (\"{Shorten(result.DamageMessage, 120)}\"), so SDE reports that reason and 0% instead of a percentage.");
				break;
			case DeterminationClass.Incomplete:
				steps.Add("There's no percentage yet: the building value for the chosen basis is missing or zero, so FEMA's calculation stops at \"Data Entry Incomplete\"."
					+ (result.MissingInputs.IsEmpty ? "" : " Needed: " + string.Join(", ", result.MissingInputs.Select(m => m.Label)) + "."));
				break;
			default:
				bool capped = result.PercentDamage == 100m && result.RepairCost > result.BuildingValue;
				steps.Add($"Percent damaged = repair cost ÷ building value = {Money(result.RepairCost)} ÷ {Money(result.BuildingValue)} = {percent}" + (capped ? " (capped at 100%)." : "."));
				string threshold = substantialPercent.ToString("0.##", Us) + "%";
				string closeBand = (substantialPercent - closePercent).ToString("0.##", Us);
				string close = state == DeterminationClass.Close ? $" It is within {closeBand} points of the threshold, so SDE shows it as Close: worth double-checking the inputs." : "";
				steps.Add(state == DeterminationClass.Substantial
					? $"{percent} is at or above the {threshold} threshold, so the structure is Substantially Damaged under NFIP rules."
					: result.PercentDamage >= substantialPercent
						// Only at the NFIP's 50%: FEMA's calculation compares the unrounded result (see Determinations.Classify).
						? $"{percent} is rounded for display. The unrounded result is just below the {threshold} threshold, and that is what FEMA's calculation compares, so the structure is Not Substantially Damaged." + close
						: $"{percent} is below the {threshold} threshold, so the structure is Not Substantially Damaged." + close);
				break;
		}
		return steps;
	}

	private static string Money(decimal? value) => value is decimal d ? d.ToString("C2", Us) : "not entered";

	private static string Number(decimal? value, string format = "#,##0.##") => value is decimal d ? d.ToString(format, Us) : "not entered";

	private static string Percent(decimal? value) => value is decimal d ? d.ToString("0.0", Us) + "%" : "not entered";

	private static string Shorten(string text, int max) => text == null || text.Length <= max ? text : text[..max] + "… (shortened)";
}
