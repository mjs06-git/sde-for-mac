using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Compliance deadline rules: a deadline set from a trigger date, only when blank (v4.0).</summary>
public class DeadlineRuleTests
{
	private static readonly DateTime Today = new DateTime(2026, 10, 20);

	private static DeadlineRule Rule(string trigger, int amount = 30, string unit = "Days", bool enabled = true) =>
		new DeadlineRule { Trigger = trigger, Enabled = enabled, Amount = amount, Unit = unit };

	private static TempDatabase NewDb()
	{
		TempDatabase db = new TempDatabase();
		db.Store.Clock = () => Today;
		return db;
	}

	[Fact]
	public void CaseOpened_SetsTheDeadlineAndNotesIt()
	{
		using TempDatabase db = NewDb();
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.CaseOpened, 2, "Months") });
		AssessmentFile f = SampleCases.RanchFlood(db.Store);
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(f.Assessment.AssessmentID);
		Assert.Equal(new DateTime(2026, 12, 20), cc.Deadline);
		Assert.Equal(cc.Deadline, db.Store.GetComplianceCase(cc.CaseID).Deadline);
		Assert.Contains(db.Store.GetComplianceEntries(cc.CaseID), e => e.Text.StartsWith("Deadline set by a rule: Dec 20, 2026"));
		// The Agenda lists it like any typed deadline.
		Assert.Contains(db.Store.GetAgenda(null, null), e => e.Kind == AgendaEntryKind.ComplianceDeadline && e.CaseId == cc.CaseID && e.Date == cc.Deadline);
	}

	[Fact]
	public void LetterAndFinal_SetADeadlineOnAnExistingCase_FromTheirOwnDate()
	{
		using TempDatabase db = NewDb();
		AssessmentFile f = SampleCases.RanchFlood(db.Store);
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(f.Assessment.AssessmentID);
		Assert.Null(cc.Deadline);

		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal, 10) });
		db.Store.Clock = () => Today.AddDays(1);
		db.Store.SetStatus(f.Assessment.AssessmentID, AssessmentStatus.Final);
		Assert.Equal(Today.AddDays(11), db.Store.GetComplianceCase(cc.CaseID).Deadline);

		ComplianceCaseRecord second = db.Store.OpenComplianceCase(SampleCases.RanchFlood(db.Store).Assessment.AssessmentID);
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.LetterWritten, 45) });
		db.Store.AddLetters(new[] { new LetterLogRecord { AssessmentID = second.AssessmentID.Value, Kind = "Substantial damage" } });
		Assert.Equal(Today.AddDays(1 + 45), db.Store.GetComplianceCase(second.CaseID).Deadline);
	}

	[Fact]
	public void ATypedDeadline_IsNeverChanged()
	{
		using TempDatabase db = NewDb();
		AssessmentFile f = SampleCases.RanchFlood(db.Store);
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(f.Assessment.AssessmentID);
		cc.Deadline = new DateTime(2027, 1, 5);
		db.Store.SaveComplianceCase(cc);
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal, 10), Rule(DeadlineTriggers.CaseOpened, 10) });
		db.Store.SetStatus(f.Assessment.AssessmentID, AssessmentStatus.Final);
		Assert.Equal(0, db.Store.CountDeadlineRuleMatches());
		Assert.Equal(0, db.Store.RecalculateDeadlines());
		Assert.Equal(new DateTime(2027, 1, 5), db.Store.GetComplianceCase(cc.CaseID).Deadline);
	}

	[Fact]
	public void Recalculate_OnlyFillsBlanks_AndCountsThemFirst()
	{
		using TempDatabase db = NewDb();
		ComplianceCaseRecord blank = db.Store.OpenComplianceCase(SampleCases.RanchFlood(db.Store).Assessment.AssessmentID);
		ComplianceCaseRecord typed = db.Store.OpenComplianceCase(SampleCases.RanchFlood(db.Store).Assessment.AssessmentID);
		typed.Deadline = new DateTime(2027, 3, 1);
		db.Store.SaveComplianceCase(typed);
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.CaseOpened, 60) });

		Assert.Equal(1, db.Store.CountDeadlineRuleMatches());
		Assert.Equal(1, db.Store.RecalculateDeadlines());
		Assert.Equal(Today.AddDays(60), db.Store.GetComplianceCase(blank.CaseID).Deadline);
		Assert.Equal(new DateTime(2027, 3, 1), db.Store.GetComplianceCase(typed.CaseID).Deadline);
		Assert.Equal(0, db.Store.RecalculateDeadlines());
	}

	[Fact]
	public void ARuleThatIsOff_DoesNothing()
	{
		using TempDatabase db = NewDb();
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.CaseOpened, 30, enabled: false) });
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(SampleCases.RanchFlood(db.Store).Assessment.AssessmentID);
		Assert.Null(cc.Deadline);
		Assert.Equal(0, db.Store.CountDeadlineRuleMatches());
		Assert.Equal(0, db.Store.RecalculateDeadlines());
		Assert.Null(db.Store.GetComplianceCase(cc.CaseID).Deadline);
	}
}
