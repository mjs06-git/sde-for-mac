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

	[Theory]
	[InlineData("snapshot")]
	[InlineData("history")]
	[InlineData("legacy")]
	public void FinalDeadline_UsesFinalDateAfterLetterSent_WithLegacyFallbacks(string source)
	{
		using TempDatabase db = NewDb();
		AssessmentFile f = SampleCases.RanchFlood(db.Store);
		Guid id = f.Assessment.AssessmentID;
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.Clock = () => Today.AddDays(20);
		db.Store.MarkLetterSent(id);
		using (Microsoft.Data.Sqlite.SqliteConnection c = db.Database.Connect())
		{
			if (source != "snapshot")
				Dapper.SqlMapper.Execute(c, "DELETE FROM FinalSnapshot WHERE AssessmentID = @id", new { id = id.ToString("D") });
			if (source == "legacy")
				Dapper.SqlMapper.Execute(c, "DELETE FROM EditHistory WHERE AssessmentID = @id AND Field = 'Status' AND NewValue = 'Final'", new { id = id.ToString("D") });
		}
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal, 30) });
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(id);
		Assert.Equal((source == "legacy" ? Today.AddDays(20) : Today).AddDays(30), cc.Deadline);
	}

	[Fact]
	public void RecalculateFinalDeadline_UsesFinalDateAfterLetterSent()
	{
		using TempDatabase db = NewDb();
		Guid id = SampleCases.RanchFlood(db.Store).Assessment.AssessmentID;
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.Clock = () => Today.AddDays(20);
		db.Store.MarkLetterSent(id);
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(id);
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal, 30) });
		Assert.Equal(1, db.Store.RecalculateDeadlines());
		Assert.Equal(Today.AddDays(30), db.Store.GetComplianceCase(cc.CaseID).Deadline);
	}

	[Fact]
	public void FinalDeadline_DoesNotUseOldSnapshotAfterReopening_AndUsesLatestFinal()
	{
		using TempDatabase db = NewDb();
		Guid id = SampleCases.RanchFlood(db.Store).Assessment.AssessmentID;
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.SetStatus(id, AssessmentStatus.Reviewed, "Reopened");
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal) });
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(id);
		Assert.Null(cc.Deadline);
		db.Store.Clock = () => Today.AddDays(5);
		db.Store.SetStatus(id, AssessmentStatus.Final);
		Assert.Equal(Today.AddDays(35), db.Store.GetComplianceCase(cc.CaseID).Deadline);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LetterAfterReopening_UsesOnlyACurrentFinalOrTheNextRule(bool finalizedAgain)
	{
		using TempDatabase db = NewDb();
		Guid id = SampleCases.RanchFlood(db.Store).Assessment.AssessmentID;
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.Clock = () => Today.AddDays(5);
		db.Store.SetStatus(id, AssessmentStatus.Reviewed, "New inspection");
		if (finalizedAgain)
		{
			db.Store.Clock = () => Today.AddDays(14);
			db.Store.SetStatus(id, AssessmentStatus.Final);
		}
		db.Store.Clock = () => Today.AddDays(20);
		db.Store.MarkLetterSent(id);
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal), Rule(DeadlineTriggers.CaseOpened, 7) });
		ComplianceCaseRecord cc = db.Store.OpenComplianceCase(id);
		Assert.Equal(Today.AddDays(finalizedAgain ? 44 : 27), cc.Deadline);
	}

	[Fact]
	public void LetterWithMissingFinalHistory_UsesOnlyASnapshotFromTheNewCycle()
	{
		using TempDatabase db = NewDb();
		Guid id = SampleCases.RanchFlood(db.Store).Assessment.AssessmentID;
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.Clock = () => Today.AddDays(5);
		db.Store.SetStatus(id, AssessmentStatus.Reviewed, "New inspection");
		db.Store.Clock = () => Today.AddDays(14);
		db.Store.SetStatus(id, AssessmentStatus.Final);
		db.Store.Clock = () => Today.AddDays(20);
		db.Store.MarkLetterSent(id);
		db.Database.InTransaction((c, tx) => Dapper.SqlMapper.Execute(c, "DELETE FROM EditHistory WHERE Field = 'Status' AND NewValue = 'Final'", transaction: tx));
		db.Store.SetDeadlineRules(new[] { Rule(DeadlineTriggers.AssessmentFinal) });
		Assert.Equal(Today.AddDays(44), db.Store.OpenComplianceCase(id).Deadline);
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
