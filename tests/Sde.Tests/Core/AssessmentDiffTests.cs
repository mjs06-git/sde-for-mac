using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Tests.Core;

/// <summary>
/// The field-by-field comparison behind edit history and the locked-assessment check: what counts as a change, and
/// the key and text each change is recorded under.
/// </summary>
public sealed class AssessmentDiffTests : IDisposable
{
	private readonly TempDatabase _db = new TempDatabase();
	private readonly Guid _id;

	public AssessmentDiffTests() => _id = SampleCases.RanchFlood(_db.Store).Assessment.AssessmentID;

	public void Dispose() => _db.Dispose();

	private ReferenceData Reference => _db.Store.Reference;

	/// <summary>Two separate copies of the saved sample, as history compares them.</summary>
	private (AssessmentFile Before, AssessmentFile After) Pair() => (_db.Store.LoadAssessment(_id), _db.Store.LoadAssessment(_id));

	private List<FieldDiff> Compare(AssessmentFile before, AssessmentFile after) => AssessmentDiff.Compare(before, after, Reference);

	private static AttachmentRecord Photo(string file, string description = null, bool report = false) =>
		new AttachmentRecord { FileName = file, Description = description, Active = true, DefaultImage = report };

	[Fact]
	public void TheSameAssessment_HasNoDifferences()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		Assert.Empty(Compare(before, after));
	}

	[Fact]
	public void AFieldChange_IsRecordedUnderItsCatalogKey_WithCanonicalText()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		after.Assessment.InspectorName = "Lee";
		after.Assessment.DateDamageOccurred = new DateTime(2026, 9, 15, 14, 30, 0);
		after.Assessment.BaseCost = 120.5m;

		List<FieldDiff> diffs = Compare(before, after);

		Assert.Equal(3, diffs.Count);
		Assert.Contains(new FieldDiff("Assessment.InspectorName", "Inspector", "Inspector A", "Lee"), diffs);
		Assert.Contains(diffs, d => d.Key == "Assessment.DateDamageOccurred" && d.OldValue == "2026-09-14" && d.NewValue == "2026-09-15 14:30:00");
		Assert.Contains(diffs, d => d.Key == "Assessment.BaseCost" && d.OldValue == "118.75" && d.NewValue == "120.5");
	}

	[Fact]
	public void ScaleAndBlankText_AreNotChanges()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		after.Assessment.BaseCost = 118.750000m;
		before.Assessment.CostData = null;
		after.Assessment.CostData = "";
		before.Property.SquareFootage = 1450m;
		after.Property.SquareFootage = 1450.00m;
		Assert.Empty(Compare(before, after));
	}

	[Fact]
	public void CalculatedResults_AreLeftOut()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		after.Assessment.PercentDamage = 12.3m;
		after.ElementPercentages[0].ItemCost = "1.0000";
		after.CostAdjustments.ForEach(c => c.TotalCost = 1m);
		Assert.Empty(Compare(before, after));
	}

	[Fact]
	public void ElementDamage_IsMatchedByName_EvenWhenTheRowsAreReordered()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		after.ElementPercentages.Reverse();
		Assert.Empty(Compare(before, after));

		after.ElementPercentages.Single(e => e.ElementName == "Foundation").UserDamage = 50m;
		FieldDiff d = Assert.Single(Compare(before, after));
		Assert.Equal(new FieldDiff(FieldCatalog.ElementKey("Foundation"), "Foundation damage %", "10", "50"), d);
	}

	[Fact]
	public void CostAndAdditionalAdjustments_AreKeyedByLookupAndPosition()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		CostAdjustmentResultRecord garage = after.CostAdjustments.Single(c => Reference.LookupName(c.CostAdjustmentLookupID) == "Garage");
		garage.Quantity = 300;
		AdditionalAdjustmentRecord shed = after.AdditionalAdjustments.Single(a => a.zOrder == 1);
		shed.AdjustmentName = "Barn";
		after.AdditionalAdjustments.Single(a => a.zOrder == 2).UnitCost = 99m;

		List<FieldDiff> diffs = Compare(before, after);

		Assert.Equal(3, diffs.Count);
		Assert.Contains(new FieldDiff($"CostAdjustment.{garage.CostAdjustmentLookupID}.Quantity", "Garage quantity", "240", "300"), diffs);
		Assert.Contains(new FieldDiff("Additional.1.Name", "Additional adjustment 1 name", "Shed", "Barn"), diffs);
		Assert.Contains(new FieldDiff("Additional.2.UnitCost", "Additional adjustment 2 unit cost", null, "99"), diffs);
	}

	[Fact]
	public void Photos_AddedRemovedDescribedReportPhotoAndOrder()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		before.Attachments.AddRange(new[] { Photo("a.jpg", "Front"), Photo("b.jpg", "Back"), Photo("c.jpg", "Side"), Photo("gone.jpg", "Shed") });
		after.Attachments.AddRange(new[] { Photo("c.jpg", "Side"), Photo("a.jpg", "Front, flooded", report: true), Photo("b.jpg", "Back"), Photo("new.jpg") });
		after.Attachments.Add(new AttachmentRecord { FileName = "gone.jpg", Description = "Shed", Active = false });

		List<FieldDiff> diffs = Compare(before, after);

		Assert.Contains(new FieldDiff(AssessmentDiff.PhotoKey, "Photo added", null, "Photo"), diffs);
		Assert.Contains(new FieldDiff(AssessmentDiff.PhotoKey, "Photo removed", "Shed", null), diffs);
		Assert.Contains(new FieldDiff(AssessmentDiff.PhotoKey + ".Description", "Photo description", "Front", "Front, flooded"), diffs);
		Assert.Contains(new FieldDiff(AssessmentDiff.PhotoKey + ".Report", "Report photo", null, "Front, flooded"), diffs);
		Assert.Contains(new FieldDiff(AssessmentDiff.PhotoKey + ".Order", "Photo order", "Front, Back, Side", "Side, Front, flooded, Back"), diffs);
		Assert.Equal(5, diffs.Count);
	}

	[Fact]
	public void ThePhotosInTheSameOrder_AreNotAChange()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		before.Attachments.AddRange(new[] { Photo("a.jpg"), Photo("b.jpg") });
		after.Attachments.AddRange(new[] { Photo("a.jpg"), Photo("b.jpg") });
		Assert.Empty(Compare(before, after));
	}

	[Fact]
	public void CompareProperty_LooksOnlyAtTheStructure()
	{
		(AssessmentFile before, AssessmentFile after) = Pair();
		after.Property.OwnerLastName = "Other";
		after.Property.SquareFootage = 1500m;
		after.Assessment.InspectorName = "Not compared here";

		List<FieldDiff> diffs = AssessmentDiff.CompareProperty(before.Property, after.Property);

		Assert.Equal(2, diffs.Count);
		Assert.Contains(diffs, d => d.Key == "Property.OwnerLastName" && d.OldValue == "Example" && d.NewValue == "Other");
		Assert.Contains(new FieldDiff("Property.SquareFootage", "Square footage", "1450", "1500"), diffs);
	}
}
