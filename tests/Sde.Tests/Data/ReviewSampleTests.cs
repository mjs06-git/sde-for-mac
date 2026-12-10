using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Picking a sample for second review, and marking it reviewed when the assessment is next Reviewed or Final.</summary>
public class ReviewSampleTests
{
	private static List<Guid> Make(TempDatabase t, string inspector, int count)
	{
		List<Guid> ids = new List<Guid>();
		for (int i = 0; i < count; i++)
		{
			PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = (i + 1).ToString(), StreetName = inspector, StructureTypeID = 1, YearOfConstruction = 1980 });
			AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, false);
			f.Assessment.InspectorName = inspector;
			t.Store.SaveAssessment(f);
			ids.Add(f.Assessment.AssessmentID);
		}
		return ids;
	}

	[Fact]
	public void Pick_TakesAShareOfEachInspector_RecordsWhoAndWhen_AndAPickAgainDrawsNewOnes()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ann = Make(t, "Ann", 20);
		List<Guid> bob = Make(t, "Bob", 4);
		List<Guid> all = ann.Concat(bob).ToList();
		DateTime when = new DateTime(2026, 9, 20, 9, 0, 0);

		List<ReviewSampleRecord> first = t.Store.PickReviewSample(all, null, 10m, new SaveContext { User = "Reviewer R" }, when);
		Assert.Equal(3, first.Count);
		Assert.Equal(2, first.Count(r => ann.Contains(r.AssessmentID)));
		Assert.Equal(1, first.Count(r => bob.Contains(r.AssessmentID)));
		Dictionary<Guid, ReviewSampleRecord> stored = t.Store.GetReviewSamples();
		Assert.Equal(3, stored.Count);
		Assert.All(stored.Values, r => Assert.Equal(("Reviewer R", when, false), (r.PickedBy, r.PickedOn, r.IsReviewed)));
		Assert.Contains(t.Store.GetHistory(first[0].AssessmentID), h => h.Label == "Picked for second review");

		// Picked ones aren't drawn again, and Final ones never are.
		Guid final = all.First(id => !stored.ContainsKey(id));
		t.Store.SetStatus(final, AssessmentStatus.Final);
		List<ReviewSampleRecord> second = t.Store.PickReviewSample(all, null, 50m, null, when.AddHours(1));
		Assert.DoesNotContain(second, r => stored.ContainsKey(r.AssessmentID) || r.AssessmentID == final);
		Assert.Equal(3 + second.Count, t.Store.GetReviewSamples().Count);
		Assert.Throws<ArgumentException>(() => t.Store.PickReviewSample(all, null, 0m));
	}

	[Fact]
	public void ASampledAssessment_IsReviewedWhenNextMarkedReviewedOrFinal()
	{
		using TempDatabase t = new TempDatabase();
		List<Guid> ids = Make(t, "Ann", 3);
		t.Store.PickReviewSample(ids, null, 100m);
		Assert.All(t.Store.GetReviewSamples().Values, r => Assert.False(r.IsReviewed));

		t.Store.SetStatus(ids[0], AssessmentStatus.Reviewed);
		t.Store.SetStatus(ids[1], AssessmentStatus.Final);
		Dictionary<Guid, ReviewSampleRecord> samples = t.Store.GetReviewSamples();
		Assert.True(samples[ids[0]].IsReviewed);
		Assert.True(samples[ids[1]].IsReviewed);
		Assert.False(samples[ids[2]].IsReviewed);

		// Appeal doesn't count, and a sample already Reviewed when picked is reviewed by marking it again.
		t.Store.SetStatus(ids[2], AssessmentStatus.Appeal);
		Assert.False(t.Store.GetReviewSamples()[ids[2]].IsReviewed);
		Assert.Equal(1, t.Store.MarkSamplesReviewed(new[] { ids[2] }));
		Assert.Equal(0, t.Store.MarkSamplesReviewed(ids));
	}
}
