using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Core.Records;
using Sde.Data;
using Sde.Field;

namespace Sde.Field.Tests;

/// <summary>The rule checks the phone shows beside fields: FEMA's validation rules and the Mac's per-assessment quality checks.</summary>
public sealed class IssueTests : IDisposable
{
	private readonly TempDatabase _db = new TempDatabase();
	private readonly AssessmentFile _file;

	public IssueTests()
	{
		PropertyRecord p = _db.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "1", StreetName = "Main", City = "Testville" });
		_file = _db.Store.CreateAssessment(p.PropertyID, applyDefaults: false);
	}

	public void Dispose() => _db.Dispose();

	private AssessmentDto Change(params (string Key, string Value)[] changes)
	{
		FieldApi.Apply(_file, changes.Select(c => new ChangeDto(c.Key, c.Value)), _db.Store.Reference, _db.Store.Calculator);
		_db.Store.SaveAssessment(_file);
		return FieldApi.Describe(_db.Store, _db.Store.LoadAssessment(_file.Assessment.AssessmentID));
	}

	[Fact]
	public void BlankRequiredFieldIsFlaggedAndClearsWhenFilled()
	{
		AssessmentDto first = FieldApi.Describe(_db.Store, _file);
		Assert.Contains(first.Issues, i => i.Key == "Property.ResidenceTypeID" && i.Severity == "error");
		string choice = FieldApi.Describe(_db.Store, _file).Steps.SelectMany(s => s.Fields).First(f => f.Key == "Property.ResidenceTypeID").Options[0].Id;
		AssessmentDto fixedUp = Change(("Property.ResidenceTypeID", choice));
		Assert.DoesNotContain(fixedUp.Issues, i => i.Key == "Property.ResidenceTypeID");
	}

	[Fact]
	public void InspectionBeforeDamageAppearsThenGoes()
	{
		AssessmentDto bad = Change(("Assessment.DateDamageOccurred", "2024-06-01"), ("Assessment.DateofInspection", "2024-05-01"));
		Assert.Contains(bad.Issues, i => i.Key == "Assessment.DateofInspection" && i.Message.Length > 0);
		AssessmentDto ok = Change(("Assessment.DateofInspection", "2024-06-02"));
		Assert.DoesNotContain(ok.Issues, i => i.Key == "Assessment.DateofInspection");
	}

	[Fact]
	public void SetAsideQualityFindingIsLeftOut()
	{
		AssessmentDto dto = Change(("Assessment.DateDamageOccurred", "2024-06-01"), ("Assessment.DateofInspection", "2024-05-01"));
		int before = dto.Issues.Count(i => i.Key == "Assessment.DateofInspection");
		Assert.True(before >= 1, string.Join(" ; ", dto.Issues.Select(i => i.Key + "=" + i.Message)));
		Guid id = _file.Assessment.AssessmentID;
		QaFinding finding = QaRules.Check(_db.Store.LoadQaInput(new[] { id })).Single(f => f.RuleId == QaRuleIds.InspectedBeforeDamage);
		_db.Store.DismissQaFinding(finding, "Checked with the inspector");
		AssessmentDto after = FieldApi.Describe(_db.Store, _db.Store.LoadAssessment(id));
		// FEMA's own rule for the same slip stays; only the quality check's line goes.
		Assert.Equal(before - 1, after.Issues.Count(i => i.Key == "Assessment.DateofInspection"));
	}

	[Fact]
	public void IdenticalMessagesOnOneFieldAreListedOnce()
	{
		AssessmentDto dto = FieldApi.Describe(_db.Store, _file);
		Assert.Equal(dto.Issues.Count, dto.Issues.Select(i => (i.Key, i.Message)).Distinct().Count());
	}
}
