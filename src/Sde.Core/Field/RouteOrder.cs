using System.Diagnostics;
using System.Globalization;
using Sde.Core.Geo;

namespace Sde.Core.Field;

/// <summary>A place a field team has to visit: usually a structure, with its position and address.</summary>
/// <param name="Id">What the stop is (a PropertyID or an Assignment ID); the route keeps it as given.</param>
/// <param name="Latitude">Decimal degrees, or null when the structure isn't on the map yet.</param>
/// <param name="Longitude">Decimal degrees, or null.</param>
/// <param name="Address">The address, for the route sheet and for Maps when there's no position.</param>
public sealed record RouteStop(Guid Id, double? Latitude, double? Longitude, string Address = null)
{
	/// <summary>True when the stop has a usable position (both values, in range, and not 0, 0).</summary>
	public bool HasPosition => Latitude is double lat && Longitude is double lon
		&& lat >= -90 && lat <= 90 && lon >= -180 && lon <= 180 && !(lat == 0 && lon == 0);
}

/// <summary>Stops in the order to visit them, and how far that is.</summary>
public sealed class RoutePlan
{
	/// <summary>Every stop: those with a position in route order, then those without one in the order they were given.</summary>
	public IReadOnlyList<RouteStop> Stops { get; init; } = Array.Empty<RouteStop>();

	/// <summary>The straight-line length of the route through the stops with a position, from the start point when one was given.</summary>
	public double Meters { get; init; }

	/// <summary>How many stops have no position (they are at the end of <see cref="Stops"/>).</summary>
	public int WithoutPosition { get; init; }
}

/// <summary>
/// Puts a team's stops in a sensible order: nearest neighbour from the start point, then 2-opt (reversing any stretch
/// of the route that makes it shorter, which removes every crossing), then Or-opt (moving 1 to 3 stops in a row to a
/// better place), on straight-line distance. Not the shortest
/// possible route, but close, quick for a few hundred stops, and the same every time for the same stops.
/// </summary>
public static class RouteOrder
{
	/// <summary>A change has to save more than this to count, so rounding can't make the search go round in circles.</summary>
	private const double MinimumGainMeters = 1e-6;

	/// <summary>The time limit the app gives the search, so a very large set never hangs the screen (the best order so far is used).</summary>
	public static readonly TimeSpan InteractiveBudget = TimeSpan.FromSeconds(2);

	/// <summary>Largest stop count for which a precomputed pairwise distance matrix is allocated (2000 × 2000 = 32 MB).</summary>
	public const int MatrixLimit = 2000;

	/// <summary>
	/// Orders the stops. With a start point (the office, or where the team is), the route starts there; without one,
	/// nearest neighbour starts at the first stop with a position and 2-opt may then turn either end of the route round.
	/// Stops without a position go last, in their original order. Ties go to the stop given first, so the same stops
	/// always give the same route.
	/// </summary>
	public static RoutePlan Plan(IEnumerable<RouteStop> stops, double? startLatitude = null, double? startLongitude = null, TimeSpan? budget = null, bool orOpt = true)
	{
		long deadline = budget is TimeSpan b ? Stopwatch.GetTimestamp() + (long)(b.TotalSeconds * Stopwatch.Frequency) : long.MaxValue;
		List<RouteStop> placed = new List<RouteStop>();
		List<RouteStop> unplaced = new List<RouteStop>();
		foreach (RouteStop s in stops ?? Enumerable.Empty<RouteStop>())
		{
			if (s == null)
			{
				continue;
			}
			if (s.HasPosition)
			{
				placed.Add(s);
			}
			else
			{
				unplaced.Add(s);
			}
		}
		RouteStop start = startLatitude is double sla && startLongitude is double slo ? new RouteStop(Guid.Empty, sla, slo) : null;
		if (start != null && !start.HasPosition)
		{
			start = null;
		}

		List<RouteStop> route;
		double meters;
		if (placed.Count >= 2 && placed.Count <= MatrixLimit)
		{
			int n = placed.Count;
			double[] dist = BuildDistanceMatrix(placed);
			double[] fromStart = start == null ? null : BuildStartDistances(placed, start);
			int[] order = NearestNeighbourMatrix(n, dist, fromStart);
			TwoOptMatrix(order, dist, fromStart, deadline);
			if (orOpt)
			{
				OrOpt(order, start != null, (a, c) => a == n ? fromStart[c] : c == n ? fromStart[a] : dist[a * n + c], deadline);
			}
			route = new List<RouteStop>(n + unplaced.Count);
			for (int i = 0; i < n; i++)
			{
				route.Add(placed[order[i]]);
			}
			meters = LengthMatrix(order, dist, fromStart);
		}
		else
		{
			route = NearestNeighbour(placed, start, deadline);
			TwoOpt(route, start, deadline);
			if (orOpt)
			{
				int[] order = Enumerable.Range(0, route.Count).ToArray();
				List<RouteStop> before = route;
				int m = before.Count;
				OrOpt(order, start != null, (a, c) => Distance(a == m ? start : before[a], c == m ? start : before[c]), deadline);
				route = order.Select(i => before[i]).ToList();
			}
			meters = Length(route, start);
		}
		if (unplaced.Count > 0)
		{
			route.AddRange(unplaced);
		}
		return new RoutePlan
		{
			Stops = route,
			Meters = meters,
			WithoutPosition = unplaced.Count,
		};
	}

	/// <summary>
	/// A link that opens Apple Maps with directions to the stop: to its position when it has one
	/// (<c>https://maps.apple.com/?daddr=39.712345,-84.178901</c>), otherwise to its address; null when it has neither.
	/// </summary>
	public static string MapsLink(RouteStop stop)
	{
		if (stop == null)
		{
			return null;
		}
		if (stop.HasPosition)
		{
			return "https://maps.apple.com/?daddr=" + stop.Latitude.Value.ToString("0.######", CultureInfo.InvariantCulture)
				+ "," + stop.Longitude.Value.ToString("0.######", CultureInfo.InvariantCulture);
		}
		return string.IsNullOrWhiteSpace(stop.Address) ? null : "https://maps.apple.com/?daddr=" + Uri.EscapeDataString(stop.Address.Trim());
	}

	/// <summary>The straight-line length in metres of visiting the stops in order, from <paramref name="start"/> when given.</summary>
	public static double Length(IReadOnlyList<RouteStop> route, RouteStop start = null)
	{
		double total = 0;
		RouteStop previous = start;
		foreach (RouteStop s in route)
		{
			if (previous != null)
			{
				total += Distance(previous, s);
			}
			previous = s;
		}
		return total;
	}

	/// <summary>Nearest neighbour; once the deadline passes, the stops not yet placed follow in their given order.</summary>
	private static List<RouteStop> NearestNeighbour(List<RouteStop> stops, RouteStop start, long deadline)
	{
		List<RouteStop> route = new List<RouteStop>(stops.Count);
		List<RouteStop> left = new List<RouteStop>(stops);
		RouteStop current = start;
		if (current == null && left.Count > 0)
		{
			current = left[0];
			left.RemoveAt(0);
			route.Add(current);
		}
		while (left.Count > 0)
		{
			int best = 0;
			double bestDistance = Distance(current, left[0]);
			for (int i = 1; i < left.Count; i++)
			{
				double d = Distance(current, left[i]);
				if (d < bestDistance)
				{
					best = i;
					bestDistance = d;
				}
			}
			current = left[best];
			left.RemoveAt(best);
			route.Add(current);
			if (Expired(deadline))
			{
				route.AddRange(left);
				break;
			}
		}
		return route;
	}

	/// <summary>
	/// Improves an open route (it doesn't return to the start) by reversing stretches: for stops i to j, the legs
	/// (before i, i) and (j, after j) become (before i, j) and (i, after j). The leg before the first stop exists only
	/// with a start point, and the leg after the last stop never does, so either end of the route can turn round too.
	/// Repeats until no reversal shortens it.
	/// </summary>
	private static void TwoOpt(List<RouteStop> route, RouteStop start, long deadline)
	{
		int n = route.Count;
		if (n < 2)
		{
			return;
		}
		RouteStop At(int k) => k < 0 ? start : k >= n ? null : route[k];
		double Leg(RouteStop a, RouteStop b) => a == null || b == null ? 0 : Distance(a, b);
		int passes = 0;
		bool improved = true;
		while (improved && passes++ < 10 * n + 10)
		{
			improved = false;
			for (int i = 0; i < n - 1 && !Expired(deadline); i++)
			{
				for (int j = i + 1; j < n; j++)
				{
					RouteStop before = At(i - 1);
					RouteStop after = At(j + 1);
					double now = Leg(before, route[i]) + Leg(route[j], after);
					double reversed = Leg(before, route[j]) + Leg(route[i], after);
					if (reversed < now - MinimumGainMeters)
					{
						route.Reverse(i, j - i + 1);
						improved = true;
					}
				}
			}
		}
	}

	private static bool Expired(long deadline) => deadline != long.MaxValue && Stopwatch.GetTimestamp() > deadline;

	/// <summary>
	/// Or-opt on an open route of stops 0 to n-1 (<paramref name="order"/>): moves a run of 1 to 3 stops, either way
	/// round, to wherever it adds least, while that shortens the route. <paramref name="dist"/> gives the distance
	/// between two stops; with a start point it is stop n. Stops when the deadline passes, keeping the order so far.
	/// </summary>
	private static void OrOpt(int[] order, bool hasStart, Func<int, int, double> dist, long deadline)
	{
		int n = order.Length;
		if (n < 3)
		{
			return;
		}
		int startNode = hasStart ? n : -1;
		double Leg(int a, int b) => a < 0 || b < 0 ? 0 : dist(a, b);
		int[] next = new int[n];
		int passes = 0;
		bool improved = true;
		while (improved && passes++ < 10 * n + 10 && !Expired(deadline))
		{
			improved = false;
			for (int len = 1; len <= 3 && len < n; len++)
			{
				for (int i = 0; i + len <= n; i++)
				{
					if (Expired(deadline))
					{
						return;
					}
					int j = i + len - 1;
					int first = order[i];
					int last = order[j];
					int p = i > 0 ? order[i - 1] : startNode;
					int q = j + 1 < n ? order[j + 1] : -1;
					double removed = Leg(p, first) + Leg(last, q) - Leg(p, q);
					double bestGain = MinimumGainMeters;
					int bestGap = -1;
					bool bestReversed = false;
					for (int m = 0; m <= n; m++)
					{
						if (m >= i && m <= j + 1)
						{
							continue;
						}
						int a = m > 0 ? order[m - 1] : startNode;
						int b = m < n ? order[m] : -1;
						double without = Leg(a, b);
						double forward = removed - (Leg(a, first) + Leg(last, b) - without);
						if (forward > bestGain)
						{
							bestGain = forward;
							bestGap = m;
							bestReversed = false;
						}
						double reversed = removed - (Leg(a, last) + Leg(first, b) - without);
						if (reversed > bestGain)
						{
							bestGain = reversed;
							bestGap = m;
							bestReversed = true;
						}
					}
					if (bestGap < 0)
					{
						continue;
					}
					int k = 0;
					for (int m = 0; m <= n; m++)
					{
						if (m == bestGap)
						{
							for (int t = 0; t < len; t++)
							{
								next[k++] = bestReversed ? order[j - t] : order[i + t];
							}
						}
						if (m < n && (m < i || m > j))
						{
							next[k++] = order[m];
						}
					}
					Array.Copy(next, order, n);
					improved = true;
				}
			}
		}
	}

	/// <summary>
	/// Splits stops into <paramref name="groups"/> groups whose sizes differ by at most 1. The stops with a position are
	/// ordered into one good route and cut into runs, so each group is a stretch of that route and so compact; stops
	/// without a position are shared out evenly. Groups come back in route order, each in its own visiting order.
	/// The same stops always give the same groups, unless a <paramref name="budget"/> is given: a budget that runs out
	/// stops the route search early, so the result then depends on how fast the machine is.
	/// </summary>
	public static IReadOnlyList<IReadOnlyList<RouteStop>> Split(IEnumerable<RouteStop> stops, int groups, TimeSpan? budget = null)
		=> Cut(Plan(stops, budget: budget), groups);

	/// <summary>Cuts an already planned route into groups, as <see cref="Split"/> does (cheap, so a preview can try several counts).</summary>
	public static IReadOnlyList<IReadOnlyList<RouteStop>> Cut(RoutePlan plan, int groups)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(groups, 1);
		int placed = plan.Stops.Count - plan.WithoutPosition;
		int total = plan.Stops.Count;
		List<IReadOnlyList<RouteStop>> result = new List<IReadOnlyList<RouteStop>>(groups);
		int placedAt = 0;
		int unplacedAt = placed;
		for (int g = 0; g < groups; g++)
		{
			int size = total / groups + (g < total % groups ? 1 : 0);
			int unplaced = plan.WithoutPosition / groups + (g < plan.WithoutPosition % groups ? 1 : 0);
			List<RouteStop> group = new List<RouteStop>(size);
			for (int i = 0; i < size - unplaced; i++)
			{
				group.Add(plan.Stops[placedAt++]);
			}
			for (int i = 0; i < unplaced; i++)
			{
				group.Add(plan.Stops[unplacedAt++]);
			}
			result.Add(group);
		}
		return result;
	}

	private static double[] BuildDistanceMatrix(List<RouteStop> stops)
	{
		int n = stops.Count;
		double[] dist = new double[n * n];
		for (int i = 0; i < n; i++)
		{
			RouteStop a = stops[i];
			int row = i * n;
			for (int j = i + 1; j < n; j++)
			{
				double d = Distance(a, stops[j]);
				dist[row + j] = d;
				dist[j * n + i] = d;
			}
		}
		return dist;
	}

	private static double[] BuildStartDistances(List<RouteStop> stops, RouteStop start)
	{
		int n = stops.Count;
		double[] dist = new double[n];
		for (int i = 0; i < n; i++)
		{
			dist[i] = Distance(start, stops[i]);
		}
		return dist;
	}

	private static int[] NearestNeighbourMatrix(int n, double[] dist, double[] fromStart)
	{
		int[] order = new int[n];
		bool[] used = new bool[n];
		int pos = 0;
		int current;
		if (fromStart == null)
		{
			current = 0;
			used[0] = true;
			order[pos++] = 0;
		}
		else
		{
			int best = 0;
			double bestDistance = fromStart[0];
			for (int i = 1; i < n; i++)
			{
				if (fromStart[i] < bestDistance)
				{
					best = i;
					bestDistance = fromStart[i];
				}
			}
			current = best;
			used[best] = true;
			order[pos++] = best;
		}
		while (pos < n)
		{
			int row = current * n;
			int best = -1;
			double bestDistance = double.PositiveInfinity;
			for (int i = 0; i < n; i++)
			{
				if (used[i])
				{
					continue;
				}
				double d = dist[row + i];
				if (best < 0 || d < bestDistance)
				{
					best = i;
					bestDistance = d;
				}
			}
			current = best;
			used[best] = true;
			order[pos++] = best;
		}
		return order;
	}

	private static void TwoOptMatrix(int[] order, double[] dist, double[] fromStart, long deadline)
	{
		int n = order.Length;
		int passes = 0;
		bool improved = true;
		while (improved && passes++ < 10 * n + 10)
		{
			improved = false;
			for (int i = 0; i < n - 1 && !Expired(deadline); i++)
			{
				int beforeIdx = i - 1;
				int beforeRow = beforeIdx >= 0 ? order[beforeIdx] * n : -1;
				int oi = order[i];
				double legBeforeI = beforeIdx >= 0 ? dist[beforeRow + oi] : (fromStart != null ? fromStart[oi] : 0.0);
				for (int j = i + 1; j < n; j++)
				{
					int oj = order[j];
					int afterIdx = j + 1;
					double legJAfter = afterIdx < n ? dist[oj * n + order[afterIdx]] : 0.0;
					double now = legBeforeI + legJAfter;
					double legBeforeJ = beforeIdx >= 0 ? dist[beforeRow + oj] : (fromStart != null ? fromStart[oj] : 0.0);
					double legIAfter = afterIdx < n ? dist[oi * n + order[afterIdx]] : 0.0;
					double reversed = legBeforeJ + legIAfter;
					if (reversed < now - MinimumGainMeters)
					{
						Array.Reverse(order, i, j - i + 1);
						oi = order[i];
						legBeforeI = beforeIdx >= 0 ? dist[beforeRow + oi] : (fromStart != null ? fromStart[oi] : 0.0);
						improved = true;
					}
				}
			}
		}
	}

	private static double LengthMatrix(int[] order, double[] dist, double[] fromStart)
	{
		int n = order.Length;
		double total = fromStart != null ? fromStart[order[0]] : 0.0;
		for (int i = 1; i < n; i++)
		{
			total += dist[order[i - 1] * n + order[i]];
		}
		return total;
	}

	private static double Distance(RouteStop a, RouteStop b) => GeoMath.Meters(a.Latitude.Value, a.Longitude.Value, b.Latitude.Value, b.Longitude.Value);
}
