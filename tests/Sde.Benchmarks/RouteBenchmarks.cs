using BenchmarkDotNet.Attributes;
using Sde.Core.Field;

namespace Sde.Benchmarks;

/// <summary>Ordering a field team's stops (nearest neighbor, then 2-opt) over scattered structures in a 3 km square.</summary>
[MemoryDiagnoser]
public class RouteBenchmarks
{
	private List<RouteStop> _stops;

	[Params(500, 2_000)]
	public int Stops { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		Random random = new Random(Stops);
		_stops = Enumerable.Range(0, Stops)
			.Select(_ => new RouteStop(Guid.NewGuid(), 39.94 + random.NextDouble() * 0.03, -82.01 + random.NextDouble() * 0.04))
			.ToList();
	}

	[Benchmark]
	public RoutePlan Plan() => RouteOrder.Plan(_stops, 39.94, -82.01);
}
