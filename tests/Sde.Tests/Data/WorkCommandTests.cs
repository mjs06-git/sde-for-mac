using Newtonsoft.Json.Linq;
using Sde.Cli;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.Tests.Data;

/// <summary>sde recalc, edit, --json and calc over a CSV or JSON lines file.</summary>
[Collection("CommandLine")]
public class WorkCommandTests : IDisposable
{
	private readonly TempDatabase _t = new TempDatabase();
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "sde-work-" + Guid.NewGuid().ToString("N"));

	public WorkCommandTests() => Directory.CreateDirectory(_folder);

	public void Dispose()
	{
		_t.Dispose();
		Directory.Delete(_folder, recursive: true);
	}

	private (int Code, string Output, string Errors) Run(params string[] args)
	{
		TextWriter oldOut = Console.Out;
		TextWriter oldError = Console.Error;
		StringWriter output = new StringWriter();
		StringWriter errors = new StringWriter();
		Console.SetOut(output);
		Console.SetError(errors);
		try
		{
			return (Program.Main(new[] { "--db", _t.Database.FilePath }.Concat(args).ToArray()), output.ToString(), errors.ToString());
		}
		finally
		{
			Console.SetOut(oldOut);
			Console.SetError(oldError);
		}
	}

	/// <summary>Makes the stored percent damaged wrong, as if the reference data had changed since.</summary>
	private void MakeStale(Guid id) => _t.Database.InTransaction((c, tx) =>
		Dapper.SqlMapper.Execute(c, "UPDATE Assessment SET PercentDamage = 10 WHERE AssessmentID = @id", new { id = id.ToString() }, tx));

	[Fact]
	public void Recalc_ListsWhatWouldChange_AndSavesOnlyWithSave_SkippingFinal()
	{
		AssessmentFile draft = SampleCases.RanchFlood(_t.Store);
		AssessmentFile final = TestCase(_t.Store);
		MakeStale(draft.Assessment.AssessmentID);
		MakeStale(final.Assessment.AssessmentID);
		_t.Store.SetStatus(final.Assessment.AssessmentID, AssessmentStatus.Final);

		(int code, string output, string _) = Run("recalc");
		Assert.Equal(0, code);
		Assert.Contains(draft.Assessment.AssessmentID.ToString(), output);
		Assert.DoesNotContain(final.Assessment.AssessmentID.ToString(), output);
		Assert.Contains("1 of 2 would change", output);
		Assert.Equal(10m, _t.Store.LoadAssessment(draft.Assessment.AssessmentID).Assessment.PercentDamage);

		(int saveCode, string saved, string _) = Run("recalc", "--save");
		Assert.Equal(0, saveCode);
		Assert.Contains("Recalculated 1 of 2", saved);
		Assert.Equal(75m, _t.Store.LoadAssessment(draft.Assessment.AssessmentID).Assessment.PercentDamage);
		Assert.Equal(10m, _t.Store.LoadAssessment(final.Assessment.AssessmentID).Assessment.PercentDamage);
		Assert.Contains(_t.Store.GetHistory(draft.Assessment.AssessmentID), h => h.Via == SaveVia.BulkEdit && h.BatchId != null);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void RecalcReportsOnlyTheChangesCommittedAfterACompetingRecalculation(bool mixed)
	{
		Guid first = SampleCases.RanchFlood(_t.Store).Assessment.AssessmentID;
		Guid second = TestCase(_t.Store).Assessment.AssessmentID;
		MakeStale(first);
		MakeStale(second);
		TextWriter oldOut = Console.Out;
		using StringWriter output = new StringWriter();
		Console.SetOut(output);
		try
		{
			Assert.Equal(0, WorkCommands.Recalc(_t.Store, null, new[] { first.ToString(), second.ToString() }, true, true, () =>
			{
				_t.Store.ApplyRecalculation(mixed ? new[] { first } : new[] { first, second }, SaveContext.App);
				if (mixed)
				{
					_t.Database.InTransaction((c, tx) => Dapper.SqlMapper.Execute(c,
						"UPDATE Assessment SET PercentDamage = 11 WHERE AssessmentID = @id", new { id = second.ToString() }, tx));
				}
			}));
		}
		finally { Console.SetOut(oldOut); }
		JObject result = JObject.Parse(output.ToString());
		Assert.Equal(mixed, result["saved"].Value<bool>());
		Assert.Empty(result["skipped"]);
		if (mixed)
		{
			JToken change = Assert.Single(result["changes"]);
			Assert.Equal(second.ToString(), change["assessmentId"].Value<string>());
			Assert.Equal(11m, change["oldPercent"].Value<decimal>());
		}
		else
		{
			Assert.Empty(result["changes"]);
			Assert.Equal(JTokenType.Null, result["batchId"].Type);
		}
	}

	[Fact]
	public void Recalc_ReportsAnAssessmentLockedAfterPreviewOnlyAsSkipped()
	{
		AssessmentFile draft = SampleCases.RanchFlood(_t.Store);
		Guid id = draft.Assessment.AssessmentID;
		MakeStale(id);
		TextWriter oldOut = Console.Out;
		StringWriter output = new StringWriter();
		Console.SetOut(output);
		try
		{
			Assert.Equal(0, WorkCommands.Recalc(_t.Store, null, new[] { id.ToString() }, true, true,
				() => _t.Store.SetStatus(id, AssessmentStatus.Final)));
		}
		finally { Console.SetOut(oldOut); }
		JObject result = JObject.Parse(output.ToString());
		Assert.False(result["saved"].Value<bool>());
		Assert.Equal(JTokenType.Null, result["batchId"].Type);
		Assert.Empty(result["changes"]);
		Assert.Equal(id.ToString(), Assert.Single(result["skipped"]).Value<string>());
		Assert.Equal(10m, _t.Store.LoadAssessment(id).Assessment.PercentDamage);
	}

	[Fact]
	public void Recalc_ReportsOnlySavedAssessmentsWhenSomeBecomeLocked()
	{
		AssessmentFile first = SampleCases.RanchFlood(_t.Store);
		AssessmentFile second = TestCase(_t.Store);
		Guid locked = first.Assessment.AssessmentID;
		Guid saved = second.Assessment.AssessmentID;
		MakeStale(locked);
		MakeStale(saved);
		TextWriter oldOut = Console.Out;
		StringWriter output = new StringWriter();
		Console.SetOut(output);
		try
		{
			Assert.Equal(0, WorkCommands.Recalc(_t.Store, null, new[] { locked.ToString(), saved.ToString() }, true, true,
				() => _t.Store.SetStatus(locked, AssessmentStatus.Final)));
		}
		finally { Console.SetOut(oldOut); }
		JObject result = JObject.Parse(output.ToString());
		Assert.True(result["saved"].Value<bool>());
		Assert.NotEqual(JTokenType.Null, result["batchId"].Type);
		Assert.Equal(locked.ToString(), Assert.Single(result["skipped"]).Value<string>());
		Assert.Equal(saved.ToString(), Assert.Single(result["changes"])["assessmentId"].Value<string>());
	}

	[Fact]
	public void Edit_ChangesFieldsInOneBatch_AndRefusesBadValuesAndFinal()
	{
		AssessmentFile draft = SampleCases.RanchFlood(_t.Store);
		string id = draft.Assessment.AssessmentID.ToString();

		(int code, string output, string _) = Run("--json", "edit", id, "Assessment.InspectorName=Pat Q", "Assessment.GeographicAdjustment=0.8");
		Assert.Equal(0, code);
		Assert.Equal(2, JObject.Parse(output)["changed"].Count());
		AssessmentRecord stored = _t.Store.LoadAssessment(draft.Assessment.AssessmentID).Assessment;
		Assert.Equal("Pat Q", stored.InspectorName);
		Assert.Equal(0.8m, stored.GeographicAdjustment);
		Assert.Contains(_t.Store.GetHistory(draft.Assessment.AssessmentID), h => h.Via == SaveVia.CommandLine && h.Field == "Assessment.InspectorName");

		(int badCode, string _, string errors) = Run("edit", id, "Assessment.InspectorName=Other", "Assessment.GeographicAdjustment=abc");
		Assert.Equal(2, badCode);
		Assert.Contains("Nothing was changed", errors);
		Assert.Equal("Pat Q", _t.Store.LoadAssessment(draft.Assessment.AssessmentID).Assessment.InspectorName);

		_t.Store.SetStatus(draft.Assessment.AssessmentID, AssessmentStatus.Final);
		(int lockedCode, string _, string lockedErrors) = Run("edit", id, "Assessment.InspectorName=Late");
		Assert.Equal(2, lockedCode);
		Assert.Contains("Final", lockedErrors);
		Assert.Equal("Pat Q", _t.Store.LoadAssessment(draft.Assessment.AssessmentID).Assessment.InspectorName);
	}

	[Fact]
	public void EditAndRecalcSave_RefuseAnAssessmentInRecentlyDeleted()
	{
		AssessmentFile draft = SampleCases.RanchFlood(_t.Store);
		Guid id = draft.Assessment.AssessmentID;
		MakeStale(id);
		_t.Store.TrashAssessment(id);

		(int editCode, string _, string editErrors) = Run("edit", id.ToString(), "Assessment.InspectorName=Late");
		Assert.Equal(2, editCode);
		Assert.Contains("is in Recently deleted", editErrors);
		Assert.NotEqual("Late", _t.Store.LoadAssessment(id).Assessment.InspectorName);

		(int recalcCode, string _, string recalcErrors) = Run("recalc", "--save", id.ToString());
		Assert.Equal(2, recalcCode);
		Assert.Contains("is in Recently deleted", recalcErrors);
		Assert.Equal(10m, _t.Store.LoadAssessment(id).Assessment.PercentDamage);
	}

	[Fact]
	public void Json_PrintsRecordsAsJson_AndTextIsUnchangedWithoutIt()
	{
		AssessmentFile draft = SampleCases.RanchFlood(_t.Store);
		(int _, string json, string _) = Run("--json", "list");
		Assert.Equal(draft.Assessment.AssessmentID.ToString(), JArray.Parse(json)[0]["AssessmentID"].ToString());
		(int _, string text, string _) = Run("list");
		Assert.Contains("1 rows", text);
		Assert.Equal(75m, JObject.Parse(Run("--json", "show", draft.Assessment.AssessmentID.ToString()).Output)["assessment"]["PercentDamage"].Value<decimal>());
		Assert.Equal(0, JObject.Parse(Run("--json", "qa").Output)["required"].Value<int>());
	}

	[Fact]
	public void Calc_EmptyCsvIsACommandError()
	{
		string path = Path.Combine(_folder, "empty.csv");
		File.WriteAllText(path, "");
		(int code, string output, string errors) = Run("calc", path);
		Assert.Equal(2, code);
		Assert.Empty(output);
		Assert.Contains("The CSV file is empty.", errors);
	}

	[Theory]
	[InlineData("SquareFeet")]
	[InlineData("SquareFeet\n\n  \n")]
	public void Calc_HeaderWithNoRowsEndsAtEof(string csv)
	{
		string path = Path.Combine(_folder, "header.csv");
		File.WriteAllText(path, csv);
		(int code, string output, string errors) = Run("calc", path);
		Assert.Equal(0, code);
		Assert.Empty(output);
		Assert.Empty(errors);
	}

	[Fact]
	public void Calc_LastCsvRowWithoutNewlineIsProcessed()
	{
		string path = Path.Combine(_folder, "last.csv");
		File.WriteAllText(path, "SquareFeet\n123");
		(int code, string output, string errors) = Run("calc", path);
		Assert.Equal(0, code);
		Assert.StartsWith("row 2:", output);
		Assert.Empty(errors);
	}

	[Fact]
	public void Calc_BadCsvHeaderIsACommandError()
	{
		string path = Path.Combine(_folder, "bad-header.csv");
		File.WriteAllText(path, "\"unterminated\n");
		(int code, string _, string errors) = Run("calc", path);
		Assert.Equal(2, code);
		Assert.Contains("error:", errors);
	}

	[Fact]
	public void Calc_OverflowDoesNotStopLaterCsvRows()
	{
		string path = Path.Combine(_folder, "overflow.csv");
		File.WriteAllText(path, "SquareFeet\n999999999999999999999999999999999999999999999999999\n123\n");
		(int code, string output, string _) = Run("calc", path);
		Assert.Equal(1, code);
		Assert.Contains("row 2: error:", output);
		Assert.Contains("row 3:", output);
	}

	[Fact]
	public void Calc_OverCsv_ReportsEachRow_AndTheBadRowNumber()
	{
		string header = "StructureTypeID,BaseCostPerSqFt,SquareFeet,GeographicAdjustment,DepreciationPercentage,ValueOfBuildingID,TaxAssessedValue,FactorAdjustment,CostOfRepairsID,ContractorEstimate,ResidentialData.ResidenceID";
		string path = Path.Combine(_folder, "rows.csv");
		File.WriteAllText(path, header + "\n1,125.5,1800,1.05,22.1,392,150000,1.15,394,90000,92\n1,125.5,abc,1.05,22.1,392,150000,1.15,394,40000,92\n1,125.5,1800,1.05,22.1,392,150000,1.15,394,40000,92\n");
		(int code, string output, string errors) = Run("calc", path);
		Assert.Equal(1, code);
		string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		Assert.StartsWith("row 2: 52.2%", lines[0]);
		Assert.StartsWith("row 3: error:", lines[1]);
		Assert.StartsWith("row 4: 23.2%", lines[2]);
		Assert.Contains("1 row(s) failed", errors);

		string jsonl = Path.Combine(_folder, "rows.jsonl");
		File.WriteAllText(jsonl, "{\"StructureTypeID\":1,\"SquareFeet\":1800}\n\nnot json\n");
		(int jsonCode, string jsonOutput, string _) = Run("--json", "calc", jsonl);
		Assert.Equal(1, jsonCode);
		string[] jsonLines = jsonOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		Assert.Equal(2, jsonLines.Length);
		Assert.Equal(3, JObject.Parse(jsonLines[1])["row"].Value<int>());
	}

	/// <summary>A second, smaller structure, so a run has one assessment to leave alone.</summary>
	private static AssessmentFile TestCase(SdeStore store) => CaseInput.Add(store, Path.Combine(Repo(), "tests", "cases", "twostory-close.json"));

	private static string Repo()
	{
		string dir = AppContext.BaseDirectory;
		while (dir != null && !Directory.Exists(Path.Combine(dir, "tests", "cases")))
		{
			dir = Path.GetDirectoryName(dir);
		}
		return dir ?? throw new DirectoryNotFoundException("tests/cases");
	}
}
