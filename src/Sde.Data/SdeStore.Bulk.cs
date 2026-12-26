using System.Data;
using System.Globalization;
using Dapper;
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

	/// <summary>For ApplyRecalculation, the differences actually saved under the write lock.</summary>
	public List<RecalculationRow> Recalculations { get; } = new();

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

	/// <summary>
	/// Applies a preview to copies of the current unlocked assessments under the write lock. The caller validates
	/// the combined edits again and identifies which structure fields came from each assessment for history.
	/// </summary>
	public BulkResult SavePreviewedAssessments(IReadOnlyDictionary<Guid, IReadOnlyList<string>> structureFields,
		Action<IReadOnlyList<AssessmentFile>> apply, SaveContext context)
	{
		List<AssessmentFile> files = new();
		Dictionary<Guid, Dictionary<string, Guid>> sources = new();
		void Prepare(IDbConnection c, IDbTransaction tx, Dictionary<Guid, AssessmentFile> stored, HashSet<Guid> locked, BulkResult result)
		{
			foreach ((Guid id, IReadOnlyList<string> fields) in structureFields)
			{
				if (locked?.Contains(id) == true)
				{
					result.Locked.Add(id);
					continue;
				}
				if (!stored.TryGetValue(id, out AssessmentFile file) || !file.Assessment.Active || !file.Property.Active)
				{
					throw new InvalidOperationException("An assessment is no longer available. Open the file again to refresh the preview.");
				}
				files.Add(file.CopyForFieldChanges());
				Guid pid = file.Property.PropertyID;
				if (!sources.TryGetValue(pid, out Dictionary<string, Guid> owners))
				{
					owners = new Dictionary<string, Guid>();
					sources.Add(pid, owners);
				}
				foreach (string field in fields)
				{
					// Identical values may have more than one contributor. Use the same one in any row order.
					if (!owners.TryGetValue(field, out Guid existing) || id.CompareTo(existing) < 0)
					{
						owners[field] = id;
					}
				}
			}
			apply(files);
		}
		return SaveAssessmentsInternal(files, context, recalculate: true, prepare: Prepare, loadIds: (_, _) => structureFields.Keys.ToList(), sources: sources);
	}

	private BulkResult SaveAssessmentsInternal(IReadOnlyList<AssessmentFile> files, SaveContext context, bool recalculate, bool calculatedCount = false,
		List<PropertyRecord> properties = null, string revertedBatch = null,
		Action<IDbConnection, IDbTransaction, Dictionary<Guid, AssessmentFile>, HashSet<Guid>, BulkResult> prepare = null,
		Func<IDbConnection, IDbTransaction, List<Guid>> loadIds = null, Dictionary<Guid, Dictionary<string, Guid>> sources = null)
	{
		SaveContext ctx = context.AsBatch();
		AssessmentCalculator calc = recalculate ? Calculator : null;
		if (recalculate && prepare == null)
		{
			foreach (AssessmentFile f in files)
			{
				calc.Recalculate(f);
			}
		}
		BulkResult result = new BulkResult { BatchId = ctx.BatchId };
		if (files.Count == 0 && (properties == null || properties.Count == 0) && prepare == null && loadIds == null)
		{
			return result;
		}
		Database.InTransaction((c, tx) =>
		{
			List<Guid> ids = loadIds?.Invoke(c, tx) ?? files.Select(f => f.Assessment.AssessmentID).Distinct().ToList();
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
			if (prepare != null)
			{
				prepare(c, tx, beforeById, lockedOrOut, result);
				if (recalculate)
				{
					foreach (AssessmentFile file in files.Where(f => !(lockedOrOut?.Contains(f.Assessment.AssessmentID) ?? false)))
					{
						calc.Recalculate(file);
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
					if (before != null && Differs(before, f, calculatedCount) && !result.Locked.Contains(aid))
					{
						result.Locked.Add(aid);
					}
					continue;
				}
				if (prepare != null && sources == null && before != null && savedProperties.Contains(f.Property.PropertyID))
				{
					// A shared reversal may leave just the sibling's calculated values to write.
					before.Property = f.Property;
				}
				if (before != null && !Differs(before, f, calculatedCount))
				{
					continue;
				}
				SaveTracked(c, tx, f, ctx, stored: savedProperties.Add(f.Property.PropertyID) ? before : null,
					structureSources: sources?.GetValueOrDefault(f.Property.PropertyID));
				result.Changed++;
			}
			if (properties != null)
			{
				foreach (PropertyRecord p in properties)
				{
					if (SavePropertyTracked(c, tx, p, ctx))
					{
						result.Changed++;
					}
				}
			}
			if (revertedBatch != null && result.Changed > 0 && result.Locked.Count == 0 && result.ChangedSince == 0)
			{
				MarkReverted(c, tx, revertedBatch, ctx.BatchId);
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
	public BulkResult ApplyRecalculation(IReadOnlyCollection<Guid> assessmentIds, SaveContext context)
	{
		List<AssessmentFile> files = new();
		AssessmentCalculator calculator = Calculator;
		void Prepare(IDbConnection c, IDbTransaction tx, Dictionary<Guid, AssessmentFile> stored, HashSet<Guid> locked, BulkResult result)
		{
			// Another writer may have recalculated or changed inputs since the preview. Only
			// return the differences that will actually be written under this transaction.
			MethodsSettings methods = (GetSetting<MethodsSettings>(c, MethodsKey, tx: tx) ?? new MethodsSettings()).Checked();
			IEnumerable<AssessmentFile> current = stored.Values.Where(f => f.Assessment.Active && f.Property.Active);
			foreach (RecalculationRow row in EventRecalculation.Preview(current, calculator, Reference, methods.SubstantialPercent, methods.ClosePercent))
			{
				Guid id = row.Stored.Assessment.AssessmentID;
				if (locked?.Contains(id) == true)
				{
					result.Locked.Add(id);
					continue;
				}
				result.Recalculations.Add(row);
				files.Add(row.Recalculated);
			}
		}
		return SaveAssessmentsInternal(files, context, recalculate: false, calculatedCount: true,
			prepare: Prepare, loadIds: (_, _) => assessmentIds.Distinct().ToList());
	}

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
		List<EditHistoryRecord> rows = new();
		List<AssessmentFile> fileList = new();
		List<PropertyRecord> properties = new();

		// Read history, membership, locks and current values under the same write lock. A calculation-only
		// save may have no history row of its own. Every active visit uses the shared structure inputs.
		List<Guid> LoadIds(IDbConnection c, IDbTransaction tx)
		{
			List<EditHistoryRecord> history = TableMap<EditHistoryRecord>.Select(c, "BatchId = @batchId", new { batchId }, tx, "HistoryID").ToList();
			if (history.Any(r => r.Via == SaveVia.Merge))
			{
				throw new InvalidOperationException("This merge can no longer be undone because its undo record is unavailable.");
			}
			rows.AddRange(history.Where(r => r.Field != null && FieldCatalog.Get(r.Field) != null));
			HashSet<Guid> ids = rows.Select(r => r.AssessmentID).OfType<Guid>().ToHashSet();
			foreach (Guid[] chunk in rows.Where(r => FieldCatalog.Get(r.Field).Model == FieldModel.Property
				&& (r.AssessmentID.HasValue || CalculationFields.Contains(FieldCatalog.Get(r.Field).Member)))
				.Select(r => r.PropertyID).OfType<Guid>().Distinct().Chunk(500))
			{
				ids.UnionWith(c.Query<Guid>("SELECT AssessmentID FROM Assessment WHERE Active = 1 AND PropertyID IN @chunk", new { chunk = IdText(chunk) }, tx));
			}
			return ids.ToList();
		}

		void PrepareRevert(IDbConnection c, IDbTransaction tx, Dictionary<Guid, AssessmentFile> stored, HashSet<Guid> locked, BulkResult result)
		{
			Dictionary<Guid, AssessmentFile> files = stored.ToDictionary(x => x.Key, x => x.Value.CopyForFieldChanges());
			Dictionary<Guid, PropertyRecord> shared = new();
			foreach (AssessmentFile file in files.Values)
			{
				shared.TryAdd(file.Property.PropertyID, file.Property);
				file.Property = shared[file.Property.PropertyID];
			}
			foreach (Guid[] chunk in rows.Where(r => r.AssessmentID == null).Select(r => r.PropertyID).OfType<Guid>().Distinct().Chunk(500))
			{
				foreach (PropertyRecord p in TableMap<PropertyRecord>.Select(c, "PropertyID IN @chunk", new { chunk = IdText(chunk) }, tx))
				{
					shared.TryAdd(p.PropertyID, p);
					properties.Add(shared[p.PropertyID]);
				}
			}

			ILookup<Guid, Guid> siblings = files.Values.Where(f => f.Assessment.Active).ToLookup(f => f.Property.PropertyID, f => f.Assessment.AssessmentID);
			HashSet<Guid> changed = new();
			HashSet<Guid> blocked = new();
			// One field can have a chain of successive changes in the same batch. Reverse the whole
			// chain or none of it. On retry the original value means that field is already back.
			foreach (IGrouping<(string Field, Guid? Owner), EditHistoryRecord> chain in rows.GroupBy(r =>
				(r.Field, FieldCatalog.Get(r.Field).Model == FieldModel.Property ? r.PropertyID : r.AssessmentID)))
			{
				FieldInfo field = FieldCatalog.Get(chain.Key.Field);
				bool property = field.Model == FieldModel.Property;
				Guid owner = chain.Key.Owner.GetValueOrDefault();
				Guid[] visits = chain.Select(h => h.AssessmentID).OfType<Guid>().Distinct().ToArray();
				AssessmentFile target = property ? new AssessmentFile { Property = shared.GetValueOrDefault(owner) } : files.GetValueOrDefault(owner);
				if (target?.Property == null || (property && chain.Any(h => h.AssessmentID is Guid id
					&& (!files.TryGetValue(id, out AssessmentFile file) || file.Property.PropertyID != owner || !SameStructureForUndo(c, tx, h, owner)))))
				{
					result.ChangedSince++;
					continue;
				}
				string current = FieldCatalog.Canonical(FieldCatalog.GetValue(target, field));
				string original = chain.First().OldValue;
				if (current == original)
				{
					continue;
				}
				if (current != chain.Last().NewValue || chain.Zip(chain.Skip(1)).Any(pair => pair.First.NewValue != pair.Second.OldValue))
				{
					result.ChangedSince++;
					continue;
				}
				bool affectsResults = property && CalculationFields.Contains(field.Member);
				// Don't change a shared input under a Final or checked-out sibling. A structure-only
				// search and replace still follows its own lock policy for non-calculation fields.
				IEnumerable<Guid> affected = property && (visits.Length > 0 || affectsResults) ? visits.Concat(siblings[owner]) : visits;
				List<Guid> unavailable = locked == null ? new List<Guid>() : affected.Where(locked.Contains).ToList();
				if (unavailable.Count > 0)
				{
					blocked.UnionWith(unavailable);
					continue;
				}
				FieldCatalog.SetValue(target, field, original == null ? null : FieldCatalog.Convert(original, field.RecordProperty.PropertyType));
				changed.UnionWith(affectsResults ? affected : visits);
			}
			result.Locked.AddRange(blocked);
			fileList.AddRange(changed.Select(id => files[id]));
		}
		SaveContext ctx = (context ?? SaveContext.Batch(SaveVia.Undo, "Reverted a change made to several assessments")).AsBatch();
		return SaveAssessmentsInternal(fileList, ctx, recalculate: true, calculatedCount: true,
			properties: properties, revertedBatch: markReverted ? batchId : null, prepare: PrepareRevert, loadIds: LoadIds);
	}

	/// <summary>
	/// Assessment history follows a merge, but its earlier structure edits cannot be applied to the kept structure.
	/// Older rows have no original ID. Refuse them if a subsequent move has no explicit undo.
	/// </summary>
	private static bool SameStructureForUndo(IDbConnection c, IDbTransaction tx, EditHistoryRecord row, Guid propertyId)
	{
		if (row.OriginalPropertyID is Guid original)
		{
			return original == propertyId;
		}
		return row.PropertyID == propertyId && Dapper.SqlMapper.ExecuteScalar<int>(c, """
			SELECT EXISTS (
				SELECT 1 FROM EditHistory move
				WHERE move.AssessmentID = @AssessmentID AND move.HistoryID > @HistoryID
				  AND move.Field IS NULL AND move.Label GLOB 'Moved here from the duplicate structure at *'
				  AND NOT EXISTS (SELECT 1 FROM MacSetting WHERE Key = 'Reverted.' || move.BatchId))
			""", new { row.AssessmentID, row.HistoryID }, tx) == 0;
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
		catch (Exception ex) when (ex is FormatException or OverflowException)
		{
			return null;
		}
	}
}
