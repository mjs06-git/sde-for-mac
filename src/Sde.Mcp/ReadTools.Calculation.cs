using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Mcp;

/// <summary>One input a calculation step uses.</summary>
public sealed record TraceInputItem(string Name, decimal? Value);

/// <summary>One step of FEMA's calculation, in the engine's order.</summary>
public sealed record TraceStepItem(
	[property: Description("What the step works out: BaseCost, Adjustment, TotalAdjustments, ReplacementCost, ReplacementCostPerSqFt, Element, ComputedDamages, ActualCashValue, AdjustedTaxValue, BuildingValue, RepairCost or PercentDamaged.")] string Kind,
	string Label,
	string Formula,
	IReadOnlyList<TraceInputItem> Inputs,
	decimal? Value);

/// <summary>get_calculation_trace: every step of a fresh calculation.</summary>
public sealed record CalculationTraceResult(string Database, string AssessmentId, string Address, ResultSummary Result, IReadOnlyList<TraceStepItem> Steps);

/// <summary>One element's margin.</summary>
public sealed record ElementMarginItem(string Element, decimal PercentDamaged,
	[property: Description("The smallest % damaged for this element at which the result is substantial, other inputs unchanged; missing when no amount makes it so.")] decimal? SubstantialFrom);

/// <summary>get_margin: how close an assessment is to the threshold, one input at a time.</summary>
public sealed record MarginResult(
	string Database,
	string AssessmentId,
	string Address,
	ResultSummary Result,
	[property: Description("The repair cost now.")] decimal? RepairCost,
	[property: Description("The result is substantial at this repair cost or more (building value unchanged).")] decimal? RepairCostFrom,
	decimal BuildingValue,
	[property: Description("The result is substantial at this building value or less (repair cost unchanged).")] decimal? BuildingValueUpTo,
	IReadOnlyList<ElementMarginItem> Elements,
	[property: Description("Set when there is nothing to measure, such as an incomplete assessment.")] string Note);

/// <summary>One assessment a scenario moves across the threshold.</summary>
public sealed record ScenarioFlipItem(string AssessmentId, string Address, ResultSummary Before, ResultSummary After);

/// <summary>get_event_scenario: what a change to every assessment would do. Nothing is saved.</summary>
public sealed record ScenarioResult(
	string Database,
	string Scope,
	string Change,
	int Assessments,
	int SubstantialBefore,
	int SubstantialAfter,
	int BecomeSubstantial,
	int NoLongerSubstantial,
	[property: Description("The assessments whose result crosses the threshold, up to 50.")] IReadOnlyList<ScenarioFlipItem> Flips,
	IReadOnlyList<string> Skipped,
	string Note);

/// <summary>The read tools for the calculation: its steps, the margin to the threshold and event-wide what-ifs.</summary>
public sealed partial class ReadTools
{
	/// <summary>The most assessments one get_event_scenario call takes.</summary>
	public const int MaxScenarioAssessments = 1000;

	/// <summary>The most flipped assessments a scenario lists.</summary>
	public const int MaxScenarioFlips = 50;

	[McpServerTool(Name = "get_calculation_trace", Title = "Read a calculation's steps", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
	[Description("Lists every step of FEMA's calculation for one assessment, in order, run fresh: each step's formula, the named inputs it used and its value (base cost, adjustments, replacement cost, each element's damage, actual cash value, building value, repair cost, percent damaged). explain_result gives the same story in sentences; use this for the exact numbers behind each step. Saves nothing." + Untrusted)]
	public CalculationTraceResult GetCalculationTrace([Description("The assessment's ID (find_structures lists them).")] string assessmentId)
	{
		AssessmentFile file = sde.LoadAssessment(sde.Reader, assessmentId);
		CalculationResult result = sde.Reader.Calculator.Calculate(file);
		List<TraceStepItem> steps = result.Trace.Select(s => new TraceStepItem(s.Kind.ToString(), Describe.Shorten(s.Label), s.Formula,
			s.Inputs.Select(i => new TraceInputItem(i.Name, i.Value)).ToList(), s.Value)).ToList();
		return new CalculationTraceResult(sde.DatabasePath, file.Assessment.AssessmentID.ToString(), Describe.Address(file.Property, sde.Reader.Reference),
			Describe.Result(result.DamageMessage, result.PercentDamage, sde.Reader.GetMethods()), steps);
	}

	[McpServerTool(Name = "get_margin", Title = "How close to the threshold", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
	[Description("Says how far an assessment is from the substantial damage threshold: the repair cost at which the result becomes substantial, the building value at which it stops being, and for each element the % damaged at which it becomes substantial, each changed alone with everything else as it is. Uses FEMA's calculation and this database's threshold. Saves nothing." + Untrusted)]
	public MarginResult GetMargin([Description("The assessment's ID (find_structures lists them).")] string assessmentId)
	{
		AssessmentFile file = sde.LoadAssessment(sde.Reader, assessmentId);
		SdeStore store = sde.Reader;
		MethodsSettings methods = store.GetMethods();
		CalculationResult now = store.Calculator.Calculate(file);
		ResultSummary summary = Describe.Result(now.DamageMessage, now.PercentDamage, methods);
		string id = file.Assessment.AssessmentID.ToString();
		string address = Describe.Address(file.Property, store.Reference);
		Margin m = MarginAnalysis.Analyze(file, store.Calculator, methods.SubstantialPercent);
		if (m == null)
		{
			return new MarginResult(sde.DatabasePath, id, address, summary, null, null, 0m, null, new List<ElementMarginItem>(),
				"There is no margin to measure: the assessment has no percent damaged yet (it is incomplete or undetermined).");
		}
		return new MarginResult(sde.DatabasePath, id, address, summary, m.RepairCost, m.RepairCostFrom, m.BuildingValue, m.BuildingValueUpTo,
			m.Elements.Select(e => new ElementMarginItem(e.Name, e.PercentDamaged, e.SubstantialFrom)).ToList(),
			m.Elements.Length == 0 ? "Element margins are given only when the repair cost is the computed damages." : null);
	}

	[McpServerTool(Name = "get_event_scenario", Title = "Try a change on every assessment", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
	[Description("A what-if over many assessments (one event, chosen assessments, or every structure's latest): applies one change in memory to each, recalculates with FEMA's calculation, and says how many are substantial before and after and which cross the threshold. change is geographicAdjustment (amount is the new factor, above 0), depreciationRating (amount is the rating's lookup ID, from get_field_options on Assessment.DepreciationRatingID) or buildingValuePercent (amount is the percent to raise each building value by, above -100). Nothing is saved." + Untrusted)]
	public ScenarioResult GetEventScenario(
		[Description("geographicAdjustment, depreciationRating or buildingValuePercent.")] string change,
		[Description("The amount for the change, as described above.")] decimal amount,
		[Description("The event's name or ID (list_events lists them). Leave out for the whole database.")] string @event = null,
		[Description("Only these assessments (IDs from find_structures), instead of the event's or the database's.")] string[] assessmentIds = null)
	{
		sde.RequireDatabase();
		SdeStore store = sde.Reader;
		ScenarioChange chosen = ParseScenario(store, change, amount);
		EventRecord e = Lookups.OptionalEvent(store, @event);
		(List<Guid> ids, List<string> skipped, string scope) = Lookups.Choose(store, assessmentIds, e, MaxScenarioAssessments);
		MethodsSettings methods = store.GetMethods();
		IReadOnlyList<ScenarioRow> rows = EventScenario.Run(store.LoadAssessments(ids), chosen, store.Calculator, methods.SubstantialPercent);
		List<ScenarioFlipItem> flips = rows.Where(r => r.Flips).Take(MaxScenarioFlips).Select(r => new ScenarioFlipItem(r.File.Assessment.AssessmentID.ToString(),
			Describe.Address(r.File.Property, store.Reference), Describe.Result(r.Before.DamageMessage, r.Before.PercentDamage, methods),
			Describe.Result(r.After.DamageMessage, r.After.PercentDamage, methods))).ToList();
		int become = rows.Count(r => r.Flips && r.IsSubstantial);
		int total = rows.Count(r => r.Flips);
		return new ScenarioResult(sde.DatabasePath, scope, change.Trim() + " " + amount.ToString(CultureInfo.InvariantCulture), rows.Count,
			rows.Count(r => r.WasSubstantial), rows.Count(r => r.IsSubstantial), become, total - become, flips, skipped,
			(total > flips.Count ? $"Showing the first {flips.Count} of {total} that cross the threshold. " : "") + "Nothing was saved.");
	}

	private static ScenarioChange ParseScenario(SdeStore store, string change, decimal amount)
	{
		switch ((change ?? "").Trim().ToLowerInvariant())
		{
			case "geographicadjustment":
				return amount > 0m ? new ScenarioChange(ScenarioChangeKind.GeographicAdjustment, amount) : throw new McpException("A geographic adjustment must be above 0.");
			case "depreciationrating":
				if (!store.Reference.OfType(LookupTypes.DepreciationRating).Any(l => l.LookupID == amount))
				{
					throw new McpException("amount must be the lookup ID of a depreciation rating: " + string.Join(", ",
						store.Reference.OfType(LookupTypes.DepreciationRating).Select(l => $"{l.LookupID} ({l.LookupFieldName})")) + ".");
				}
				return new ScenarioChange(ScenarioChangeKind.DepreciationRating, amount);
			case "buildingvaluepercent":
				return amount > -100m ? new ScenarioChange(ScenarioChangeKind.BuildingValuePercent, amount) : throw new McpException("A building value change must be above -100 percent.");
			default:
				throw new McpException("change must be geographicAdjustment, depreciationRating or buildingValuePercent.");
		}
	}
}
