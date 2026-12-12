using Sde.Core.ElevationCertificates;

namespace Sde.Tests.Core;

/// <summary>Reading values from the text recognized on a scanned elevation certificate: only a label with a number beside it counts.</summary>
public sealed class EcOcrParserTests
{
	/// <summary>Lines from top to bottom, one text height apart, as recognition returns them.</summary>
	private static List<EcOcrLine> Page(params string[] texts) =>
		texts.Select((t, i) => new EcOcrLine(0, t, 0.05, 0.95 - i * 0.03, 0.8, 0.02)).ToList();

	[Fact]
	public void Reads_values_on_the_same_line_as_their_labels()
	{
		ElevationCertificateValues v = EcOcrParser.Parse(Page(
			"A7. Building Diagram Number 1B",
			"B9. Base Flood Elevation(s) (Zone AO, use depth): 741.5",
			"C2. Elevations - Vertical Datum: NAVD 1988",
			"a) Top of bottom floor (including basement, crawlspace, or enclosure floor) 742.3 feet",
			"b) Top of next higher floor 750.1 feet",
			"f) Lowest adjacent (finished) grade next to building (LAG) 738.9 feet"));
		Assert.Equal("1B", v.BuildingDiagram);
		Assert.Equal(741.5m, v.Bfe);
		Assert.Equal("NAVD 1988", v.ElevationDatum);
		Assert.Equal(new EcElevation(742.3m, LengthUnit.Feet), v.TopOfBottomFloor);
		Assert.Equal(new EcElevation(738.9m, LengthUnit.Feet), v.LowestAdjacentGrade);
		Assert.Null(v.TopOfNextHigherFloor);
		Assert.Contains(EcOcrParser.ScanNote, v.Notes);
		Assert.DoesNotContain(v.Notes, n => n.Contains("assumed"));
	}

	[Fact]
	public void Takes_a_number_alone_on_the_next_line_and_meters_when_written()
	{
		ElevationCertificateValues v = EcOcrParser.Parse(Page(
			"a) Top of bottom floor (including basement, crawlspace, or enclosure floor)",
			"225.80 m",
			"f) Lowest adjacent grade next to building (LAG)",
			"223.1 meters"));
		Assert.Equal(new EcElevation(225.80m, LengthUnit.Meters), v.TopOfBottomFloor);
		Assert.Equal(LengthUnit.Meters, v.LowestAdjacentGrade.Unit);
	}

	[Fact]
	public void Assumes_feet_when_the_form_prints_both_units_and_skips_item_numbers()
	{
		ElevationCertificateValues v = EcOcrParser.Parse(Page(
			"B9. Base Flood Elevation(s) (Zone AO, use Base Flood Depth): 741.5",
			"B10. Indicate the source of the Base Flood Elevation (BFE) data or base flood depth entered in Item B9:",
			"a) Top of bottom floor (including basement, crawlspace, or enclosure floor) 742.3 feet meters"));
		Assert.Equal(741.5m, v.Bfe);
		Assert.Equal(new EcElevation(742.3m, LengthUnit.Feet), v.TopOfBottomFloor);
		Assert.Contains(v.Notes, n => n.Contains("assumed"));
	}

	[Fact]
	public void Joins_pieces_on_one_line_left_to_right()
	{
		// Recognition often returns the label and the typed value as two boxes.
		ElevationCertificateValues v = EcOcrParser.Parse(new List<EcOcrLine>
		{
			new(0, "742.3", 0.7, 0.501, 0.1, 0.02),
			new(0, "a) Top of bottom floor (including basement)", 0.05, 0.5, 0.6, 0.02),
		});
		Assert.Equal(742.3m, v.TopOfBottomFloor.Value);
		Assert.Contains(v.Notes, n => n.Contains("feet were assumed"));
	}

	[Fact]
	public void Never_takes_a_number_that_belongs_to_another_label_or_is_ambiguous()
	{
		ElevationCertificateValues v = EcOcrParser.Parse(Page(
			"a) Top of bottom floor (including basement, crawlspace, or enclosure floor)",
			"b) Top of next higher floor 750.1 feet",
			"f) Lowest adjacent grade next to building (LAG) 738.9 and 739.5",
			"Vertical Datum: NGVD 1929 NAVD 1988",
			"h) Lowest adjacent grade at lowest elevation of deck or stairs 737.0",
			"Building Diagram Number"));
		Assert.False(v.HasAnyValue);
	}

	[Fact]
	public void Leaves_out_a_label_seen_twice_with_different_numbers()
	{
		ElevationCertificateValues v = EcOcrParser.Parse(Page(
			"Top of bottom floor 742.3 feet",
			"Top of bottom floor 744.0 feet",
			"Base flood elevation 741.0",
			"Base flood elevation 741.0"));
		Assert.Null(v.TopOfBottomFloor);
		Assert.Equal(741.0m, v.Bfe);
	}

	[Fact]
	public void Finds_nothing_on_no_text()
	{
		Assert.False(EcOcrParser.Parse(null).HasAnyValue);
		Assert.False(EcOcrParser.Parse(Page("SECTION A - PROPERTY INFORMATION", "Page 1 of 4")).HasAnyValue);
	}
}
