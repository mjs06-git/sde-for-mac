using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sde.Calculation;
using Sde.Calculation.Models;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Quality;
using Sde.Core.Records;
using Sde.Data;
using Sde.Mcp;

namespace Sde.Cli;

/// <summary>
/// The commands that can change the database or run many calculations: recalc, edit and calc over a CSV or JSON lines
/// file. Recalc and edit use the code behind the app's Recalculate event sheet and the MCP edit tools, so the same
/// rules apply and each save is one batch in edit history.
/// </summary>
public static class WorkCommands
{
	public const string RecalcHelp = """
		Usage: sde [--db PATH] [--json] recalc [--event NAME-OR-ID | ASSESSMENT-ID...] [--save]

		Recalculates assessments with the current reference data and thresholds and lists the ones whose stored values
		would change, as SDE's Recalculate event sheet does. With no event or IDs it checks the latest assessment of
		every structure. Nothing is saved unless you give --save, which saves them as one batch in edit history.
		Final, Letter sent and checked-out assessments are never changed; they are counted as skipped.
		""";

	public const string EditHelp = """
		Usage: sde [--db PATH] [--json] edit ASSESSMENT-ID FIELD=VALUE...

		Changes fields on one assessment, checking each value as the phone form and the AI assistant tools do (field keys
		such as Assessment.InspectorName come from the MCP get_assessment tool). A choice may be given by name or ID, an
		empty value clears the field, and the changes are saved together as one batch in edit history, or not at all.
		Final and Letter sent assessments and ones checked out to another Mac are refused.
		""";

	public const string CalcHelp = """
		Usage: sde [--json] calc INPUT.json|INPUT.csv|INPUT.jsonl

		Runs FEMA's calculation engine on raw inputs. A .json file is one input and prints its result. A .csv file
		(header row of input keys, such as SquareFeet or ResidentialData.FoundationType; a cell holding JSON, such as
		an ElementPercentages list, is read as JSON) or a .jsonl file (one input per line) prints one result per row.
		A bad row is reported with its row number and the rest still run; the exit code is 1 if any row failed.
		""";

	/// <summary>Writes a value as indented JSON.</summary>
	public static void Print(object value) => Console.WriteLine(JsonConvert.SerializeObject(value, Formatting.Indented));

	/// <summary>Lists what a recalculation would change, and saves it with <paramref name="save"/>.</summary>
	public static int Recalc(SdeStore s, string eventText, IReadOnlyList<string> idTexts, bool save, bool json)
		=> Recalc(s, eventText, idTexts, save, json, null);

	internal static int Recalc(SdeStore s, string eventText, IReadOnlyList<string> idTexts, bool save, bool json, Action beforeSave)
	{
		List<Guid> ids;
		if (idTexts.Count > 0)
		{
			ids = idTexts.Select(Guid.Parse).Distinct().ToList();
		}
		else if (eventText != null)
		{
			ids = s.ActiveAssessmentIdsInEvent(ReviewCommands.FindEvent(s, eventText).EventID);
		}
		else
		{
			ids = s.ListMapPoints().Where(r => r.AssessmentID != null).Select(r => r.AssessmentID.Value).ToList();
		}
		List<AssessmentFile> files = s.LoadAssessments(ids);
		if (idTexts.Count > 0 && files.Count < ids.Count)
		{
			throw new ArgumentException("No assessment " + ids.First(id => files.All(f => f.Assessment.AssessmentID != id)));
		}
		files.ForEach(RefuseDeleted);
		MethodsSettings methods = s.GetMethods();
		IReadOnlyList<RecalculationRow> rows = EventRecalculation.Preview(files, s.Calculator, s.Reference, methods.SubstantialPercent, methods.ClosePercent);
		// The same skip rule as the app's sheet: Final, Letter sent and checked-out assessments are left alone.
		Dictionary<Guid, AssessmentStatusRecord> statuses = s.GetStatuses();
		HashSet<Guid> checkedOut = s.GetCheckOuts().Select(c => c.AssessmentID).ToHashSet();
		List<RecalculationRow> changing = new List<RecalculationRow>();
		List<Guid> skipped = new List<Guid>();
		foreach (RecalculationRow row in rows)
		{
			Guid id = row.Stored.Assessment.AssessmentID;
			if (checkedOut.Contains(id) || (statuses.TryGetValue(id, out AssessmentStatusRecord st) && st.IsLocked))
			{
				skipped.Add(id);
			}
			else
			{
				changing.Add(row);
			}
		}
		BulkResult saved = null;
		if (save && changing.Count > 0)
		{
			beforeSave?.Invoke();
			saved = s.ApplyRecalculation(changing.Select(r => r.Stored.Assessment.AssessmentID).ToList(), SaveContext.Batch(SaveVia.BulkEdit, "Recalculated from the command line"));
			skipped.AddRange(saved.Locked);
			changing = saved.Recalculations;
			if (saved.Changed == 0) saved = null;
		}
		if (json)
		{
			Print(new
			{
				saved = saved != null,
				batchId = saved?.BatchId,
				checkedCount = files.Count,
				skipped,
				changes = changing.Select(r => new
				{
					assessmentId = r.Stored.Assessment.AssessmentID,
					address = QaRules.Address(r.Stored.Property, s.Reference),
					oldPercent = r.OldPercent,
					newPercent = r.NewPercent,
					oldDetermination = Determinations.Label(r.OldDetermination),
					newDetermination = Determinations.Label(r.NewDetermination),
					fields = r.Changes.Select(c => new { key = c.Key, label = c.Label, oldValue = c.OldValue, newValue = c.NewValue }),
				}),
			});
			return 0;
		}
		foreach (RecalculationRow r in changing)
		{
			Console.WriteLine($"{r.Stored.Assessment.AssessmentID}  {Trunc(QaRules.Address(r.Stored.Property, s.Reference), 30),-30} {r.OldPercent,5:0.0}% {Determinations.Label(r.OldDetermination)} -> {r.NewPercent:0.0}% {Determinations.Label(r.NewDetermination)}  ({string.Join(", ", r.Changes.Take(3).Select(c => c.Label))}{(r.Changes.Count > 3 ? $" and {r.Changes.Count - 3} more" : "")})");
		}
		string skipText = skipped.Count == 0 ? "" : $" {skipped.Count} that would change are Final, have had a letter sent or are checked out, and {(save ? "were" : "will be")} skipped.";
		Console.WriteLine(saved != null
			? $"Recalculated {saved.Changed} of {files.Count} assessments in one batch ({saved.BatchId}).{skipText}"
			: $"{changing.Count} of {files.Count} would change.{skipText}" + (changing.Count > 0 ? " Nothing was saved; run again with --save to save them." : ""));
		return 0;
	}

	/// <summary>The rule the MCP tools apply: an assessment, or its structure, in Recently deleted is not changed.</summary>
	private static void RefuseDeleted(AssessmentFile file)
	{
		if (!file.Assessment.Active || file.Property == null || !file.Property.Active)
		{
			throw new ArgumentException($"Assessment {file.Assessment.AssessmentID} is in Recently deleted in SDE, so it can't be changed here.");
		}
	}

	/// <summary>Changes fields on one assessment with the MCP edit tools' rules, as one batch in edit history.</summary>
	public static int Edit(SdeStore s, Guid id, IReadOnlyList<string> assignments, bool json)
	{
		if (assignments.Count == 0)
		{
			throw new ArgumentException("Give at least one FIELD=VALUE. Run 'sde edit --help'.");
		}
		FieldChangeInput[] changes = assignments.Select(a =>
		{
			int eq = a.IndexOf('=');
			return eq > 0 ? new FieldChangeInput(a[..eq].Trim(), a[(eq + 1)..]) : throw new ArgumentException($"'{a}' is not FIELD=VALUE.");
		}).ToArray();
		if (changes.Length > EditTools.MaxChanges)
		{
			throw new ArgumentException($"One command changes at most {EditTools.MaxChanges} fields.");
		}
		AssessmentFile check = s.LoadAssessment(id) ?? throw new ArgumentException("No assessment " + id);
		RefuseDeleted(check);
		EditTools.RefuseLocked(s, id, "the sde command");
		// Every value is checked on a copy first, so a refused value changes nothing.
		List<FieldInputChange> resolved = EditTools.Resolve(check, changes, s);
		EditTools.RefuseSharedStructureChange(s, id, check.Property, "the sde command");
		SaveContext ctx = new SaveContext { Via = SaveVia.CommandLine, BatchId = Guid.NewGuid().ToString("N") };
		AssessmentFile after;
		try
		{
			after = s.Apply(id, file => FieldInput.Apply(file, resolved, s.Reference, s.Calculator), ctx);
		}
		catch (FieldInputException ex)
		{
			throw new ArgumentException(ex.Message + " Nothing was changed.");
		}
		catch (AssessmentLockedException)
		{
			throw new InvalidOperationException("This assessment is Final or Letter sent, so it can't be changed. Nothing was changed.");
		}
		catch (AssessmentCheckedOutException ex)
		{
			throw new InvalidOperationException(ex.Message + " Nothing was changed.");
		}
		var changed = s.GetBatch(ctx.BatchId).Where(h => h.Field != null).Select(h => new
		{
			field = h.Field,
			label = h.Label,
			from = Shown(h.Field, h.OldValue, s.Reference),
			to = Shown(h.Field, h.NewValue, s.Reference),
		}).ToList();
		if (json)
		{
			Print(new { assessmentId = id, batchId = changed.Count == 0 ? null : ctx.BatchId, changed, percentDamage = after.Assessment.PercentDamage, determination = after.Assessment.DamageMessage });
			return 0;
		}
		Console.WriteLine(changed.Count == 0 ? "Nothing changed: the fields already had these values." : $"Changed {changed.Count} field(s) on {QaRules.Address(after.Property, s.Reference)} (batch {ctx.BatchId}):");
		foreach (var c in changed)
		{
			Console.WriteLine($"  {c.label}: {c.from ?? "(empty)"} -> {c.to ?? "(empty)"}");
		}
		Console.WriteLine($"  PERCENT DAMAGED {after.Assessment.PercentDamage:0.0}%  ->  {after.Assessment.DamageMessage}");
		return 0;
	}

	/// <summary>
	/// Runs the engine on a .json file (one input), or on every row of a .csv or .jsonl file. A bad row is reported with
	/// its row number and the run goes on; the exit code is 1 if any row failed.
	/// </summary>
	public static int Calc(string path, bool json)
	{
		string ext = Path.GetExtension(path).ToLowerInvariant();
		if (ext is not (".csv" or ".jsonl"))
		{
			Print(Run(JObject.Parse(File.ReadAllText(path))));
			return 0;
		}
		int failed = 0;
		foreach ((int row, Func<JObject> read) in ext == ".csv" ? CsvRows(path) : JsonLines(path))
		{
			try
			{
				DataInputOutputModel result = Run(read());
				Console.WriteLine(json ? JsonConvert.SerializeObject(result) : $"row {row}: {AssessmentCalculator.Percent(result.PercentDamaged):0.0}%  {(string.IsNullOrEmpty(result.FinalAssessment) ? result.DamageUndeterminedMessage : result.FinalAssessment)}");
			}
			catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidCastException or OverflowException)
			{
				failed++;
				Console.WriteLine(json ? JsonConvert.SerializeObject(new { row, error = ex.Message }) : $"row {row}: error: {ex.Message}");
			}
		}
		if (failed > 0)
		{
			Console.Error.WriteLine($"{failed} row(s) failed.");
		}
		return failed > 0 ? ReviewCommands.FoundProblems : 0;
	}

	private static DataInputOutputModel Run(JObject json)
	{
		DataInputOutputModel input = json.ToObject<DataInputOutputModel>() ?? throw new ArgumentException("The input is empty.");
		input.CostAdjustments ??= new();
		input.AdditionalAdjustments ??= new();
		input.ElementPercentages ??= new();
		input.ResidentialData ??= new();
		input.CommercialData ??= new();
		return new Calculations().RunCalulations(input);
	}

	/// <summary>Each non-blank line of a JSON lines file, numbered from 1. A line that isn't JSON fails only its own row.</summary>
	private static IEnumerable<(int Row, Func<JObject> Read)> JsonLines(string path)
	{
		int n = 0;
		foreach (string line in File.ReadLines(path))
		{
			n++;
			if (!string.IsNullOrWhiteSpace(line))
			{
				string text = line;
				yield return (n, () => JObject.Parse(text));
			}
		}
	}

	/// <summary>
	/// The data rows of a CSV file, numbered as a spreadsheet numbers them (the header is row 1). A header such as
	/// ResidentialData.FoundationType fills a nested object; an empty cell is left out; a cell that starts with [ or {
	/// is read as JSON.
	/// </summary>
	private static IEnumerable<(int Row, Func<JObject> Read)> CsvRows(string path)
	{
		using TextFieldParser parser = new TextFieldParser(path) { Delimiters = [","], HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
		string[] header;
		try
		{
			header = parser.EndOfData ? null : parser.ReadFields();
		}
		catch (MalformedLineException ex)
		{
			throw new InvalidDataException("The CSV header is malformed: " + ex.Message, ex);
		}
		if (header == null) throw new InvalidDataException("The CSV file is empty.");
		int row = 1;
		while (!parser.EndOfData)
		{
			row++;
			string[] cells = null;
			string problem = null;
			try
			{
				cells = parser.ReadFields();
			}
			catch (MalformedLineException ex)
			{
				problem = ex.Message;
			}
			if (problem != null)
			{
				yield return (row, () => throw new FormatException(problem));
			}
			else if (cells != null && !cells.All(string.IsNullOrWhiteSpace))
			{
				yield return (row, () => Build(header, cells));
			}
		}
	}

	private static JObject Build(string[] header, string[] cells)
	{
		JObject o = new JObject();
		for (int i = 0; i < header.Length && i < cells.Length; i++)
		{
			string cell = cells[i].Trim();
			if (cell.Length == 0 || header[i].Trim().Length == 0)
			{
				continue;
			}
			JObject target = o;
			string[] path = header[i].Trim().Split('.');
			foreach (string part in path[..^1])
			{
				target = target[part] as JObject ?? (JObject)(target[part] = new JObject());
			}
			target[path[^1]] = cell[0] is '[' or '{' ? JToken.Parse(cell) : new JValue(cell);
		}
		return o;
	}

	private static string Shown(string field, string canonical, ReferenceData reference)
	{
		if (string.IsNullOrEmpty(canonical))
		{
			return null;
		}
		FieldInfo f = FieldCatalog.Get(field);
		return f == null ? canonical : FieldCatalog.DisplayCanonical(f, canonical, reference);
	}

	private static string Trunc(string s, int n) => s == null ? "" : s.Length <= n ? s : s[..(n - 1)] + "…";
}
