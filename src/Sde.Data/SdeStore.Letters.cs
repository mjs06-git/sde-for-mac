using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>A letter written to an owner (Mac-only table LetterLog).</summary>
[Table("LetterLog")]
public sealed class LetterLogRecord
{
	[Key] public Guid LetterID { get; set; }

	public Guid AssessmentID { get; set; }

	/// <summary>"Substantial damage", "Not substantially damaged", "Substantial improvement", or a compliance letter ("Compliance options", "ICC support", "Deadline reminder").</summary>
	public string Kind { get; set; }

	/// <summary>The template's file name.</summary>
	public string Template { get; set; }

	public DateTime? GeneratedOn { get; set; }

	/// <summary>When it was sent (null until someone marks it as sent).</summary>
	public DateTime? SentOn { get; set; }

	/// <summary>Where the letter was written (full path).</summary>
	public string FileName { get; set; }

	/// <summary>The SHA-256 of the file as it was written (see <see cref="SdeStore.LetterHash"/>); null for letters logged before it was kept.</summary>
	public string FileHash { get; set; }
}

public sealed partial class SdeStore
{
	/// <summary>
	/// The SHA-256 of a letter file, in lowercase hex, that ties the logged letter to the file SDE wrote; null when the
	/// file can't be read.
	/// </summary>
	public static string LetterHash(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		try
		{
			using FileStream stream = File.OpenRead(path);
			return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return null;
		}
	}

	/// <summary>
	/// Records letters just written (one row each, LetterID, GeneratedOn and FileHash filled in when missing), with a
	/// history event per letter.
	/// </summary>
	public void AddLetters(IEnumerable<LetterLogRecord> letters, SaveContext context = null)
	{
		ArgumentNullException.ThrowIfNull(letters);
		SaveContext ctx = context ?? SaveContext.App;
		Database.InTransaction((c, tx) =>
		{
			foreach (LetterLogRecord l in letters)
			{
				Guid propertyId = PropertyOf(c, tx, l.AssessmentID);
				if (l.LetterID == Guid.Empty)
				{
					l.LetterID = Guid.NewGuid();
				}
				l.GeneratedOn ??= Clock();
				l.FileHash ??= LetterHash(l.FileName);
				TableMap<LetterLogRecord>.Insert(c, l, tx);
				WriteEvent(c, tx, propertyId, l.AssessmentID, $"Letter written: {l.Kind ?? "letter"} ({Path.GetFileName(l.FileName ?? "")})", ctx);
				ApplyDeadlineRuleForAssessment(c, tx, l.AssessmentID, ctx);
			}
		});
	}

	/// <summary>An assessment's letters, newest first.</summary>
	public List<LetterLogRecord> GetLetters(Guid assessmentId) => Database.Read(c => GetLetters(c, new[] { assessmentId }));

	/// <summary>The letters of several assessments, newest first, read in chunks over one connection.</summary>
	public List<LetterLogRecord> GetLetters(IEnumerable<Guid> assessmentIds) => Database.Read(c =>
	{
		List<LetterLogRecord> found = new List<LetterLogRecord>();
		foreach (Guid[] chunk in assessmentIds.Distinct().Chunk(500))
		{
			found.AddRange(GetLetters(c, chunk));
		}
		if (found.Count > 1)
		{
			found.Sort((a, b) => Nullable.Compare(b.GeneratedOn, a.GeneratedOn));
		}
		return found;
	});

	/// <summary>The letters of several assessments, newest first, over a connection the caller holds.</summary>
	internal static List<LetterLogRecord> GetLetters(System.Data.IDbConnection c, IReadOnlyCollection<Guid> assessmentIds) =>
		TableMap<LetterLogRecord>.Select(c, "AssessmentID IN @assessmentIds", new { assessmentIds = IdText(assessmentIds) }, orderBy: "GeneratedOn DESC").ToList();

	/// <summary>
	/// Marks an assessment's letter as sent: every letter of it not yet marked gets <paramref name="sentOn"/> (today
	/// when null), and the assessment's status becomes Letter sent, which locks it. Both happen together or not at all.
	/// Returns how many letters were marked (0 when none had been written in SDE; the status still changes).
	/// </summary>
	public int MarkLetterSent(Guid assessmentId, DateTime? sentOn = null, SaveContext context = null)
	{
		SaveContext ctx = context ?? SaveContext.App;
		return Database.InTransaction((c, tx) =>
		{
			Guid propertyId = PropertyOf(c, tx, assessmentId);
			DateTime when = sentOn ?? Clock().Date;
			List<LetterLogRecord> unsent = TableMap<LetterLogRecord>.Select(c, "AssessmentID = @assessmentId AND SentOn IS NULL", new { assessmentId }, tx).ToList();
			foreach (LetterLogRecord l in unsent)
			{
				l.SentOn = when;
				TableMap<LetterLogRecord>.Update(c, l, tx);
				WriteEvent(c, tx, propertyId, assessmentId, $"Letter sent: {l.Kind ?? "letter"} ({when.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture)})", ctx);
			}
			SetStatus(c, tx, assessmentId, AssessmentStatus.LetterSent, null, ctx);
			return unsent.Count;
		});
	}
}
