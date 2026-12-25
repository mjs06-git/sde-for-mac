using Sde.Core.Geo;

namespace Sde.Tests.Core;

public class PointIndexTests
{
	[Theory]
	[InlineData(0, 180, -180)]
	[InlineData(90, 70, -30)]
	[InlineData(-90, 0, 110)]
	public void ZeroRadiusIncludesEquivalentPositions(double latitude, double first, double second)
	{
		PointIndex<int> index = new PointIndex<int>(new[] { (1, latitude, first) }, 1);
		Assert.Equal(0, Assert.Single(index.Within(latitude, second, 0)).Meters);
	}

	[Theory]
	[InlineData(179.9999)]
	[InlineData(-179.9999)]
	public void Within_FindsNeighborsAcrossTheAntimeridian_InDistanceAndInputOrder(double longitude)
	{
		List<(int, double, double)> points = Enumerable.Range(0, 180).Select(i => (i, -40.0, i * 2.0 - 180)).ToList();
		points.AddRange(new[] { (180, 0.0, -longitude), (181, 0.0, longitude), (182, 0.0, -longitude), (183, 0.0, -longitude * 0.999) });
		PointIndex<int> index = new PointIndex<int>(points, 30);

		Assert.Equal(new[] { 181, 180, 182 }, index.Within(0, longitude, 30).Select(hit => hit.Item));
	}

	[Theory]
	[InlineData(89.999)]
	[InlineData(-89.999)]
	public void Within_FindsNearbyPointsFarApartInLongitudeAtHighLatitudes(double latitude)
	{
		PointIndex<string> index = new PointIndex<string>(new[]
		{
			("near", latitude, 45.0), ("opposite", latitude, 180.0), ("far", 0.0, 0.0),
		}, 100);

		Assert.Equal("near", Assert.Single(index.Within(latitude, 0, 100)).Item);
		Assert.Equal(new[] { "near", "opposite" }, index.Within(Math.CopySign(90, latitude), 0, 120).Select(hit => hit.Item));
	}

	[Fact]
	public void Within_HandlesGlobalRadiiOnASparseFineGrid()
	{
		PointIndex<string> index = new PointIndex<string>(new[]
		{
			("antipode", 0.0, 180.0), ("quarter", 0.0, 90.0), ("origin", 0.0, 0.0),
		}, 1);

		Assert.Equal(new[] { "origin", "quarter" }, index.Within(0, 0, 15_000_000).Select(hit => hit.Item));
		Assert.Equal(new[] { "origin", "quarter", "antipode" }, index.Within(0, 0, double.PositiveInfinity).Select(hit => hit.Item));
		Assert.Equal("origin", Assert.Single(index.Within(0, 0, 0)).Item);
		Assert.Empty(index.Within(0, 0, double.NaN));
		Assert.Empty(index.Within(0, 0, -1));
	}

	[Theory]
	[InlineData(39.94, -82.01)]
	[InlineData(0, 180)]
	[InlineData(-89.9995, 20)]
	public void WithinUnordered_FindsWhatWithinFinds_DownToTheEdgeOfTheRadius(double latitude, double longitude)
	{
		List<(int, double, double)> points = Enumerable.Range(0, 900).Select(i => (i, latitude + (i / 30 - 15) * 0.00003, longitude + (i % 30 - 15) * 0.0004)).ToList();
		PointIndex<int> index = new PointIndex<int>(points, 30);
		List<double> distances = index.Within(latitude, longitude, 1000).Where((_, i) => i % 40 == 0).Select(hit => hit.Meters).ToList();
		Assert.True(distances.Count > 5);

		// A radius of exactly one point's distance holds that point; the next smaller number does not.
		foreach (double radius in distances.SelectMany(d => new[] { d, Math.BitDecrement(d) }).Concat(new[] { -1, double.NaN, double.PositiveInfinity }))
		{
			Assert.Equal(index.Within(latitude, longitude, radius).Select(hit => hit.Item).Order(), index.WithinUnordered(latitude, longitude, radius).Order());
		}
	}

	[Fact]
	public void InvalidPositions_AreNeverIndexedOrQueried()
	{
		PointIndex<string> index = new PointIndex<string>(new[]
		{
			("invalid latitude", 91.0, 0.0), ("infinite longitude", 0.0, double.NegativeInfinity),
			("NaN latitude", double.NaN, 0.0), ("invalid longitude", 0.0, 360.0), ("valid", 0.0, 0.0),
		}, 10);

		Assert.Equal("valid", Assert.Single(index.Within(0, 0, double.PositiveInfinity)).Item);
		Assert.Empty(index.Within(double.NaN, 0, 10));
		Assert.Empty(index.Within(0, 360, 10));
	}
}
