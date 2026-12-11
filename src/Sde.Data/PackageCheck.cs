using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Core.Quality;

namespace Sde.Data;

/// <summary>One thing that came back different from a written package: which assessment, which field, and both values.</summary>
public sealed record PackageDifference(Guid AssessmentID, string Assessment, string Field, string Written, string ReadBack);

public sealed class PackageCheckResult
{
	public int Assessments { get; init; }
	public List<PackageDifference> Differences { get; } = new();

	/// <summary>Why the check itself could not run (the package was still written), or null.</summary>
	public string Error { get; init; }

	public bool IsClean => Error == null && Differences.Count == 0;

	/// <summary>"Checked: all 120 assessments came back the same", or how many did not.</summary>
	public string Summary => Error != null ? "The package was written, but it couldn't be checked: " + Error
		: IsClean ? $"Checked: all {Assessments} assessment{(Assessments == 1 ? "" : "s")} came back the same."
		: $"Check failed: {Differences.Where(d => d.AssessmentID != Guid.Empty).Select(d => d.AssessmentID).Distinct().Count()} of {Assessments} assessments came back different"
			+ (Differences.Any(d => d.AssessmentID == Guid.Empty) ? ", and some photo files did not." : ".") + " The folder was kept.";

	/// <summary>The first few differences, one line each.</summary>
	public IEnumerable<string> Lines(int max = 10) => Differences.Take(max)
		.Select(d => $"{d.Assessment}: {d.Field} was \"{d.Written}\", read back as \"{d.ReadBack}\".")
		.Concat(Differences.Count > max ? new[] { $"…and {Differences.Count - max} more." } : Array.Empty<string>());
}

public sealed partial class ExchangeService
{
	/// <summary>
	/// Reads a written SDE_n folder back into a scratch database (never the user's) and compares each assessment and its
	/// structure with what is in the database now, by <see cref="AssessmentDiff"/>. The folder is left alone.
	/// Not compared, because the exchange format does not carry them or the import legitimately rewrites them:
	/// calculated results (AssessmentDiff skips them; the import recalculates), row IDs and LastUpdate (regenerated),
	/// and everything SDE for Mac keeps outside the FEMA package (status, history, links, letters).
	/// </summary>
	public PackageCheckResult CheckPackage(string folder, IReadOnlyCollection<Guid> assessmentIds, IProgress<(int Done, int Total)> progress = null)
	{
		string scratch = Path.Combine(Path.GetTempPath(), "sde-check-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(scratch);
		try
		{
			SdeStore copy = new SdeStore(SdeDatabase.Create(Path.Combine(scratch, "check.sqlite")));
			ImportResult import = new ExchangeService(copy).ImportFolder(folder, ExistingRecordAction.Skip);
			PackageCheckResult result = new PackageCheckResult { Assessments = assessmentIds.Count };
			// One read of each side instead of two per assessment.
			Dictionary<Guid, AssessmentFile> source = _store.LoadAssessments(assessmentIds).ToDictionary(f => f.Assessment.AssessmentID);
			Dictionary<Guid, AssessmentFile> readBack = copy.LoadAssessments(assessmentIds).ToDictionary(f => f.Assessment.AssessmentID);
			int done = 0;
			foreach (Guid id in assessmentIds)
			{
				AssessmentFile written = source.GetValueOrDefault(id);
				AssessmentFile back = readBack.GetValueOrDefault(id);
				string name = written == null ? id.ToString() : QaRules.Address(written.Property, _store.Reference);
				if (written != null && back == null)
				{
					result.Differences.Add(new PackageDifference(id, name, "Assessment", "in the package", "missing"));
				}
				else if (written != null)
				{
					foreach (FieldDiff d in AssessmentDiff.Compare(written, back, _store.Reference))
					{
						result.Differences.Add(new PackageDifference(id, name, d.Label, d.OldValue, d.NewValue));
					}
				}
				progress?.Report((++done, assessmentIds.Count));
			}
			foreach (string w in import.Warnings.Where(w => w.StartsWith("Photo", StringComparison.Ordinal)))
			{
				result.Differences.Add(new PackageDifference(Guid.Empty, "Photos", "Photo file", "in the package", w));
			}
			return result;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException or FormatException or Newtonsoft.Json.JsonException)
		{
			// The folder is already written; a check that can't run must not turn the export into a failure.
			return new PackageCheckResult { Assessments = assessmentIds.Count, Error = ex.Message };
		}
		finally
		{
			SqliteConnection.ClearAllPools();
			try
			{
				Directory.Delete(scratch, recursive: true);
			}
			catch (IOException)
			{
			}
		}
	}
}
