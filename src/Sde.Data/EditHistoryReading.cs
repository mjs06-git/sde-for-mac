namespace Sde.Data;

/// <summary>Questions to ask of an assessment's <see cref="EditHistoryRecord"/> rows once they are read (as <see cref="SdeStore.GetHistory"/> returns them).</summary>
public static class EditHistoryReading
{
	/// <summary>The history key of a status change (its NewValue is the status's label).</summary>
	public const string StatusField = "Status";

	/// <summary>The latest change to each field, by field key. Events and status changes are left out.</summary>
	public static Dictionary<string, EditHistoryRecord> LatestPerField(IEnumerable<EditHistoryRecord> rows) =>
		rows.Where(IsFieldChange)
			.GroupBy(r => r.Field)
			.ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ChangedOn).ThenByDescending(r => r.HistoryID).First());

	/// <summary>When the assessment was last made Reviewed, or null if it never was.</summary>
	public static DateTime? LastReviewed(IEnumerable<EditHistoryRecord> rows) =>
		rows.Where(r => r.Field == StatusField && r.NewValue == AssessmentStatuses.Label(AssessmentStatus.Reviewed))
			.Select(r => (DateTime?)r.ChangedOn)
			.Max();

	/// <summary>The field changes made after the assessment was last made Reviewed, newest first. Empty if it never was.</summary>
	public static List<EditHistoryRecord> ChangedSinceReviewed(IEnumerable<EditHistoryRecord> rows)
	{
		List<EditHistoryRecord> all = rows.ToList();
		return LastReviewed(all) is DateTime reviewed
			? all.Where(r => IsFieldChange(r) && r.ChangedOn > reviewed).OrderByDescending(r => r.ChangedOn).ThenByDescending(r => r.HistoryID).ToList()
			: new List<EditHistoryRecord>();
	}

	private static bool IsFieldChange(EditHistoryRecord r) => r.Field != null && r.Field != StatusField;
}
