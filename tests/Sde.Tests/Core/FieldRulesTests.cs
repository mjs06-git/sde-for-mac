using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Tests.Core;

/// <summary>
/// What else changes when one field changes (FEMA's dependent resets). The editor, bulk edit, copy-from and the phone
/// form all go through <see cref="FieldRules"/>, so these are the rules every one of them follows.
/// </summary>
public sealed class FieldRulesTests : IDisposable
{
	private readonly TempDatabase _db = new TempDatabase();
	private readonly AssessmentFile _file;

	public FieldRulesTests() => _file = _db.Store.LoadAssessment(SampleCases.RanchFlood(_db.Store).Assessment.AssessmentID);

	public void Dispose() => _db.Dispose();

	private AssessmentCalculator Calc => _db.Store.Calculator;

	private ReferenceData Reference => _db.Store.Reference;

	private void Change(string member) => FieldRules.AfterChange(_file, member, Calc);

	/// <summary>Makes the sample non-residential, with stories, use and a condition rating that the depreciation table has.</summary>
	private (int Story, int OtherStory, int Use, int Rating) MakeNonResidential()
	{
		int rating = Reference.OfType(LookupTypes.DepreciationRating).First(r => r.LookupID != LookupIds.DepreciationOther).LookupID;
		int use = Reference.OfType(LookupTypes.StructureUse)[0].LookupID;
		List<int> stories = Reference.OfType(LookupTypes.Stories).Select(s => s.LookupID)
			.Where(s => Reference.DepreciationPercent(s, use, 2, rating) != 0m).ToList();
		int story = stories[0];
		int other = stories.First(s => Reference.DepreciationPercent(s, use, 2, rating) != Reference.DepreciationPercent(story, use, 2, rating));
		PropertyRecord p = _file.Property;
		p.StructureTypeID = 2;
		p.StoryTypeID = story;
		p.StructureUseID = use;
		Calc.ApplyDepreciationRating(_file, rating);
		return (story, other, use, rating);
	}

	[Fact]
	public void ANewStructureType_ClearsStoriesAndUse()
	{
		_file.Property.StructureUseID = Reference.OfType(LookupTypes.StructureUse)[0].LookupID;
		_file.Property.StructureTypeID = 2;
		Change(nameof(PropertyRecord.StructureTypeID));
		Assert.Null(_file.Property.StoryTypeID);
		Assert.Null(_file.Property.StructureUseID);
	}

	[Fact]
	public void NewStories_OnANonResidentialBuilding_ResetSprinklersAndConveyance_AndDepreciation()
	{
		(_, int other, int use, int rating) = MakeNonResidential();
		PropertyRecord p = _file.Property;
		p.SprinklerSystem = 2;
		p.Conveyance = 3;
		p.StoryTypeID = other;
		Change(nameof(PropertyRecord.StoryTypeID));
		Assert.Equal(0, p.SprinklerSystem);
		Assert.Equal(0, p.Conveyance);
		Assert.Equal(Reference.DepreciationPercent(other, use, 2, rating), _file.Assessment.DepreciationValue);
	}

	[Fact]
	public void NewStories_OnAResidence_KeepSprinklersAndConveyance()
	{
		PropertyRecord p = _file.Property;
		p.SprinklerSystem = 2;
		p.Conveyance = 3;
		p.StoryTypeID = Reference.OfType(LookupTypes.Stories).First(s => s.LookupID != p.StoryTypeID).LookupID;
		Change(nameof(PropertyRecord.StoryTypeID));
		Assert.Equal(2, p.SprinklerSystem);
		Assert.Equal(3, p.Conveyance);
	}

	[Fact]
	public void ADepreciationEnteredByHand_IsKept_WhenStoriesOrUseChange()
	{
		(_, int other, _, _) = MakeNonResidential();
		Calc.ApplyDepreciationRating(_file, LookupIds.DepreciationOther);
		_file.Assessment.DepreciationValue = 12.5m;
		_file.Assessment.DepreciationExplanation = "Appraiser's figure";
		_file.Property.StoryTypeID = other;
		Change(nameof(PropertyRecord.StoryTypeID));
		Assert.Equal(12.5m, _file.Assessment.DepreciationValue);
		Assert.Equal("Appraiser's figure", _file.Assessment.DepreciationExplanation);
	}

	[Fact]
	public void ANewConditionRating_SetsDepreciationFromTheTable_AndClearsTheExplanation()
	{
		(int story, _, int use, _) = MakeNonResidential();
		int rating = Reference.OfType(LookupTypes.DepreciationRating)
			.Select(r => r.LookupID)
			.First(r => r != LookupIds.DepreciationOther && r != _file.Assessment.DepreciationRatingID && Reference.DepreciationPercent(story, use, 2, r) != 0m);
		_file.Assessment.DepreciationExplanation = "Old note";
		_file.Assessment.DepreciationRatingID = rating;
		Change(nameof(AssessmentRecord.DepreciationRatingID));
		Assert.Equal(Reference.DepreciationPercent(story, use, 2, rating), _file.Assessment.DepreciationValue);
		Assert.Equal("", _file.Assessment.DepreciationExplanation);
	}

	[Theory]
	[InlineData(LookupIds.CauseFlood, true, false)]
	[InlineData(LookupIds.CauseFloodAndWind, true, false)]
	[InlineData(LookupIds.CauseOther, false, true)]
	[InlineData(0, false, false)]   // any other cause (wind, fire…): picked from the lookups below
	public void ACauseOfDamage_KeepsOnlyTheDetailsThatApplyToIt(int cause, bool keepsFlood, bool keepsDescription)
	{
		if (cause == 0)
		{
			cause = Reference.OfType(LookupTypes.CauseOfDamage).Select(l => l.LookupID)
				.First(id => id is not (LookupIds.CauseFlood or LookupIds.CauseFloodAndWind or LookupIds.CauseOther));
		}
		AssessmentRecord a = _file.Assessment;
		a.DepthOfFlood = 3.5m;
		a.DepthOfFloodAboveFFE = 1.5m;
		a.CauseOfDamageDescription = "Ice dam";
		a.CauseofDamageID = cause;
		Change(nameof(AssessmentRecord.CauseofDamageID));
		Assert.Equal(keepsFlood, a.DurationOfFlood != null);
		Assert.Equal(keepsFlood, a.DurationOfFloodUnitsID != null);
		Assert.Equal(keepsFlood, a.DepthOfFlood != null);
		Assert.Equal(keepsFlood, a.DepthOfFloodAboveFFE != null);
		Assert.Equal(keepsDescription, a.CauseOfDamageDescription != null);
	}

	[Fact]
	public void AFieldWithoutRules_ChangesNothingElse()
	{
		AssessmentFile before = _db.Store.LoadAssessment(_file.Assessment.AssessmentID);
		_file.Assessment.InspectorName = "Lee";
		Change(nameof(AssessmentRecord.InspectorName));
		FieldDiff only = Assert.Single(AssessmentDiff.Compare(before, _file, Reference));
		Assert.Equal("Assessment." + nameof(AssessmentRecord.InspectorName), only.Key);
	}

	[Fact]
	public void Apply_SetsInOrder_AppliesTheRulesAfterEach_ReportsUnknownKeys_AndRecalculates()
	{
		string cause = "Assessment." + nameof(AssessmentRecord.CauseofDamageID);
		string description = "Assessment." + nameof(AssessmentRecord.CauseOfDamageDescription);
		_file.Assessment.PercentDamage = null;

		IReadOnlyList<string> unknown = FieldRules.Apply(_file, new[]
		{
			new FieldChange(description, "Cleared by the next change"),
			new FieldChange(cause, LookupIds.CauseFlood),
			new FieldChange("Assessment.NoSuchField", 1),
			new FieldChange(cause, LookupIds.CauseOther),
			new FieldChange(description, "Ice dam"),
		}, Calc);

		Assert.Equal(new[] { "Assessment.NoSuchField" }, unknown);
		Assert.Equal(LookupIds.CauseOther, _file.Assessment.CauseofDamageID);
		Assert.Equal("Ice dam", _file.Assessment.CauseOfDamageDescription);
		Assert.Null(_file.Assessment.DurationOfFlood);
		Assert.Equal(75.0m, _file.Assessment.PercentDamage);
	}
}
