namespace Sde.Core.Quality;

/// <summary>
/// Picks a random share of each inspector's assessments for a second review. The draw is repeatable: the same
/// candidates, share and seed always give the same picks, so a test (or an audit) can run it again.
/// </summary>
public static class ReviewSampling
{
	/// <summary>The share picked when nobody chooses another, in percent.</summary>
	public const decimal DefaultSharePercent = 10m;

	/// <summary>Shown for an assessment with no inspector's name; they are sampled together as one group.</summary>
	public const string NoInspector = "(not recorded)";

	/// <summary>
	/// The seed for a pick: the event's ID (nothing, for a pick across the whole database) and the time of the pick,
	/// mixed with FNV-1a, which gives the same number on every run and machine (unlike string hashing).
	/// </summary>
	public static int Seed(Guid? eventId, DateTime pickedOn)
	{
		unchecked
		{
			uint hash = 2166136261;
			foreach (byte b in (eventId ?? Guid.Empty).ToByteArray().Concat(BitConverter.GetBytes(pickedOn.Ticks)))
			{
				hash = (hash ^ b) * 16777619;
			}
			return (int)hash;
		}
	}

	/// <summary>How many of <paramref name="count"/> an inspector's assessments are picked: the share rounded, and at least 1 (never more than they have).</summary>
	public static int PickCount(int count, decimal sharePercent) =>
		count <= 0 ? 0 : Math.Min(count, Math.Max(1, (int)Math.Round(count * sharePercent / 100m, MidpointRounding.AwayFromZero)));

	/// <summary>
	/// Picks <see cref="PickCount"/> assessments at random from each inspector's (names are compared without regard to
	/// case, and blanks are one group). The result is in no particular order beyond that.
	/// </summary>
	public static List<Guid> Pick(IEnumerable<(Guid AssessmentId, string Inspector)> candidates, decimal sharePercent, int seed)
	{
		Random random = new Random(seed);
		List<Guid> picked = new List<Guid>();
		IEnumerable<IGrouping<string, Guid>> groups = candidates
			.GroupBy(c => string.IsNullOrWhiteSpace(c.Inspector) ? NoInspector : c.Inspector.Trim(), c => c.AssessmentId, StringComparer.OrdinalIgnoreCase)
			.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
		foreach (IGrouping<string, Guid> group in groups)
		{
			// Sorted first, so the draw doesn't depend on the order the candidates came in.
			List<Guid> ids = group.Distinct().Order().ToList();
			for (int i = ids.Count - 1; i > 0; i--)
			{
				int j = random.Next(i + 1);
				(ids[i], ids[j]) = (ids[j], ids[i]);
			}
			picked.AddRange(ids.Take(PickCount(ids.Count, sharePercent)));
		}
		return picked;
	}
}
