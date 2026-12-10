using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Sde.Calculation;
using Sde.Core.Assessments;

namespace Sde.Core.Calculation;

/// <summary>
/// The text a Final snapshot stores: the calculation's input (the assessment file), its result with the trace, and a
/// hash of FEMA's element tables, so an auditor can tell later whether the tables the number came from have changed.
/// </summary>
public static class SnapshotData
{
	private static readonly string[] TableResources = { "Sde.Calculation.residential.tsv.gz", "Sde.Calculation.commercial.tsv.gz", "Sde.Calculation.lookup.json" };

	private static readonly Lazy<string> _tablesHash = new(ComputeTablesHash, LazyThreadSafetyMode.ExecutionAndPublication);

	private static readonly JsonSerializerSettings Settings = new()
	{
		Formatting = Formatting.Indented,
		Converters = { new StringEnumConverter() },
		DateParseHandling = DateParseHandling.None,
	};

	/// <summary>SHA-256 (hex) of the element tables embedded in the calculation engine. Read only; it changes only with a new engine build.</summary>
	public static string TablesHash => _tablesHash.Value;

	public static string InputJson(AssessmentFile file) => JsonConvert.SerializeObject(file, Settings);

	public static AssessmentFile ReadInput(string json) => JsonConvert.DeserializeObject<AssessmentFile>(json, Settings);

	public static string ResultJson(CalculationResult result) => JsonConvert.SerializeObject(result, Settings);

	private static string ComputeTablesHash()
	{
		Assembly engine = typeof(ElementTables).Assembly;
		using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		foreach (string name in TableResources)
		{
			using Stream s = engine.GetManifestResourceStream(name) ?? throw new InvalidOperationException("The engine's table " + name + " is missing.");
			byte[] buffer = new byte[81920];
			int n;
			while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
			{
				hash.AppendData(buffer, 0, n);
			}
		}
		return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
	}
}
