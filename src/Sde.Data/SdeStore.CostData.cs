using System.Data;
using Dapper;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Costs;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>A cost data set and its rows.</summary>
public sealed record StoredCostData(CostDataSetRecord Set, IReadOnlyList<CostDataRowRecord> Rows);

/// <summary>What applying a cost data set would do to one assessment.</summary>
public enum CostApplyOutcome
{
	/// <summary>Its values would change.</summary>
	Change,

	/// <summary>The set gives the values it already has.</summary>
	NoChange,

	/// <summary>No row of the set fits the structure's building characteristics.</summary>
	NoMatch,

	/// <summary>Final, letter sent, or checked out: left alone.</summary>
	Locked,
}

/// <summary>One assessment in a cost data preview, with its values before and after (worked out on a copy; nothing is saved).</summary>
public sealed record CostDataPreviewRow(
	Guid AssessmentID,
	PropertyRecord Property,
	CostApplyOutcome Outcome,
	decimal? OldBaseCost,
	decimal? NewBaseCost,
	decimal? OldPercent,
	decimal? NewPercent,
	DeterminationClass OldClass,
	DeterminationClass NewClass)
{
	/// <summary>True when the result moves across the database's substantial-damage threshold, in either direction.</summary>
	public bool Crosses => Outcome == CostApplyOutcome.Change && OldPercent != null && NewPercent != null
		&& (OldClass == DeterminationClass.Substantial) != (NewClass == DeterminationClass.Substantial);
}

/// <summary>The preview of applying a cost data set to some assessments.</summary>
public sealed class CostDataPreview(CostDataSetRecord set, IReadOnlyList<CostDataPreviewRow> rows, decimal substantialPercent)
{
	public CostDataSetRecord Set { get; } = set;

	/// <summary>The database's substantial-damage threshold the rows were classed by (<see cref="SdeStore.GetMethods"/>).</summary>
	public decimal SubstantialPercent { get; } = substantialPercent;

	public IReadOnlyList<CostDataPreviewRow> Rows { get; } = rows;

	public int Changing => Rows.Count(r => r.Outcome == CostApplyOutcome.Change);

	public int Unchanged => Rows.Count(r => r.Outcome == CostApplyOutcome.NoChange);

	public int NoMatch => Rows.Count(r => r.Outcome == CostApplyOutcome.NoMatch);

	/// <summary>Final, letter sent and checked-out assessments, which an apply skips.</summary>
	public int Locked => Rows.Count(r => r.Outcome == CostApplyOutcome.Locked);

	public int Crossing => Rows.Count(r => r.Crosses);
}

/// <summary>
/// Versioned cost data sets (Mac-only CostDataSet and CostDataRow tables, never exported). A set is a name, year, source,
/// import date and optional region factor, with base costs per sq ft keyed by building characteristics. Applying one
/// copies its values into the assessments, so deleting the set later changes nothing.
/// </summary>
public sealed partial class SdeStore
{
	private sealed record Worked(AssessmentFile File, CostApplyOutcome Outcome, decimal? OldBaseCost, decimal? OldPercent, string OldMessage);

	/// <summary>Keeps a set. Refused when the name is empty or taken, or there are no rows or a cost isn't above zero.</summary>
	public CostDataSetRecord SaveCostDataSet(string name, int? year, string source, decimal? geographicFactor, IReadOnlyList<CostDataRowRecord> rows)
	{
		ArgumentNullException.ThrowIfNull(rows);
		if (Clean(name) == null)
		{
			throw new ArgumentException("Give the cost data set a name.");
		}
		if (rows.Count == 0 || rows.Any(r => r.CostPerSqFt <= 0m))
		{
			throw new ArgumentException("A cost data set needs at least one row, and every cost must be more than zero.");
		}
		if (geographicFactor <= 0m)
		{
			throw new ArgumentException("The geographic factor must be more than zero.");
		}
		CostDataSetRecord set = new CostDataSetRecord
		{
			SetID = Guid.NewGuid(),
			Name = Clean(name),
			Year = year,
			Source = Clean(source),
			ImportedOn = Clock(),
			ImportedBy = UserName,
			GeographicFactor = geographicFactor,
			RowCount = rows.Count,
		};
		Database.InTransaction((c, tx) =>
		{
			if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM CostDataSet WHERE Name = @Name", new { set.Name }, tx) > 0)
			{
				throw new ArgumentException($"A cost data set named \"{set.Name}\" already exists.");
			}
			TableMap<CostDataSetRecord>.Insert(c, set, tx);
			foreach (CostDataRowRecord r in rows)
			{
				TableMap<CostDataRowRecord>.Insert(c, new CostDataRowRecord
				{
					SetID = set.SetID,
					StructureTypeID = r.StructureTypeID,
					ResidenceTypeID = r.ResidenceTypeID,
					StoriesID = r.StoriesID,
					StructureUseID = r.StructureUseID,
					CostPerSqFt = r.CostPerSqFt,
				}, tx);
			}
		});
		return set;
	}

	/// <summary>Every set (without its rows), newest first.</summary>
	public List<CostDataSetRecord> GetCostDataSets() =>
		Database.Read(c => TableMap<CostDataSetRecord>.Select(c, orderBy: "ImportedOn DESC, Name").ToList());

	/// <summary>A set with its rows, or null when it no longer exists.</summary>
	public StoredCostData GetCostDataSet(Guid setId) => Database.Read(c =>
	{
		CostDataSetRecord set = TableMap<CostDataSetRecord>.Get(c, new { SetID = setId });
		return set == null ? null : new StoredCostData(set, TableMap<CostDataRowRecord>.Select(c, "SetID = @setId", new { setId }).ToList());
	});

	/// <summary>Deletes a set and its rows. Assessments it was applied to keep their values. Returns false when it was already gone.</summary>
	public bool DeleteCostDataSet(Guid setId) => Database.InTransaction((c, tx) => TableMap<CostDataSetRecord>.Delete(c, "SetID = @setId", new { setId }, tx) > 0);

	/// <summary>
	/// What applying a set would do to these assessments: each is loaded afresh, the set's values go onto that copy and it
	/// is recalculated in memory, and the old and new base cost, percent damaged and determination (by the database's
	/// threshold) are listed. Nothing is saved.
	/// </summary>
	public CostDataPreview PreviewCostData(IReadOnlyCollection<Guid> assessmentIds, Guid setId)
	{
		List<Worked> worked = WorkOut(assessmentIds, setId, out StoredCostData data);
		MethodsSettings methods = GetMethods();
		DeterminationClass Class(string message, decimal? percent) => Determinations.Classify(message, percent, methods.SubstantialPercent, methods.ClosePercent);
		return new CostDataPreview(data.Set, worked.Select(w =>
		{
			AssessmentRecord a = w.File.Assessment;
			bool recalculated = w.Outcome is CostApplyOutcome.Change or CostApplyOutcome.NoChange;
			decimal? newPercent = recalculated ? a.PercentDamage : w.OldPercent;
			return new CostDataPreviewRow(a.AssessmentID, w.File.Property, w.Outcome, w.OldBaseCost, recalculated ? a.BaseCost : w.OldBaseCost,
				w.OldPercent, newPercent, Class(w.OldMessage, w.OldPercent), recalculated ? Class(a.DamageMessage, newPercent) : Class(w.OldMessage, w.OldPercent));
		}).ToList(), methods.SubstantialPercent);
	}

	/// <summary>
	/// Applies a set to these assessments as one batch of edit history: base cost, the set's geographic factor (when it has
	/// one), and the cost data text and date, then recalculates. Final, letter sent and checked-out assessments, and those
	/// the set has no row for, are left alone; the result lists the locked ones.
	/// </summary>
	public BulkResult ApplyCostData(IReadOnlyCollection<Guid> assessmentIds, Guid setId, SaveContext context = null)
	{
		List<Worked> worked = WorkOut(assessmentIds, setId, out StoredCostData data);
		SaveContext ctx = (context ?? new SaveContext { Via = SaveVia.CostData, Event = "Cost data set: " + data.Set.Name }).AsBatch();
		BulkResult result = SaveAssessments(worked.Where(w => w.Outcome == CostApplyOutcome.Change).Select(w => w.File).ToList(), ctx);
		result.Locked.AddRange(worked.Where(w => w.Outcome == CostApplyOutcome.Locked).Select(w => w.File.Assessment.AssessmentID));
		return result;
	}

	private List<Worked> WorkOut(IReadOnlyCollection<Guid> assessmentIds, Guid setId, out StoredCostData data)
	{
		data = GetCostDataSet(setId) ?? throw new ArgumentException("That cost data set no longer exists.");
		Dictionary<Guid, AssessmentStatusRecord> statuses = GetStatuses();
		HashSet<Guid> checkedOut = GetCheckOuts().Select(c => c.AssessmentID).ToHashSet();
		AssessmentCalculator calc = Calculator;
		List<Worked> worked = new List<Worked>();
		foreach (AssessmentFile f in LoadAssessments(assessmentIds))
		{
			AssessmentRecord a = f.Assessment;
			decimal? oldBase = a.BaseCost;
			decimal? oldPercent = a.PercentDamage;
			string oldMessage = a.DamageMessage;
			CostDataRowRecord row = CostDataRowRecord.Find(data.Rows, f.Property);
			if ((statuses.TryGetValue(a.AssessmentID, out AssessmentStatusRecord s) && s.IsLocked) || checkedOut.Contains(a.AssessmentID))
			{
				worked.Add(new Worked(f, CostApplyOutcome.Locked, oldBase, oldPercent, oldMessage));
				continue;
			}
			if (row == null)
			{
				worked.Add(new Worked(f, CostApplyOutcome.NoMatch, oldBase, oldPercent, oldMessage));
				continue;
			}
			decimal? oldFactor = a.GeographicAdjustment;
			string oldText = a.CostData;
			DateTime? oldDate = a.CostDataDate;
			a.BaseCost = row.CostPerSqFt;
			if (data.Set.GeographicFactor is decimal factor)
			{
				a.GeographicAdjustment = factor;
			}
			a.CostData = data.Set.Name;
			a.CostDataDate = data.Set.ImportedOn.Date;
			bool same = oldBase == a.BaseCost && oldFactor == a.GeographicAdjustment && oldText == a.CostData && oldDate == a.CostDataDate;
			calc.Recalculate(f);
			worked.Add(new Worked(f, same ? CostApplyOutcome.NoChange : CostApplyOutcome.Change, oldBase, oldPercent, oldMessage));
		}
		return worked;
	}
}
