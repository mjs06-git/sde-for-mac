using Dapper;
using Sde.Core.Assessments;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>
/// Two copies of SDE saving to one database file at the same moment (two Macs on a shared folder, or the app and the
/// AI assistant server). Every save must get its own version and sequence number, a save based on an old version must
/// be refused instead of overwriting, and each copy's change watcher must see the other's saves and not its own.
/// </summary>
public class TwoWritersTests
{
	private const int Rounds = 50;

	private sealed record Outcome(int Saved, int Refused, int LastSavedRound);

	/// <summary>
	/// <paramref name="rounds"/> times: an edit to the writer's own assessment, which always saves, then an edit to the
	/// shared one with the versions it was loaded at, which is refused when the other writer saved it in between.
	/// </summary>
	private static Outcome Write(SdeStore store, Guid own, Guid shared, string who, Barrier start)
	{
		start.SignalAndWait();
		int saved = 0, refused = 0, last = -1;
		for (int i = 0; i < Rounds; i++)
		{
			AssessmentFile mine = store.LoadAssessment(own);
			mine.Assessment.InspectorName = $"{who} {i}";
			store.SaveAssessment(mine);

			(AssessmentFile file, VersionStamp loaded) = store.LoadAssessmentWithStamp(shared);
			file.Assessment.CostData = $"{who} {i}";
			try
			{
				store.SaveAssessment(file, SaveContext.App.Expecting(loaded));
				saved++;
				last = i;
			}
			catch (ConcurrencyException)
			{
				refused++;
			}
		}
		return new Outcome(saved, refused, last);
	}

	[Fact]
	public async Task TwoWritersSavingAtOnce_KeepEverySave_RefuseStaleOnes_AndSeeEachOther()
	{
		using TempDatabase t = new TempDatabase();
		SdeStore a = t.Store;
		SdeStore b = new SdeStore(SdeDatabase.Open(t.Database.FilePath));
		Guid ownA = SampleCases.RanchFlood(a).Assessment.AssessmentID;
		Guid ownB = SampleCases.RanchFlood(b).Assessment.AssessmentID;
		Guid shared = SampleCases.RanchFlood(a).Assessment.AssessmentID;
		long seq = a.GetListMark().Seq;
		Dictionary<Guid, VersionStamp> before = a.GetStamps(new[] { ownA, ownB, shared });
		using ChangeWatcher watchA = new ChangeWatcher(a.Database);
		using ChangeWatcher watchB = new ChangeWatcher(b.Database);

		using Barrier start = new Barrier(2);
		Task<Outcome> runA = Task.Run(() => Write(a, ownA, shared, "A", start), TestContext.Current.CancellationToken);
		Task<Outcome> runB = Task.Run(() => Write(b, ownB, shared, "B", start), TestContext.Current.CancellationToken);
		Outcome[] outcomes = await Task.WhenAll(runA, runB);   // a busy database or any other error fails here
		Outcome outA = outcomes[0], outB = outcomes[1];
		TestContext.Current.TestOutputHelper?.WriteLine($"Shared assessment: A saved {outA.Saved} and was refused {outA.Refused}, B saved {outB.Saved} and was refused {outB.Refused}");

		// Every save of a writer's own assessment counted, and nothing else changed its structure.
		Dictionary<Guid, VersionStamp> after = a.GetStamps(new[] { ownA, ownB, shared });
		Assert.Equal(before[ownA].Assessment + Rounds, after[ownA].Assessment);
		Assert.Equal(before[ownB].Assessment + Rounds, after[ownB].Assessment);
		Assert.Equal(before[ownA].Property, after[ownA].Property);
		Assert.Equal($"A {Rounds - 1}", b.LoadAssessment(ownA).Assessment.InspectorName);
		Assert.Equal($"B {Rounds - 1}", a.LoadAssessment(ownB).Assessment.InspectorName);

		// The shared assessment: each attempt either saved or was refused, and its version counts exactly the saves.
		Assert.Equal(Rounds, outA.Saved + outA.Refused);
		Assert.Equal(Rounds, outB.Saved + outB.Refused);
		Assert.Equal(before[shared].Assessment + outA.Saved + outB.Saved, after[shared].Assessment);

		// Every version bump got its own sequence number (two writers never took the same one).
		Assert.Equal(seq + 2 * Rounds + outA.Saved + outB.Saved, a.GetListMark().Seq);

		// The shared assessment holds the last successful save, by the writer its version row names: no save was lost.
		RowVersionRecord sharedRow = Assert.Single(a.ChangesSince(seq), r => r.ObjectID == shared);
		Assert.Contains(sharedRow.WriterId, new[] { a.Database.WriterId, b.Database.WriterId });
		(string lastWriter, Outcome lastOutcome) = sharedRow.WriterId == a.Database.WriterId ? ("A", outA) : ("B", outB);
		Assert.Equal($"{lastWriter} {lastOutcome.LastSavedRound}", a.LoadAssessment(shared).Assessment.CostData);

		// Each watcher reports the other writer's saves, never its own. A save over the other's version is based on it,
		// so the shared assessment is news only to the writer that didn't save it last.
		ExternalChanges seenByA = watchA.Poll();
		ExternalChanges seenByB = watchB.Poll();
		Assert.Equal(lastWriter == "B" ? new[] { ownB, shared }.ToHashSet() : new[] { ownB }.ToHashSet(), seenByA.Assessments);
		Assert.Equal(lastWriter == "A" ? new[] { ownA, shared }.ToHashSet() : new[] { ownA }.ToHashSet(), seenByB.Assessments);
		Assert.Empty(seenByA.Properties);
		Assert.Empty(seenByB.Properties);
		Assert.False(seenByA.Unversioned || seenByB.Unversioned);
		Assert.Null(watchA.Poll());
		Assert.Null(watchB.Poll());

		// What's on disk agrees: no two RowVersion rows share a sequence number, and none was left without one.
		using Microsoft.Data.Sqlite.SqliteConnection c = t.Database.Connect();
		Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM (SELECT Seq FROM RowVersion GROUP BY Seq HAVING COUNT(*) > 1)"));
		Assert.Equal(0, c.ExecuteScalar<long>("SELECT COUNT(*) FROM RowVersion WHERE Seq IS NULL OR WriterId IS NULL"));
	}
}
