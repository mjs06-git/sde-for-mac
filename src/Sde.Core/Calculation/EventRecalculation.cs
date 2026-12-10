using System.Globalization;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>
/// One assessment whose stored values would change if it were recalculated now: the stored copy, the recalculated copy,
/// percent damaged and determination before and after, and the fields that would change.
/// </summary>
public sealed record RecalculationRow(AssessmentFile Stored, AssessmentFile Recalculated, decimal OldPercent, decimal NewPercent,
	DeterminationClass OldDetermination, DeterminationClass NewDetermination, IReadOnlyList<FieldDiff> Changes);

/// <summary>
/// Recalculating many assessments in memory, after reference data, cost data or the threshold may have changed. Nothing
/// is saved here; the store saves the result as one batch.
/// </summary>
public static class EventRecalculation
{
	/// <summary>
	/// The assessments whose stored values differ from a fresh calculation, classed before and after by the database's
	/// thresholds (<c>SdeStore.GetMethods()</c>). Ones that already match are left out.
	/// </summary>
	public static IReadOnlyList<RecalculationRow> Preview(IEnumerable<AssessmentFile> files, AssessmentCalculator calculator, ReferenceData reference,
		decimal substantialPercent = Determinations.DefaultSubstantialPercent, decimal closePercent = Determinations.DefaultClosePercent)
	{
		ArgumentNullException.ThrowIfNull(files);
		ArgumentNullException.ThrowIfNull(calculator);
		List<RecalculationRow> rows = new List<RecalculationRow>();
		foreach (AssessmentFile stored in files)
		{
			AssessmentFile fresh = AssessmentCalculator.CopyForCalculation(stored);
			fresh.Attachments = stored.Attachments;
			fresh.CustomFields = stored.CustomFields;
			calculator.Recalculate(fresh);
			List<FieldDiff> changes = Compare(stored, fresh, reference);
			if (changes.Count == 0)
			{
				continue;
			}
			rows.Add(new RecalculationRow(stored, fresh, stored.Assessment.PercentDamage ?? 0m, fresh.Assessment.PercentDamage ?? 0m,
				Determinations.Classify(stored.Assessment.DamageMessage, stored.Assessment.PercentDamage, substantialPercent, closePercent),
				Determinations.Classify(fresh.Assessment.DamageMessage, fresh.Assessment.PercentDamage, substantialPercent, closePercent), changes));
		}
		return rows;
	}

	/// <summary>
	/// Everything that differs between a stored assessment and its recalculated copy: the inputs
	/// (<see cref="AssessmentDiff"/>) and the calculated values it leaves out.
	/// </summary>
	public static List<FieldDiff> Compare(AssessmentFile before, AssessmentFile after, ReferenceData reference)
	{
		List<FieldDiff> diffs = AssessmentDiff.Compare(before, after, reference);
		AssessmentRecord b = before.Assessment;
		AssessmentRecord a = after.Assessment;
		void Add(string key, string label, object oldValue, object newValue)
		{
			string o = Text(oldValue);
			string n = Text(newValue);
			if (o != n)
			{
				diffs.Add(new FieldDiff(key, label, o, n));
			}
		}
		Add("Calculated.PercentDamage", "Percent damaged", b.PercentDamage, a.PercentDamage);
		Add("Calculated.DamageMessage", "Determination", b.DamageMessage, a.DamageMessage);
		Add("Calculated.TotalReplacementCost", "Total replacement cost", b.TotalReplacementCost, a.TotalReplacementCost);
		Add("Calculated.ReplacementCostSqFt", "Replacement cost per sq ft", b.ReplacementCostSqFt, a.ReplacementCostSqFt);
		Add("Calculated.TotalAdjustments", "Total adjustments", b.TotalAdjustments, a.TotalAdjustments);
		Add("Calculated.ComputedActualCashValue", "Computed actual cash value", b.ComputedActualCashValue, a.ComputedActualCashValue);
		Add("Calculated.ComputedDamages", "Computed damages", b.ComputedDamages, a.ComputedDamages);
		Add("Calculated.RepairReconstructPercent", "Repair to reconstruct percent", b.RepairReconstructPercent, a.RepairReconstructPercent);
		Dictionary<int, ElementPercentageRecord> oldElements = before.ElementPercentages.GroupBy(e => e.CalcID).ToDictionary(g => g.Key, g => g.First());
		foreach (ElementPercentageRecord e in after.ElementPercentages)
		{
			oldElements.TryGetValue(e.CalcID, out ElementPercentageRecord o);
			Add("Calculated.Element." + e.CalcID.ToString(CultureInfo.InvariantCulture), e.ElementName + " share and cost",
				o == null ? null : $"{Text(o.ElementPercentage)} {Text(o.ItemCost)} {Text(o.DamageValues)}", $"{Text(e.ElementPercentage)} {Text(e.ItemCost)} {Text(e.DamageValues)}");
		}
		Dictionary<int, CostAdjustmentResultRecord> oldCosts = before.CostAdjustments.GroupBy(c => c.CostAdjustmentLookupID).ToDictionary(g => g.Key, g => g.First());
		foreach (CostAdjustmentResultRecord c in after.CostAdjustments)
		{
			oldCosts.TryGetValue(c.CostAdjustmentLookupID, out CostAdjustmentResultRecord o);
			Add("Calculated.CostAdjustment." + c.CostAdjustmentLookupID.ToString(CultureInfo.InvariantCulture),
				(reference.LookupName(c.CostAdjustmentLookupID) ?? "Cost adjustment") + " total", o?.TotalCost, c.TotalCost);
		}
		Dictionary<int, AdditionalAdjustmentRecord> oldExtra = before.AdditionalAdjustments.GroupBy(x => x.zOrder ?? 0).ToDictionary(g => g.Key, g => g.First());
		foreach (AdditionalAdjustmentRecord x in after.AdditionalAdjustments)
		{
			oldExtra.TryGetValue(x.zOrder ?? 0, out AdditionalAdjustmentRecord o);
			Add("Calculated.Additional." + (x.zOrder ?? 0).ToString(CultureInfo.InvariantCulture), "Additional adjustment " + (x.zOrder ?? 0).ToString(CultureInfo.InvariantCulture) + " total",
				o?.TotalCost, x.TotalCost);
		}
		return diffs;
	}

	/// <summary>A value as text for comparing: numbers (and money text such as "1234.5600") by value, so 13 and 13.0 match.</summary>
	private static string Text(object v) => v switch
	{
		null => "",
		decimal d => Plain(d),
		string s when decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d) => Plain(d),
		IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
		_ => v.ToString(),
	};

	private static string Plain(decimal d) => (d / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}
