using BenchmarkDotNet.Attributes;
using Sde.Calculation.Models;
using Sde.Core.Assessments;

namespace Sde.Benchmarks;

/// <summary>FEMA's calculation through <see cref="AssessmentCalculator.Recalculate"/>: one assessment (every edit), and 1,000 (a recalculation of a whole event).</summary>
[MemoryDiagnoser]
public class CalculationBenchmarks
{
	private TempDatabase _db;
	private AssessmentCalculator _calculator;
	private List<AssessmentFile> _files;

	[GlobalSetup]
	public void Setup()
	{
		_db = new TempDatabase();
		Community.Populate(_db.Store, 1_000);
		_calculator = _db.Store.Calculator;
		_files = _db.Store.LoadAllAssessments();
	}

	[GlobalCleanup]
	public void Cleanup() => _db.Dispose();

	[Benchmark]
	public DataInputOutputModel RecalculateOne() => _calculator.Recalculate(_files[0]);

	[Benchmark]
	public void Recalculate1000()
	{
		foreach (AssessmentFile f in _files)
		{
			_calculator.Recalculate(f);
		}
	}
}
