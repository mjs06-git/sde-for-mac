using Sde.Core.Assessments;
using Sde.Core.Exchange;
using Sde.Core.Records;
using Sde.Data;
using Sde.Data.Infrastructure;

namespace Sde.Tests.Data;

/// <summary>The exchange import can be stopped without leaving anything half-imported, and skips Final and checked-out assessments.</summary>
public class ImportCancellationTests
{
	/// <summary>The ranch case copied <paramref name="count"/> times, each with its own structure and new IDs.</summary>
	internal static SdeDataset Copies(SdeDataset one, int count)
	{
		SdeDataset many = new SdeDataset();
		for (int i = 0; i < count; i++)
		{
			PropertyRecord p = TableMap<PropertyRecord>.Clone(one.Properties[0]);
			p.PropertyID = Guid.NewGuid();
			AssessmentRecord a = TableMap<AssessmentRecord>.Clone(one.Assessments[0]);
			a.AssessmentID = Guid.NewGuid();
			a.PropertyID = p.PropertyID;
			many.Properties.Add(p);
			many.Assessments.Add(a);
		}
		return many;
	}

	[Fact]
	public void Cancelled_BeforeItStarts_ChangesNothing()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		ExchangeService x = new ExchangeService(t.Store);
		SdeDataset data = x.ReadDataset();
		data.Assessments[0].InspectorName = "Changed In File";
		using CancellationTokenSource cancel = new CancellationTokenSource();
		cancel.Cancel();

		Assert.Throws<OperationCanceledException>(() => x.Import(data, null, ExistingRecordAction.Overwrite, ct: cancel.Token));

		Assert.Equal("Inspector A", t.Store.LoadAssessment(f.Assessment.AssessmentID).Assessment.InspectorName);
		Assert.Equal((1, 1), t.Store.Counts());
	}

	[Fact]
	public void Cancelled_PartwayThrough_RollsEverythingBack()
	{
		using TempDatabase t = new TempDatabase();
		AssessmentFile f = SampleCases.RanchFlood(t.Store);
		ExchangeService x = new ExchangeService(t.Store);
		SdeDataset data = Copies(x.ReadDataset(), 2);
		SaveContext context = SaveContext.Batch(SaveVia.Import);
		long commits = t.Database.CommitCount;
		using CancellationTokenSource cancel = new CancellationTokenSource();
		int clockCalls = 0;
		Func<DateTime> clock = t.Store.Clock;
		t.Store.Clock = () =>
		{
			// The first two timestamps are for the new structure and assessment versions.
			// The third is for their import history, after both rows and versions have been written.
			if (++clockCalls == 3)
			{
				cancel.Cancel();
			}
			return clock();
		};

		OperationCanceledException error = Assert.Throws<OperationCanceledException>(() =>
			x.Import(data, null, ExistingRecordAction.Skip, context: context, ct: cancel.Token));

		Assert.Equal(cancel.Token, error.CancellationToken);
		Assert.Equal(3, clockCalls);
		Assert.Equal((1, 1), t.Store.Counts());
		Assert.Null(t.Store.GetProperty(data.Properties[0].PropertyID));
		Assert.Null(t.Store.LoadAssessment(data.Assessments[0].AssessmentID));
		Assert.Equal(0, t.Store.GetVersion(data.Properties[0].PropertyID));
		Assert.Equal(0, t.Store.GetVersion(data.Assessments[0].AssessmentID));
		Assert.Empty(t.Store.GetBatch(context.BatchId));
		Assert.Equal(commits, t.Database.CommitCount);
		Assert.Equal("Inspector A", t.Store.LoadAssessment(f.Assessment.AssessmentID).Assessment.InspectorName);
	}

	[Fact]
	public void FinalAndCheckedOutAssessments_AreSkippedWithAWarning_TheRestAreReplaced()
	{
		using TempDatabase t = new TempDatabase();
		SampleCases.RanchFlood(t.Store);
		ExchangeService x = new ExchangeService(t.Store);
		SdeDataset data = Copies(x.ReadDataset(), 3);
		Assert.Equal(3, x.Import(data, null, ExistingRecordAction.Skip).AssessmentsAdded);
		Guid locked = data.Assessments[0].AssessmentID, away = data.Assessments[1].AssessmentID, open = data.Assessments[2].AssessmentID;
		t.Store.SetStatus(locked, AssessmentStatus.Final);
		WorkPackages.CheckOut(t.Store, new[] { away }, Path.Combine(t.Folder, "out" + WorkPackages.Extension), "Team 1");
		foreach (AssessmentRecord a in data.Assessments)
		{
			a.InspectorName = "Changed In File";
		}

		ImportResult result = x.Import(data, null, ExistingRecordAction.Overwrite);

		Assert.Equal(1, result.AssessmentsUpdated);
		Assert.Equal(2, result.Skipped);
		Assert.Single(result.Warnings, w => w.Contains(locked.ToString()) && w.Contains("Final"));
		Assert.Single(result.Warnings, w => w.Contains(away.ToString()) && w.Contains("checked out"));
		Assert.NotEqual("Changed In File", t.Store.LoadAssessment(locked).Assessment.InspectorName);
		Assert.NotEqual("Changed In File", t.Store.LoadAssessment(away).Assessment.InspectorName);
		Assert.Equal("Changed In File", t.Store.LoadAssessment(open).Assessment.InspectorName);
	}
}
