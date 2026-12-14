using System.Text;
using Newtonsoft.Json.Linq;
using Sde.Core.Depth;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>
/// Files from the user that are cut short or damaged. Each reader may only fail with what its caller already catches:
/// the Import page for an exchange folder, the Depth sheet (and the review command) for a high-water-mark file.
/// </summary>
public class MalformedInputTests
{
	private const string MarksCsv = "HWM ID,Latitude,Longitude,Elevation (ft),Vertical Datum,Quality\r\n"
		+ "1,39.7001,-84.2001,742.3,NAVD88,Good\r\n2,39.7002,-84.2003,742.9,NAVD88,2\r\n3,39.7010,-84.2010,743.1,NGVD29,\"Fair\"\r\n";

	private const string MarksGeoJson = """
		{"type":"FeatureCollection","features":[
		{"type":"Feature","id":7,"geometry":{"type":"Point","coordinates":[-84.2001,39.7001]},"properties":{"hwm_id":"A","elev_ft":742.3,"vdatum":"NAVD88","hwm_quality_id":2}},
		{"type":"Feature","geometry":{"type":"Point","coordinates":[-84.2003,39.7002]},"properties":{"label":"B","elevation":"742.9","quality":"Good"}},
		{"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]},"properties":{}}]}
		""";

	/// <summary>What the Depth sheet's catch shows as "Couldn't read the file".</summary>
	private static bool IsHighWaterMarkFailure(Exception ex) => ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException;

	[Theory]
	[InlineData("marks.csv", MarksCsv)]
	[InlineData("marks.geojson", MarksGeoJson)]
	public void HighWaterMarkFile_Damaged_FailsCleanly(string fileName, string content)
	{
		Malformed.CheckBytes(new UTF8Encoding(false).GetBytes(content), fileName, path => HighWaterMarkFiles.Read(path), IsHighWaterMarkFailure);
	}

	/// <summary>What the Import page's catch shows as "Can't import that".</summary>
	private static bool IsExchangeFailure(Exception ex) => ex is InvalidDataException or InvalidOperationException or IOException or Newtonsoft.Json.JsonException;

	[Fact]
	public void ExchangeFolder_DamagedExportJson_FailsCleanly()
	{
		using TempDatabase t = new TempDatabase();
		string json = Path.Combine(TestPaths.Root, "tests", "fixtures", "mdb-source", "Export.json");
		Malformed.CheckBytes(File.ReadAllBytes(json), "Export.json", path => new ExchangeService(t.Store).ImportFolder(Path.GetDirectoryName(path), ExistingRecordAction.Skip), IsExchangeFailure);
	}

	/// <summary>Well-formed JSON with the wrong thing in a place: a list given a null record or a number, or its first record's fields set to null, text or a huge number.</summary>
	[Fact]
	public void ExchangeFolder_WrongKindOfValue_FailsCleanly()
	{
		using TempDatabase t = new TempDatabase();
		JObject original = JObject.Parse(File.ReadAllText(Path.Combine(TestPaths.Root, "tests", "fixtures", "mdb-source", "Export.json")));
		List<string> failures = new();
		foreach (JProperty list in original.Properties().Where(p => p.Value is JArray { Count: > 0 }))
		{
			foreach (string variant in new[] { "null item", "number", "null fields", "text fields", "huge fields" })
			{
				JObject copy = (JObject)original.DeepClone();
				JArray array = (JArray)copy[list.Name];
				if (variant == "null item")
				{
					array.Insert(0, JValue.CreateNull());
				}
				else if (variant == "number")
				{
					copy[list.Name] = 7;
				}
				else
				{
					foreach (JProperty field in ((JObject)array[0]).Properties().ToList())
					{
						field.Value = variant == "null fields" ? JValue.CreateNull() : variant == "text fields" ? "x" : 99999999999999999999.0;
					}
				}
				string folder = Path.Combine(t.Folder, "ex-" + failures.Count + list.Name + variant.Replace(' ', '-'));
				Directory.CreateDirectory(folder);
				File.WriteAllText(Path.Combine(folder, "Export.json"), copy.ToString());
				try
				{
					new ExchangeService(t.Store).ImportFolder(folder, ExistingRecordAction.Skip);
				}
				catch (Exception ex)
				{
					if (!IsExchangeFailure(ex))
					{
						failures.Add($"{list.Name}, {variant}: {ex.GetType().Name}: {ex.Message} at {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
					}
				}
			}
		}
		Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
	}

	/// <summary>Well-formed GeoJSON with the wrong kind of value in each place a mark is read from.</summary>
	[Theory]
	[InlineData("""{"type":5}""")]
	[InlineData("""{"type":"FeatureCollection","features":[null,1,"x",[],{}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":5,"coordinates":[1,2]}}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":null,"coordinates":[1,2]}}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":["a",null]}}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[[1],{}]}}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","id":{},"geometry":{"type":"Point","coordinates":[-84.2,39.7]},"properties":{"elev_ft":{},"vdatum":[],"hwm_quality_id":true}}]}""")]
	[InlineData("""{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[-84.2,39.7]},"properties":[1,2]}]}""")]
	[InlineData("""{"type":"FeatureCollection","crs":{"type":"name","properties":5},"features":[]}""")]
	[InlineData("""{"type":"FeatureCollection","crs":5,"features":{}}""")]
	public void HighWaterMarkFile_WrongKindOfValue_FailsCleanly(string json)
	{
		string path = Path.Combine(Path.GetTempPath(), "sde-marks-" + Guid.NewGuid().ToString("N") + ".geojson");
		File.WriteAllText(path, json);
		try
		{
			Exception thrown = Record.Exception(() => HighWaterMarkFiles.Read(path));
			Assert.True(thrown == null || IsHighWaterMarkFailure(thrown), thrown?.ToString());
		}
		finally
		{
			File.Delete(path);
		}
	}
}
