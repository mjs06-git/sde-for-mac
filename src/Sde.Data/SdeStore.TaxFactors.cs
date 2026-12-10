using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Core.Records;

namespace Sde.Data;

/// <summary>One assessment that "Set Tax Factors" would fill in: its structure, the damage year and the factor for it.</summary>
public sealed record TaxFactorChange(Guid AssessmentID, string Address, int Year, decimal Factor, bool Locked);

/// <summary>
/// What "Set Tax Factors" would do to the assessments chosen. <see cref="Changes"/> are the ones it would fill in
/// (locked ones are listed, and left alone when applied); the counts say why the others are not in it.
/// </summary>
public sealed class TaxFactorPlan
{
	public List<TaxFactorChange> Changes { get; } = new();

	/// <summary>The adjusted tax value is the basis and the factor is blank, but the damage date is blank.</summary>
	public int NoDamageDate { get; set; }

	/// <summary>The adjusted tax value is the basis and the factor is blank, but no factor is set for the damage year.</summary>
	public int NoFactorForYear { get; set; }

	/// <summary>The value basis is something else, or the factor is already filled in.</summary>
	public int NotApplicable { get; set; }

	/// <summary>What would be filled in.</summary>
	public int WillChange => Changes.Count(c => !c.Locked);

	public int Locked => Changes.Count(c => c.Locked);
}

public sealed partial class SdeStore
{
	/// <summary>The MacSetting key of the tax value factor for each damage year (a JSON object of year to factor).</summary>
	public const string TaxFactorsKey = "TaxFactors.ByYear";

	/// <summary>The tax value factor adjustments set for this database, by damage year.</summary>
	public Dictionary<int, decimal> GetTaxFactors() => CleanTaxFactors(GetSetting<Dictionary<int, decimal>>(TaxFactorsKey));

	/// <summary>Saves the factors by year (null or empty removes them). Years and factors out of range are left out.</summary>
	public void SetTaxFactors(IReadOnlyDictionary<int, decimal> factors)
	{
		Dictionary<int, decimal> clean = CleanTaxFactors(factors);
		SetSetting(TaxFactorsKey, clean.Count == 0 ? null : clean);
	}

	/// <summary>A factor is a positive number (0 would make the building value $0) kept to 2 places, as the field is; the year is a four-digit one.</summary>
	private static Dictionary<int, decimal> CleanTaxFactors(IEnumerable<KeyValuePair<int, decimal>> factors) =>
		(factors ?? Array.Empty<KeyValuePair<int, decimal>>())
			.Where(f => f.Key is >= 1900 and <= 2200 && Math.Round(f.Value, 2) is > 0m and <= 100m)
			.ToDictionary(f => f.Key, f => Math.Round(f.Value, 2));

	/// <summary>
	/// Which of these assessments "Set Tax Factors" would fill in: the value basis is the adjusted tax value, the
	/// factor adjustment is blank, and <paramref name="factors"/> has a factor for the year of the damage date. Nothing
	/// is changed.
	/// </summary>
	public TaxFactorPlan PlanTaxFactors(IReadOnlyCollection<Guid> assessmentIds, IReadOnlyDictionary<int, decimal> factors)
	{
		Dictionary<int, decimal> clean = CleanTaxFactors(factors);
		Dictionary<Guid, AssessmentStatusRecord> statuses = GetStatuses();
		HashSet<Guid> checkedOut = GetCheckOuts().Select(c => c.AssessmentID).ToHashSet();
		ReferenceData reference = Reference;
		TaxFactorPlan plan = new TaxFactorPlan();
		foreach (AssessmentFile f in LoadAssessments(assessmentIds))
		{
			AssessmentRecord a = f.Assessment;
			if (a.ValueOfBuildingID != LookupIds.ValueAdjustedTax || a.FactorAdjustment != null)
			{
				plan.NotApplicable++;
			}
			else if (a.DateDamageOccurred is not DateTime damaged)
			{
				plan.NoDamageDate++;
			}
			else if (!clean.TryGetValue(damaged.Year, out decimal factor))
			{
				plan.NoFactorForYear++;
			}
			else
			{
				bool locked = (statuses.TryGetValue(a.AssessmentID, out AssessmentStatusRecord s) && s.IsLocked) || checkedOut.Contains(a.AssessmentID);
				plan.Changes.Add(new TaxFactorChange(a.AssessmentID, QaRules.Address(f.Property, reference), damaged.Year, factor, locked));
			}
		}
		return plan;
	}

	/// <summary>
	/// Fills in the factor adjustment of the assessments <see cref="PlanTaxFactors"/> finds, in one transaction and one
	/// batch of edit history (so Revert can put it back), then keeps <paramref name="factors"/> as this database's. The
	/// factors are kept only once that save worked; Revert puts back the assessments, not the list of factors.
	/// Final, Letter sent and checked-out assessments are skipped and listed in the result.
	/// </summary>
	public BulkResult ApplyTaxFactors(IReadOnlyCollection<Guid> assessmentIds, IReadOnlyDictionary<int, decimal> factors, SaveContext context)
	{
		Dictionary<int, decimal> clean = CleanTaxFactors(factors);
		List<AssessmentFile> files = LoadAssessments(assessmentIds)
			.Where(f => f.Assessment.ValueOfBuildingID == LookupIds.ValueAdjustedTax && f.Assessment.FactorAdjustment == null
				&& f.Assessment.DateDamageOccurred != null && clean.ContainsKey(f.Assessment.DateDamageOccurred.Value.Year))
			.ToList();
		foreach (AssessmentFile f in files)
		{
			f.Assessment.FactorAdjustment = clean[f.Assessment.DateDamageOccurred.Value.Year];
		}
		BulkResult result = SaveAssessments(files, context);
		SetTaxFactors(factors);
		return result;
	}
}
