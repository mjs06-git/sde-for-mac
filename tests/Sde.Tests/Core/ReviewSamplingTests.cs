using Sde.Core.Quality;

namespace Sde.Tests.Core;

/// <summary>The random sample for second review: how many, from whom, and that the draw can be repeated.</summary>
public class ReviewSamplingTests
{
	private static List<(Guid, string)> Candidates(params (string Inspector, int Count)[] groups) =>
		groups.SelectMany(g => Enumerable.Range(0, g.Count).Select(_ => (Guid.NewGuid(), g.Inspector))).ToList();

	[Theory]
	[InlineData(0, 10, 0)]
	[InlineData(1, 10, 1)]
	[InlineData(12, 10, 1)]
	[InlineData(25, 10, 3)]
	[InlineData(20, 10, 2)]
	[InlineData(4, 100, 4)]
	[InlineData(3, 250, 3)]
	public void PickCount_IsTheRoundedShare_AtLeastOne_NeverMoreThanThereAre(int count, int share, int expected) =>
		Assert.Equal(expected, ReviewSampling.PickCount(count, share));

	[Fact]
	public void Pick_TakesTheShareOfEachInspector_CaseAndBlanksAside()
	{
		List<(Guid, string)> all = Candidates(("Ann", 20), ("ann ", 10), ("Bob", 5), (null, 3), (" ", 4));
		List<Guid> picked = ReviewSampling.Pick(all, 10m, 1);
		// Ann 30 -> 3, Bob 5 -> 1 (at least one), the blank names 7 -> 1.
		Assert.Equal(5, picked.Count);
		Assert.Equal(5, picked.Distinct().Count());
		Dictionary<Guid, string> who = all.ToDictionary(c => c.Item1, c => (c.Item2 ?? "").Trim().ToLowerInvariant());
		Assert.Equal(new[] { "", "ann", "ann", "ann", "bob" }, picked.Select(id => who[id]).Order());
	}

	[Fact]
	public void Pick_IsRepeatableForTheSameSeed_AndNotTiedToTheOrderOfTheCandidates()
	{
		List<(Guid, string)> all = Candidates(("Ann", 40), ("Bob", 40));
		List<Guid> first = ReviewSampling.Pick(all, 10m, 42);
		Assert.Equal(first.Order(), ReviewSampling.Pick(all, 10m, 42).Order());
		Assert.Equal(first.Order(), ReviewSampling.Pick(Enumerable.Reverse(all), 10m, 42).Order());
		Assert.NotEqual(first.Order(), ReviewSampling.Pick(all, 10m, 43).Order());
	}

	[Fact]
	public void Seed_IsStable_AndChangesWithTheEventAndTheTime()
	{
		Guid e = new Guid("11111111-2222-3333-4444-555555555555");
		DateTime t = new DateTime(2026, 9, 20, 10, 30, 0);
		Assert.Equal(ReviewSampling.Seed(e, t), ReviewSampling.Seed(e, t));
		Assert.NotEqual(ReviewSampling.Seed(e, t), ReviewSampling.Seed(e, t.AddMinutes(1)));
		Assert.NotEqual(ReviewSampling.Seed(e, t), ReviewSampling.Seed(null, t));
	}
}
