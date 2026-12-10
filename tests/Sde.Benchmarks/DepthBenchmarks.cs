using BenchmarkDotNet.Attributes;
using Sde.Core.Depth;

namespace Sde.Benchmarks;

/// <summary>
/// Water-surface estimates from 500 high-water marks: one structure (the editor's suggestion), and 10,000 through the
/// spatial index (depths for a whole event). Marks and structures cover the same 3 km square as <see cref="Community"/>.
/// </summary>
[MemoryDiagnoser]
public class DepthBenchmarks
{
	private List<HighWaterMark> _marks;
	private List<(double Lat, double Lon)> _structures;

	[GlobalSetup]
	public void Setup()
	{
		Random random = new Random(1);
		_marks = Enumerable.Range(0, 500).Select(i => new HighWaterMark
		{
			Id = "HWM" + i,
			Latitude = 39.94 + random.NextDouble() * 0.03,
			Longitude = -82.01 + random.NextDouble() * 0.04,
			ElevationFt = 700m + (decimal)Math.Round(random.NextDouble() * 5, 2),
			DatumName = "NAVD88",
			Quality = random.Next(1, 7),
		}).ToList();
		_structures = Enumerable.Range(0, 10_000).Select(i => (39.94 + i / 100 * 0.0003, -82.01 + i % 100 * 0.0004)).ToList();
	}

	[Benchmark]
	public WaterSurfaceEstimate EstimateOne() => HighWaterMarks.Estimate(_marks, 39.955, -81.99);

	[Benchmark]
	public int Estimate10000WithIndex()
	{
		HighWaterMarkIndex index = HighWaterMarks.Index(_marks);
		int estimated = 0;
		foreach ((double lat, double lon) in _structures)
		{
			estimated += index.Estimate(lat, lon).ElevationFt != null ? 1 : 0;
		}
		return estimated;
	}
}
