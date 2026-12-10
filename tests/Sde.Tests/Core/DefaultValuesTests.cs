using Sde.Core.Assessments;
using Sde.Core.Records;

namespace Sde.Tests.Core;

/// <summary>"Enter Default Data" applied to a new structure and a new assessment: text is parsed, and text that isn't a value is skipped instead of crashing.</summary>
public class DefaultValuesTests
{
	private static DefaultValuesRecord Filled() => new DefaultValuesRecord
	{
		City = "Exampleville", Zip = "43702.", YearOfConstruction = "1962", NFIPCommunityName = "Exampleville, City of",
		NFIPCommunityID = "399990", BFE = "612.5", FirmPanelNumber = "0123", State = 36, County = 2000, FirmZone = 7,
		Suffix = "E", RegulatoryFloodway = 1, CommunityUse = "Note", DateOfFirmPanel = "6/3/2019",
		DateDamagedOccurred = "2026-09-14", CauseOfDamage = "20", DurationOfFlood = "2", DurationOfFloodUnit = "359",
		LocalMultiplier = "0.93", CostDataDate = "2026-01-01", InspectedBy = "Inspector A", InspectedPhone = "555-0100",
		DateOfInspection = "9/20/2026", CostDataRef = "RSMeans 2026", BaseCost = 118.75m, Datum = "NAVD88",
	};

	private static AssessmentFile NewFile() => new AssessmentFile { Property = new PropertyRecord(), Assessment = new AssessmentRecord() };

	[Fact]
	public void ApplyToProperty_ParsesEachValue()
	{
		PropertyRecord p = new PropertyRecord();
		DefaultValues.ApplyToProperty(Filled(), p);
		Assert.Equal("Exampleville", p.City);
		Assert.Equal("43702", p.ZipCode);
		Assert.Equal(1962, p.YearOfConstruction);
		Assert.Equal("399990", p.NFIPCID);
		Assert.Equal(612.5m, p.BFE);
		Assert.Equal(36, p.StateID);
		Assert.Equal(2000, p.CountyID);
		Assert.Equal(7, p.FIRMZone);
		Assert.Equal("E", p.PanelSuffix);
		Assert.Equal(new DateTime(2019, 6, 3), p.FIRMPanelDate);   // month first, whatever the Mac's region
	}

	[Fact]
	public void ApplyToProperty_SkipsTextThatIsNotAValue()
	{
		PropertyRecord p = new PropertyRecord { FIRMPanelDate = new DateTime(2001, 1, 1) };
		DefaultValues.ApplyToProperty(new DefaultValuesRecord { YearOfConstruction = "nineteen", BFE = "", DateOfFirmPanel = "soon" }, p);
		Assert.Null(p.YearOfConstruction);
		Assert.Null(p.BFE);
		Assert.Equal("", p.NFIPCID);                                // a missing community ID is blank, not null
		Assert.Equal(new DateTime(2001, 1, 1), p.FIRMPanelDate);    // an unreadable date keeps the one already there
		Assert.Null(p.ZipCode);
	}

	[Fact]
	public void ApplyToAssessment_ParsesEachValue_KeepingTheGeographicAdjustmentsDecimals()
	{
		AssessmentFile f = NewFile();
		DefaultValues.ApplyToAssessment(Filled(), f);
		AssessmentRecord a = f.Assessment;
		Assert.Equal(new DateTime(2026, 9, 14), a.DateDamageOccurred);
		Assert.Equal(20, a.CauseofDamageID);
		Assert.Equal(2m, a.DurationOfFlood);
		Assert.Equal(359, a.DurationOfFloodUnitsID);
		Assert.Equal(0.93m, a.GeographicAdjustment);   // FEMA's code truncated this to 0
		Assert.Equal(new DateTime(2026, 9, 20), a.DateofInspection);
		Assert.Equal("Inspector A", a.InspectorName);
		Assert.Equal("RSMeans 2026", a.CostData);
		Assert.Equal(118.75m, a.BaseCost);
		Assert.Equal("NAVD88", f.Property.Datum);
	}

	[Fact]
	public void ApplyToAssessment_SkipsTextThatIsNotAValue()
	{
		AssessmentFile f = NewFile();
		DefaultValues.ApplyToAssessment(new DefaultValuesRecord { LocalMultiplier = "about one", CauseOfDamage = "Flood", DurationOfFlood = "2.5", DateOfInspection = "" }, f);
		Assert.Null(f.Assessment.GeographicAdjustment);
		Assert.Null(f.Assessment.CauseofDamageID);
		Assert.Null(f.Assessment.DurationOfFlood);     // whole numbers only, as FEMA's screen allowed
		Assert.Null(f.Assessment.DateofInspection);
	}
}
