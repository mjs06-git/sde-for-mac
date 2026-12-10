using System.Collections.Immutable;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Core.Calculation;

/// <summary>
/// An input FEMA's engine needs before it can give a percentage, and why. <see cref="Model"/> and <see cref="Member"/>
/// name the record field; <see cref="Step"/> is the editor step it is entered in.
/// </summary>
public sealed record MissingInput(FieldModel Model, string Member, string Label, int Step, string Reason)
{
	/// <summary>As a required validation issue, so the editor's To check list and step badges count it.</summary>
	public ValidationIssue ToIssue() => new ValidationIssue(0, IssueSeverity.Required, FieldCatalog.Steps[Step - 1], Label, Member, Model.ToString(), Reason);

	/// <summary>
	/// Why the engine said "Data Entry Incomplete" for a calculated <paramref name="file"/>: it has no building value to
	/// divide by, because the basis is missing or the inputs behind its amount are empty, 0 or less.
	/// </summary>
	internal static ImmutableArray<MissingInput> For(AssessmentFile file)
	{
		AssessmentRecord a = file.Assessment;
		List<MissingInput> list = new List<MissingInput>();
		switch (a.ValueOfBuildingID)
		{
			case LookupIds.ValueComputedAcv:
				const string forAcv = "Needed for the replacement cost, which the actual cash value comes from.";
				if (a.BaseCost is not > 0m)
				{
					list.Add(Field(nameof(AssessmentRecord.BaseCost), forAcv));
				}
				if (file.Property.SquareFootage is not > 0m)
				{
					// Square footage is entered as shapes on the Cost step, so it isn't a catalog field.
					list.Add(new MissingInput(FieldModel.Property, nameof(PropertyRecord.SquareFootage), "Square footage", FieldCatalog.CostStep, forAcv));
				}
				if (a.GeographicAdjustment is not > 0m)
				{
					list.Add(Field(nameof(AssessmentRecord.GeographicAdjustment), forAcv));
				}
				if (a.DepreciationValue >= 100m)
				{
					list.Add(Field(nameof(AssessmentRecord.DepreciationValue), "At 100% depreciation or more, the actual cash value is $0 or less."));
				}
				if (list.Count == 0)
				{
					list.Add(new MissingInput(FieldModel.Assessment, nameof(AssessmentRecord.TotalAdjustments), "Adjustments", FieldCatalog.CostStep,
						"The adjustments bring the replacement cost to $0 or less."));
				}
				break;
			case LookupIds.ValueMarketAppraisal:
				list.Add(Field(nameof(AssessmentRecord.MarketAppraisal), "Enter the appraisal, or choose another building value basis."));
				break;
			case LookupIds.ValueAdjustedTax:
				const string forTax = "The adjusted tax assessed value is the tax assessed value times the factor adjustment.";
				if (a.TaxAssessedValue is not > 0m)
				{
					list.Add(Field(nameof(AssessmentRecord.TaxAssessedValue), forTax));
				}
				if (a.FactorAdjustment is not > 0m || list.Count == 0)
				{
					list.Add(Field(nameof(AssessmentRecord.FactorAdjustment), forTax));
				}
				break;
			default:
				list.Add(Field(nameof(AssessmentRecord.ValueOfBuildingID), "Choose the building value the percent damaged is worked out from."));
				break;
		}
		return list.ToImmutableArray();
	}

	private static MissingInput Field(string member, string reason)
	{
		FieldInfo f = FieldCatalog.Find(FieldModel.Assessment, member);
		return new MissingInput(FieldModel.Assessment, member, f.Label, f.Step, reason);
	}
}
