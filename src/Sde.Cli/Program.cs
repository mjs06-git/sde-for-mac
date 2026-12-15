using System.Globalization;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ModelContextProtocol;
using Sde.Calculation;
using Sde.Calculation.Models;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Cli;

/// <summary>
/// Command-line front end for the SDE Mac port. Proves the recompiled FEMA logic runs natively,
/// and is handy for batch work and tests.
/// </summary>
public static class Program
{
	private const string Usage = """
		sde: FEMA Substantial Damage Estimator (Mac port) command line

		Usage: sde [--db PATH] [--json] <command> [args]

		Commands:
		  init                        Create a new SDE database (seeded with FEMA reference data)
		  info                        Database location and record counts
		  list                        List structures and their latest results
		  add CASE.json               Add a structure + assessment from a case file and calculate it
		  show ASSESSMENT-ID          Show an assessment's calculation
		  validate ASSESSMENT-ID      Run SDE's validation rules on an assessment
		  calc INPUT.json|.csv|.jsonl Run FEMA's calculation engine on raw inputs (one result per row for .csv and .jsonl)
		  recalc [--event E | IDS...] [--save]
		                              List determinations that would change on recalculation; --save saves them
		  edit ASSESSMENT-ID FIELD=VALUE...
		                              Change fields on one assessment, checked as the AI assistant tools check them
		  export FOLDER [IDS...]      Write an SDE exchange folder (SDE_n/Export.json + photos)
		  import PATH [--existing skip|overwrite|copy]
		                              Import an SDE exchange folder or a FEMA SDE .mdb database
		  lookups [TYPE-ID]           List lookup values (building types, causes, …)
		  events                      List events with their dates and assessment counts
		  qa [--event E] [--all] [--marks FILE]  Run the quality checks; exit code 1 if any required finding is open
		  compliance [--overdue] [--due-within DAYS] [--all]
		                              List compliance cases with status and deadline
		  report structure ASSESSMENT-ID FILE.pdf [--kind summary|detail] [--no-photos]
		  report event FILE.pdf [--event E]
		                              Write a PDF report

		--json prints list, show, validate, calc, recalc, events and qa as JSON (calc over a file of rows as JSON lines).
		Run 'sde COMMAND --help' for a command's options.

		Default database: ~/Library/Application Support/SDE/sde.sqlite
		Only init makes a new database. The other commands open one that already exists.
		""";

	public static int Main(string[] args)
	{
		CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
		List<string> a = args.ToList();
		string dbPath = TakeOption(a, "--db") ?? SdeDatabase.DefaultPath;
		bool json = TakeFlag(a, "--json");
		if (a.Count == 0 || a[0] is "-h" or "--help" or "help")
		{
			Console.WriteLine(Usage);
			return a.Count == 0 ? 1 : 0;
		}
		try
		{
			string command = a[0];
			List<string> rest = a.Skip(1).ToList();
			if (rest.Any(x => x is "-h" or "--help") && CommandHelp(command) is string help)
			{
				Console.WriteLine(help);
				return 0;
			}
			return command switch
			{
				"init" => Init(dbPath),
				"info" => Info(dbPath),
				"list" => List(ReadStore(dbPath), json),
				"add" => Add(Store(dbPath), Arg(rest, 0, "CASE.json")),
				"show" => Show(ReadStore(dbPath), Guid.Parse(Arg(rest, 0, "ASSESSMENT-ID")), json),
				"validate" => Validate(ReadStore(dbPath), Guid.Parse(Arg(rest, 0, "ASSESSMENT-ID")), json),
				"calc" => WorkCommands.Calc(Arg(rest, 0, "INPUT.json"), json),
				"recalc" => Recalc(dbPath, rest, json),
				"edit" => WorkCommands.Edit(Store(dbPath), Guid.Parse(Arg(rest, 0, "ASSESSMENT-ID")), rest.Skip(1).ToList(), json),
				"export" => Export(ReadStore(dbPath), Arg(rest, 0, "FOLDER"), rest.Skip(1)),
				"import" => Import(Store(dbPath), rest),
				"lookups" => Lookups(ReadStore(dbPath), rest.Count > 0 ? int.Parse(rest[0], CultureInfo.InvariantCulture) : null),
				"events" => ReviewCommands.Events(ReadStore(dbPath), json),
				"qa" => Qa(dbPath, rest, json),
				"compliance" => Compliance(dbPath, rest),
				"report" => Report(dbPath, rest),
				_ => throw new ArgumentException($"Unknown command '{command}'. Run 'sde help'."),
			};
		}
		catch (SqliteException ex)
		{
			Console.Error.WriteLine($"error: SDE couldn't use the database at {dbPath} ({ex.Message}).");
			return 2;
		}
		catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or InvalidDataException or InvalidOperationException or FormatException or OverflowException
			or IOException or UnauthorizedAccessException or JsonException or McpException)
		{
			Console.Error.WriteLine("error: " + ex.Message);
			return 2;
		}
	}

	/// <summary>
	/// Opens the database for a command. Only "init" makes a new one, so a mistyped --db path is an error rather than a
	/// new, empty database.
	/// </summary>
	private static SdeStore Store(string dbPath)
	{
		if (!File.Exists(dbPath))
		{
			throw new FileNotFoundException($"There is no SDE database at {dbPath}. Check the path, or run 'sde --db \"{dbPath}\" init' to make a new one.", dbPath);
		}
		// The CLI can't see the app's chosen backups folder, so its pre-upgrade backup goes beside the database.
		return WithLogo(new SdeStore(SdeDatabase.Open(dbPath, db => new BackupService(db).BackUp(BackupService.BeforeUpgradeReason))));
	}

	/// <summary>Reports made by this run carry the database's logo, as the app's do.</summary>
	private static SdeStore WithLogo(SdeStore store)
	{
		Sde.Reports.ReportLogo.Use(store.GetReportLogo());
		return store;
	}

	/// <summary>
	/// Opens the database for a command that only reads. It is opened read-only when it is up to date, so the command
	/// cannot change it; a database last opened by an older version is updated first, as the other commands do.
	/// </summary>
	private static SdeStore ReadStore(string dbPath)
	{
		if (!File.Exists(dbPath))
		{
			return Store(dbPath);
		}
		return SdeDatabase.NeedsUpgrade(dbPath) ? Store(dbPath) : WithLogo(new SdeStore(SdeDatabase.OpenReadOnly(dbPath)));
	}

	private static string CommandHelp(string command) => command switch
	{
		"events" => ReviewCommands.EventsHelp,
		"qa" => ReviewCommands.QaHelp,
		"compliance" => ReviewCommands.ComplianceHelp,
		"report" => ReviewCommands.ReportHelp,
		"recalc" => WorkCommands.RecalcHelp,
		"edit" => WorkCommands.EditHelp,
		"calc" => WorkCommands.CalcHelp,
		_ => null,
	};

	private static int Recalc(string dbPath, List<string> rest, bool json)
	{
		string eventText = TakeOption(rest, "--event");
		bool save = TakeFlag(rest, "--save");
		if (eventText != null && rest.Count > 0)
		{
			throw new ArgumentException("Give --event or assessment IDs, not both.");
		}
		return WorkCommands.Recalc(save ? Store(dbPath) : ReadStore(dbPath), eventText, rest, save, json);
	}

	private static int Qa(string dbPath, List<string> rest, bool json)
	{
		string eventText = TakeOption(rest, "--event");
		bool all = TakeFlag(rest, "--all");
		string marks = TakeOption(rest, "--marks");
		RejectExtra(rest);
		return ReviewCommands.Qa(ReadStore(dbPath), eventText, all, marks, json);
	}

	private static int Compliance(string dbPath, List<string> rest)
	{
		string within = TakeOption(rest, "--due-within");
		bool overdue = TakeFlag(rest, "--overdue");
		bool all = TakeFlag(rest, "--all");
		RejectExtra(rest);
		int? days = null;
		if (within != null)
		{
			if (!int.TryParse(within, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
			{
				throw new ArgumentException($"--due-within needs a whole number of days, not '{within}'.");
			}
			days = n;
		}
		if (all && (overdue || days != null))
		{
			throw new ArgumentException("--all cannot be combined with --overdue or --due-within, which list open cases only.");
		}
		return ReviewCommands.Compliance(ReadStore(dbPath), overdue, days, all);
	}

	private static int Report(string dbPath, List<string> rest)
	{
		string what = Arg(rest, 0, "structure or event");
		rest.RemoveAt(0);
		string eventText = TakeOption(rest, "--event");
		string kind = TakeOption(rest, "--kind");
		bool noPhotos = TakeFlag(rest, "--no-photos");
		switch (what)
		{
			case "structure":
				string id = Arg(rest, 0, "ASSESSMENT-ID");
				string file = Arg(rest, 1, "FILE.pdf");
				RejectExtra(rest.Skip(2).ToList());
				return ReviewCommands.ReportStructure(ReadStore(dbPath), Guid.Parse(id), file, kind, !noPhotos);
			case "event":
				string path = Arg(rest, 0, "FILE.pdf");
				RejectExtra(rest.Skip(1).ToList());
				return ReviewCommands.ReportEvent(ReadStore(dbPath), path, eventText);
			default:
				throw new ArgumentException($"Unknown report '{what}'. Use 'structure' or 'event'. Run 'sde report --help'.");
		}
	}

	private static void RejectExtra(List<string> rest)
	{
		if (rest.Count > 0)
		{
			throw new ArgumentException($"Unexpected '{rest[0]}'. Run 'sde help'.");
		}
	}

	private static bool TakeFlag(List<string> a, string name) => a.Remove(name);

	private static int Init(string dbPath)
	{
		SdeDatabase db = SdeDatabase.Create(dbPath);
		Console.WriteLine($"Created {db.FilePath}");
		Console.WriteLine($"Photos folder: {db.AttachmentsFolder}");
		return 0;
	}

	private static int Info(string dbPath)
	{
		SdeStore s = ReadStore(dbPath);
		(int props, int assessments) = s.Counts();
		Console.WriteLine($"Database:    {s.Database.FilePath}");
		Console.WriteLine($"Photos:      {s.AttachmentsFolder}");
		Console.WriteLine($"Structures:  {props}");
		Console.WriteLine($"Assessments: {assessments}");
		Console.WriteLine($"Lookups:     {s.Reference.Lookups.Count}, counties: {s.Reference.Counties.Count}");
		Console.WriteLine($"Element tables: {ElementTables.Default.ResidentialKeyCount:N0} residential, {ElementTables.Default.CommercialKeyCount:N0} non-residential configurations");
		return 0;
	}

	private static int List(SdeStore s, bool json)
	{
		List<StructureSummary> rows = s.ListStructures();
		if (json)
		{
			WorkCommands.Print(rows);
			return 0;
		}
		Console.WriteLine($"{"Assessment",-36}  {"Type",-7} {"Address",-32} {"Inspected",-10} {"% Dmg",6}  Result");
		foreach (StructureSummary r in rows)
		{
			Console.WriteLine($"{r.AssessmentID?.ToString() ?? "(no assessment)",-36}  {(r.StructureTypeID == 1 ? "Res" : "Non-Res"),-7} {Trunc(r.Address, 32),-32} {r.DateofInspection:yyyy-MM-dd} {r.PercentDamage,6:0.0}  {r.DamageMessage}");
		}
		Console.WriteLine($"{rows.Count} rows");
		return 0;
	}

	/// <summary>
	/// Case file: { "Property": { PropertyRecord fields }, "Assessment": { AssessmentRecord fields },
	///   "ElementDamage": { "Foundation": 40, "HVAC": 100, … }  (element name or CalcID → % damaged),
	///   "CostAdjustments": { "Garage": [quantity, unitCost], … }, "AdditionalAdjustments": [ ["Shed", 1, 2500], … ],
	///   "DepreciationRating": 386 }
	/// </summary>
	private static int Add(SdeStore s, string path)
	{
		AssessmentFile file = CaseInput.Add(s, path);
		Console.WriteLine($"Added assessment {file.Assessment.AssessmentID}");
		PrintResult(file, s.Reference);
		return 0;
	}

	private static int Show(SdeStore s, Guid id, bool json)
	{
		AssessmentFile file = s.LoadAssessment(id) ?? throw new ArgumentException("No assessment " + id);
		if (json)
		{
			WorkCommands.Print(new { property = file.Property, assessment = file.Assessment, elements = file.ElementPercentages, costAdjustments = file.CostAdjustments, additionalAdjustments = file.AdditionalAdjustments });
			return 0;
		}
		PrintResult(file, s.Reference);
		return 0;
	}

	private static void PrintResult(AssessmentFile f, ReferenceData r)
	{
		PropertyRecord p = f.Property;
		AssessmentRecord a = f.Assessment;
		Console.WriteLine($"  {p.StreetNumber} {p.StreetName}, {p.City}  ({(p.StructureTypeID == 1 ? r.LookupName(p.ResidenceTypeID) ?? "Residential" : r.LookupName(p.StructureUseID) ?? "Non-Residential")})");
		Console.WriteLine($"  Base cost {a.BaseCost:C}/sf × {p.SquareFootage:N0} sf × {a.GeographicAdjustment} geo adj + adjustments {a.TotalAdjustments:C}");
		Console.WriteLine($"  Replacement cost      {a.TotalReplacementCost,14:C}");
		Console.WriteLine($"  Depreciation          {a.DepreciationValue,13:0.0}%  ({r.LookupName(a.DepreciationRatingID)})");
		Console.WriteLine($"  Actual cash value     {a.ComputedActualCashValue,14:C}");
		Console.WriteLine($"  Computed damages      {a.ComputedDamages,14:C}");
		foreach (ElementPercentageRecord e in f.ElementPercentages)
		{
			Console.WriteLine($"      {e.ElementName,-26} {e.ElementPercentage,5:0.0}% of cost  {e.UserDamage,5:0.##}% damaged  = {Money(e.DamageValues),12:C}");
		}
		Console.WriteLine($"  Value basis: {r.LookupName(a.ValueOfBuildingID)};  repair basis: {r.LookupName(a.CostOfRepairsID)}");
		Console.WriteLine($"  PERCENT DAMAGED       {a.PercentDamage,13:0.0}%  →  {a.DamageMessage}");
	}

	private static int Validate(SdeStore s, Guid id, bool json)
	{
		AssessmentFile file = s.LoadAssessment(id) ?? throw new ArgumentException("No assessment " + id);
		List<ValidationIssue> issues = new AssessmentValidator(s.Reference).Validate(file, s.GetPreferences().LatLong);
		if (json)
		{
			WorkCommands.Print(new { required = issues.Count(i => i.Severity == IssueSeverity.Required), total = issues.Count, issues = issues.OrderBy(i => i.Severity).Select(i => new { severity = i.Severity.ToString(), tab = i.Tab, field = i.FieldName, message = i.Message }) });
			return 0;
		}
		foreach (ValidationIssue i in issues.OrderBy(i => i.Severity))
		{
			Console.WriteLine($"{i.Severity,-11} {i.Tab,-16} {i.FieldName,-32} {i.Message}");
		}
		Console.WriteLine($"{issues.Count(i => i.Severity == IssueSeverity.Required)} required, {issues.Count} total");
		return 0;
	}

	private static int Export(SdeStore s, string folder, IEnumerable<string> ids)
	{
		ExchangeService x = new ExchangeService(s);
		List<Guid> idList = ids.Select(Guid.Parse).ToList();
		Core.Exchange.SdeDataset data = idList.Count == 0 ? x.ReadDataset() : x.ReadDataset(idList);
		Directory.CreateDirectory(folder);
		(string written, IReadOnlyList<string> missing) = x.Export(data, folder);
		Console.WriteLine($"Exported {data.Properties.Count} structures, {data.Assessments.Count} assessments to {written}");
		foreach (string m in missing)
		{
			Console.WriteLine("  photo not found: " + m);
		}
		return 0;
	}

	private static int Import(SdeStore s, List<string> rest)
	{
		string mode = TakeOption(rest, "--existing") ?? "skip";
		ExistingRecordAction existing = Enum.Parse<ExistingRecordAction>(mode, ignoreCase: true);
		string path = Arg(rest, 0, "PATH");
		ExchangeService x = new ExchangeService(s);
		ImportResult result = path.EndsWith(".mdb", StringComparison.OrdinalIgnoreCase) ? x.ImportMdb(path, existing) : x.ImportFolder(path, existing);
		Console.WriteLine(result);
		foreach (string w in result.Warnings)
		{
			Console.WriteLine("  warning: " + w);
		}
		return 0;
	}

	private static int Lookups(SdeStore s, int? type)
	{
		foreach (LookupRecord l in s.Reference.Lookups.Where(l => type == null || l.LookupTypeID == type).OrderBy(l => l.LookupTypeID).ThenBy(l => l.zOrder ?? int.MinValue))
		{
			Console.WriteLine($"{l.LookupTypeID,3} {l.LookupID,5}  {l.LookupFieldName}");
		}
		return 0;
	}

	private static decimal? Money(string s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d) ? d : null;

	private static string Trunc(string s, int n) => s == null ? "" : s.Length <= n ? s : s[..(n - 1)] + "…";

	private static string Arg(List<string> a, int i, string name) =>
		i < a.Count ? a[i] : throw new ArgumentException($"Missing {name}. Run 'sde help'.");

	private static string TakeOption(List<string> a, string name)
	{
		int i = a.IndexOf(name);
		if (i < 0 || i + 1 >= a.Count)
		{
			return null;
		}
		string v = a[i + 1];
		a.RemoveRange(i, 2);
		return v;
	}
}
