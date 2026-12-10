using System.Data;
using System.Globalization;
using Dapper;
using Sde.Data.Infrastructure;

namespace Sde.Data;

/// <summary>What starts a compliance deadline clock. Each one is a date the app already records.</summary>
public static class DeadlineTriggers
{
	/// <summary>The substantial damage letter was written (the LetterLog row's GeneratedOn).</summary>
	public const string LetterWritten = "LetterWritten";

	/// <summary>The assessment became Final (the status change date).</summary>
	public const string AssessmentFinal = "AssessmentFinal";

	/// <summary>The compliance case was opened (the case's CreatedOn).</summary>
	public const string CaseOpened = "CaseOpened";

	/// <summary>In the order they are tried: the first enabled rule with a date wins.</summary>
	public static readonly IReadOnlyList<string> All = new[] { LetterWritten, AssessmentFinal, CaseOpened };

	public static string Label(string trigger) => trigger switch
	{
		LetterWritten => "the substantial damage letter is written",
		AssessmentFinal => "the assessment becomes Final",
		_ => "the compliance case is opened",
	};
}

/// <summary>When a trigger happens, the deadline is this many days or months later. One per trigger.</summary>
public sealed class DeadlineRule
{
	public string Trigger { get; set; }

	public bool Enabled { get; set; }

	public int Amount { get; set; } = 30;

	/// <summary>Days or Months.</summary>
	public string Unit { get; set; } = "Days";

	public DateTime DueFrom(DateTime start) => Unit == "Months" ? start.Date.AddMonths(Amount) : start.Date.AddDays(Amount);

	public string Describe() => $"{Amount} {(Unit == "Months" ? "month" : "day")}{(Amount == 1 ? "" : "s")} after {DeadlineTriggers.Label(Trigger)}";
}

public sealed class DeadlineRuleSettings
{
	public List<DeadlineRule> Rules { get; set; } = new();
}

public sealed partial class SdeStore
{
	/// <summary>The MacSetting key of the compliance deadline rules.</summary>
	public const string DeadlineRulesKey = "Compliance.DeadlineRules";

	/// <summary>The three rules, in trigger order; any not saved yet is off.</summary>
	public List<DeadlineRule> GetDeadlineRules() => Database.Read(c => GetDeadlineRules(c, null));

	private static List<DeadlineRule> GetDeadlineRules(IDbConnection c, IDbTransaction tx)
	{
		List<DeadlineRule> saved = GetSetting<DeadlineRuleSettings>(c, DeadlineRulesKey, null, tx)?.Rules ?? new List<DeadlineRule>();
		return DeadlineTriggers.All.Select(t => saved.FirstOrDefault(r => r.Trigger == t) ?? new DeadlineRule { Trigger = t }).ToList();
	}

	public void SetDeadlineRules(IEnumerable<DeadlineRule> rules) =>
		SetSetting(DeadlineRulesKey, new DeadlineRuleSettings { Rules = rules.ToList() });

	/// <summary>
	/// Sets the deadline of an open case that has none from the first enabled rule whose trigger has a date. Never
	/// changes a deadline that is already there. Returns true when it set one (and wrote a line on the timeline).
	/// </summary>
	private bool ApplyDeadlineRule(IDbConnection c, IDbTransaction tx, ComplianceCaseRecord cc, IReadOnlyList<DeadlineRule> rules, SaveContext context)
	{
		if (cc.Deadline != null || !cc.IsOpen)
		{
			return false;
		}
		foreach (DeadlineRule rule in rules.Where(r => r.Enabled && r.Amount > 0))
		{
			DateTime? start = TriggerDate(c, tx, cc, rule.Trigger);
			if (start == null)
			{
				continue;
			}
			cc.Deadline = rule.DueFrom(start.Value);
			cc.UpdatedOn = Clock();
			TableMap<ComplianceCaseRecord>.Update(c, cc, tx);
			AddEntry(c, tx, cc.CaseID, "Status",
				$"Deadline set by a rule: {cc.Deadline.Value.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US"))} ({rule.Describe()})", null, context);
			return true;
		}
		return false;
	}

	private static DateTime? TriggerDate(IDbConnection c, IDbTransaction tx, ComplianceCaseRecord cc, string trigger)
	{
		if (trigger == DeadlineTriggers.CaseOpened)
		{
			return cc.CreatedOn;
		}
		if (cc.AssessmentID is not Guid id)
		{
			return null;
		}
		return trigger == DeadlineTriggers.LetterWritten
			? c.ExecuteScalar<DateTime?>("SELECT MIN(GeneratedOn) FROM LetterLog WHERE AssessmentID = @id AND Kind = 'Substantial damage'", new { id }, tx)
			: c.ExecuteScalar<DateTime?>("SELECT ChangedOn FROM AssessmentStatus WHERE AssessmentID = @id AND Status IN ('Final', 'LetterSent')", new { id }, tx);
	}

	/// <summary>Applies the rules to an assessment's case, if it has one without a deadline (after a letter or a status change).</summary>
	private void ApplyDeadlineRuleForAssessment(IDbConnection c, IDbTransaction tx, Guid assessmentId, SaveContext context)
	{
		List<DeadlineRule> rules = GetDeadlineRules(c, tx);
		if (!rules.Any(r => r.Enabled))
		{
			return;
		}
		ComplianceCaseRecord cc = TableMap<ComplianceCaseRecord>.Select(c, "AssessmentID = @assessmentId AND Deadline IS NULL", new { assessmentId }, tx).FirstOrDefault();
		if (cc != null)
		{
			ApplyDeadlineRule(c, tx, cc, rules, context);
		}
	}

	/// <summary>How many open cases without a deadline the rules would give one to now.</summary>
	public int CountDeadlineRuleMatches() => Database.Read(c =>
	{
		List<DeadlineRule> rules = GetDeadlineRules(c, null).Where(r => r.Enabled && r.Amount > 0).ToList();
		return TableMap<ComplianceCaseRecord>.Select(c, "Status <> 'Closed' AND Deadline IS NULL")
			.Count(cc => rules.Any(r => TriggerDate(c, null, cc, r.Trigger) != null));
	});

	/// <summary>Gives every open case without a deadline the one the rules say. Typed deadlines are left alone. Returns how many were set.</summary>
	public int RecalculateDeadlines(SaveContext context = null) => Database.InTransaction((c, tx) =>
	{
		List<DeadlineRule> rules = GetDeadlineRules(c, tx);
		return TableMap<ComplianceCaseRecord>.Select(c, "Status <> 'Closed' AND Deadline IS NULL", null, tx).ToList()
			.Count(cc => ApplyDeadlineRule(c, tx, cc, rules, context));
	});
}
