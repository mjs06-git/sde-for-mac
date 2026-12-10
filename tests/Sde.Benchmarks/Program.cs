using BenchmarkDotNet.Running;

namespace Sde.Benchmarks;

/// <summary>
/// The speed baselines in docs/TEST-REPORT.md. Run them all in Release from the repository root with
/// <c>dotnet run -c Release --project tests/Sde.Benchmarks -- --filter '*'</c>, or one class with a filter such as
/// <c>'*Route*'</c>. Results go to BenchmarkDotNet.Artifacts in the current folder.
/// </summary>
public static class Program
{
	public static void Main(string[] args) => BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}
