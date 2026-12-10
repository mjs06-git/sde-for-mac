using System.Text.RegularExpressions;
using Sde.Core.Exchange;
using Sde.Data;

namespace Sde.TestSupport;

/// <summary>A community-sized database for the scale tests and the benchmarks.</summary>
public static class Community
{
	private static readonly Regex IdPattern = new Regex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.Compiled);

	/// <summary>
	/// Fills the database with <paramref name="count"/> copies of the sample ranch through one import: new IDs, street
	/// numbers from 1001, damage that varies by element, a parcel number, a flood elevation, and a place on a grid about
	/// 30 m apart. The copies are the same on every run, so timings compare.
	/// </summary>
	public static void Populate(SdeStore store, int count)
	{
		SampleCases.RanchFlood(store);
		ExchangeService x = new ExchangeService(store);
		string one = SdeExchangeFolder.Serialize(x.ReadDataset());
		Random random = new Random(count);
		byte[] bytes = new byte[16];
		SdeDataset all = new SdeDataset();
		for (int i = 1; i < count; i++)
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
	}
}
