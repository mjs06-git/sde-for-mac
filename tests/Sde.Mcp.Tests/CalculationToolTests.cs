using System.Text.Json;
using Sde.Core.Assessments;
using Sde.TestSupport;

namespace Sde.Mcp.Tests;

/// <summary>get_calculation_trace, get_margin and get_event_scenario: read-only views of FEMA's calculation.</summary>
public sealed class CalculationToolTests
{
	[Fact]
	public async Task Trace_lists_every_step_and_matches_the_stored_result()
	{
		await using McpSession s = await McpSession.StartAsync();
		AssessmentFile ranch = SampleCases.RanchFlood(s.Store);
		JsonElement t = await s.CallOkAsync("get_calculation_trace", new { assessmentId = ranch.Id().ToString() });
		List<JsonElement> steps = t.List("steps");
		Assert.Equal("BaseCost", steps[0].Str("kind"));
		Assert.Equal("PercentDamaged", steps[^1].Str("kind"));
		Assert.Equal(75.0m, steps[^1].Dec("value"));
		Assert.Contains(steps, x => x.Str("kind") == "Adjustment" && x.Str("label") == "Garage" && x.Dec("value") == 7800m);
		Assert.Equal(2, steps[^1].List("inputs").Count);
		Assert.Equal(s.Store.LoadAssessment(ranch.Id()).Assessment.TotalReplacementCost, steps.Single(x => x.Str("kind") == "ReplacementCost").Dec("value"));
	}

	[Fact]
	public async Task Margin_gives_the_repair_cost_that_flips_the_result_and_saves_nothing()
	{
		await using McpSession s = await McpSession.StartAsync();
		AssessmentFile ranch = SampleCases.RanchFlood(s.Store);
		DateTime? before = s.Store.LoadAssessment(ranch.Id()).Assessment.LastUpdate;
		JsonElement m = await s.CallOkAsync("get_margin", new { assessmentId = ranch.Id().ToString() });
		decimal building = m.Dec("buildingValue").Value;
		decimal from = m.Dec("repairCostFrom").Value;
		Assert.InRange(from / building, 0.4999m, 0.5001m);
		Assert.NotEmpty(m.List("elements"));
		Assert.Equal(before, s.Store.LoadAssessment(ranch.Id()).Assessment.LastUpdate);
	}

	[Fact]
	public async Task Margin_says_when_there_is_nothing_to_measure()
	{
		await using McpSession s = await McpSession.StartAsync();
		AssessmentFile blank = TestData.Structure(s.Store, "9");
		JsonElement m = await s.CallOkAsync("get_margin", new { assessmentId = blank.Id().ToString() });
		Assert.Contains("no margin", m.Str("note"));
	}

	[Fact]
	public async Task Scenario_counts_flips_and_refuses_bad_changes()
	{
		await using McpSession s = await McpSession.StartAsync();
		AssessmentFile ranch = SampleCases.RanchFlood(s.Store);
		DateTime? before = s.Store.LoadAssessment(ranch.Id()).Assessment.LastUpdate;
		// A 50% drop in building value leaves a substantial structure substantial; a 500% rise makes it not.
		JsonElement up = await s.CallOkAsync("get_event_scenario", new { change = "buildingValuePercent", amount = 500 });
		Assert.Equal(1, up.Int("assessments"));
		Assert.Equal(1, up.Int("substantialBefore"));
		Assert.Equal(0, up.Int("substantialAfter"));
		Assert.Equal(1, up.Int("noLongerSubstantial"));
		Assert.Single(up.List("flips"));
		JsonElement same = await s.CallOkAsync("get_event_scenario", new { change = "geographicAdjustment", amount = 0.93 });
		Assert.Empty(same.List("flips"));
		Assert.Contains("lookup ID", await s.CallErrorAsync("get_event_scenario", new { change = "depreciationRating", amount = 1 }));
		Assert.Contains("above 0", await s.CallErrorAsync("get_event_scenario", new { change = "geographicAdjustment", amount = 0 }));
		Assert.Contains("change must be", await s.CallErrorAsync("get_event_scenario", new { change = "nope", amount = 1 }));
		Assert.Equal(before, s.Store.LoadAssessment(ranch.Id()).Assessment.LastUpdate);
	}
}
