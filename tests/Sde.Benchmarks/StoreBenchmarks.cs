using BenchmarkDotNet.Attributes;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.Benchmarks;

/// <summary>Reading a 10,000-structure database: the Structures list, and every assessment in full (exports, reports, recalculation).</summary>
[MemoryDiagnoser]
public class StoreBenchmarks
{
	private TempDatabase _db;

	[GlobalSetup]
	public void Setup()
	{
		_db = new TempDatabase();
		Community.Populate(_db.Store, 10_000);
	}

	[GlobalCleanup]
	public void Cleanup() => _db.Dispose();

	[Benchmark]
	public List<StructureSummary> ListStructures() => _db.Store.ListStructures();

	[Benchmark]
	public List<AssessmentFile> LoadAllAssessments() => _db.Store.LoadAllAssessments();
}
