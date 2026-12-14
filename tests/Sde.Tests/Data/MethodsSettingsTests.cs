using Dapper;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Depth;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Each database's Methods settings (v4): stored, and used by the quality checks and the depth tool.</summary>
public class MethodsSettingsTests
{
	[Fact]
	public void UntilChanged_TheDefaultsAreUsed_AndRestoringPutsThemBack()
	{
		using TempDatabase t = new TempDatabase();
		Assert.Equal(50m, t.Store.GetMethods().SubstantialPercent);
		Assert.Equal(40m, t.Store.GetMethods().ClosePercent);
		Assert.Equal(new QaOptions().NearThresholdMargin, t.Store.GetMethods().Qa.NearThresholdMargin);
		Assert.Equal(new HighWaterMarkOptions().RadiusMeters, t.Store.GetMethods().Marks.RadiusMeters);

		t.Store.SetMethods(new MethodsSettings { SubstantialPercent = 40m, ClosePercent = 30m, Qa = new QaOptions { NearThresholdMargin = 3m }, Marks = new HighWaterMarkOptions { RadiusMeters = 250 } });
		MethodsSettings m = t.Store.GetMethods();
		Assert.Equal((40m, 30m, 3m, 250d), (m.SubstantialPercent, m.ClosePercent, m.Qa.NearThresholdMargin, m.Marks.RadiusMeters));
		Assert.Equal(new QaOptions().MadLimit, m.Qa.MadLimit);

		t.Store.SetMethods(null);
		Assert.Equal(50m, t.Store.GetMethods().SubstantialPercent);
	}

	[Theory]
	[InlineData(60, 40, 50, 40)]
	[InlineData(0, 40, 50, 40)]
	[InlineData(40, 45, 40, 30)]
	[InlineData(30, 30, 30, 20)]
	[InlineData(5, -1, 5, 0)]
	public void AStoredThreshold_CanOnlyBeStricterThanTheNfips(double substantial, double close, double expectedSubstantial, double expectedClose)
	{
		using TempDatabase t = new TempDatabase();
		t.Store.SetMethods(new MethodsSettings { SubstantialPercent = (decimal)substantial, ClosePercent = (decimal)close });
		MethodsSettings m = t.Store.GetMethods();
		Assert.Equal((decimal)expectedSubstantial, m.SubstantialPercent);
		Assert.Equal((decimal)expectedClose, m.ClosePercent);
	}

	[Fact]
	public void TheQualityChecks_UseTheDatabasesThresholdAndMargin()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		decimal percent = t.Store.LoadAssessment(f.Assessment.AssessmentID).Assessment.PercentDamage.Value;
		List<QaFinding> Near() => QaRules.Check(t.Store.LoadQaInput(new[] { f.Assessment.AssessmentID }))
			.Where(x => x.RuleId == QaRuleIds.NearThreshold).ToList();

		// A community threshold some way from the sample's percent, so a wide margin reaches it and a narrow one doesn't.
		decimal threshold = percent >= 30m ? 20m : 45m;
		decimal gap = Math.Abs(percent - threshold);
		t.Store.SetMethods(new MethodsSettings { SubstantialPercent = threshold, ClosePercent = 0m, Qa = new QaOptions { NearThresholdMargin = gap + 1m } });
		Assert.Contains(threshold.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "% threshold", Assert.Single(Near()).Message);
		t.Store.SetMethods(new MethodsSettings { SubstantialPercent = threshold, ClosePercent = 0m, Qa = new QaOptions { NearThresholdMargin = gap - 1m } });
		Assert.Empty(Near());
	}

	[Fact]
	public void TheDepthTool_UsesTheDatabasesSearchRadius()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		t.Store.Apply(f.Assessment.AssessmentID, x =>
		{
			x.Property.Latitude = 39.7m;
			x.Property.Longitude = -84.2m;
			x.Property.Datum = "NAVD88";
			x.Property.FirstFloorElevation = 740m;
		});
		// One mark 600 m north: inside the default 1,000 m radius, outside a 500 m one.
		HighWaterMark[] marks = { new HighWaterMark { Latitude = 39.7 + 600 / 111195.0, Longitude = -84.2, ElevationFt = 742.5m, DatumName = "NAVD88", Quality = 2 } };
		Guid[] ids = { f.Assessment.AssessmentID };

		Assert.True(Assert.Single(DepthFromMarks.Propose(t.Store, ids, marks)).CanApply);
		t.Store.SetMethods(new MethodsSettings { Marks = new HighWaterMarkOptions { RadiusMeters = 500 } });
		Assert.False(Assert.Single(DepthFromMarks.Propose(t.Store, ids, marks)).CanApply);
	}

	[Theory]
	[InlineData(45, 47.0, "Not Substantially Damaged", true)]    // a stricter threshold reaches a building FEMA calls not substantial
	[InlineData(45, 44.0, "Not Substantially Damaged", false)]
	[InlineData(50, 50.0, "Not Substantially Damaged", false)]   // 49.96% shown as 50.0: FEMA compares the unrounded result
	[InlineData(50, 75.0, "Substantially Damaged", true)]
	public void ComplianceCases_FollowTheDatabasesThreshold(int threshold, double percent, string message, bool opens)
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		t.Store.SetMethods(new MethodsSettings { SubstantialPercent = threshold, ClosePercent = threshold - 10 });
		t.Database.InTransaction((c, tx) => c.Execute("UPDATE Assessment SET PercentDamage = @percent, DamageMessage = @message WHERE AssessmentID = @id",
			new { percent = (decimal)percent, message, id = f.Assessment.AssessmentID }, tx));

		if (opens)
		{
			Assert.NotNull(t.Store.OpenComplianceCase(f.Assessment.AssessmentID));
		}
		else
		{
			InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => t.Store.OpenComplianceCase(f.Assessment.AssessmentID));
			Assert.Contains($"{threshold}% or more", refused.Message);
		}
	}
}
