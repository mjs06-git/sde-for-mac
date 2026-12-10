using BenchmarkDotNet.Attributes;
using Sde.Core.Quality;

namespace Sde.Benchmarks;

/// <summary>Every quality check over a whole event, as the Review page and the check before an SDE export run them.</summary>
[MemoryDiagnoser]
public class QualityBenchmarks
{
	private TempDatabase _db;
	private QaInput _input;

	[Params(1_000, 10_000)]
	public int Assessments { get; set; }

	[GlobalSetup]
	public void Setup()
	{
		_db = new TempDatabase();
		Community.Populate(_db.Store, Assessments);
		_input = _db.Store.LoadQaInput();
	}

	[GlobalCleanup]
	public void Cleanup() => _db.Dispose();

	[Benchmark]
	public QaResult CheckWithStatus() => QaRules.CheckWithStatus(_input);
}
