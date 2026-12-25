using System.Text.RegularExpressions;
using Dapper;
using Sde.Core.Exchange;
using Sde.Data;

namespace Sde.TestSupport;

/// <summary>A community-sized database for the scale tests and the benchmarks.</summary>
public static class Community
{
	/// <summary>Damage repeats every 3 structures and depth every 9 (see the import below).</summary>
	private const int Pattern = 9;

	private static readonly Regex IdPattern = new Regex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.Compiled);

	/// <summary>
	/// Fills the database with <paramref name="count"/> copies of the sample ranch: new IDs, street numbers from 1001,
	/// damage that varies by element, a parcel number, a flood elevation, and a place on a grid about 30 m apart. The
	/// copies are the same on every run, so timings compare. The first nine go through one import. Damage and depth
	/// repeat after nine, so the rest are copied from those nine inside the database, which is about ten times faster.
	/// </summary>
	public static void Populate(SdeStore store, int count)
	{
		SampleCases.RanchFlood(store);
		ExchangeService x = new ExchangeService(store);
		string one = SdeExchangeFolder.Serialize(x.ReadDataset());
		Random random = new Random(count);
		byte[] bytes = new byte[16];
		SdeDataset all = new SdeDataset();
		for (int i = 1; i < Math.Min(count, Pattern + 1); i++)
		{
			Dictionary<string, string> ids = new();
			SdeDataset copy = SdeExchangeFolder.Deserialize(IdPattern.Replace(one, m =>
			{
				if (!ids.TryGetValue(m.Value, out string id))
				{
					random.NextBytes(bytes);
					ids[m.Value] = id = new Guid(bytes).ToString();
				}
				return id;
			}));
			copy.Properties[0].StreetNumber = (1000 + i).ToString();
			copy.Properties[0].ParcelNumber = $"12-{i:000000}";
			copy.Properties[0].Latitude = Math.Round(39.94m + i / 100 * 0.0003m, 6);
			copy.Properties[0].Longitude = Math.Round(-82.01m + i % 100 * 0.0004m, 6);
			copy.Assessments[0].DepthOfFlood = 700m + i % 9 * 0.5m;
			copy.ElementPercentages.ForEach(e => e.UserDamage = (i * 7 + e.CalcID * 13) % 21 * 5);
			all.Properties.AddRange(copy.Properties);
			all.Assessments.AddRange(copy.Assessments);
			all.ElementPercentages.AddRange(copy.ElementPercentages);
			all.CostAdjustments.AddRange(copy.CostAdjustments);
			all.AdditionalAdjustments.AddRange(copy.AdditionalAdjustments);
		}
		x.Import(all, null, ExistingRecordAction.Skip);
		if (count > Pattern + 1)
		{
			CopyRows(store, count);
		}
	}

	private static void CopyRows(SdeStore store, int count) => store.Database.InTransaction((c, tx) =>
	{
		// Structure n is a copy of the one of the nine with its damage and depth. Its IDs are that one's, with n as the first eight digits.
		c.Execute("""
			CREATE TEMP TABLE Copies AS
			WITH RECURSIVE k(n) AS (SELECT @first UNION ALL SELECT n + 1 FROM k WHERE n < @last)
			SELECT k.n, printf('%08x', k.n) AS Prefix, p.PropertyID AS FromProperty, a.AssessmentID AS FromAssessment
			FROM k JOIN Property p ON p.StreetNumber = CAST(1001 + (k.n - 1) % @pattern AS TEXT) JOIN Assessment a ON a.PropertyID = p.PropertyID
			""", new { first = Pattern + 1, last = count - 1, pattern = Pattern }, tx);
		Dictionary<string, string> changed = new Dictionary<string, string>
		{
			["Property.StreetNumber"] = "CAST(1000 + n AS TEXT)",
			["Property.ParcelNumber"] = "printf('12-%06d', n)",
			["Property.Latitude"] = "ROUND(39.94 + n / 100 * 0.0003, 6)",
			["Property.Longitude"] = "ROUND(-82.01 + n % 100 * 0.0004, 6)",
			["LastFiveAssesments.StreetAddress"] = "(1000 + n) || SUBSTR(t.StreetAddress, INSTR(t.StreetAddress, ' '))",
			["RowVersion.Seq"] = "t.Seq + n * 1000",
		};
		string[] ids = { "PropertyID", "AssessmentID", "ElementID", "ResultID", "AdditionalAdjustmentID", "OriginalPropertyID", "ObjectID" };
		foreach ((string table, string from) in new[]
		{
			("Property", "t.PropertyID = FromProperty"),
			("Assessment", "t.AssessmentID = FromAssessment"),
			("ElementPercentage", "t.AssessmentID = FromAssessment"),
			("CostAdjustmentResult", "t.AssessmentID = FromAssessment"),
			("AdditionalAdjustment", "t.AssessmentID = FromAssessment"),
			("LastFiveAssesments", "t.AssessmentID = FromAssessment"),
			("EditHistory", "t.PropertyID = FromProperty"),
			("RowVersion", "t.ObjectID IN (FromProperty, FromAssessment)"),
		})
		{
			List<string> columns = c.Query<string>("SELECT name FROM pragma_table_info(@table) WHERE name <> 'HistoryID'", new { table }, tx).ToList();
			IEnumerable<string> values = columns.Select(name => changed.TryGetValue(table + "." + name, out string value) ? value
				: ids.Contains(name) ? $"Prefix || SUBSTR(t.{name}, 9)" : "t." + name);
			c.Execute($"INSERT INTO {table} ({string.Join(", ", columns)}) SELECT {string.Join(", ", values)} FROM Copies JOIN {table} t ON {from} ORDER BY n", transaction: tx);
		}
		c.Execute("DROP TABLE Copies", transaction: tx);
	});
}
