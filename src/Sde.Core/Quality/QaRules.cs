using System.Globalization;
using Sde.Core.Addresses;
using Sde.Core.Assessments;
using Sde.Core.Geo;
using Sde.Core.Records;

namespace Sde.Core.Quality;

/// <summary>
/// The quality checks: likely mistakes and gaps in a set of assessments, each with a plain-English message and the
/// field to look at. Pure functions over a <see cref="QaInput"/>, so the Review page, the check before an SDE export
/// and the AI assistant's qa_check tool all find the same things. Nothing here changes an assessment.
/// </summary>
public static class QaRules
{
	/// <summary>Every check, in the order findings are listed.</summary>
	public static readonly IReadOnlyList<QaRuleInfo> Catalog = new[]
	{
		new QaRuleInfo(QaRuleIds.UnacceptedSuggestions, "Suggestions not accepted", QaSeverity.Error, false,
			"Damage percentages filled in from the depth table that nobody has accepted. They block making the assessment Final."),
		new QaRuleInfo(QaRuleIds.InspectedBeforeDamage, "Inspected before the damage", QaSeverity.Error, true,
			"The inspection date is before the date the damage occurred."),
		new QaRuleInfo(QaRuleIds.AdjustedTaxNoFactor, "Tax value with no factor", QaSeverity.Error, true,
			"The building value is the adjusted tax value, but the factor adjustment is blank. The calculation then counts it as 0, so the building value is $0."),
		new QaRuleInfo(QaRuleIds.RepairAboveReplacement, "Repairs cost more than replacing", QaSeverity.Warning, true,
			"The cost of repairs is more than the total replacement cost."),
		new QaRuleInfo(QaRuleIds.OldCostData, "Cost data out of date", QaSeverity.Warning, true,
			"The cost data date is more than 3 years (by default) before the date the damage occurred."),
		new QaRuleInfo(QaRuleIds.PhotoBeforeDamage, "Photo taken before the damage", QaSeverity.Warning, true,
			"A photo's own date is before the date the damage occurred."),
		new QaRuleInfo(QaRuleIds.DuplicateParcel, "Same parcel number", QaSeverity.Warning, true,
			"Two or more structures have the same parcel number.") { Pairwise = true },
		new QaRuleInfo(QaRuleIds.DuplicateAddress, "Same address", QaSeverity.Warning, true,
			"Two or more structures have the same address, written the same way or not (case, spacing and street suffix are ignored).") { Pairwise = true },
		new QaRuleInfo(QaRuleIds.DuplicateLocation, "Same location", QaSeverity.Warning, true,
			"Two or more structures are within a few meters of each other (5 m by default).") { Pairwise = true },
		new QaRuleInfo(QaRuleIds.MissingCoordinates, "No location", QaSeverity.Warning, true,
			"The structure has no latitude and longitude, so it isn't on the map."),
		new QaRuleInfo(QaRuleIds.MissingPhotos, "No photos", QaSeverity.Warning, true,
			"The assessment has no photos."),
		new QaRuleInfo(QaRuleIds.DuplicatePhoto, "Same photo twice", QaSeverity.Warning, true,
			"The same photo file is attached more than once, to this assessment or to another structure's (often a photo attached to the wrong structure)."),
		new QaRuleInfo(QaRuleIds.PhotoFarFromStructure, "Photo taken far from the structure", QaSeverity.Warning, true,
			"A photo's GPS position is more than 200 m (by default) from the structure, so it may belong to another structure. Photos with no stored position aren't checked."),
		new QaRuleInfo(QaRuleIds.MissingDamageDate, "No damage date", QaSeverity.Warning, true,
			"The date the damage occurred is blank."),
		new QaRuleInfo(QaRuleIds.UnlikelyYearBuilt, "Unlikely year built", QaSeverity.Warning, true,
			"The year built is before 1600, or after the year of the damage (or this year, with no damage date)."),
		new QaRuleInfo(QaRuleIds.ValuePerSqFt, "Unusual value per sq ft", QaSeverity.Warning, true,
			"The building value per square foot is far from the other assessments' (by default, more than 3 median absolute deviations from the median)."),
		new QaRuleInfo(QaRuleIds.SquareFootageUnusual, "Unusual square footage", QaSeverity.Warning, true,
			"The structure's square footage is far from the other assessments' of the same event and structure type (by default, more than 3 median absolute deviations from the median)."),
		new QaRuleInfo(QaRuleIds.DepthVsNeighbours, "Flood elevation unlike neighbors'", QaSeverity.Warning, true,
			"The flood elevation is far from the median of nearby assessments'."),
		new QaRuleInfo(QaRuleIds.DepthVsHighWaterMarks, "Flood elevation unlike high-water marks", QaSeverity.Warning, true,
			"The flood elevation is far from what nearby high-water marks suggest."),
		new QaRuleInfo(QaRuleIds.ZoneDiffersFromNfhl, "Zone differs from the flood map", QaSeverity.Warning, true,
			"The FIRM zone isn't the zone FEMA's flood map (NFHL) shows at the structure."),
		new QaRuleInfo(QaRuleIds.SeveralDamageDates, "Several damage dates", QaSeverity.Warning, true,
			"The assessments in one event have more than one damage date."),
		new QaRuleInfo(QaRuleIds.NearThreshold, "Close to the threshold", QaSeverity.Info, true,
			"The percent damaged is close to the substantial-damage threshold (by default, within 5 points of it), so check it twice."),
		new QaRuleInfo(QaRuleIds.RoundedToThreshold, "Rounded up to the threshold", QaSeverity.Info, true,
			"The percent damaged shows as the substantial threshold (50.0) only because it was rounded, and FEMA's message says not substantially damaged."),
		new QaRuleInfo(QaRuleIds.SameElementPercent, "Every element the same percent", QaSeverity.Info, true,
			"Every element has the same percent damaged (not 0), which often means one value was copied to all of them."),
		new QaRuleInfo(QaRuleIds.MissingMailingAddress, "No mailing address", QaSeverity.Info, true,
			"The structure has no mailing address, so letters go to the structure's own address."),
		new QaRuleInfo(QaRuleIds.MissingOwner, "No owner name", QaSeverity.Info, true,
			"The structure has no owner's name and no mailing name, so letters can't be addressed to anyone."),
	};

	private static readonly Dictionary<string, QaRuleInfo> ById = Catalog.ToDictionary(r => r.Id, StringComparer.Ordinal);
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	/// <summary>A check by its ID, or null.</summary>
	public static QaRuleInfo Rule(string id) => id != null && ById.TryGetValue(id, out QaRuleInfo r) ? r : null;

	/// <summary>
	/// Runs every check that its inputs allow and returns the findings in <see cref="Catalog"/> order (within a check,
	/// in the order of the assessments given). Findings that were set aside come back with their dismissal attached.
	/// </summary>
	public static List<QaFinding> Check(QaInput input)
	{
		if (input?.Reference == null)
		{
			throw new ArgumentException("The quality checks need the reference data.", nameof(input));
		}
		return Check(new Context(input));
	}

	private static List<QaFinding> Check(Context ctx)
	{
		List<QaFinding> found = new List<QaFinding>();
		found.AddRange(UnacceptedSuggestions(ctx));
		found.AddRange(InspectedBeforeDamage(ctx));
		found.AddRange(AdjustedTaxNoFactor(ctx));
		found.AddRange(RepairAboveReplacement(ctx));
		found.AddRange(OldCostData(ctx));
		found.AddRange(PhotoBeforeDamage(ctx));
		found.AddRange(DuplicateParcels(ctx));
		found.AddRange(DuplicateAddresses(ctx));
		found.AddRange(DuplicateLocations(ctx));
		found.AddRange(MissingCoordinates(ctx));
		found.AddRange(MissingPhotos(ctx));
		found.AddRange(DuplicatePhotos(ctx));
		found.AddRange(PhotoFarFromStructure(ctx));
		found.AddRange(MissingDamageDates(ctx));
		found.AddRange(UnlikelyYearsBuilt(ctx));
		found.AddRange(ValuePerSqFt(ctx));
		found.AddRange(SquareFootageUnusual(ctx));
		found.AddRange(DepthVsNeighbours(ctx));
		found.AddRange(DepthVsHighWaterMarks(ctx));
		found.AddRange(ZoneDiffersFromNfhl(ctx));
		found.AddRange(SeveralDamageDates(ctx));
		found.AddRange(NearThreshold(ctx));
		found.AddRange(RoundedToThreshold(ctx));
		found.AddRange(SameElementPercent(ctx));
		found.AddRange(MissingMailingAddresses(ctx));
		found.AddRange(MissingOwners(ctx));
		return ApplyDismissals(found, ctx.Input.Dismissals);
	}

	/// <summary>
	/// <see cref="Check"/>, plus the checks that could not run because the data they compare with is not already
	/// available: the flood map zone check without a stored lookup, the high-water mark check without marks. Nothing here
	/// goes online. An unavailable check is listed, never skipped silently.
	/// </summary>
	public static QaResult CheckWithStatus(QaInput input)
	{
		if (input?.Reference == null)
		{
			throw new ArgumentException("The quality checks need the reference data.", nameof(input));
		}
		Context ctx = new Context(input);
		return new QaResult(Check(ctx), NotChecked(ctx));
	}

	/// <summary>The checks that cannot run, or cannot run for every structure, with the data they are missing.</summary>
	public static List<QaNotChecked> NotChecked(QaInput input)
	{
		if (input?.Reference == null)
		{
			throw new ArgumentException("The quality checks need the reference data.", nameof(input));
		}
		return NotChecked(new Context(input));
	}

	private static List<QaNotChecked> NotChecked(Context ctx)
	{
		QaInput input = ctx.Input;
		List<QaNotChecked> list = new List<QaNotChecked>();
		if (ctx.Structures.Count > 0)
		{
			QaRuleInfo zone = Rule(QaRuleIds.ZoneDiffersFromNfhl);
			int total = ctx.Structures.Count;
			HashSet<Guid> stale = input.StaleFloodLookups == null ? new HashSet<Guid>() : new HashSet<Guid>(input.StaleFloodLookups);
			List<PropertyRecord> missing = ctx.Structures.Where(p => input.NfhlZones == null || !input.NfhlZones.ContainsKey(p.PropertyID)).ToList();
			int moved = missing.Count(p => stale.Contains(p.PropertyID));
			int none = missing.Count - moved;
			if (none == total)
			{
				list.Add(new QaNotChecked(zone.Id, zone.Title, QaNotCheckedReason.NoStoredFloodLookup, "Not checked: no stored flood lookup.", CanCheckOnline: true));
			}
			else if (none > 0)
			{
				list.Add(new QaNotChecked(zone.Id, zone.Title, QaNotCheckedReason.NoStoredFloodLookup,
					$"Not checked for {none} of {total} structures: no stored flood lookup.", CanCheckOnline: true, none));
			}
			if (moved == total)
			{
				string what = total == 1 ? "the structure has moved since its flood lookup" : "the structures have moved since their flood lookups";
				list.Add(new QaNotChecked(zone.Id, zone.Title, QaNotCheckedReason.StaleFloodLookup, $"Not checked: {what}.", CanCheckOnline: true));
			}
			else if (moved > 0)
			{
				list.Add(new QaNotChecked(zone.Id, zone.Title, QaNotCheckedReason.StaleFloodLookup,
					$"Not checked for {moved} of {total} structures: moved since the flood lookup.", CanCheckOnline: true, moved));
			}
		}
		if (ctx.Files.Count > 0)
		{
			QaRuleInfo marks = Rule(QaRuleIds.DepthVsHighWaterMarks);
			HashSet<Guid> without = input.AssessmentsWithoutMarks == null ? new HashSet<Guid>() : new HashSet<Guid>(input.AssessmentsWithoutMarks);
			int none = input.HighWaterMarkEstimates == null ? ctx.Files.Count : ctx.Files.Count(f => without.Contains(f.Assessment.AssessmentID));
			if (none == ctx.Files.Count)
			{
				list.Add(new QaNotChecked(marks.Id, marks.Title, QaNotCheckedReason.NoHighWaterMarks, "Not checked: no high-water marks stored.", CanCheckOnline: true));
			}
			else if (none > 0)
			{
				list.Add(new QaNotChecked(marks.Id, marks.Title, QaNotCheckedReason.NoHighWaterMarks,
					$"Not checked for {none} of {ctx.Files.Count} assessments: no high-water marks stored for their event.", CanCheckOnline: true, none));
			}
		}
		if (input.PhotoDetails != null)
		{
			int photos = 0;
			int noPosition = 0;
			foreach (AttachmentRecord a in ctx.Files.SelectMany(f => f.Attachments ?? new List<AttachmentRecord>()).Where(a => a.Active))
			{
				photos++;
				if (!input.PhotoDetails.TryGetValue(a.AttachmentID, out PhotoPlace place) || place.Latitude == null || place.Longitude == null)
				{
					noPosition++;
				}
			}
			if (noPosition > 0)
			{
				QaRuleInfo rule = Rule(QaRuleIds.PhotoFarFromStructure);
				list.Add(new QaNotChecked(rule.Id, rule.Title, QaNotCheckedReason.NoPhotoPosition,
					noPosition == photos ? "Not checked: no photo has a stored GPS position." : $"Not checked for {noPosition} of {photos} photos: no stored GPS position.",
					CanCheckOnline: false, noPosition == photos ? 0 : noPosition));
			}
		}
		return list;
	}

	/// <summary>
	/// The findings with any matching dismissal attached. A dismissal matches its rule, object and detail exactly; for a
	/// check that compares structures it also matches the same group seen from another of its structures. Dismissals of
	/// checks that can't be set aside are ignored.
	/// </summary>
	public static List<QaFinding> ApplyDismissals(IEnumerable<QaFinding> findings, IEnumerable<QaDismissalRecord> dismissals)
	{
		List<QaDismissalRecord> list = dismissals?.Where(d => d != null).ToList() ?? new List<QaDismissalRecord>();
		if (list.Count == 0)
		{
			return findings.ToList();
		}
		Dictionary<(string RuleId, Guid ObjectId, string Detail), QaDismissalRecord> exact = new Dictionary<(string, Guid, string), QaDismissalRecord>(list.Count);
		Dictionary<(string RuleId, string Group), QaDismissalRecord> byGroup = null;
		foreach (QaDismissalRecord d in list)
		{
			string detail = d.Detail ?? "";
			exact.TryAdd((d.RuleId, d.ObjectID, detail), d);
			QaRuleInfo rule = Rule(d.RuleId);
			if (rule != null && rule.Pairwise)
			{
				string group = CanonicalGroup(d.ObjectID, detail);
				if (group != null)
				{
					byGroup ??= new Dictionary<(string, string), QaDismissalRecord>();
					byGroup.TryAdd((d.RuleId, group), d);
				}
			}
		}
		List<QaFinding> result = new List<QaFinding>();
		foreach (QaFinding f in findings)
		{
			QaRuleInfo rule = Rule(f.RuleId);
			if (rule == null || !rule.CanDismiss)
			{
				result.Add(f);
				continue;
			}
			if (!exact.TryGetValue((f.RuleId, f.ObjectId, f.Detail), out QaDismissalRecord match) && rule.Pairwise && byGroup != null)
			{
				string group = CanonicalGroup(f.ObjectId, f.Detail);
				if (group != null)
				{
					byGroup.TryGetValue((f.RuleId, group), out match);
				}
			}
			result.Add(match == null ? f : f with { Dismissal = match });
		}
		return result;
	}

	/// <summary>A structure's address for messages, e.g. "123 River Road"; "a structure with no address" when it has none.</summary>
	public static string Address(PropertyRecord p, ReferenceData reference)
	{
		string text = string.Join(" ", new[] { p?.StreetNumber, p?.StreetName, reference?.LookupName(p?.StreetSuffixID) }
			.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));
		return text.Length == 0 ? "a structure with no address" : text;
	}

	// ───────────────────────── Assessment checks ─────────────────────────

	private static IEnumerable<QaFinding> UnacceptedSuggestions(Context ctx)
	{
		if (ctx.Input.SuggestionCounts == null)
		{
			yield break;
		}
		foreach (AssessmentFile f in ctx.Files)
		{
			if (ctx.Input.SuggestionCounts.TryGetValue(f.Assessment.AssessmentID, out int n) && n > 0)
			{
				string what = n == 1 ? "1 damage percentage came" : n.ToString(CultureInfo.InvariantCulture) + " damage percentages came";
				yield return ForAssessment(QaRuleIds.UnacceptedSuggestions, f, "",
					$"{what} from the depth table and {(n == 1 ? "hasn't" : "haven't")} been accepted. Accept or change {(n == 1 ? "it" : "them")} before making this assessment Final.");
			}
		}
	}

	private static IEnumerable<QaFinding> InspectedBeforeDamage(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			AssessmentRecord a = f.Assessment;
			if (a.DateofInspection is DateTime inspected && a.DateDamageOccurred is DateTime damaged && inspected.Date < damaged.Date)
			{
				yield return ForAssessment(QaRuleIds.InspectedBeforeDamage, f, Iso(inspected) + "|" + Iso(damaged),
					$"Inspected on {Day(inspected)}, before the damage on {Day(damaged)}.", nameof(AssessmentRecord.DateofInspection));
			}
		}
	}

	private static IEnumerable<QaFinding> MissingPhotos(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			if (f.Attachments == null || !f.Attachments.Any(x => x.Active))
			{
				yield return ForAssessment(QaRuleIds.MissingPhotos, f, "", "There are no photos.");
			}
		}
	}

	/// <summary>
	/// Photos whose file content is identical. Each assessment holding one gets a finding naming where else it is
	/// attached. The detail is the photo's hash, so setting a finding aside only covers that photo.
	/// </summary>
	private static IEnumerable<QaFinding> DuplicatePhotos(Context ctx)
	{
		if (ctx.Input.PhotoHashes == null)
		{
			yield break;
		}
		List<(AssessmentFile File, AttachmentRecord Photo, string Hash)> photos = new();
		foreach (AssessmentFile f in ctx.Files)
		{
			foreach (AttachmentRecord a in f.Attachments ?? new List<AttachmentRecord>())
			{
				if (a.Active && ctx.Input.PhotoHashes.TryGetValue(a.AttachmentID, out string hash) && hash != null)
				{
					photos.Add((f, a, hash));
				}
			}
		}
		// Rows sharing one stored file are the same photo, not a copy of it.
		foreach (var group in photos.GroupBy(x => x.Hash).Where(g => g.Select(x => x.Photo.FileName).Distinct().Count() > 1))
		{
			foreach (var mine in group.GroupBy(x => x.File.Assessment.AssessmentID))
			{
				AssessmentFile f = mine.First().File;
				List<string> where = new List<string>();
				if (mine.Count() > 1)
				{
					where.Add("this assessment again");
				}
				where.AddRange(group.Where(x => x.File.Assessment.AssessmentID != f.Assessment.AssessmentID)
					.Select(x => x.File).DistinctBy(x => x.Assessment.AssessmentID)
					.Select(x => x.Property.PropertyID == f.Property.PropertyID ? "another assessment of this structure" : Address(x.Property, ctx.Input.Reference)));
				yield return ForAssessment(QaRuleIds.DuplicatePhoto, f, group.Key,
					$"The photo {Path.GetFileName(mine.First().Photo.FileName)} is also attached to {string.Join(", ", where)}.");
			}
		}
	}

	/// <summary>
	/// A photo whose stored GPS position is farther than <see cref="QaOptions.PhotoDistanceMeters"/> from its structure.
	/// Photos with no stored position are left out here and counted by <see cref="NotChecked(QaInput)"/>.
	/// </summary>
	private static IEnumerable<QaFinding> PhotoFarFromStructure(Context ctx)
	{
		if (ctx.Input.PhotoDetails == null)
		{
			yield break;
		}
		foreach (AssessmentFile f in ctx.Files)
		{
			if (!GeoMath.IsPosition(f.Property.Latitude, f.Property.Longitude))
			{
				continue;
			}
			foreach (AttachmentRecord a in f.Attachments ?? new List<AttachmentRecord>())
			{
				if (a.Active && ctx.Input.PhotoDetails.TryGetValue(a.AttachmentID, out PhotoPlace place) && place.Latitude is double lat && place.Longitude is double lon)
				{
					double meters = GeoMath.Meters((double)f.Property.Latitude.Value, (double)f.Property.Longitude.Value, lat, lon);
					if (meters > ctx.Options.PhotoDistanceMeters)
					{
						string name = Path.GetFileName(a.FileName);
						yield return ForAssessment(QaRuleIds.PhotoFarFromStructure, f, name,
							$"The photo {name} was taken {Meters(meters)} from the structure (the limit is {Meters(ctx.Options.PhotoDistanceMeters)}). Is it attached to the right structure?");
					}
				}
			}
		}
	}

	private static IEnumerable<QaFinding> MissingDamageDates(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			if (f.Assessment.DateDamageOccurred == null)
			{
				yield return ForAssessment(QaRuleIds.MissingDamageDate, f, "", "The date the damage occurred is blank.", nameof(AssessmentRecord.DateDamageOccurred));
			}
		}
	}

	private static IEnumerable<QaFinding> NearThreshold(Context ctx)
	{
		QaOptions o = ctx.Options;
		foreach (AssessmentFile f in ctx.Files)
		{
			AssessmentRecord a = f.Assessment;
			bool determined = a.DamageMessage is Determinations.SubstantialMessage or Determinations.NotSubstantialMessage;
			decimal threshold = ctx.Input.SubstantialPercent;
			if (determined && a.PercentDamage is decimal pct && Math.Abs(pct - threshold) <= o.NearThresholdMargin)
			{
				yield return ForAssessment(QaRuleIds.NearThreshold, f, FieldCatalog.Canonical(pct),
					$"{Percent(pct)} damaged is close to the {Percent(threshold)} threshold. Check it twice.");
			}
		}
	}

	/// <summary>Adjusted tax value is tax value times the factor, and a blank factor counts as 0, so the building value is $0.</summary>
	private static IEnumerable<QaFinding> AdjustedTaxNoFactor(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			if (f.Assessment.ValueOfBuildingID == LookupIds.ValueAdjustedTax && f.Assessment.FactorAdjustment == null)
			{
				yield return ForAssessment(QaRuleIds.AdjustedTaxNoFactor, f, "",
					"The building value is the adjusted tax value, but the tax factor adjustment is blank, so the building value is $0.",
					nameof(AssessmentRecord.FactorAdjustment));
			}
		}
	}

	private static IEnumerable<QaFinding> RepairAboveReplacement(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			if (AssessmentAmounts.RepairCost(f.Assessment) is decimal repair && f.Assessment.TotalReplacementCost is decimal replacement
				&& replacement > 0m && repair > replacement)
			{
				yield return ForAssessment(QaRuleIds.RepairAboveReplacement, f, FieldCatalog.Canonical(repair) + "|" + FieldCatalog.Canonical(replacement),
					$"The cost of repairs ({Dollars((double)repair)}) is more than the replacement cost ({Dollars((double)replacement)}).",
					RepairField(f.Assessment));
			}
		}
	}

	private static IEnumerable<QaFinding> OldCostData(Context ctx)
	{
		int years = Math.Max(0, ctx.Options.CostDataMaxAgeYears);
		foreach (AssessmentFile f in ctx.Files)
		{
			if (f.Assessment.CostDataDate is DateTime costDate && f.Assessment.DateDamageOccurred is DateTime damaged
				&& damaged.Year > years && costDate.Date < damaged.Date.AddYears(-years))
			{
				yield return ForAssessment(QaRuleIds.OldCostData, f, Iso(costDate) + "|" + Iso(damaged),
					$"The cost data is dated {Day(costDate)}, more than {years} {(years == 1 ? "year" : "years")} before the damage on {Day(damaged)}.",
					nameof(AssessmentRecord.CostDataDate));
			}
		}
	}

	/// <summary>A photo's own date (stored when it was attached) before the damage date: it can't show the damage.</summary>
	private static IEnumerable<QaFinding> PhotoBeforeDamage(Context ctx)
	{
		if (ctx.Input.PhotoDetails == null)
		{
			yield break;
		}
		foreach (AssessmentFile f in ctx.Files)
		{
			if (f.Assessment.DateDamageOccurred is not DateTime damaged)
			{
				continue;
			}
			foreach (AttachmentRecord a in f.Attachments ?? new List<AttachmentRecord>())
			{
				if (a.Active && ctx.Input.PhotoDetails.TryGetValue(a.AttachmentID, out PhotoPlace place) && place.TakenOn is DateTime taken && taken.Date < damaged.Date)
				{
					string name = Path.GetFileName(a.FileName);
					yield return ForAssessment(QaRuleIds.PhotoBeforeDamage, f, name,
						$"The photo {name} was taken on {Day(taken)}, before the damage on {Day(damaged)}.");
				}
			}
		}
	}

	/// <summary>
	/// A percent that was rounded up to the 50 threshold. FEMA decides on the unrounded result, so 49.96% is stored
	/// as 50.0 and still comes out not substantially damaged. A community's own lower threshold compares the stored
	/// percent, so it can't disagree and isn't checked.
	/// </summary>
	private static IEnumerable<QaFinding> RoundedToThreshold(Context ctx)
	{
		if (ctx.Input.SubstantialPercent != Determinations.DefaultSubstantialPercent)
		{
			yield break;
		}
		foreach (AssessmentFile f in ctx.Files)
		{
			AssessmentRecord a = f.Assessment;
			if (a.DamageMessage == Determinations.NotSubstantialMessage && a.PercentDamage is decimal pct && pct >= Determinations.DefaultSubstantialPercent)
			{
				yield return ForAssessment(QaRuleIds.RoundedToThreshold, f, FieldCatalog.Canonical(pct),
					$"The percent damaged shows as {Percent(pct)}, but it was rounded up, and FEMA's result is not substantially damaged.",
					nameof(AssessmentRecord.PercentDamage));
			}
		}
	}

	private static IEnumerable<QaFinding> SameElementPercent(Context ctx)
	{
		foreach (AssessmentFile f in ctx.Files)
		{
			List<decimal> percents = (f.ElementPercentages ?? new List<ElementPercentageRecord>()).Select(e => e.UserDamage).ToList();
			// All 0 is an assessment nobody has filled in yet.
			if (percents.Count > 1 && percents[0] != 0m && percents.All(p => p == percents[0]))
			{
				yield return ForAssessment(QaRuleIds.SameElementPercent, f, FieldCatalog.Canonical(percents[0]),
					$"All {percents.Count} elements are {Percent(percents[0])} damaged. Was one value copied to the rest?");
			}
		}
	}

	/// <summary>
	/// Building value per square foot against the other assessments of the same event and structure type: flagged when
	/// it is more than <see cref="QaOptions.MadLimit"/> scaled median absolute deviations (1.4826 x MAD, which matches
	/// a standard deviation for normal data) from the median. When most values are equal the spread is taken as at
	/// least 5% of the median, so a group of identical values doesn't flag every small difference.
	/// </summary>
	private static IEnumerable<QaFinding> ValuePerSqFt(Context ctx)
	{
		List<(AssessmentFile File, double Value)> values = ctx.Files
			.Select(f => (File: f, Value: BasisValue(f.Assessment), SqFt: f.Property.SquareFootage))
			.Where(x => x.Value is > 0m && x.SqFt is > 0m)
			.Select(x => (x.File, (double)(x.Value.Value / x.SqFt.Value)))
			.ToList();
		foreach (Outlier o in MadOutliers(ctx, values))
		{
			string among = o.Event != null ? "this event's" : "these";
			string kind = o.StructureType == 2 ? "non-residential" : "residential";
			yield return ForAssessment(QaRuleIds.ValuePerSqFt, o.File, Math.Round(o.Value).ToString("0", CultureInfo.InvariantCulture),
				$"The building value is {Dollars(o.Value)} per sq ft. For {among} {kind} assessments it is usually {Dollars(o.Median)} ({Dollars(Math.Max(0, o.Low))} to {Dollars(o.High)}).",
				BasisField(o.File.Assessment));
		}
	}

	/// <summary>
	/// Square footage against the other structures of the same event and structure type, by the same method and limits
	/// as <see cref="ValuePerSqFt"/>. A structure counts once per event however many times it was assessed.
	/// </summary>
	private static IEnumerable<QaFinding> SquareFootageUnusual(Context ctx)
	{
		List<(AssessmentFile File, double Value)> values = ctx.Files
			.Where(f => f.Property.SquareFootage is > 0m)
			.DistinctBy(f => (ctx.EventOf(f), f.Property.PropertyID))
			.Select(f => (f, (double)f.Property.SquareFootage.Value))
			.ToList();
		foreach (Outlier o in MadOutliers(ctx, values))
		{
			string among = o.Event != null ? "this event's" : "these";
			string kind = o.StructureType == 2 ? "non-residential" : "residential";
			yield return ForAssessment(QaRuleIds.SquareFootageUnusual, o.File, Math.Round(o.Value).ToString("0", CultureInfo.InvariantCulture),
				$"The structure is {SqFt(o.Value)} sq ft. For {among} {kind} assessments it is usually {SqFt(o.Median)} ({SqFt(Math.Max(0, o.Low))} to {SqFt(o.High)}).");
		}
	}

	private sealed record Outlier(AssessmentFile File, double Value, double Median, double Low, double High, Guid? Event, int? StructureType);

	/// <summary>
	/// The values far from the median of their group (same event, same structure type): more than
	/// <see cref="QaOptions.MadLimit"/> scaled median absolute deviations away, in groups of at least
	/// <see cref="QaOptions.MinimumForValueCheck"/>. When most values are equal the spread is taken as at least 5% of
	/// the median.
	/// </summary>
	private static IEnumerable<Outlier> MadOutliers(Context ctx, List<(AssessmentFile File, double Value)> values)
	{
		QaOptions o = ctx.Options;
		foreach (IGrouping<(Guid? Event, int? Type), (AssessmentFile File, double Value)> group in values.GroupBy(x => (ctx.EventOf(x.File), x.File.Property.StructureTypeID)))
		{
			if (group.Count() < Math.Max(2, o.MinimumForValueCheck))
			{
				continue;
			}
			double median = Median(group.Select(x => x.Value));
			double mad = Median(group.Select(x => Math.Abs(x.Value - median)));
			double spread = Math.Max(1.4826 * mad, 0.05 * Math.Abs(median));
			double low = median - o.MadLimit * spread;
			double high = median + o.MadLimit * spread;
			foreach ((AssessmentFile f, double value) in group)
			{
				if (value < low || value > high)
				{
					yield return new Outlier(f, value, median, low, high, group.Key.Event, group.Key.Type);
				}
			}
		}
	}

	/// <summary>
	/// A flood elevation far from its neighbours': the median flood elevation of other structures' assessments in the
	/// same event within <see cref="QaOptions.NeighbourRadiusMeters"/>, when there are at least
	/// <see cref="QaOptions.MinimumNeighbours"/>. A flood elevation of 0 counts as blank, as in FEMA's lists.
	/// </summary>
	private static IEnumerable<QaFinding> DepthVsNeighbours(Context ctx)
	{
		QaOptions o = ctx.Options;
		List<(AssessmentFile File, decimal Depth, double Lat, double Lon)> withDepth = ctx.Files
			.Where(f => FieldCatalog.IsFlood(f) && FloodElevation(f) != null && GeoMath.IsPosition(f.Property.Latitude, f.Property.Longitude))
			.Select(f => (File: f, Depth: FloodElevation(f).Value, Lat: (double)f.Property.Latitude.Value, Lon: (double)f.Property.Longitude.Value))
			.ToList();
		foreach (IGrouping<Guid?, (AssessmentFile File, decimal Depth, double Lat, double Lon)> group in withDepth.GroupBy(x => ctx.EventOf(x.File)))
		{
			PointIndex<(AssessmentFile File, decimal Depth)> index = new PointIndex<(AssessmentFile, decimal)>(
				group.Select(x => ((x.File, x.Depth), x.Lat, x.Lon)), o.NeighbourRadiusMeters);
			foreach ((AssessmentFile f, decimal depth, double lat, double lon) in group)
			{
				List<decimal> neighbours = index.Within(lat, lon, o.NeighbourRadiusMeters)
					.Where(n => n.Item.File.Property.PropertyID != f.Property.PropertyID)
					.Select(n => n.Item.Depth)
					.ToList();
				if (neighbours.Count < Math.Max(1, o.MinimumNeighbours))
				{
					continue;
				}
				decimal median = Median(neighbours);
				if (Math.Abs(depth - median) > o.NeighbourToleranceFt)
				{
					yield return ForAssessment(QaRuleIds.DepthVsNeighbours, f, FieldCatalog.Canonical(depth),
						$"The flood elevation is {Feet(depth)}, but {neighbours.Count} neighbors within {Meters(o.NeighbourRadiusMeters)} have about {Feet(median)}.",
						nameof(AssessmentRecord.DepthOfFlood));
				}
			}
		}
	}

	private static IEnumerable<QaFinding> DepthVsHighWaterMarks(Context ctx)
	{
		if (ctx.Input.HighWaterMarkEstimates == null)
		{
			yield break;
		}
		foreach (AssessmentFile f in ctx.Files)
		{
			if (FloodElevation(f) is decimal depth && ctx.Input.HighWaterMarkEstimates.TryGetValue(f.Assessment.AssessmentID, out decimal estimate)
				&& Math.Abs(depth - estimate) > ctx.Options.HighWaterMarkToleranceFt)
			{
				decimal shown = Math.Round(estimate, 1, MidpointRounding.AwayFromZero);
				yield return ForAssessment(QaRuleIds.DepthVsHighWaterMarks, f, FieldCatalog.Canonical(depth) + "|" + FieldCatalog.Canonical(shown),
					$"The flood elevation is {Feet(depth)}, but the high-water marks suggest about {Feet(shown)}.", nameof(AssessmentRecord.DepthOfFlood));
			}
		}
	}

	// ───────────────────────── Structure checks ─────────────────────────

	private static IEnumerable<QaFinding> DuplicateParcels(Context ctx)
	{
		Dictionary<string, List<PropertyRecord>> byParcel = new Dictionary<string, List<PropertyRecord>>(StringComparer.Ordinal);
		string[] normalized = new string[ctx.Structures.Count];
		for (int i = 0; i < ctx.Structures.Count; i++)
		{
			PropertyRecord p = ctx.Structures[i];
			string parcel = ParcelNumbers.Normalize(p.ParcelNumber);
			normalized[i] = parcel;
			if (parcel == null)
			{
				continue;
			}
			if (!byParcel.TryGetValue(parcel, out List<PropertyRecord> list))
			{
				list = new List<PropertyRecord>();
				byParcel[parcel] = list;
			}
			list.Add(p);
		}
		for (int i = 0; i < ctx.Structures.Count; i++)
		{
			string parcel = normalized[i];
			if (parcel == null || byParcel[parcel].Count < 2)
			{
				continue;
			}
			PropertyRecord p = ctx.Structures[i];
			List<PropertyRecord> others = byParcel[parcel].Where(x => x.PropertyID != p.PropertyID).ToList();
			yield return ForStructure(ctx, QaRuleIds.DuplicateParcel, p, GroupDetail(others),
				$"{Others(ctx, others)} {(others.Count == 1 ? "has" : "have")} the same parcel number ({p.ParcelNumber.Trim()}).",
				nameof(PropertyRecord.ParcelNumber));
		}
	}

	private static IEnumerable<QaFinding> DuplicateAddresses(Context ctx)
	{
		AddressMatcher matcher = new AddressMatcher(ctx.Input.Reference, matchUnit: true);
		AddressKey[] keys = new AddressKey[ctx.Structures.Count];
		for (int i = 0; i < ctx.Structures.Count; i++)
		{
			keys[i] = matcher.KeyFor(ctx.Structures[i]);
		}
		int idx = 0;
		AddressIndex<PropertyRecord> index = matcher.Index(ctx.Structures, _ => keys[idx++]);
		for (int i = 0; i < ctx.Structures.Count; i++)
		{
			PropertyRecord p = ctx.Structures[i];
			List<PropertyRecord> others = index.Find(keys[i])
				.Where(x => x.PropertyID != p.PropertyID && !DifferentCities(p, x))
				.ToList();
			if (others.Count == 0)
			{
				continue;
			}
			yield return ForStructure(ctx, QaRuleIds.DuplicateAddress, p, GroupDetail(others),
				$"{Others(ctx, others, withAddress: false)} {(others.Count == 1 ? "has" : "have")} the same address.",
				nameof(PropertyRecord.StreetName));
		}
	}

	private static IEnumerable<QaFinding> DuplicateLocations(Context ctx)
	{
		double radius = ctx.Options.DuplicateDistanceMeters;
		List<PropertyRecord> placed = ctx.Structures.Where(p => GeoMath.IsPosition(p.Latitude, p.Longitude)).ToList();
		PointIndex<PropertyRecord> index = new PointIndex<PropertyRecord>(placed.Select(p => (p, (double)p.Latitude.Value, (double)p.Longitude.Value)), Math.Max(radius, 1));
		foreach (PropertyRecord p in placed)
		{
			List<(PropertyRecord Item, double Meters)> near = index.Within((double)p.Latitude.Value, (double)p.Longitude.Value, radius)
				.Where(x => x.Item.PropertyID != p.PropertyID).ToList();
			if (near.Count == 0)
			{
				continue;
			}
			string message = near.Count == 1
				? $"{Capital(Address(near[0].Item, ctx.Input.Reference))} is {Meters(near[0].Meters)} away. Is it the same building?"
				: $"{near.Count} other structures are within {Meters(radius)}: {List(ctx, near.Select(x => x.Item).ToList())}. Is one of them the same building?";
			yield return ForStructure(ctx, QaRuleIds.DuplicateLocation, p, GroupDetail(near.Select(x => x.Item)), message, nameof(PropertyRecord.Latitude));
		}
	}

	private static IEnumerable<QaFinding> MissingCoordinates(Context ctx)
	{
		foreach (PropertyRecord p in ctx.Structures)
		{
			if (!GeoMath.IsPosition(p.Latitude, p.Longitude))
			{
				yield return ForStructure(ctx, QaRuleIds.MissingCoordinates, p, "", "There's no latitude and longitude, so the structure isn't on the map.", nameof(PropertyRecord.Latitude));
			}
		}
	}

	private static IEnumerable<QaFinding> MissingMailingAddresses(Context ctx)
	{
		foreach (PropertyRecord p in ctx.Structures)
		{
			// The letters' own rule: a mailing address is a street number or name (LetterFields).
			if (string.IsNullOrWhiteSpace(p.MailingStreetName) && string.IsNullOrWhiteSpace(p.MailingStreetNumber))
			{
				yield return ForStructure(ctx, QaRuleIds.MissingMailingAddress, p, "", "There's no mailing address, so letters will go to the structure's own address.",
					nameof(PropertyRecord.MailingStreetName));
			}
		}
	}

	private static IEnumerable<QaFinding> MissingOwners(Context ctx)
	{
		foreach (PropertyRecord p in ctx.Structures)
		{
			if (new[] { p.OwnerFirstName, p.OwnerLastName, p.MailingOwnerFirstName, p.MailingOwnerLastName }.All(string.IsNullOrWhiteSpace))
			{
				yield return ForStructure(ctx, QaRuleIds.MissingOwner, p, "", "There's no owner's name, so letters can't be addressed to anyone.",
					nameof(PropertyRecord.OwnerLastName));
			}
		}
	}

	/// <summary>A year built before 1600 or after the damage is almost always a typing slip (197, 19750, 2062). 0 is read as "not known".</summary>
	private static IEnumerable<QaFinding> UnlikelyYearsBuilt(Context ctx)
	{
		foreach (PropertyRecord p in ctx.Structures)
		{
			if (p.YearOfConstruction is not int year || year == 0)
			{
				continue;
			}
			DateTime? damaged = ctx.Newest[p.PropertyID].Assessment.DateDamageOccurred;
			int latest = damaged?.Year ?? DateTime.Today.Year;
			string message = year < 1600 ? $"The year built is {year}, before 1600."
				: year > latest ? (damaged == null ? $"The year built is {year}, which hasn't come yet." : $"The year built is {year}, after the damage in {latest}.")
				: null;
			if (message != null)
			{
				yield return ForStructure(ctx, QaRuleIds.UnlikelyYearBuilt, p, year.ToString(CultureInfo.InvariantCulture), message, nameof(PropertyRecord.YearOfConstruction));
			}
		}
	}

	private static IEnumerable<QaFinding> ZoneDiffersFromNfhl(Context ctx)
	{
		if (ctx.Input.NfhlZones == null)
		{
			yield break;
		}
		foreach (PropertyRecord p in ctx.Structures)
		{
			if (!ctx.Input.NfhlZones.TryGetValue(p.PropertyID, out string zone) || FirmZones.ChoiceName(zone) is not string mapped)
			{
				continue;
			}
			string current = ctx.Input.Reference.LookupName(p.FIRMZone);
			if (string.Equals(current, mapped, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			string shown = zone.Trim().ToUpperInvariant();
			yield return ForStructure(ctx, QaRuleIds.ZoneDiffersFromNfhl, p, (current ?? "") + "|" + mapped,
				$"The FIRM zone is {(current == null ? "blank" : current)}, but FEMA's flood map shows {shown} here.", nameof(PropertyRecord.FIRMZone));
		}
	}

	// ───────────────────────── Event checks ─────────────────────────

	private static IEnumerable<QaFinding> SeveralDamageDates(Context ctx)
	{
		if (ctx.Input.EventOf == null)
		{
			yield break;
		}
		foreach (IGrouping<Guid, AssessmentFile> group in ctx.Files.Where(f => ctx.EventOf(f) != null).GroupBy(f => ctx.EventOf(f).Value))
		{
			List<(DateTime Date, int Count)> dates = group.Where(f => f.Assessment.DateDamageOccurred != null)
				.GroupBy(f => f.Assessment.DateDamageOccurred.Value.Date)
				.Select(g => (g.Key, g.Count()))
				.OrderBy(x => x.Key)
				.ToList();
			if (dates.Count < 2)
			{
				continue;
			}
			string name = ctx.Input.Events != null && ctx.Input.Events.TryGetValue(group.Key, out QaEvent e) && !string.IsNullOrWhiteSpace(e.Name)
				? "\"" + e.Name.Trim() + "\""
				: "This event";
			string list = string.Join(", ", dates.Select(d => $"{Day(d.Date)} ({d.Count})"));
			yield return new QaFinding
			{
				RuleId = QaRuleIds.SeveralDamageDates,
				Severity = Rule(QaRuleIds.SeveralDamageDates).Severity,
				ObjectId = group.Key,
				Detail = string.Join(",", dates.Select(d => Iso(d.Date))),
				Message = $"{(name == "This event" ? name : "Event " + name)} has {dates.Count} damage dates: {list}. Cumulative damage counts each damage date as its own event, so check they are right.",
				FieldKey = FieldCatalog.Find(FieldModel.Assessment, nameof(AssessmentRecord.DateDamageOccurred)).Key,
			};
		}
	}

	// ───────────────────────── Helpers ─────────────────────────

	/// <summary>The checked inputs, with the structures among the assessments and the newest assessment of each.</summary>
	private sealed class Context
	{
		public Context(QaInput input)
		{
			Input = input;
			Options = input.Options ?? new QaOptions();
			Files = (input.Assessments ?? Array.Empty<AssessmentFile>()).Where(f => f?.Assessment != null && f.Property != null).ToList();
			Dictionary<Guid, AssessmentFile> newest = new Dictionary<Guid, AssessmentFile>();
			List<PropertyRecord> structures = new List<PropertyRecord>();
			foreach (AssessmentFile f in Files)
			{
				Guid pid = f.Property.PropertyID;
				if (!newest.TryGetValue(pid, out AssessmentFile current))
				{
					newest[pid] = f;
					structures.Add(f.Property);
				}
				else if (Later(f.Assessment, current.Assessment))
				{
					newest[pid] = f;
				}
			}
			Newest = newest;
			Structures = structures;
		}

		public QaInput Input { get; }
		public QaOptions Options { get; }
		public List<AssessmentFile> Files { get; }
		public List<PropertyRecord> Structures { get; }
		public Dictionary<Guid, AssessmentFile> Newest { get; }

		public Guid? EventOf(AssessmentFile f) =>
			Input.EventOf != null && Input.EventOf.TryGetValue(f.Assessment.AssessmentID, out Guid e) ? e : null;

		private static bool Later(AssessmentRecord a, AssessmentRecord b) =>
			(a.DateofInspection ?? DateTime.MinValue, a.LastUpdate ?? DateTime.MinValue).CompareTo((b.DateofInspection ?? DateTime.MinValue, b.LastUpdate ?? DateTime.MinValue)) > 0;
	}

	private static QaFinding ForAssessment(string ruleId, AssessmentFile f, string detail, string message, string assessmentMember = null) => new QaFinding
	{
		RuleId = ruleId,
		Severity = Rule(ruleId).Severity,
		ObjectId = f.Assessment.AssessmentID,
		AssessmentId = f.Assessment.AssessmentID,
		PropertyId = f.Property.PropertyID,
		Detail = detail ?? "",
		Message = message,
		FieldKey = assessmentMember == null ? null : FieldCatalog.Find(FieldModel.Assessment, assessmentMember)?.Key,
	};

	private static QaFinding ForStructure(Context ctx, string ruleId, PropertyRecord p, string detail, string message, string propertyMember = null) => new QaFinding
	{
		RuleId = ruleId,
		Severity = Rule(ruleId).Severity,
		ObjectId = p.PropertyID,
		AssessmentId = ctx.Newest[p.PropertyID].Assessment.AssessmentID,
		PropertyId = p.PropertyID,
		Detail = detail ?? "",
		Message = message,
		FieldKey = propertyMember == null ? null : FieldCatalog.Find(FieldModel.Property, propertyMember)?.Key,
	};

	/// <summary>The detail of a finding about a group of structures: the other structures' IDs, sorted, so it is the same however they were found.</summary>
	private static string GroupDetail(IEnumerable<PropertyRecord> others) =>
		string.Join(",", others.Select(o => o.PropertyID.ToString("N")).Distinct().OrderBy(s => s, StringComparer.Ordinal));

	/// <summary>Sorted comma-joined member IDs for a pairwise group (null if fewer than 2 members).</summary>
	private static string CanonicalGroup(Guid objectId, string detail)
	{
		HashSet<string> set = new HashSet<string>(StringComparer.Ordinal) { objectId.ToString("N") };
		if (!string.IsNullOrEmpty(detail))
		{
			foreach (string part in detail.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				set.Add(Guid.TryParse(part, out Guid g) ? g.ToString("N") : part);
			}
		}
		if (set.Count <= 1)
		{
			return null;
		}
		string[] sorted = new string[set.Count];
		set.CopyTo(sorted);
		Array.Sort(sorted, StringComparer.Ordinal);
		return string.Join(",", sorted);
	}

	private static bool DifferentCities(PropertyRecord a, PropertyRecord b)
	{
		string ca = Squash(a.City);
		string cb = Squash(b.City);
		return ca.Length > 0 && cb.Length > 0 && ca != cb;
	}

	private static string Squash(string s)
	{
		if (string.IsNullOrEmpty(s))
		{
			return "";
		}
		Span<char> buf = s.Length <= 128 ? stackalloc char[s.Length] : new char[s.Length];
		int len = 0;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			if (char.IsLetterOrDigit(c))
			{
				buf[len++] = char.ToLowerInvariant(c);
			}
		}
		return len == 0 ? "" : new string(buf.Slice(0, len));
	}

	/// <summary>"Another structure, 125 River Road," or "2 other structures (125 River Road and 127 River Road)".</summary>
	private static string Others(Context ctx, List<PropertyRecord> others, bool withAddress = true)
	{
		if (others.Count == 1)
		{
			return withAddress ? "Another structure, " + Address(others[0], ctx.Input.Reference) + "," : "Another structure";
		}
		return others.Count.ToString(CultureInfo.InvariantCulture) + " other structures" + (withAddress ? " (" + List(ctx, others) + ")" : "");
	}

	/// <summary>Up to three addresses, then "and n more".</summary>
	private static string List(Context ctx, List<PropertyRecord> structures)
	{
		List<string> names = structures.Take(3).Select(s => Address(s, ctx.Input.Reference)).ToList();
		if (structures.Count > 3)
		{
			names.Add((structures.Count - 3).ToString(CultureInfo.InvariantCulture) + " more");
		}
		return names.Count switch
		{
			1 => names[0],
			2 => names[0] + " and " + names[1],
			_ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
		};
	}

	private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

	/// <summary>The building value the percentage is computed against, by the assessment's chosen basis (no matter the percentage).</summary>
	private static decimal? BasisValue(AssessmentRecord a) => a.ValueOfBuildingID switch
	{
		LookupIds.ValueAdjustedTax => a.TaxAssessedValue is decimal t ? t * (a.FactorAdjustment ?? 0m) : null,
		LookupIds.ValueComputedAcv => a.ComputedActualCashValue,
		LookupIds.ValueMarketAppraisal => a.MarketAppraisal,
		_ => null,
	};

	/// <summary>The field behind the building value: the base cost for a computed value, otherwise the amount entered.</summary>
	private static string BasisField(AssessmentRecord a) => a.ValueOfBuildingID switch
	{
		LookupIds.ValueAdjustedTax => nameof(AssessmentRecord.TaxAssessedValue),
		LookupIds.ValueMarketAppraisal => nameof(AssessmentRecord.MarketAppraisal),
		_ => nameof(AssessmentRecord.BaseCost),
	};

	/// <summary>The field behind the repair cost: the contractor's or community's estimate, otherwise the computed damages.</summary>
	private static string RepairField(AssessmentRecord a) => a.CostOfRepairsID switch
	{
		LookupIds.RepairContractorEstimate => nameof(AssessmentRecord.ContractorEstimate),
		LookupIds.RepairCommunityEstimate => nameof(AssessmentRecord.CommunityEstimate),
		_ => null,
	};

	/// <summary>An assessment's flood elevation (Assessment.DepthOfFlood); 0 counts as blank, as in FEMA's lists.</summary>
	private static decimal? FloodElevation(AssessmentFile f) => f.Assessment.DepthOfFlood is decimal d && d != 0m ? d : null;

	private static double Median(IEnumerable<double> values)
	{
		List<double> sorted = values.OrderBy(v => v).ToList();
		int n = sorted.Count;
		return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
	}

	private static decimal Median(IEnumerable<decimal> values)
	{
		List<decimal> sorted = values.OrderBy(v => v).ToList();
		int n = sorted.Count;
		return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
	}

	private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

	private static string Day(DateTime d) => d.ToString("MMM d, yyyy", Us);

	private static string Percent(decimal p) => p.ToString("0.#", CultureInfo.InvariantCulture) + "%";

	private static string Feet(decimal ft) => ft.ToString("#,##0.0#", Us) + " ft";

	private static string SqFt(double d) => Math.Round(d).ToString("#,##0", Us);

	private static string Dollars(double d) => "$" + Math.Round(d).ToString("#,##0", Us);

	private static string Meters(double m) => Math.Round(m).ToString("#,##0", Us) + " m";
}
