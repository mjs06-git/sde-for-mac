using System.IO.Compression;
using NetTopologySuite.Geometries;
using Sde.Gis.Features;
using Sde.Gis.Formats;
using Sde.Gis.Projections;

namespace Sde.Gis.Tests;

/// <summary>Shapefiles written by GDAL (State Plane feet with an ESRI .prj; a Windows-1252 .dbf) and by SDE itself.</summary>
public class ShapefileTests
{
	[Fact]
	public void ZipDeclaredSizes_AreCheckedWithoutOverflow()
	{
		Assert.True(GisFile.ExceedsLimit(new long[] { long.MaxValue, 1 }, long.MaxValue));
		Assert.True(GisFile.ExceedsLimit(new long[] { -1 }, 100));
		Assert.False(GisFile.ExceedsLimit(new long[] { long.MaxValue - 1, 1 }, long.MaxValue));
	}

	[Fact]
	public void StatePlaneShapefile_IsConvertedToWgs84()
	{
		FeatureLayer layer = ShapefileFormat.Read(Fixtures.Town("parcels-stateplane.shp"));
		Assert.Equal(GeometryKind.Polygon, layer.GeometryKind);
		Assert.Equal("NAD_1983_StatePlane_Ohio_South_FIPS_3402_Feet", layer.SourceCoordinateSystem.Name);
		Assert.Same(LinearUnit.UsSurveyFoot, layer.SourceCoordinateSystem.Unit);
		// 1e-7 degrees is about 1 cm.
		Fixtures.AssertSameParcels(layer, 1e-7);
		Assert.Empty(layer.Warnings);
	}

	/// <summary>A county's zipped Shapefile: read from inside the zip, ignoring macOS's extra files and entry folders.</summary>
	[Fact]
	public void ZippedShapefile_IsReadFromTheZip()
	{
		using TempFolder temp = new TempFolder();
		string Zip(string name, params (string Entry, string File)[] entries)
		{
			string zip = temp.Path(name);
			using ZipArchive a = ZipFile.Open(zip, ZipArchiveMode.Create);
			foreach ((string entry, string file) in entries)
			{
				a.CreateEntryFromFile(file, entry);
			}
			return zip;
		}
		(string, string)[] Parts(string folder) => new[] { ".shp", ".shx", ".dbf", ".prj" }
			.Select(ext => (folder + "parcels-stateplane" + ext, Fixtures.Town("parcels-stateplane" + ext))).ToArray();

		// Inside a folder, with a "../" entry name and macOS's __MACOSX copies: only the file names count.
		string good = Zip("parcels.zip", Parts("County Data/").Append(("__MACOSX/County Data/._parcels-stateplane.shp", Fixtures.Town("parcels-stateplane.shp"))).ToArray());
		FeatureLayer layer = GisFile.Read(good);
		Assert.Equal("parcels-stateplane", layer.Name);
		Fixtures.AssertSameParcels(layer, 1e-7);
		FeatureLayer windows = GisFile.Read(Zip("windows.zip", Parts("County Data\\")));
		Assert.Equal("parcels-stateplane", windows.Name);
		Fixtures.AssertSameParcels(windows, 1e-7);
		string sneaky = Zip("sneaky.zip", Parts("../../"));
		Fixtures.AssertSameParcels(GisFile.Read(sneaky), 1e-7);
		Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "..", "parcels-stateplane.shp")));

		GisException none = Assert.Throws<GisException>(() => GisFile.Read(Zip("none.zip", ("readme.txt", Fixtures.Town("parcels-stateplane.prj")))));
		Assert.Contains("no Shapefile", none.Message);
		GisException two = Assert.Throws<GisException>(() => GisFile.Read(Zip("two.zip", Parts("a/").Concat(new[] { ("b/other.shp", Fixtures.Town("parcels-stateplane.shp")) }).ToArray())));
		Assert.Contains("2 Shapefiles", two.Message);
		// The same name in two folders is two Shapefiles, not one made of both.
		GisException twoYears = Assert.Throws<GisException>(() => GisFile.Read(Zip("years.zip", Parts("2023/").Concat(Parts("2024/")).ToArray())));
		Assert.Contains("2 Shapefiles", twoYears.Message);
		Assert.Contains("2024/parcels-stateplane.shp", twoYears.Message);
		string mixed = Zip("mixed.zip", Parts("North/").Concat(Parts("north/")).ToArray());
		Assert.Contains("2 Shapefiles", Assert.Throws<GisException>(() => GisFile.Read(mixed)).Message);
		string duplicate = Zip("duplicate.zip", Parts("A/").Append(("A\\parcels-stateplane.DBF", Fixtures.Town("parcels-stateplane.dbf"))).ToArray());
		Assert.Contains("duplicate parts", Assert.Throws<GisException>(() => GisFile.Read(duplicate)).Message);
		string inner = Directory.CreateDirectory(temp.Path("inner")).FullName;
		Fixtures.AssertSameParcels(GisFile.ReadZippedShapefile(good, temporaryRoot: Path.Combine(inner, "..")), 1e-7);

		// Stored (not compressed) entries that each claim to unpack to 1 byte. The .NET 10.0.13 runtime writes a stored
		// entry in full whatever it declares; 10.0.16 stops at the declared size. The cap counts the bytes written, so
		// either way no more than the cap reaches the disk.
		string understated = temp.Path("understated.zip");
		using (ZipArchive a = ZipFile.Open(understated, ZipArchiveMode.Create))
		{
			foreach ((string entry, string file) in Parts(""))
			{
				a.CreateEntryFromFile(file, entry, CompressionLevel.NoCompression);
			}
		}
		byte[] bytes = File.ReadAllBytes(understated);
		for (int i = 0; i + 4 <= bytes.Length; i++)
		{
			uint signature = BitConverter.ToUInt32(bytes, i);
			int sizeAt = signature == 0x04034b50 ? i + 22 : signature == 0x02014b50 ? i + 24 : -1;
			if (sizeAt > 0)
			{
				BitConverter.GetBytes(1u).CopyTo(bytes, sizeAt);
			}
		}
		File.WriteAllBytes(understated, bytes);
		long cap = 1000;
		Assert.True(Parts("").Sum(p => new FileInfo(p.Item2).Length) > cap);
		bool writtenInFull;
		using (ZipArchive probe = ZipFile.OpenRead(understated))
		using (Stream shp = probe.GetEntry("parcels-stateplane.shp").Open())
		using (MemoryStream copy = new MemoryStream())
		{
			shp.CopyTo(copy);
			writtenInFull = copy.Length > 1;
		}
		if (writtenInFull)
		{
			GisException big = Assert.Throws<GisException>(() => GisFile.ReadZippedShapefile(understated, cap));
			Assert.Contains("more than", big.Message);
			Fixtures.AssertSameParcels(GisFile.ReadZippedShapefile(understated, GisFile.MaxUnzippedBytes), 1e-7);
		}
		else
		{
			// Each part comes out 1 byte long, so the read fails on what it got, without writing past the cap.
			Assert.ThrowsAny<GisException>(() => GisFile.ReadZippedShapefile(understated, cap));
		}
	}

	[Fact]
	public void Attributes_KeepTheirTypesAndText()
	{
		FeatureLayer layer = ShapefileFormat.Read(Fixtures.Town("parcels-stateplane.shp"));
		Assert.Equal(FieldType.Text, layer.Fields["parcel_id"].Type);
		Assert.Equal(FieldType.Integer, layer.Fields["house_no"].Type);
		Assert.Equal(FieldType.Real, layer.Fields["land_value"].Type);
		Assert.Equal(FieldType.Date, layer.Fields["survey_dat"].Type);
		Feature first = layer.Features.Single(f => (string)f["parcel_id"] == "CF-0001");
		Assert.Equal(100L, first["house_no"]);
		Assert.Equal(21500.25, first["land_value"]);
		Assert.Equal(new DateTime(2024, 3, 2), first["survey_dat"]);
		Assert.Null(layer.Features.Single(f => (string)f["parcel_id"] == "CF-0007")["year_built"]);
		Assert.Contains(layer.Features, f => (string)f["street"] == "Rue Élan");
	}

	[Fact]
	public void Cp1252Dbf_IsDecodedFromTheCpgFile()
	{
		Assert.Equal(1252, ShapefileFormat.EncodingFromCpg(Fixtures.Town("parcels-cp1252.cpg")).CodePage);
		FeatureLayer layer = ShapefileFormat.Read(Fixtures.Town("parcels-cp1252.shp"));
		Assert.Contains(layer.Features, f => (string)f["street"] == "Rue Élan");
		Assert.Null(layer.SourceCoordinateSystem);
		Fixtures.AssertSameParcels(layer, 1e-9);
	}

	[Fact]
	public void Cp1252Dbf_ReadsFromSeveralThreadsAtOnce()
	{
		// Only a fresh process can show the old race (a thread saw the setup flag before the code pages were
		// registered); here it checks that parallel readers all get the decoded text.
		string path = Fixtures.Town("parcels-cp1252.shp");
		Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
			Assert.Contains(ShapefileFormat.Read(path).Features, f => (string)f["street"] == "Rue Élan"));
	}

	[Theory]
	[InlineData("UTF-8", 65001)]
	[InlineData("utf8", 65001)]
	[InlineData("1252", 1252)]
	[InlineData("ANSI 1252", 1252)]
	[InlineData("CP1252", 1252)]
	[InlineData("ISO 88591", 28591)]
	[InlineData("ISO-8859-1", 28591)]
	[InlineData("437", 437)]
	public void CpgNames_AreUnderstood(string text, int codePage)
	{
		using TempFolder temp = new TempFolder();
		File.WriteAllText(temp.Path("x.cpg"), text);
		Assert.Equal(codePage, ShapefileFormat.EncodingFromCpg(temp.Path("x.cpg")).CodePage);
	}

	[Theory]
	[InlineData("ISO-8859-10")]
	[InlineData("8859-0")]
	[InlineData("ISO-8859-999999999")]
	[InlineData("999")]
	[InlineData("no such encoding")]
	public void CpgNames_NoEncodingHas_AreNull(string text)
	{
		using TempFolder temp = new TempFolder();
		File.WriteAllText(temp.Path("x.cpg"), text);
		Assert.Null(ShapefileFormat.EncodingFromCpg(temp.Path("x.cpg")));
	}

	[Fact]
	public void MissingPrj_StatePlaneCoordinates_AreRefused()
	{
		using TempFolder temp = new TempFolder();
		temp.CopyTown("parcels-stateplane", ".shp", ".shx", ".dbf");
		GisException ex = Assert.Throws<GisException>(() => ShapefileFormat.Read(temp.Path("parcels-stateplane.shp")));
		Assert.Equal("This Shapefile has no .prj file, so SDE can't tell where it is. Copy its .prj file next to it, or set its coordinate system in QGIS first.", ex.Message);
	}

	[Fact]
	public void MissingPrj_LongitudeLatitude_IsReadAsWgs84WithAWarning()
	{
		using TempFolder temp = new TempFolder();
		temp.CopyTown("parcels-cp1252", ".shp", ".shx", ".dbf", ".cpg");
		FeatureLayer layer = ShapefileFormat.Read(temp.Path("parcels-cp1252.shp"));
		Assert.Equal(30, layer.Features.Count);
		Assert.Contains(layer.Warnings, w => w.Contains("no .prj file", StringComparison.Ordinal));
	}

	[Fact]
	public void Nad27Prj_IsRefused()
	{
		using TempFolder temp = new TempFolder();
		temp.CopyTown("parcels-stateplane", ".shp", ".shx", ".dbf");
		File.Copy(Fixtures.Path("prj", "ohio-south-ftus-nad27.esri.prj"), temp.Path("parcels-stateplane.prj"));
		UnsupportedCoordinateSystemException ex = Assert.Throws<UnsupportedCoordinateSystemException>(() => ShapefileFormat.Read(temp.Path("parcels-stateplane.shp")));
		Assert.Equal("This file's coordinate system (NAD27) isn't supported. Reproject it to NAD83 or WGS 84 in QGIS first.", ex.Message);
	}

	[Fact]
	public void MissingDbf_SaysWhatToDo()
	{
		using TempFolder temp = new TempFolder();
		temp.CopyTown("parcels-stateplane", ".shp", ".shx", ".prj");
		GisException ex = Assert.Throws<GisException>(() => ShapefileFormat.Read(temp.Path("parcels-stateplane.shp")));
		Assert.Contains(".dbf", ex.Message);
	}

	[Fact]
	public void UpperCaseParts_AreFound()
	{
		using TempFolder temp = new TempFolder();
		foreach (string ext in new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg" })
		{
			File.Copy(Fixtures.Town("parcels-stateplane" + ext), temp.Path("PARCELS" + ext.ToUpperInvariant()));
		}
		Assert.Equal(30, GisFile.Read(temp.Path("PARCELS.SHP")).Features.Count);
	}

	[Theory]
	[InlineData(3735)]
	[InlineData(2223)]
	[InlineData(4326)]
	public void Write_ThenRead_GivesTheSameParcels(int epsg)
	{
		using TempFolder temp = new TempFolder();
		FeatureLayer source = Fixtures.SourceParcels();
		CoordinateSystem target = CoordinateSystem.FromEpsg(epsg);
		ShapefileFormat.Write(temp.Path("out.shp"), source, target);
		Assert.Equal("UTF-8", File.ReadAllText(temp.Path("out.cpg")));
		Assert.Equal(target.IsGeographic, CoordinateSystem.FromWkt(File.ReadAllText(temp.Path("out.prj"))).IsGeographic);
		FeatureLayer back = ShapefileFormat.Read(temp.Path("out.shp"));
		Fixtures.AssertSameParcels(back, 1e-9);
		Assert.Contains(back.Features, f => (string)f["street"] == "Rue Élan");
		Assert.Equal(FieldType.Boolean, back.Fields["has_garage"].Type);
		Assert.Equal(FieldType.Integer, back.Fields["year_built"].Type);
		if (Gdal.OgrInfo != null)
		{
			(int code, string output) = Gdal.RunOgrInfo("-so", "-al", temp.Path("out.shp"));
			Assert.True(code == 0, output);
			Assert.Contains("Feature Count: 30", output);
		}
	}

	[Fact]
	public void Write_RefusesAMixOfKinds()
	{
		using TempFolder temp = new TempFolder();
		FeatureLayer mixed = new FeatureLayer("mixed");
		mixed.AddFeature(GisSetup.Factory.CreatePoint(new Coordinate(-84, 39)));
		mixed.AddFeature(GisSetup.Factory.CreateLineString(new[] { new Coordinate(-84, 39), new Coordinate(-84.1, 39.1) }));
		Assert.Throws<GisException>(() => ShapefileFormat.Write(temp.Path("mixed.shp"), mixed));
	}
}
