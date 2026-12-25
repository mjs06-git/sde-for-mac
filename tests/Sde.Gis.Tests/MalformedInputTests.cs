using Sde.Gis.Formats;

namespace Sde.Gis.Tests;

/// <summary>Layer files that are cut short or damaged: the map page catches GisException and shows its message, so that is all a reader may throw.</summary>
public class MalformedInputTests
{
	private static bool IsGisException(Exception ex) => ex is GisException;

	/// <summary>Each part of a Shapefile in turn is damaged while the others stay good.</summary>
	[Theory]
	[InlineData(".shp")]
	[InlineData(".shx")]
	[InlineData(".dbf")]
	[InlineData(".prj")]
	[InlineData(".cpg")]
	public void Shapefile_DamagedPart_FailsWithAGisException(string part)
	{
		string shp = Fixtures.Town("parcels-stateplane.shp");
		string damaged = Path.ChangeExtension(shp, part);
		Malformed.CheckBytes(File.ReadAllBytes(damaged), Path.GetFileName(damaged), path => ShapefileFormat.Read(Path.ChangeExtension(path, ".shp")), IsGisException, siblingsOf: shp);
	}

	/// <summary>A .shp cut short used to read without complaint (after about 5 seconds) with its missing shapes empty.</summary>
	[Fact]
	public void Shapefile_CutShort_IsRefused()
	{
		using TempFolder temp = new TempFolder();
		temp.CopyTown("parcels-stateplane", ".shp", ".shx", ".dbf", ".prj", ".cpg");
		string copy = temp.Path("parcels-stateplane.shp");
		byte[] bytes = File.ReadAllBytes(copy);
		File.WriteAllBytes(copy, bytes[..(bytes.Length / 2)]);
		Assert.Contains("cut short", Assert.Throws<GisException>(() => ShapefileFormat.Read(copy)).Message);
	}

	[Theory]
	[InlineData("parcels.geojson")]
	[InlineData("parcels-stateplane.geojson")]
	public void GeoJson_DamagedFile_FailsWithAGisException(string file)
	{
		Malformed.CheckFile(Fixtures.Town(file), path => GeoJsonFormat.Read(path), IsGisException);
	}
}
