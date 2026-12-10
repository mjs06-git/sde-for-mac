using System.Data;
using System.Reflection;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data.Infrastructure;

namespace Sde.Data;

public sealed partial class SdeStore
{
	/// <summary>What edit history says when a Final snapshot is saved (the History sheet and the case file timeline show it).</summary>
	public const string FinalSnapshotEvent = "Final snapshot kept";

	/// <summary>The same, when the stored values were out of date and differ from a fresh calculation.</summary>
	public const string FinalSnapshotStaleEvent = FinalSnapshotEvent + ", but its stored values differ from a fresh calculation";

	/// <summary>The app's version, written into every Final snapshot. The app sets it; tests and the command line use this default.</summary>
	public string AppVersion { get; set; } =
		typeof(SdeStore).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1";

	/// <summary>
	/// An assessment's Final snapshots, oldest first: one for every time it was made Final. They are never changed or
	/// replaced, and they go away only with the assessment.
	/// </summary>
	public List<FinalSnapshotRecord> GetFinalSnapshots(Guid assessmentId) => Database.Read(c =>
		TableMap<FinalSnapshotRecord>.Select(c, "AssessmentID = @id", new { id = assessmentId.ToString("D") }, orderBy: "CreatedOn, SnapshotID").ToList());

	/// <summary>Keeps what the assessment was, in the caller's transaction: its input, its calculation with the trace, and the engine's tables.</summary>
	private void KeepFinalSnapshot(IDbConnection c, IDbTransaction tx, Guid propertyId, Guid assessmentId, SaveContext ctx)
	{
		AssessmentFile file = LoadAssessment(c, tx, assessmentId);
		AssessmentRecord a = file.Assessment;
		bool agree = EventRecalculation.Preview(new[] { file }, Calculator, Reference).Count == 0;
		string stored = Newtonsoft.Json.JsonConvert.SerializeObject(new
		{
			a.PercentDamage, a.DamageMessage, a.TotalReplacementCost, a.ReplacementCostSqFt, a.TotalAdjustments,
			a.ComputedActualCashValue, a.ComputedDamages, a.TotalEstimatedDamages, a.RepairReconstructPercent,
		}, Newtonsoft.Json.Formatting.Indented);
		TableMap<FinalSnapshotRecord>.Insert(c, new FinalSnapshotRecord
		{
			AssessmentID = assessmentId,
			CreatedOn = Clock(),
			CreatedBy = ctx.User ?? UserName,
			AppVersion = AppVersion,
			TablesHash = SnapshotData.TablesHash,
			Input = SnapshotData.InputJson(file),
			StoredResult = stored,
			ResultsAgree = agree,
			Result = SnapshotData.ResultJson(Calculator.Calculate(file)),
		}, tx);
		WriteEvent(c, tx, propertyId, assessmentId, agree ? FinalSnapshotEvent : FinalSnapshotStaleEvent, ctx);
	}
}
