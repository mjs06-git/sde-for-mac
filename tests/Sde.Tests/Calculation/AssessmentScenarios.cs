using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using static Sde.Tests.Calculation.ScenarioGenerator;

namespace Sde.Tests.Calculation;

/// <summary>
/// Deterministic random assessments as the editor holds them, in the style of <see cref="ScenarioGenerator"/>: every
/// building selection the screens offer, blanks and odd values, and child rows that are missing, out of order or in place.
/// </summary>
internal sealed class AssessmentScenarios
{
	private readonly Random _rng;
	private readonly AssessmentCalculator _calc;
	private readonly IReadOnlyList<LookupRecord> _undetermined;

	public AssessmentScenarios(int seed, AssessmentCalculator calc, ReferenceData reference)
	{
		_rng = new Random(seed);
		_calc = calc;
		_undetermined = reference.OfType(LookupTypes.UndeterminedDamageType);
	}

	public AssessmentFile Next()
	{
		bool residential = _rng.Next(2) == 0;
		PropertyRecord p = new PropertyRecord
		{
			PropertyID = Guid.NewGuid(),
			StructureTypeID = residential ? 1 : 2,
			StoryTypeID = Id(residential ? ResStory : NonResStory),
			SquareFootage = Pick(0.05, null, () => _rng.Next(4) == 0 ? _rng.Next(300, 9000) + 0.5m : _rng.Next(0, 9000)),
		};
		if (residential)
		{
			p.ResidenceTypeID = Id(Residence);
			p.FoundationTypeID = Id(Foundation);
			p.SuperStructureTypeID = Id(Superstructure);
			p.RoofCoveringTypeID = Id(Roof);
			p.ExteriorFinishTypeID = Id(Exterior);
			p.HVACTypeID = Id(Hvac);
		}
		else
		{
			p.StructureUseID = Id(StructureUse);
			p.SprinklerSystem = Id(Sprinkler);
			p.Conveyance = Id(Conveyance);
		}

		AssessmentFile f = AssessmentFile.CreateNew(p);
		AssessmentRecord a = f.Assessment;
		a.BaseCost = Pick(0.05, null, () => Money(40, 400));
		a.GeographicAdjustment = Pick(0.05, null, () => (decimal)Math.Round(0.7 + _rng.NextDouble() * 0.6, _rng.Next(1, 4)));
		a.DepreciationRatingID = _rng.Next(383, 390);
		a.DepreciationValue = Pick(0.05, null, () => (decimal)Math.Round(_rng.NextDouble() * 75, 1));
		a.ValueOfBuildingID = OneOf<int?>(390, 390, 390, 391, 392, null, 0, 999);
		a.CostOfRepairsID = OneOf<int?>(393, 393, 393, 394, 395, null, 7);
		a.MarketAppraisal = Pick(0.3, null, () => Money(20000, 600000));
		a.TaxAssessedValue = Pick(0.3, null, () => Money(10000, 500000));
		a.FactorAdjustment = Pick(0.3, null, () => (decimal)Math.Round(0.5 + _rng.NextDouble() * 2, 2));
		a.ContractorEstimate = Pick(0.3, null, () => Money(0, 400000));
		a.CommunityEstimate = Pick(0.3, null, () => Money(0, 400000));
		a.ExistingImprovementPercent = Pick(0.5, null, () => (decimal)Math.Round(_rng.NextDouble() * 30, 2));
		a.PhysicalDamage = _rng.Next(20) == 0;
		a.UndeterminedDamageTypeID = a.PhysicalDamage && _rng.Next(8) > 0 ? _undetermined[_rng.Next(_undetermined.Count)].LookupID : null;

		if (_rng.Next(10) == 0)
		{
			return f; // no child rows yet: NormalizeRows adds them
		}
		_calc.NormalizeRows(f);
		foreach (ElementPercentageRecord e in f.ElementPercentages)
		{
			e.UserDamage = _rng.Next(4) switch
			{
				0 => 0m,
				1 => 100m,
				2 => _rng.Next(0, 101),
				_ => (decimal)Math.Round(_rng.NextDouble() * 100, _rng.Next(1, 3)),
			};
		}
		foreach (CostAdjustmentResultRecord c in f.CostAdjustments)
		{
			c.Quantity = Pick(0.4, null, () => _rng.Next(3) == 0 ? (decimal)Math.Round(_rng.NextDouble() * 500, 2) : _rng.Next(0, 6));
			c.UnitCost = Pick(0.4, null, () => Money(0, 25000));
		}
		foreach (AdditionalAdjustmentRecord x in f.AdditionalAdjustments)
		{
			x.Quantity = Pick(0.5, null, () => _rng.Next(0, 4));
			x.UnitCost = Pick(0.5, null, () => Money(-500, 15000));
		}
		if (_rng.Next(5) == 0)
		{
			f.ElementPercentages.Reverse();
			f.AdditionalAdjustments.RemoveAt(_rng.Next(f.AdditionalAdjustments.Count));
		}
		return f;
	}

	/// <summary>A lookup ID from the screen's choices; 0 (nothing selected) is stored as null.</summary>
	private int? Id(int[] choices) => OneOf(choices) is int id and > 0 ? id : null;

	private decimal Money(int min, int max) => (decimal)Math.Round(min + _rng.NextDouble() * (max - min), 2);

	private decimal? Pick(double chance, decimal? special, Func<decimal> value) => _rng.NextDouble() < chance ? special : value();

	private T OneOf<T>(params T[] options) => options[_rng.Next(options.Length)];
}
