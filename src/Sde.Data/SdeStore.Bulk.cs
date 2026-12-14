using System.Globalization;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>What a bulk change did: how many assessments changed, which were left alone because they are locked.</summary>
public sealed class BulkResult
{
	public string BatchId { get; init; }

	public int Changed { get; set; }

	/// <summary>Assessments that weren't changed because they are Final or their letter was sent.</summary>
	public List<Guid> Locked { get; } = new();

	/// <summary>Values that weren't put back by a revert because someone changed them again since.</summary>
	public int ChangedSince { get; set; }
}

/// <summary>A field FEMA's Search and Replace offers (Lookup type 28), with the catalog field it edits.</summary>
public sealed record SearchField(string Label, FieldInfo Field, bool IsText);

/// <summary>One value Search and Replace would change.</summary>
public sealed record SearchMatch(Guid PropertyID, Guid? AssessmentID, string Address, string Before, string After, bool Locked);

/// <summary>Changes to many assessments at once: bulk edit, copy from, search and replace, and reverting them.</summary>
public sealed partial class SdeStore
{
	/// <summary>
	/// Saves many assessments in one transaction (all or nothing), as one batch in edit history. Locked assessments are
	/// skipped (unless the context allows it) and listed in the result.
	/// </summary>
	public BulkResult SaveAssessments(IReadOnlyList<AssessmentFile> files, SaveContext context) =>
		SaveAssessmentsInternal(files, context, recalculate: true);

	private BulkResult SaveAssessmentsInternal(IReadOnlyList<AssessmentFile> files, SaveContext context, bool recalculate, bool calculatedCount = false)
	{
		SaveContext ctx = context.AsBatch();
		if (recalculate)
		{
			AssessmentCalculator calc = Calculator;
			foreach (AssessmentFile f in files)
			{
				calc.Recalculate(f);
			}
		}
		BulkResult result = new BulkResult { BatchId = ctx.BatchId };
		if (files.Count == 0)
		{
			return result;
		}
		Database.InTransaction((c, tx) =>
		{
			List<Guid> ids = files.Select(f => f.Assessment.AssessmentID).Distinct().ToList();
			Dictionary<Guid, AssessmentFile> beforeById = LoadAssessments(c, tx, ids).ToDictionary(f => f.Assessment.AssessmentID);
			HashSet<Guid> lockedOrOut = null;
			if (!ctx.AllowLocked)
			{
				lockedOrOut = new HashSet<Guid>();
				foreach (Guid[] chunk in ids.Chunk(500))
				{
					object args = new { chunk = IdText(chunk) };
					foreach (AssessmentStatusRecord s in TableMap<AssessmentStatusRecord>.Select(c, "AssessmentID IN @chunk", args, tx))
					{
						if (s.IsLocked)
						{
							lockedOrOut.Add(s.AssessmentID);
						}
					}
					foreach (Guid co in Dapper.SqlMapper.Query<Guid>(c, "SELECT AssessmentID FROM CheckOut WHERE AssessmentID IN @chunk", args, tx))
					{
						lockedOrOut.Add(co);
					}
				}
			}
			// A structure already saved in this transaction has moved on from the copy read above, so a second
			// assessment of it reloads; otherwise its structure changes would be recorded again.
			HashSet<Guid> savedProperties = new HashSet<Guid>();
			foreach (AssessmentFile f in files)
			{
				Guid aid = f.Assessment.AssessmentID;
				beforeById.TryGetValue(aid, out AssessmentFile before);
				if (lockedOrOut != null && lockedOrOut.Contains(aid))
				{
					if (before != null && Differs(before, f, calculatedCount))
					{
						result.Locked.Add(aid);
					}
					continue;
				}
				if (before != null && !Differs(before, f, calculatedCount))
				{
					continue;
				}
				SaveTracked(c, tx, f, ctx, stored: savedProperties.Add(f.Property.PropertyID) ? before : null);
				result.Changed++;
			}
		});
		return result;
	}

	/// <summary>True when saving <paramref name=after/> would change something: its inputs, or with <paramref name=calculatedCount/> its calculated values too.</summary>
	private bool Differs(AssessmentFile before, AssessmentFile after, bool calculatedCount) =>
		(calculatedCount ? EventRecalculation.Compare(before, after, Reference) : AssessmentDiff.Compare(before, after, Reference)).Count > 0;

	/// <summary>
	/// Recalculates these assessments and saves the ones whose stored values change, as one batch in edit history. Final,
	/// Letter sent and checked-out assessments are left alone and listed in <see cref=BulkResult.Locked/>.
	/// </summary>
	public BulkResult ApplyRecalculation(IReadOnlyCollection<Guid> assessmentIds, SaveContext context) =>
		SaveAssessmentsInternal(LoadAssessments(assessmentIds), context, recalculate: true, calculatedCount: true);

	/// <summary>Sets the same fields on many assessments (bulk edit), applying the editor's rules to each.</summary>
	public BulkResult ApplyChanges(IReadOnlyCollection<Guid> assessmentIds, IReadOnlyList<FieldChange> changes, SaveContext context)
	{
		AssessmentCalculator calc = Calculator;
		List<AssessmentFile> files = LoadAssessments(assessmentIds);
		foreach (AssessmentFile f in files)
		{
			FieldRules.Apply(f, changes, calc);
		}
		return SaveAssessmentsInternal(files, context, recalculate: false);
	}

	/// <summary>
	/// Puts back what one bulk edit, copy, replace or AI assistant call changed, as a new batch ("Revert"). A value
	/// someone has changed again since is left as it is and counted in <see cref="BulkResult.ChangedSince"/>. Changes
	/// made to structures on their own (a replace in a structure field) are put back on the structures. A merge of two
	/// structures is undone as a whole instead (see <see cref="UndoMerge"/>). When every value went back, the batch is
	/// noted as reverted for the Activity list (<paramref name="markReverted"/> false leaves that to a caller that undoes
	/// more than fields).
	/// </summary>
	public BulkResult RevertBatch(string batchId, SaveContext context = null, bool markReverted = true)
	{
		if (IsMergeBatch(batchId))
		{
			MergeUndoResult undone = UndoMerge(batchId, context);
			return new BulkResult { BatchId = undone.BatchId, Changed = undone.AssessmentsMovedBack + 1 };
		}
		List<EditHistoryRecord> rows = GetBatch(batchId).Where(r => r.Field != null && FieldCatalog.Get(r.Field) != null).ToList();
		// Every assessment the batch touched, read together rather than one connection each, in the order the loop meets them.
		Dictionary<Guid, AssessmentFile> files = LoadAssessments(rows.AsEnumerable().Reverse().Select(r => r.AssessmentID).OfType<Guid>().Distinct())
			.ToDictionary(x => x.Assessment.AssessmentID);
		Dictionary<Guid, PropertyRecord> preloadedProperties = GetProperties(rows.Where(r => r.AssessmentID == null && r.PropertyID.HasValue).Select(r => r.PropertyID.Value));
		Dictionary<Guid, PropertyRecord> properties = new Dictionary<Guid, PropertyRecord>();
		int changedSince = 0;
		foreach (EditHistoryRecord row in rows.AsEnumerable().Reverse())
		{
			FieldInfo f = FieldCatalog.Get(row.Field);
			AssessmentFile target;
			if (row.AssessmentID is Guid id)
			{
				if (!files.TryGetValue(id, out target))
				{
					continue;   // gone since
				}
			}
			else if (row.PropertyID is Guid pid && f.Model == FieldModel.Property)
			{
				if (!properties.TryGetValue(pid, out PropertyRecord p))
				{
					if (!preloadedProperties.TryGetValue(pid, out p))
					{
						continue;
					}
					properties[pid] = p;
				}
				target = new AssessmentFile { Property = p };
			}
			else
			{
				continue;
			}
			if (FieldCatalog.Canonical(FieldCatalog.GetValue(target, f)) != row.NewValue)
			{
				changedSince++;
				continue;
			}
			FieldCatalog.SetValue(target, f, row.OldValue == null ? null : FieldCatalog.Convert(row.OldValue, f.RecordProperty.PropertyType));
		}
		SaveContext ctx = (context ?? SaveContext.Batch(SaveVia.Undo, "Reverted a change made to several assessments")).AsBatch();
		BulkResult result = SaveAssessments(files.Values.ToList(), ctx);
		if (properties.Count > 0)
		{
			Database.InTransaction((c, tx) =>
			{
				foreach (PropertyRecord p in properties.Values)
				{
					if (SavePropertyTracked(c, tx, p, ctx))
					{
						result.Changed++;
					}
				}
			});
		}
		result.ChangedSince = changedSince;
		if (markReverted && result.Changed > 0 && result.Locked.Count == 0 && changedSince == 0)
		{
			MarkReverted(batchId, ctx.BatchId);
		}
		return result;
	}

	// ───────────── Search and replace ─────────────

	/// <summary>The fields FEMA's Search and Replace offers (Lookup type 28), in FEMA's order, that this app can edit.</summary>
	public List<SearchField> SearchFields()
	{
		List<SearchField> fields = new List<SearchField>();
		foreach (LookupRecord l in Reference.OfType(LookupTypes.SearchAndReplaceField).OrderBy(l => l.zOrder))
		{
			FieldModel model = string.Equals(l.LookupValue1, "Property", StringComparison.OrdinalIgnoreCase) ? FieldModel.Property : FieldModel.Assessment;
			FieldInfo f = FieldCatalog.All.FirstOrDefault(x => x.Model == model && string.Equals(x.Member, l.LookupValue2, StringComparison.OrdinalIgnoreCase));
			if (f != null)
			{
				fields.Add(new SearchField(l.LookupFieldName, f, f.Kind is FieldKind.Text or FieldKind.MultilineText));
			}
		}
		return fields;
	}

	/// <summary>
	/// What replacing <paramref name="search"/> with <paramref name="replace"/> in a field would change. Text fields
	/// replace the matching part only, ignoring case (FEMA's version also lowercased the rest of the value); number and
	/// date fields match the whole value. Structure fields are searched on every active structure, including ones with
	/// no assessment, and are never locked: a Final assessment keeps its own record of what it was based on in its
	/// history.
	/// </summary>
	public List<SearchMatch> PreviewReplace(SearchField field, string search, string replace)
	{
		List<SearchMatch> matches = new List<SearchMatch>();
		if (string.IsNullOrEmpty(search))
		{
			return matches;
		}
		if (field.Field.Model == FieldModel.Property)
		{
			foreach (PropertyRecord p in GetProperties())
			{
				AssessmentFile holder = new AssessmentFile { Property = p };
				object value = FieldCatalog.GetValue(holder, field.Field);
				string before = field.IsText ? value as string : FieldCatalog.Display(field.Field, value, Reference);
				string after = Replaced(field, value, search, replace);
				if (after != null && after != before)
				{
					matches.Add(new SearchMatch(p.PropertyID, null, AddressLabel(p), before, after, false));
				}
			}
			return matches;
		}
		Dictionary<Guid, AssessmentStatusRecord> statuses = GetStatuses();
		List<Guid> allIds = Database.Read(c => Dapper.SqlMapper.Query<Guid>(c,
			"SELECT a.AssessmentID FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.Active = 1 AND p.Active = 1 ORDER BY a.DateofInspection DESC").ToList());
		foreach (AssessmentFile file in LoadAssessmentHeaders(allIds))
		{
			object value = FieldCatalog.GetValue(file, field.Field);
			string before = field.IsText ? value as string : FieldCatalog.Display(field.Field, value, Reference);
			string after = Replaced(field, value, search, replace);
			if (after == null || after == before)
			{
				continue;
			}
			bool locked = statuses.TryGetValue(file.Assessment.AssessmentID, out AssessmentStatusRecord s) && s.IsLocked;
			matches.Add(new SearchMatch(file.Property.PropertyID, file.Assessment.AssessmentID, AddressLabel(file.Property), before, after, locked));
		}
		return matches;
	}

	/// <summary>Replaces as previewed, in one transaction and one batch. Locked assessments are skipped.</summary>
	public BulkResult Replace(SearchField field, string search, string replace, SaveContext context = null)
	{
		SaveContext ctx = (context ?? SaveContext.Batch(SaveVia.BulkEdit, $"Search and replace in {field.Label}")).AsBatch();
		if (field.Field.Model == FieldModel.Property)
		{
			BulkResult result = new BulkResult { BatchId = ctx.BatchId };
			List<PropertyRecord> changed = new List<PropertyRecord>();
			foreach (PropertyRecord p in GetProperties())
			{
				AssessmentFile holder = new AssessmentFile { Property = p };
				string after = Replaced(field, FieldCatalog.GetValue(holder, field.Field), search, replace);
				if (after != null)
				{
					FieldCatalog.SetValue(holder, field.Field, after.Length == 0 ? null : (object)after);
					changed.Add(p);
				}
			}
			Database.InTransaction((c, tx) =>
			{
				foreach (PropertyRecord p in changed)
				{
					if (SavePropertyTracked(c, tx, p, ctx))
					{
						result.Changed++;
					}
				}
			});
			return result;
		}
		List<Guid> allIds = Database.Read(c => Dapper.SqlMapper.Query<Guid>(c,
			"SELECT a.AssessmentID FROM Assessment a JOIN Property p ON p.PropertyID = a.PropertyID WHERE a.Active = 1 AND p.Active = 1 ORDER BY a.DateofInspection DESC").ToList());
		List<(Guid Id, string After)> matching = new List<(Guid, string)>();
		foreach (AssessmentFile header in LoadAssessmentHeaders(allIds))
		{
			string after = Replaced(field, FieldCatalog.GetValue(header, field.Field), search, replace);
			if (after != null)
			{
				matching.Add((header.Assessment.AssessmentID, after));
			}
		}
		if (matching.Count == 0)
		{
			return new BulkResult { BatchId = ctx.BatchId };
		}
		Dictionary<Guid, AssessmentFile> loaded = LoadAssessments(matching.Select(m => m.Id)).ToDictionary(f => f.Assessment.AssessmentID);
		List<AssessmentFile> files = new List<AssessmentFile>(matching.Count);
		foreach ((Guid id, string after) in matching)
		{
			if (loaded.TryGetValue(id, out AssessmentFile file))
			{
				FieldCatalog.SetValue(file, field.Field, after.Length == 0 ? null : (object)after);
				files.Add(file);
			}
		}
		return SaveAssessments(files, ctx);
	}

	/// <summary>The new text for a value, or null when it doesn't match.</summary>
	private static string Replaced(SearchField field, object value, string search, string replace)
	{
		if (field.IsText)
		{
			string text = value as string;
			return text != null && text.Contains(search, StringComparison.OrdinalIgnoreCase)
				? text.Replace(search, replace ?? "", StringComparison.OrdinalIgnoreCase)
				: null;
		}
		string canonical = FieldCatalog.Canonical(value);
		string wanted = FieldCatalog.Canonical(TryConvert(search, field.Field));
		if (canonical == null || wanted == null || canonical != wanted)
		{
			return null;
		}
		object next = TryConvert(replace, field.Field);
		return next == null && !string.IsNullOrEmpty(replace) ? null : FieldCatalog.Canonical(next) ?? "";
	}

	private static object TryConvert(string text, FieldInfo f)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		try
		{
			if (f.Kind == FieldKind.Date && DateTime.TryParse(text, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out DateTime d))
			{
				return FieldCatalog.Convert(d, f.RecordProperty.PropertyType);
			}
			return FieldCatalog.Convert(text.Trim().Replace("$", "").Replace(",", ""), f.RecordProperty.PropertyType);
		}
		catch (FormatException)
		{
			return null;
		}
	}
}
