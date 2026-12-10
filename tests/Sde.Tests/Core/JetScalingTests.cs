using System.Globalization;
using Sde.Core.Records;

namespace Sde.Tests.Core;

/// <summary>
/// How numbers are rounded and padded the way Jet stored them: half to even at the column's scale, then exactly that
/// many decimals. A wrong rounding here changes stored results and exported files, so the midpoints are tested one by one.
/// </summary>
public class JetScalingTests
{
	private static string Text(decimal d) => d.ToString(CultureInfo.InvariantCulture);

	[Theory]
	[InlineData("2.5", 0, "2")]
	[InlineData("3.5", 0, "4")]
	[InlineData("-2.5", 0, "-2")]
	[InlineData("-3.5", 0, "-4")]
	[InlineData("49.95", 1, "50.0")]
	[InlineData("49.85", 1, "49.8")]
	[InlineData("49.851", 1, "49.9")]
	[InlineData("1.00005", 4, "1.0000")]
	[InlineData("1.00015", 4, "1.0002")]
	[InlineData("1.000049999", 4, "1.0000")]
	[InlineData("39.1234565", 6, "39.123456")]
	[InlineData("39.1234575", 6, "39.123458")]
	[InlineData("1234.5", 4, "1234.5000")]
	[InlineData("0", 2, "0.00")]
	[InlineData("12", 0, "12")]
	[InlineData("922337203685477.5807", 4, "922337203685477.5807")]
	public void WithScale_RoundsHalfToEven_AndPadsToTheScale(string value, int scale, string expected)
	{
		Assert.Equal(expected, Text(JetScaling.WithScale(decimal.Parse(value, CultureInfo.InvariantCulture), scale)));
	}

	[Theory]
	[InlineData("12.5", "12.5")]
	[InlineData("  12.5 ", "12.5")]
	[InlineData("$1,234.56", "1234.56")]
	[InlineData("$ 12", "12")]
	[InlineData("-$5", "-5")]
	[InlineData("-0.25", "-0.25")]
	public void TryParse_ReadsDollarsAndThousands(string s, string expected)
	{
		Assert.True(JetScaling.TryParse(s, out decimal value));
		Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("n/a")]
	[InlineData("(5)")]
	[InlineData("1.2.3")]
	public void TryParse_RefusesWhatIsNotANumber(string s)
	{
		Assert.False(JetScaling.TryParse(s, out decimal value));
		Assert.Equal(0m, value);
	}

	[Fact]
	public void Apply_ScalesEveryMarkedColumn_AndLeavesNullsAndOtherColumnsAlone()
	{
		AssessmentRecord a = new AssessmentRecord
		{
			PercentDamage = 49.95m,
			DurationOfFlood = 2.5m,
			DepthOfFloodAboveFFE = 1.23456m,
			BaseCost = 118.75m,
			MarketAppraisal = null,
			DepthOfFlood = 3.14159m,  // no [JetScale]: kept as given
		};
		JetScaling.Apply(a);
		Assert.Equal("50.0", Text(a.PercentDamage.Value));
		Assert.Equal("2", Text(a.DurationOfFlood.Value));
		Assert.Equal("1.2346", Text(a.DepthOfFloodAboveFFE.Value));
		Assert.Equal("118.7500", Text(a.BaseCost.Value));
		Assert.Null(a.MarketAppraisal);
		Assert.Equal("3.14159", Text(a.DepthOfFlood.Value));
	}

	[Theory]
	[InlineData("1234.5", "1234.5000")]
	[InlineData("$1,234.565", "1234.5650")]
	[InlineData("0.00005", "0.0000")]
	[InlineData("0.00015", "0.0002")]
	[InlineData("n/a", "n/a")]
	[InlineData("", "")]
	[InlineData(null, null)]
	public void Apply_ScalesNumbersStoredAsText_AndKeepsOtherText(string itemCost, string expected)
	{
		ElementPercentageRecord e = JetScaling.Apply(new ElementPercentageRecord { ItemCost = itemCost });
		Assert.Equal(expected, e.ItemCost);
	}

	[Fact]
	public void Apply_ThroughABaseType_ScalesTheSame()
	{
		object record = new PropertyRecord { Latitude = 39.1234565m, SquareFootage = 1450.005m };
		JetScaling.Apply(record);
		PropertyRecord p = (PropertyRecord)record;
		Assert.Equal("39.123456", Text(p.Latitude.Value));
		Assert.Equal("1450.00", Text(p.SquareFootage.Value));
	}

	[Fact]
	public void Apply_IsIdempotent_AndNullIsNull()
	{
		AssessmentRecord a = new AssessmentRecord { PercentDamage = 49.85m };
		JetScaling.Apply(JetScaling.Apply(a));
		Assert.Equal("49.8", Text(a.PercentDamage.Value));
		Assert.Null(JetScaling.Apply<AssessmentRecord>(null));
	}
}
