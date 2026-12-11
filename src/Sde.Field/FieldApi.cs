using System.Globalization;
using System.Runtime.CompilerServices;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Field;

/// <summary>A choice in a list: its ID (as text) and name.</summary>
public sealed record OptionDto(string Id, string Name);

/// <summary>One field as the phone shows it. <see cref="Value"/> is <see cref="FieldCatalog.Canonical"/> text.</summary>
public sealed record FieldDto(string Key, string Label, int Step, string Kind, string Unit, string Value, IReadOnlyList<OptionDto> Options);

/// <summary>An editor step and its fields.</summary>
public sealed record StepDto(int Step, string Name, IReadOnlyList<FieldDto> Fields);

/// <summary>Every field the phone form knows, with the choices that don't depend on a particular assessment.</summary>
public sealed record LookupsDto(IReadOnlyList<string> Steps, IReadOnlyList<FieldDto> Fields);

/// <summary>A search result.</summary>
public sealed record StructureDto(Guid PropertyId, Guid? AssessmentId, string Address, string City, string Owner, string Parcel,
	string RecordId, string StructureType, string Result, double? Latitude = null, double? Longitude = null);

/// <summary>A field team the phone can choose (no member names or phone numbers).</summary>
public sealed record TeamDto(Guid TeamId, string Name, string Color);

/// <summary>A structure on a team's list, in route order.</summary>
public sealed record AssignmentDto(Guid AssignmentId, string ShortCode, int? RouteOrder, string Status, string DueDate, StructureDto Structure);

/// <summary>
/// One building element on the Damage step, as the engine last worked it out: its id (the element's lookup ID, which the
/// phone sends back), name, share of the replacement cost in percent, the inspector's percent damaged and the damage
/// in dollars.
/// </summary>
public sealed record ElementDto(int Id, string Name, decimal? Share, decimal Damaged, decimal DamageValue);

/// <summary>A standard cost adjustment line (garage, porch and so on): its lookup ID, name, units, the inspector's quantity and unit cost, and the total.</summary>
public sealed record CostAdjustmentDto(int Id, string Name, string Units, decimal? Quantity, decimal? UnitCost, decimal? TotalCost);

/// <summary>One of the 7 free-form additional adjustment lines (1 to 7).</summary>
public sealed record AdditionalAdjustmentDto(int Line, string Name, decimal? Quantity, decimal? UnitCost, decimal? TotalCost);

/// <summary>The cost totals the engine worked out, shown under the adjustments and elements.</summary>
public sealed record TotalsDto(decimal? TotalAdjustments, decimal? ReplacementCost, decimal? ActualCashValue, decimal? ComputedDamages);

/// <summary>Another assessment of the same structure (a re-inspection), for the switcher.</summary>
public sealed record SiblingDto(Guid AssessmentId, string Label, string Status, bool Current);

/// <summary>
/// An assessment as the phone edits it: only the fields that apply to it now. <see cref="PercentDamage"/> and
/// <see cref="DamageMessage"/> are FEMA's result as stored, for the result card and its gauge; the percentage is null
/// while data entry is incomplete, so the gauge never shows a 0% that was not worked out. <see cref="Result"/> is the
/// result as one line of text. <see cref="StatusValue"/> is the status's stored name and <see cref="StatusChoices"/>
/// the statuses the phone may move it to now (empty when it can't change the status).
/// </summary>
public sealed record AssessmentDto(Guid AssessmentId, Guid PropertyId, string Address, string StructureType, string Status, bool Locked,
	string LockedMessage, string Result, decimal? PercentDamage, string DamageMessage, int PhotoCount, IReadOnlyList<StepDto> Steps,
	string StatusValue, IReadOnlyList<OptionDto> StatusChoices, string StatusNote, bool DamageUndetermined, IReadOnlyList<ElementDto> Elements,
	IReadOnlyList<CostAdjustmentDto> CostAdjustments, IReadOnlyList<AdditionalAdjustmentDto> AdditionalAdjustments, TotalsDto Totals,
	IReadOnlyList<SiblingDto> Assessments, IReadOnlyList<IssueDto> Issues);

/// <summary>
/// One advisory rule check (FEMA's validation rules or the Mac's quality checks). <see cref="Key"/> is the phone field it is
/// about, or null when the phone shows no such field. <see cref="Severity"/> is "error" or "warning". Issues never block a
/// save, and they are not the refusal text the server sends when a value can't be stored.
/// </summary>
public sealed record IssueDto(string Key, string Severity, string Message);

/// <summary>A change sent by the phone: a field key and its new value as text (empty or null clears it).</summary>
public sealed record ChangeDto(string Key, string Value);

public sealed record ChangesRequest(IReadOnlyList<ChangeDto> Changes);

/// <summary>A new percent damaged (0 to 100) for one element, by its id.</summary>
public sealed record ElementChangeDto(int Id, decimal? Damaged);

public sealed record ElementsRequest(IReadOnlyList<ElementChangeDto> Elements);

/// <summary>A whole standard cost adjustment line: its lookup ID and new quantity and unit cost (null clears either).</summary>
public sealed record CostAdjustmentChangeDto(int Id, decimal? Quantity, decimal? UnitCost);

/// <summary>A whole additional adjustment line (1 to 7): its new description, quantity and unit cost (null clears any of them).</summary>
public sealed record AdditionalAdjustmentChangeDto(int Line, string Name, decimal? Quantity, decimal? UnitCost);

public sealed record CostsRequest(IReadOnlyList<CostAdjustmentChangeDto> Adjustments, IReadOnlyList<AdditionalAdjustmentChangeDto> Additional);

/// <summary>A new status, by its stored name (Draft or Reviewed from the phone).</summary>
public sealed record StatusRequest(string Status);

/// <summary>Starting an assessment: <see cref="Another"/> must be true when the structure already has one (a re-inspection).</summary>
public sealed record NewAssessmentRequest(bool Another);

/// <summary>A new structure: 1 residential or 2 non-residential, plus any first values (address, owner…).</summary>
public sealed record AddStructureRequest(int StructureType, IReadOnlyList<ChangeDto> Changes);

public sealed record PairRequest(string Token, string Pin, string Name);

/// <summary>What the phone form reads and how it checks and applies changes. No web code here, so it is easy to test.</summary>
public static class FieldApi
{
	public const int MaxResults = 50;
	public const int MaxTextLength = FieldInput.MaxTextLength;

	public static string KindName(FieldKind kind) => kind switch
	{
		FieldKind.MultilineText => "multiline",
		FieldKind.YesNo => "yesno",
		FieldKind.StructureType => "structureType",
		_ => kind.ToString().ToLowerInvariant(),
	};

	private static readonly ConditionalWeakTable<ReferenceData, LookupsDto> LookupsCache = new ConditionalWeakTable<ReferenceData, LookupsDto>();

	private static readonly IReadOnlyList<OptionDto> PhoneStatusOptions = new[]
	{
		new OptionDto(AssessmentStatus.Draft.ToString(), AssessmentStatuses.Label(AssessmentStatus.Draft)),
		new OptionDto(AssessmentStatus.Reviewed.ToString(), AssessmentStatuses.Label(AssessmentStatus.Reviewed)),
	};

	public static LookupsDto Lookups(ReferenceData reference) => LookupsCache.GetValue(reference, static r =>
	{
		// Choices for a blank residential assessment; counties depend on the state, so they come with each assessment.
		AssessmentFile template = AssessmentFile.CreateNew(new PropertyRecord { StructureTypeID = 1 });
		List<FieldDto> fields = FieldCatalog.All.Select(f => new FieldDto(f.Key, f.Label, f.Step, KindName(f.Kind), f.Unit, null,
			f.Kind == FieldKind.County ? Array.Empty<OptionDto>() : OptionsOf(f, template, r))).ToList();
		return new LookupsDto(FieldCatalog.Steps, fields);
	});

	private static IReadOnlyList<OptionDto> OptionsOf(FieldInfo f, AssessmentFile file, ReferenceData reference)
	{
		IReadOnlyList<(int Id, string Name)> opts = FieldCatalog.Options(f, file, reference);
		if (opts.Count == 0)
		{
			return Array.Empty<OptionDto>();
		}
		OptionDto[] result = new OptionDto[opts.Count];
		for (int i = 0; i < opts.Count; i++)
		{
			result[i] = new OptionDto(opts[i].Id.ToString(CultureInfo.InvariantCulture), opts[i].Name);
		}
		return result;
	}

	/// <summary>
	/// Structures whose address, city, ZIP, owner, parcel number or record ID contain every word of
	/// <paramref name="query"/> (any case). An empty query lists the most recently changed.
	/// A field worksheet's short code finds its structure, listed first.
	/// </summary>
	public static IReadOnlyList<StructureDto> Search(SdeStore store, string query)
	{
		string[] words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		List<StructureSummary> structures = store.ListStructures();
		List<StructureSummary> results = new List<StructureSummary>(Math.Min(MaxResults, structures.Count));
		// A field worksheet's code (typed, or read from its QR code) finds its structure first.
		AssignmentRecord coded = words.Length == 0 ? null : store.FindAssignmentByCode(query);
		Guid codedPropertyId = coded?.PropertyID ?? Guid.Empty;
		if (coded != null)
		{
			for (int i = 0; i < structures.Count; i++)
			{
				if (structures[i].PropertyID == codedPropertyId)
				{
					results.Add(structures[i]);
					break;
				}
			}
		}
		for (int i = 0; i < structures.Count && results.Count < MaxResults; i++)
		{
			StructureSummary s = structures[i];
			if (s.PropertyID == codedPropertyId)
			{
				continue;
			}
			if (MatchesAllWords(s, words))
			{
				results.Add(s);
			}
		}
		return Dtos(store, results);
	}

	private static bool MatchesAllWords(StructureSummary s, string[] words)
	{
		for (int i = 0; i < words.Length; i++)
		{
			string w = words[i];
			bool hit = (s.Address != null && s.Address.Contains(w, StringComparison.OrdinalIgnoreCase))
				|| (s.City != null && s.City.Contains(w, StringComparison.OrdinalIgnoreCase))
				|| (s.ZipCode != null && s.ZipCode.Contains(w, StringComparison.OrdinalIgnoreCase))
				|| (s.Owner != null && s.Owner.Contains(w, StringComparison.OrdinalIgnoreCase))
				|| (s.ParcelNumber != null && s.ParcelNumber.Contains(w, StringComparison.OrdinalIgnoreCase))
				|| (s.ExternalId != null && s.ExternalId.Contains(w, StringComparison.OrdinalIgnoreCase));
			if (!hit)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The structures as the phone shows them. Positions are read for just these (at most a search's 50, or one team's list),
	/// not with the whole list, so a database with thousands of structures lists as fast as before.
	/// </summary>
	private static List<StructureDto> Dtos(SdeStore store, IReadOnlyList<StructureSummary> structures)
	{
		Dictionary<Guid, PropertyRecord> positions = store.GetPropertyPositions(structures.Select(s => s.PropertyID));
		return structures.Select(s => Dto(s, positions.GetValueOrDefault(s.PropertyID))).ToList();
	}

	private static StructureDto Dto(StructureSummary s, PropertyRecord position) => new StructureDto(s.PropertyID, s.AssessmentID, Blank(s.Address, "(no address)"), s.City, s.Owner,
		s.ParcelNumber, s.ExternalId, TypeName(s.StructureTypeID), ResultText(s.PercentDamage, s.DamageMessage),
		position != null && Sde.Core.Geo.GeoMath.IsPosition(position.Latitude, position.Longitude) ? (double?)position.Latitude : null,
		position != null && Sde.Core.Geo.GeoMath.IsPosition(position.Latitude, position.Longitude) ? (double?)position.Longitude : null);

	/// <summary>The active field teams, by name.</summary>
	public static IReadOnlyList<TeamDto> Teams(SdeStore store) =>
		store.GetTeams().OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Select(t => new TeamDto(t.TeamID, t.Name, t.Color)).ToList();

	/// <summary>A team's structures in route order ("My assignments"); structures removed since are left out.</summary>
	public static IReadOnlyList<AssignmentDto> Assignments(SdeStore store, Guid teamId)
	{
		Dictionary<Guid, StructureSummary> structures = new();
		foreach (StructureSummary s in store.ListStructures())
		{
			structures.TryAdd(s.PropertyID, s);
		}
		List<AssignmentRecord> stops = store.GetAssignments(teamId).Where(a => structures.ContainsKey(a.PropertyID)).ToList();
		Dictionary<Guid, PropertyRecord> positions = store.GetPropertyPositions(stops.Select(a => a.PropertyID));
		return stops.Select(a => new AssignmentDto(a.AssignmentID, a.ShortCode, a.RouteOrder, a.Status,
			a.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Dto(structures[a.PropertyID], positions.GetValueOrDefault(a.PropertyID)))).ToList();
	}

	public static AssessmentDto Describe(SdeStore store, AssessmentFile file)
	{
		ReferenceData r = store.Reference;
		AssessmentStatusRecord status = store.GetStatus(file.Assessment.AssessmentID);
		List<StepDto> steps = new();
		foreach (IGrouping<int, FieldInfo> step in FieldCatalog.All.Where(f => f.AppliesTo(file)).GroupBy(f => f.Step).OrderBy(g => g.Key))
		{
			List<FieldDto> fields = step.Select(f => new FieldDto(f.Key, f.Label, f.Step, KindName(f.Kind), f.Unit,
				FieldCatalog.Canonical(FieldCatalog.GetValue(file, f)), OptionsOf(f, file, r))).ToList();
			steps.Add(new StepDto(step.Key, FieldCatalog.Steps[step.Key - 1], fields));
		}
		// The Damage step has no single fields, only the element rows; it is listed so the steps stay in the editor's order.
		if (file.ElementPercentages.Count > 0 && steps.All(st => st.Step != FieldCatalog.DamageStep))
		{
			steps.Add(new StepDto(FieldCatalog.DamageStep, FieldCatalog.Steps[FieldCatalog.DamageStep - 1], Array.Empty<FieldDto>()));
			steps.Sort((x, y) => x.Step.CompareTo(y.Step));
		}
		PropertyRecord p = file.Property;
		AssessmentRecord a = file.Assessment;
		string address = string.Join(" ", new[] { p.StreetNumber, p.StreetName, r.LookupName(p.StreetSuffixID) }.Where(x => !string.IsNullOrWhiteSpace(x)));
		string locked = LockedMessage(store, a.AssessmentID, status);
		List<ElementDto> elements = file.ElementPercentages.Select(e => new ElementDto(e.CalcID, e.ElementName ?? r.LookupName(e.CalcID), e.ElementPercentage,
			e.UserDamage, ParseMoney(e.DamageValues))).ToList();
		List<CostAdjustmentDto> costs = file.CostAdjustments.Select(c => new CostAdjustmentDto(c.CostAdjustmentLookupID, r.LookupName(c.CostAdjustmentLookupID),
			c.Units, c.Quantity, c.UnitCost, c.TotalCost)).ToList();
		List<AdditionalAdjustmentDto> extras = file.AdditionalAdjustments.Where(x => x.zOrder is >= 1 and <= AssessmentCalculator.AdditionalAdjustmentRows)
			.OrderBy(x => x.zOrder).Select(x => new AdditionalAdjustmentDto(x.zOrder.Value, x.AdjustmentName, x.Quantity, x.UnitCost, x.TotalCost)).ToList();
		TotalsDto totals = new TotalsDto(a.TotalAdjustments, a.TotalReplacementCost, a.ComputedActualCashValue, a.ComputedDamages);
		IReadOnlyList<OptionDto> choices = locked == null && PhoneStatuses.Contains(status.Value)
			? PhoneStatusOptions
			: Array.Empty<OptionDto>();
		string note = locked != null ? null
			: choices.Count == 0 ? $"This assessment is {AssessmentStatuses.Label(status.Value)}. Its status is changed on the Mac."
			: "Set Reviewed when someone has checked it. Final is set on the Mac.";
		return new AssessmentDto(a.AssessmentID, p.PropertyID, Blank(address, "(no address)"), TypeName(p.StructureTypeID),
			AssessmentStatuses.Label(status.Value), locked != null, locked, ResultText(a.PercentDamage, a.DamageMessage),
			GaugePercent(a), a.DamageMessage ?? "", file.Attachments.Count, steps, status.Value.ToString(), choices, note, a.PhysicalDamage,
			elements, costs, extras, totals, Siblings(store, p.PropertyID, a.AssessmentID, status), Issues(store, file));
	}

	private static readonly ConditionalWeakTable<ReferenceData, AssessmentValidator> Validators = new ConditionalWeakTable<ReferenceData, AssessmentValidator>();

	/// <summary>
	/// The rule checks on the file as it is now, as the Mac runs them: FEMA's validation rules (<see cref="AssessmentValidator"/>,
	/// with the "Lat/Long Validation" preference) and the quality checks that look at one assessment, with the database's
	/// thresholds and the findings someone set aside left out. Required rules and quality errors are "error"; recommended
	/// rules and quality warnings are "warning". FEMA's suggested (owner and mailing) rules and quality notes are left out,
	/// as the Mac keeps them out of its To Check list. The checks that compare structures (same parcel, address, location,
	/// unusual value or flood elevation) need the whole database, so they are not run here. A field the phone doesn't show
	/// for this structure has a null key. Identical messages on one field are listed once (FEMA has two rules for Base cost).
	/// </summary>
	private static IReadOnlyList<IssueDto> Issues(SdeStore store, AssessmentFile file)
	{
		List<IssueDto> list = new List<IssueDto>();
		AssessmentValidator validator = Validators.GetValue(store.Reference, static r => new AssessmentValidator(r));
		foreach (ValidationIssue i in validator.Validate(file, store.GetPreferences().LatLong))
		{
			if (i.Severity != IssueSeverity.Suggested)
			{
				AddIssue(list, file, i.Model == "Property" ? FieldModel.Property : FieldModel.Assessment, i.ControlName,
					i.Severity == IssueSeverity.Required ? "error" : "warning", i.Message);
			}
		}
		MethodsSettings methods = store.GetMethods();
		QaInput input = new QaInput
		{
			Assessments = new[] { file }, Reference = store.Reference, Options = methods.Qa, SubstantialPercent = methods.SubstantialPercent,
			Dismissals = store.GetQaDismissals(),
		};
		foreach (QaFinding f in QaRules.Check(input))
		{
			if (!f.IsDismissed && f.Severity != QaSeverity.Info && f.ObjectId == file.Assessment.AssessmentID && QaRules.Rule(f.RuleId) is { Pairwise: false })
			{
				FieldInfo field = FieldCatalog.Get(f.FieldKey);
				AddIssue(list, file, field?.Model ?? FieldModel.Assessment, field?.Member, f.Severity == QaSeverity.Error ? "error" : "warning", f.Message);
			}
		}
		return list;
	}

	private static void AddIssue(List<IssueDto> list, AssessmentFile file, FieldModel model, string member, string severity, string message)
	{
		FieldInfo field = FieldCatalog.Find(model, member);
		string key = field != null && field.AppliesTo(file) ? field.Key : null;
		string text = message?.Trim();
		if (!string.IsNullOrEmpty(text) && !list.Any(x => x.Key == key && x.Message == text))
		{
			list.Add(new IssueDto(key, severity, text));
		}
	}

	/// <summary>
	/// The statuses the phone can set: Draft and Reviewed. The Mac has no separate inspector and reviewer roles, so these
	/// are the two statuses before a determination; Final and Letter sent lock an assessment and stay a decision made on
	/// the Mac, and Appeal goes with the appeal record kept on the Mac. The phone can move an assessment only between these two.
	/// </summary>
	public static readonly IReadOnlyList<AssessmentStatus> PhoneStatuses = new[] { AssessmentStatus.Draft, AssessmentStatus.Reviewed };

	/// <summary>
	/// The status the phone asked for, checked: it must be one of <see cref="PhoneStatuses"/>, by its exact stored name.
	/// Throws <see cref="FieldInputException"/> otherwise.
	/// </summary>
	public static AssessmentStatus ParsePhoneStatus(string text)
	{
		foreach (AssessmentStatus s in PhoneStatuses)
		{
			if (string.Equals(text, s.ToString(), StringComparison.Ordinal))
			{
				return s;
			}
		}
		throw new FieldInputException("The phone can set Draft or Reviewed. Final and other statuses are set on the Mac.");
	}

	/// <summary>Every active assessment of the structure, newest inspection first, labelled as the Mac's switcher labels them.</summary>
	private static IReadOnlyList<SiblingDto> Siblings(SdeStore store, Guid propertyId, Guid current, AssessmentStatusRecord currentStatus)
	{
		List<AssessmentRecord> assessments = store.GetAssessmentsForProperty(propertyId);
		List<SiblingDto> list = new List<SiblingDto>(assessments.Count);
		foreach (AssessmentRecord a in assessments)
		{
			string label = (a.DateofInspection?.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) ?? "No date")
				+ (GaugePercent(a) is decimal pd ? ", " + pd.ToString("0.0", CultureInfo.InvariantCulture) + "%" : ", not worked out yet");
			AssessmentStatus statusValue = a.AssessmentID == current ? currentStatus.Value : store.GetStatus(a.AssessmentID).Value;
			list.Add(new SiblingDto(a.AssessmentID, label, AssessmentStatuses.Label(statusValue), a.AssessmentID == current));
		}
		return list;
	}

	/// <summary>The longest additional adjustment description the phone accepts.</summary>
	public const int MaxAdjustmentNameLength = 255;

	/// <summary>
	/// Sets the percent damaged of the elements the phone sent, as the editor's Damage step does: each id must be an
	/// element this structure shows (residential, manufactured or non-residential, from <see cref="AssessmentCalculator.VisibleElements"/>),
	/// each value from 0 to 100, kept to 2 decimals like the editor. Then FEMA's engine recalculates. Throws
	/// <see cref="FieldInputException"/> for the first problem.
	/// </summary>
	public static void ApplyElements(AssessmentFile file, IReadOnlyList<ElementChangeDto> changes, AssessmentCalculator calculator)
	{
		calculator.NormalizeRows(file);
		foreach (ElementChangeDto change in changes ?? Array.Empty<ElementChangeDto>())
		{
			ElementPercentageRecord row = file.ElementPercentages.FirstOrDefault(e => e.CalcID == change?.Id)
				?? throw new FieldInputException("That element doesn't apply to this structure. Reload the page and try again.");
			if (change.Damaged is not decimal d || d < 0m || d > 100m)
			{
				throw new FieldInputException($"{row.ElementName}: type a percentage from 0 to 100.");
			}
			row.UserDamage = Math.Round(d, 2, MidpointRounding.AwayFromZero);
		}
		calculator.Recalculate(file);
	}

	/// <summary>
	/// Sets the cost adjustment lines the phone sent, each line whole, as the editor's Cost step does. A standard line's
	/// id must be one of the adjustments offered for this structure, its quantity 0 or more; an additional line is 1 to 7,
	/// with a description of at most <see cref="MaxAdjustmentNameLength"/> characters. Numbers stay within
	/// <see cref="FieldInput.MaxMagnitude"/>. Then FEMA's engine recalculates. Throws <see cref="FieldInputException"/>
	/// for the first problem.
	/// </summary>
	public static void ApplyCosts(AssessmentFile file, CostsRequest request, AssessmentCalculator calculator, ReferenceData reference)
	{
		calculator.NormalizeRows(file);
		foreach (CostAdjustmentChangeDto change in request?.Adjustments ?? Array.Empty<CostAdjustmentChangeDto>())
		{
			CostAdjustmentResultRecord row = file.CostAdjustments.FirstOrDefault(c => c.CostAdjustmentLookupID == change?.Id)
				?? throw new FieldInputException("That cost adjustment doesn't apply to this structure. Reload the page and try again.");
			string name = reference.LookupName(row.CostAdjustmentLookupID);
			row.Quantity = Checked(change.Quantity, name + " quantity", 0m);
			row.UnitCost = Checked(change.UnitCost, name + " unit cost", -FieldInput.MaxMagnitude);
		}
		foreach (AdditionalAdjustmentChangeDto change in request?.Additional ?? Array.Empty<AdditionalAdjustmentChangeDto>())
		{
			AdditionalAdjustmentRecord row = file.AdditionalAdjustments.FirstOrDefault(x => change != null && x.zOrder == change.Line)
				?? throw new FieldInputException($"Additional adjustments are lines 1 to {AssessmentCalculator.AdditionalAdjustmentRows}.");
			string label = "Additional adjustment " + change.Line.ToString(CultureInfo.InvariantCulture);
			string text = change.Name?.Trim();
			if (text != null && text.Length > MaxAdjustmentNameLength)
			{
				throw new FieldInputException($"{label}: the description is too long (at most {MaxAdjustmentNameLength} characters).");
			}
			if (text != null && text.Any(char.IsControl))
			{
				throw new FieldInputException($"{label}: the description can't contain line breaks or other control characters.");
			}
			row.AdjustmentName = string.IsNullOrWhiteSpace(text) ? null : text;
			row.Quantity = Checked(change.Quantity, label + " quantity", -FieldInput.MaxMagnitude);
			row.UnitCost = Checked(change.UnitCost, label + " unit cost", -FieldInput.MaxMagnitude);
		}
		calculator.Recalculate(file);
	}

	private static decimal? Checked(decimal? value, string label, decimal minimum)
	{
		if (value is decimal d && (d < minimum || d > FieldInput.MaxMagnitude))
		{
			string from = minimum.ToString("#,0.##", CultureInfo.InvariantCulture);
			string to = FieldInput.MaxMagnitude.ToString("#,0", CultureInfo.InvariantCulture);
			throw new FieldInputException($"{char.ToUpperInvariant(label[0])}{label[1..]}: type a number from {from} to {to}.");
		}
		return value;
	}

	private static decimal ParseMoney(string s) =>
		decimal.TryParse(s?.Replace("$", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d) ? d : 0m;

	/// <summary>
	/// Why the phone can't change an assessment (Final or Letter sent, or checked out to another Mac in a work
	/// package), or null when it can.
	/// </summary>
	public static string LockedMessage(SdeStore store, Guid assessmentId) => LockedMessage(store, assessmentId, store.GetStatus(assessmentId));

	private static string LockedMessage(SdeStore store, Guid assessmentId, AssessmentStatusRecord status)
	{
		if (status.IsLocked)
		{
			return $"This assessment is {AssessmentStatuses.Label(status.Value)}, so it can't be changed here. It can be reopened on the Mac.";
		}
		CheckOutRecord checkOut = store.GetCheckOut(assessmentId);
		return checkOut == null ? null
			: $"This assessment is checked out to {(string.IsNullOrWhiteSpace(checkOut.CheckedOutTo) ? "another Mac" : checkOut.CheckedOutTo)} in a work package, so it can't be changed here.";
	}

	/// <summary>
	/// Applies the phone's changes in order through <see cref="FieldInput.Apply"/>: each key must be a known field that
	/// applies to the assessment at that point, each value must suit the field, and dependent fields reset as they do in
	/// the editor. Throws <see cref="FieldInputException"/> with a plain-English message for the first problem.
	/// </summary>
	public static void Apply(AssessmentFile file, IEnumerable<ChangeDto> changes, ReferenceData reference, AssessmentCalculator calculator) =>
		FieldInput.Apply(file, (changes ?? Array.Empty<ChangeDto>()).Select(c => new FieldInputChange(c?.Key, c?.Value)), reference, calculator,
			"The phone sent a field SDE doesn't know. Reload the page and try again.");

	/// <summary>A new structure and assessment (not saved), set up as the Mac's "New structure" does, with the phone's first values.</summary>
	public static AssessmentFile NewStructure(SdeStore store, AddStructureRequest request)
	{
		if (request == null || request.StructureType is not (1 or 2))
		{
			throw new FieldInputException("Choose residential or non-residential.");
		}
		bool useDefaults = store.GetPreferences()?.UseDefaults == true;
		DefaultValuesRecord defaults = useDefaults ? store.GetDefaults() : null;
		PropertyRecord p = new PropertyRecord { StructureTypeID = request.StructureType };
		if (defaults != null)
		{
			DefaultValues.ApplyToProperty(defaults, p);
		}
		AssessmentFile file = AssessmentFile.CreateNew(p, defaults);
		Apply(file, request.Changes, store.Reference, store.Calculator);
		store.Calculator.Recalculate(file);
		return file;
	}

	/// <summary>
	/// A new assessment (not saved) for a structure, as the Mac's "New assessment for this structure" starts one: the
	/// structure's fields as they are, the assessment's own fields blank (with the default values when they are turned on).
	/// </summary>
	public static AssessmentFile NewAssessment(SdeStore store, Guid propertyId)
	{
		PropertyRecord p = store.GetProperty(propertyId);
		if (p == null || !p.Active)
		{
			return null;
		}
		bool useDefaults = store.GetPreferences()?.UseDefaults == true;
		AssessmentFile file = AssessmentFile.CreateNew(p, useDefaults ? store.GetDefaults() : null);
		store.Calculator.Recalculate(file);
		return file;
	}

	private static string TypeName(int? structureType) => structureType switch
	{
		1 => "Residential",
		2 => "Non-residential",
		_ => "",
	};

	private static string ResultText(decimal? percent, string message) =>
		percent is decimal pd ? pd.ToString("0.0", CultureInfo.InvariantCulture) + "%" + (string.IsNullOrWhiteSpace(message) ? "" : ", " + message) : (message ?? "");

	/// <summary>The percentage the phone's gauge shows: none while FEMA's calculator says data entry is incomplete.</summary>
	private static decimal? GaugePercent(AssessmentRecord a) =>
		string.Equals(a.DamageMessage, "Data Entry Incomplete", StringComparison.OrdinalIgnoreCase) ? null : a.PercentDamage;

	private static string Blank(string s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s.Trim();
}
