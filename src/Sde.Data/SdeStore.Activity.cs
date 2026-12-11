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
	/// say so. <see cref="RevertBatch"/> does this on its own when everything was put back (a merge's undo needs no mark).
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
		HashSet<string> settings = c.Query<string>("SELECT Key FROM MacSetting WHERE Key IN @keys", new { keys }).ToHashSet();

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
			// A merge's undo record is removed when it is undone, and that restores every row exactly, so it can't also leave a mark.
			bool reverted = settings.Contains(RevertedKey(id)) || (via == SaveVia.Merge && !merge);
			bool ai = via == SaveVia.AiAssistant;
			string note = null;
			if (merge)
			{
				note = "Undoing a merge puts both structures back as they were. It is refused if either was changed since.";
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
			list.Add(new EditBatchSummary(id, via, on, by, assessments, structures, changes, reverted, !reverted && (catalogField || merge || ai), reverted ? null : note));
		}
		return list;
	});
}
