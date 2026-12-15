using System.Data;
using Dapper;
using Sde.Core.Assessments;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>One batch of changes in edit history (a bulk edit, import, AI assistant call, depth apply, merge...), for the Activity list.</summary>
/// <param name="Changes">Field values the batch changed, not counting events such as "Imported".</param>
/// <param name="Note">What a revert would leave as it is, or why there is no Revert; null when a revert puts everything back.</param>
public sealed record EditBatchSummary(
	string BatchId,
	string Via,
	DateTime ChangedOn,
	string ChangedBy,
	int Assessments,
	int Structures,
	int Changes,
	bool Reverted,
	bool CanRevert,
	string Note);

public sealed partial class SdeStore
{
	/// <summary>The setting that records a batch was put back; its value is the revert's own batch.</summary>
	private static string RevertedKey(string batchId) => "Reverted." + batchId;

	/// <summary>
	/// Notes that <paramref name="batchId"/> was put back by <paramref name="revertBatchId"/>, so the Activity list can
	/// say so. <see cref="RevertBatch"/> does this on its own when everything was put back (including a merge's undo).
	/// </summary>
	public void MarkReverted(string batchId, string revertBatchId) =>
		Database.InTransaction((c, tx) => MarkReverted(c, tx, batchId, revertBatchId));

	private static void MarkReverted(System.Data.IDbConnection c, System.Data.IDbTransaction tx, string batchId, string revertBatchId) =>
		TableMap<MacSettingRecord>.Upsert(c, new MacSettingRecord { Key = RevertedKey(batchId), Value = revertBatchId ?? "" }, tx);

	/// <summary>
	/// The newest <paramref name="limit"/> batches in edit history, newest first, so a database with years of history
	/// stays quick: the newest are found from IX_EditHistory_Batch alone (a batch's newest row is its highest
	/// HistoryID), and only those few are read in full. A batch can be reverted when it changed a field FEMA's
	/// version has (see <see cref="RevertBatch"/>), is an AI assistant call, or is a merge that can still be undone,
	/// and has not been put back.
	/// </summary>
	public List<EditBatchSummary> ListBatches(int limit = 100) => Database.Read(c =>
	{
		string[] ids = c.Query<string>(
			"SELECT BatchId FROM EditHistory WHERE BatchId IS NOT NULL GROUP BY BatchId ORDER BY MAX(HistoryID) DESC LIMIT @limit", new { limit }).ToArray();
		if (ids.Length == 0)
		{
			return new List<EditBatchSummary>();
		}
		Dictionary<string, (string Via, DateTime On, string By, int Assessments, int Structures)> heads = c.Query<(string BatchId, string Via, DateTime On, string By, int Assessments, int Structures)>(
			"""
			SELECT BatchId, MIN(Via), MAX(ChangedOn), MIN(ChangedBy), COUNT(DISTINCT AssessmentID),
				COUNT(DISTINCT CASE WHEN AssessmentID IS NULL THEN PropertyID END)
			FROM EditHistory WHERE BatchId IN @ids GROUP BY BatchId
			""", new { ids }).ToDictionary(r => r.BatchId, r => (r.Via, r.On, r.By, r.Assessments, r.Structures));
		ILookup<string, (string Field, int Rows)> fields = c.Query<(string BatchId, string Field, int Rows)>(
			"SELECT BatchId, Field, COUNT(*) FROM EditHistory WHERE BatchId IN @ids GROUP BY BatchId, Field", new { ids })
			.ToLookup(r => r.BatchId, r => (r.Field, r.Rows));
		string[] keys = ids.SelectMany(id => new[] { RevertedKey(id), MergeKey(id) }).ToArray();
		HashSet<string> settings = c.Query<string>("""
			SELECT Key FROM MacSetting WHERE Key IN @keys AND
				(Key NOT LIKE 'Merge.%' OR EXISTS
					(SELECT 1 FROM Property p WHERE p.PropertyID = json_extract(MacSetting.Value, '$.MergePropertyID')))
			""", new { keys }).ToHashSet();

		string[] unavailable = ids.Where(id => heads[id].Via == SaveVia.Merge && !settings.Contains(MergeKey(id)) && !settings.Contains(RevertedKey(id))).ToArray();
		HashSet<string> legacyUndos = LegacyMergeUndos(c, unavailable);
		List<EditBatchSummary> list = new List<EditBatchSummary>();
		foreach (string id in ids)
		{
			(string via, DateTime on, string by, int assessments, int structures) = heads[id];
			int changes = 0;
			int leftAlone = 0;
			bool catalogField = false;
			foreach ((string field, int rows) in fields[id])
			{
				if (field != null)
				{
					changes += rows;
				}
				if (field != null && FieldCatalog.Get(field) != null)
				{
					catalogField = true;
				}
				else
				{
					leftAlone += rows;
				}
			}
			bool merge = settings.Contains(MergeKey(id));
			bool reverted = settings.Contains(RevertedKey(id)) || legacyUndos.Contains(id);
			bool ai = via == SaveVia.AiAssistant;
			string note = null;
			if (merge)
			{
				note = "Undoing a merge puts both structures back as they were. It is refused if either was changed since.";
			}
			else if (via == SaveVia.Merge)
			{
				note = "This merge can no longer be undone because its undo record is unavailable.";
			}
			else if (ai)
			{
				note = "Puts back the fields, statuses and records this call changed. Anything changed again since is left as it is.";
			}
			else if (!catalogField)
			{
				note = "This can't be put back from here. It changed only records such as events, statuses, photos or new assessments.";
			}
			else if (leftAlone > 0)
			{
				note = "Puts back changed values only. New or removed records, statuses and photos stay as they are.";
			}
			list.Add(new EditBatchSummary(id, via, on, by, assessments, structures, changes, reverted, !reverted && (via == SaveVia.Merge ? merge : catalogField || ai), reverted ? null : note));
		}
		return list;
	});

	/// <summary>
	/// Before the explicit marker, Undo wrote reciprocal events on both structures and every moved assessment.
	/// Require one matching pair in the entire history of the duplicate, even outside the Activity page.
	/// Missing events or repeated merges of that duplicate are insufficient evidence.
	/// </summary>
	private static HashSet<string> LegacyMergeUndos(IDbConnection c, string[] candidates)
	{
		HashSet<string> reverted = new();
		if (candidates.Length == 0)
		{
			return reverted;
		}
		// Start with the batch index and look up just the related batches by structure.
		ILookup<string, EditHistoryRecord> events = c.Query<EditHistoryRecord>("""
			SELECT HistoryID, PropertyID, AssessmentID, BatchId, Via, Label FROM EditHistory
			WHERE Field IS NULL AND BatchId IN (
				SELECT related.BatchId FROM EditHistory original JOIN EditHistory related ON related.PropertyID = original.PropertyID
				WHERE original.BatchId IN @candidates AND original.AssessmentID IS NULL AND original.Label GLOB 'Merged into *'
					AND related.AssessmentID IS NULL AND related.Field IS NULL AND related.Via IN (@merge, @undo)
					AND (related.Label GLOB 'Merged into *' OR related.Label GLOB 'Merge undone: back from *'))
			""", new { candidates, merge = SaveVia.Merge, undo = SaveVia.Undo }).ToLookup(h => h.BatchId);
		ILookup<Guid?, EditHistoryRecord> byDuplicate = events.SelectMany(g => g)
			.Where(h => h.AssessmentID == null && (h.Label?.StartsWith("Merged into ", StringComparison.Ordinal) == true
				|| h.Label?.StartsWith("Merge undone: back from ", StringComparison.Ordinal) == true))
			.ToLookup(h => h.PropertyID);
		foreach (string id in candidates)
		{
			List<EditHistoryRecord> original = events[id].ToList();
			EditHistoryRecord duplicate = original.Find(h => h.AssessmentID == null && h.Label?.StartsWith("Merged into ", StringComparison.Ordinal) == true);
			const string prefix = "Merged with the duplicate structure at ";
			EditHistoryRecord kept = original.Find(h => h.AssessmentID == null && h.Label?.StartsWith(prefix, StringComparison.Ordinal) == true);
			if (duplicate?.PropertyID == null || kept?.PropertyID == null || kept.PropertyID == duplicate.PropertyID
				|| original.Any(h => h.Via != SaveVia.Merge) || original.Count(h => h.AssessmentID == null) != 3
				|| !original.Any(h => h.PropertyID == duplicate.PropertyID && h.AssessmentID == null && h.Label == "Moved to Recently deleted")
				|| byDuplicate[duplicate.PropertyID].Count() != 2)
			{
				continue;
			}
			string keepLabel = duplicate.Label["Merged into ".Length..];
			string duplicateLabel = kept.Label[prefix.Length..];
			EditHistoryRecord back = byDuplicate[duplicate.PropertyID].FirstOrDefault(h => h.Via == SaveVia.Undo && h.Label == "Merge undone: back from " + keepLabel);
			if (back == null || back.HistoryID <= original.Max(h => h.HistoryID))
			{
				continue;
			}
			List<EditHistoryRecord> undo = events[back.BatchId].ToList();
			if (undo.Any(h => h.Via != SaveVia.Undo) || undo.Count(h => h.AssessmentID == null) != 2
				|| !undo.Any(h => h.AssessmentID == null && h.PropertyID == kept.PropertyID
				&& h.Label == $"Merge undone: {duplicateLabel} is a separate structure again"))
			{
				continue;
			}
			List<EditHistoryRecord> moved = original.Where(h => h.AssessmentID.HasValue).ToList();
			List<EditHistoryRecord> restored = undo.Where(h => h.AssessmentID.HasValue).ToList();
			if (moved.All(h => h.PropertyID == duplicate.PropertyID && h.Label == "Moved here from the duplicate structure at " + duplicateLabel)
				&& restored.All(h => h.PropertyID == duplicate.PropertyID && h.Label == "Moved back from " + keepLabel + " (merge undone)")
				&& moved.Select(h => h.AssessmentID).Order().SequenceEqual(restored.Select(h => h.AssessmentID).Order()))
			{
				reverted.Add(id);
			}
		}
		return reverted;
	}
}
