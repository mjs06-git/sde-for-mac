using Sde.Core.Assessments;
using Sde.Core.Geo;
using Sde.Core.Quality;
using Sde.Core.Records;

namespace Sde.Core.Events;

/// <summary>One row of a breakdown (a street, a community or an inspector).</summary>
public sealed class EventGroup
{
	/// <summary>What the row is called in a table.</summary>
	public string Label { get; init; }

	/// <summary>Assessments in the group.</summary>
	public int Count { get; init; }

	/// <summary>Those assessments, so a row can show exactly what it counts.</summary>
	public IReadOnlyList<Guid> AssessmentIds { get; init; } = Array.Empty<Guid>();

	public int Substantial { get; init; }
	public int Close { get; init; }
	public int NotSubstantial { get; init; }

	/// <summary>Incomplete and undetermined assessments together.</summary>
	public int Other { get; init; }

	/// <summary>Sum of the building values that were provided.</summary>
	public decimal BuildingValue { get; init; }

	/// <summary>Sum of the repair costs that were provided.</summary>
	public decimal RepairCost { get; init; }

	// What follows is worked out for inspectors only (see EventSummary.ByInspector); other groups leave it empty.
	// Only assessments with a result and a percent damaged count (not Incomplete or Undetermined ones).

	/// <summary>Assessments with a percent damaged, the count behind <see cref="MeanPercent"/> and <see cref="MeanVsEvent"/>.</summary>
	public int PercentCount { get; init; }

	/// <summary>The mean percent damaged, or null when no assessment has one.</summary>
	public decimal? MeanPercent { get; init; }

	/// <summary>The group's mean percent damaged minus the mean of every assessment in the summary, in points; null when either is missing.</summary>
	public decimal? MeanVsEvent { get; init; }

	/// <summary>
	/// For each assessment with a neighbor, its percent minus the mean percent of its neighbors, averaged; null when no
	/// assessment has a neighbor. A neighbor is another inspector's assessment (of this structure or one nearby) within
	/// <see cref="QaOptions.NeighbourRadiusMeters"/> that has a percent.
	/// </summary>
	public decimal? MeanVsNeighbors { get; init; }

	/// <summary>Assessments that had at least one neighbor, the count behind <see cref="MeanVsNeighbors"/>.</summary>
	public int NeighborCompared { get; init; }

	/// <summary>Neighbors used in all, counting one assessment once for each assessment it was compared with.</summary>
	public int NeighborsUsed { get; init; }
}

/// <summary>A structure location and its result, for maps and dot plots.</summary>
public readonly record struct EventPoint(decimal Latitude, decimal Longitude, DeterminationClass Class);

/// <summary>
/// The numbers for one disaster event: how many structures fall in each result class, the dollars involved,
/// and breakdowns by street, community and inspector. Built from the assessments the caller picked, so the
/// caller decides what "the event" is (for example one date of damage, or everything in a community).
/// Counts are per assessment; pass the latest assessment of each structure to count structures.
/// </summary>
public sealed class EventSummary
{
	/// <summary>Shown for a street, community or inspector that was left blank.</summary>
	public const string NotRecorded = "(not recorded)";

	/// <summary>The event name the caller gave, or null.</summary>
	public string EventName { get; init; }

	/// <summary>The event's recorded details (kind, disaster number, dates) when the summary is of an event, or null.</summary>
	public EventDetails Event { get; init; }

	public decimal SubstantialPercent { get; init; }
	public decimal ClosePercent { get; init; }

	/// <summary>Assessments in the summary.</summary>
	public int AssessmentCount { get; init; }

	/// <summary>Structures with at least one assessment.</summary>
	public int AssessedStructures { get; init; }

	/// <summary>Structures that were listed but have no assessment yet.</summary>
	public int NotYetAssessed { get; init; }

	/// <summary>Assessed plus not yet assessed.</summary>
	public int TotalStructures => AssessedStructures + NotYetAssessed;

	/// <summary>Assessments per result class; every class is present, with 0 when empty.</summary>
	public IReadOnlyDictionary<DeterminationClass, int> ClassCounts { get; init; }

	/// <summary>Building values as the reports show them; assessments without one add nothing.</summary>
	public decimal TotalBuildingValue { get; init; }

	/// <summary>Repair costs as the reports show them; assessments without one add nothing.</summary>
	public decimal TotalRepairCost { get; init; }

	/// <summary>Earliest and latest Date of Damage, or null when none was entered.</summary>
	public DateTime? DamageStart { get; init; }
	public DateTime? DamageEnd { get; init; }

	/// <summary>Earliest and latest inspection date, or null when none was entered.</summary>
	public DateTime? InspectionStart { get; init; }
	public DateTime? InspectionEnd { get; init; }

	/// <summary>Largest groups first (then most substantial, then name).</summary>
	public IReadOnlyList<EventGroup> ByStreet { get; init; }
	public IReadOnlyList<EventGroup> ByCommunity { get; init; }
	public IReadOnlyList<EventGroup> ByInspector { get; init; }

	/// <summary>Locations of assessed structures that have coordinates.</summary>
	public IReadOnlyList<EventPoint> Points { get; init; }

	public int Count(DeterminationClass c) => ClassCounts[c];

	/// <summary>
	/// Builds the summary.
	/// </summary>
	/// <param name="assessments">The assessments to count.</param>
	/// <param name="allProperties">Every structure that should have been assessed; those without an assessment in
	/// <paramref name="assessments"/> count as not yet assessed. Null when unknown.</param>
	/// <param name="eventName">A name for the event, kept as given.</param>
	/// <param name="reference">Used to add the street suffix ("River Street"); streets are grouped by name alone without it.</param>
	/// <param name="details">The event's recorded details, when the summary is of one event; its name is used when
	/// <paramref name="eventName"/> is null.</param>
	/// <param name="qa">Its <see cref="QaOptions.NeighbourRadiusMeters"/> sets how near a neighbor is for the inspector comparison.</param>
	public static EventSummary Build(
		IEnumerable<AssessmentFile> assessments,
		IEnumerable<PropertyRecord> allProperties = null,
		string eventName = null,
		ReferenceData reference = null,
		decimal substantialPercent = Determinations.DefaultSubstantialPercent,
		decimal closePercent = Determinations.DefaultClosePercent,
		EventDetails details = null,
		QaOptions qa = null)
	{
		List<AssessmentFile> files = (assessments ?? Enumerable.Empty<AssessmentFile>()).Where(f => f?.Assessment != null).ToList();
		Dictionary<DeterminationClass, int> counts = new Dictionary<DeterminationClass, int>(5)
		{
			[DeterminationClass.Substantial] = 0,
			[DeterminationClass.Close] = 0,
			[DeterminationClass.NotSubstantial] = 0,
			[DeterminationClass.Undetermined] = 0,
			[DeterminationClass.Incomplete] = 0,
		};
		List<Row> rows = new List<Row>(files.Count);
		HashSet<Guid> assessedProperties = new HashSet<Guid>();
		List<EventPoint> points = new List<EventPoint>();
		decimal value = 0m;
		decimal cost = 0m;
		DateTime? damageStart = null;
		DateTime? damageEnd = null;
		DateTime? inspectionStart = null;
		DateTime? inspectionEnd = null;
		foreach (AssessmentFile f in files)
		{
			AssessmentRecord a = f.Assessment;
			PropertyRecord p = f.Property ?? new PropertyRecord();
			DeterminationClass c = Determinations.Classify(a, substantialPercent, closePercent);
			counts[c]++;
			decimal v = AssessmentAmounts.BuildingValue(a) ?? 0m;
			decimal r = AssessmentAmounts.RepairCost(a) ?? 0m;
			value += v;
			cost += r;
			assessedProperties.Add(a.PropertyID != Guid.Empty ? a.PropertyID : p.PropertyID);
			bool hasResult = c is DeterminationClass.NotSubstantial or DeterminationClass.Close or DeterminationClass.Substantial;
			rows.Add(new Row(a.AssessmentID, c, v, r, Street(p, reference), Community(p), Clean(a.InspectorName))
			{
				Percent = hasResult ? a.PercentDamage : null,
				Position = GeoMath.IsPosition(p.Latitude, p.Longitude) ? ((double)p.Latitude.Value, (double)p.Longitude.Value) : null,
			});
			if (p.Latitude is decimal lat && p.Longitude is decimal lon && !(lat == 0m && lon == 0m))
			{
				points.Add(new EventPoint(lat, lon, c));
			}
			if (a.DateDamageOccurred is DateTime dmg)
			{
				if (damageStart == null || dmg < damageStart.Value)
				{
					damageStart = dmg;
				}
				if (damageEnd == null || dmg > damageEnd.Value)
				{
					damageEnd = dmg;
				}
			}
			if (a.DateofInspection is DateTime insp)
			{
				if (inspectionStart == null || insp < inspectionStart.Value)
				{
					inspectionStart = insp;
				}
				if (inspectionEnd == null || insp > inspectionEnd.Value)
				{
					inspectionEnd = insp;
				}
			}
		}

		Dictionary<string, Calibration> calibration = Calibrate(rows, (qa ?? new QaOptions()).NeighbourRadiusMeters);

		int notYet = 0;
		if (allProperties != null)
		{
			HashSet<Guid> seenUnassessed = new HashSet<Guid>();
			foreach (PropertyRecord p in allProperties)
			{
				if (p != null && !assessedProperties.Contains(p.PropertyID) && seenUnassessed.Add(p.PropertyID))
				{
					notYet++;
				}
			}
		}

		return new EventSummary
		{
			EventName = eventName ?? details?.Name,
			Event = details,
			SubstantialPercent = substantialPercent,
			ClosePercent = closePercent,
			AssessmentCount = files.Count,
			AssessedStructures = assessedProperties.Count,
			NotYetAssessed = notYet,
			ClassCounts = counts,
			TotalBuildingValue = value,
			TotalRepairCost = cost,
			DamageStart = damageStart,
			DamageEnd = damageEnd,
			InspectionStart = inspectionStart,
			InspectionEnd = inspectionEnd,
			ByStreet = Group(rows, r => r.Street),
			ByCommunity = Group(rows, r => r.Community),
			ByInspector = Group(rows, r => r.Inspector, calibration),
			Points = points,
		};
	}

	private sealed record Row(Guid AssessmentId, DeterminationClass Class, decimal Value, decimal Cost, string Street, string Community, string Inspector)
	{
		/// <summary>The percent damaged, when the assessment has a result.</summary>
		public decimal? Percent { get; init; }

		public (double Latitude, double Longitude)? Position { get; init; }
	}

	private sealed record Calibration(int PercentCount, decimal? Mean, decimal? VsEvent, decimal? VsNeighbors, int Compared, int NeighborsUsed);

	/// <summary>How far each inspector's percents sit from the event's mean and from other inspectors' nearby ones.</summary>
	private static Dictionary<string, Calibration> Calibrate(List<Row> rows, double radiusMeters)
	{
		List<Row> withPercent = rows.Where(r => r.Percent != null).ToList();
		decimal? eventMean = withPercent.Count == 0 ? null : withPercent.Average(r => r.Percent.Value);
		// Rows that can be compared with each other: a percent, a position and a named inspector.
		List<Row> placed = withPercent.Where(r => r.Position != null && r.Inspector != NotRecorded).ToList();
		PointIndex<Row> index = new PointIndex<Row>(placed.Select(r => (r, r.Position.Value.Latitude, r.Position.Value.Longitude)), Math.Max(radiusMeters, 1));
		Dictionary<Guid, (decimal Diff, int Neighbors)> against = new Dictionary<Guid, (decimal, int)>();
		foreach (Row r in placed)
		{
			// A dense community has hundreds of neighbors for each structure, so they are summed as they are found.
			decimal sum = 0m;
			int near = 0;
			foreach (Row n in index.WithinUnordered(r.Position.Value.Latitude, r.Position.Value.Longitude, radiusMeters))
			{
				if (n.AssessmentId != r.AssessmentId && !string.Equals(n.Inspector, r.Inspector, StringComparison.OrdinalIgnoreCase))
				{
					sum += n.Percent.Value;
					near++;
				}
			}
			if (near > 0)
			{
				against[r.AssessmentId] = (r.Percent.Value - sum / near, near);
			}
		}
		Dictionary<string, Calibration> result = new Dictionary<string, Calibration>(StringComparer.OrdinalIgnoreCase);
		foreach (IGrouping<string, Row> g in rows.GroupBy(r => r.Inspector, StringComparer.OrdinalIgnoreCase))
		{
			List<Row> mine = g.Where(r => r.Percent != null).ToList();
			decimal? mean = mine.Count == 0 ? null : mine.Average(r => r.Percent.Value);
			List<(decimal Diff, int Neighbors)> compared = g.Where(r => against.ContainsKey(r.AssessmentId)).Select(r => against[r.AssessmentId]).ToList();
			result[g.Key] = new Calibration(mine.Count, mean, mean - eventMean, compared.Count == 0 ? null : compared.Average(c => c.Diff), compared.Count, compared.Sum(c => c.Neighbors));
		}
		return result;
	}

	private static List<EventGroup> Group(List<Row> rows, Func<Row, string> key, Dictionary<string, Calibration> calibration = null)
	{
		Dictionary<string, GroupAccumulator> acc = new Dictionary<string, GroupAccumulator>(StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < rows.Count; i++)
		{
			Row r = rows[i];
			string label = key(r);
			if (!acc.TryGetValue(label, out GroupAccumulator g))
			{
				g = new GroupAccumulator(label);
				acc[label] = g;
			}
			g.Count++;
			g.AssessmentIds.Add(r.AssessmentId);
			switch (r.Class)
			{
				case DeterminationClass.Substantial:
					g.Substantial++;
					break;
				case DeterminationClass.Close:
					g.Close++;
					break;
				case DeterminationClass.NotSubstantial:
					g.NotSubstantial++;
					break;
				default:
					g.Other++;
					break;
			}
			g.BuildingValue += r.Value;
			g.RepairCost += r.Cost;
		}
		List<EventGroup> result = new List<EventGroup>(acc.Count);
		foreach (GroupAccumulator g in acc.Values)
		{
			Calibration c = null;
			calibration?.TryGetValue(g.Label, out c);
			result.Add(new EventGroup
			{
				Label = g.Label,
				Count = g.Count,
				AssessmentIds = g.AssessmentIds,
				Substantial = g.Substantial,
				Close = g.Close,
				NotSubstantial = g.NotSubstantial,
				Other = g.Other,
				BuildingValue = g.BuildingValue,
				RepairCost = g.RepairCost,
				PercentCount = c?.PercentCount ?? 0,
				MeanPercent = c?.Mean,
				MeanVsEvent = c?.VsEvent,
				MeanVsNeighbors = c?.VsNeighbors,
				NeighborCompared = c?.Compared ?? 0,
				NeighborsUsed = c?.NeighborsUsed ?? 0,
			});
		}
		result.Sort(static (a, b) =>
		{
			int c = b.Count.CompareTo(a.Count);
			if (c != 0)
			{
				return c;
			}
			int s = b.Substantial.CompareTo(a.Substantial);
			return s != 0 ? s : StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
		});
		return result;
	}

	private sealed class GroupAccumulator(string label)
	{
		public string Label { get; } = label;
		public readonly List<Guid> AssessmentIds = new();
		public int Count;
		public int Substantial;
		public int Close;
		public int NotSubstantial;
		public int Other;
		public decimal BuildingValue;
		public decimal RepairCost;
	}

	private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? NotRecorded : string.Join(" ", s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

	/// <summary>The street name without the house number, with the suffix when the reference data can name it.</summary>
	private static string Street(PropertyRecord p, ReferenceData reference)
	{
		string name = (p.StreetName ?? "").Trim();
		if (name.Length == 0)
		{
			return NotRecorded;
		}
		string suffix = reference?.LookupName(p.StreetSuffixID);
		return Clean(string.IsNullOrWhiteSpace(suffix) ? name : name + " " + suffix.Trim());
	}

	/// <summary>The NFIP community name, or its ID when there is no name.</summary>
	private static string Community(PropertyRecord p)
	{
		if (!string.IsNullOrWhiteSpace(p.NFIPCommunityName))
		{
			return Clean(p.NFIPCommunityName);
		}
		return string.IsNullOrWhiteSpace(p.NFIPCID) ? NotRecorded : Clean(p.NFIPCID);
	}
}
