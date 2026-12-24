using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.Tests.Data;

/// <summary>The connection settings, PRAGMA optimize when a database closes, and one-snapshot loading of a single assessment.</summary>
public class ConnectionTuningTests
{
	[Fact]
	public void Connections_get_a_16_MB_cache_and_keep_WAL_with_full_synchronous()
	{
		using TempDatabase t = new TempDatabase();
		using SqliteConnection c = t.Database.Connect();
		Assert.Equal(-16384, c.ExecuteScalar<int>("PRAGMA cache_size"));
		Assert.Equal("wal", c.ExecuteScalar<string>("PRAGMA journal_mode"));
		Assert.Equal(2, c.ExecuteScalar<int>("PRAGMA synchronous"));
	}

	[Fact]
	public void SQLite_keeps_no_memory_statistics_so_threads_do_not_share_a_lock()
	{
		using TempDatabase t = new TempDatabase();
		using SqliteConnection c = t.Database.Connect();
		Assert.Equal(0, SQLitePCL.raw.sqlite3_memory_used());
	}

	[Fact]
	public void Optimize_succeeds_on_an_open_database_and_never_throws_on_a_read_only_or_missing_one()
	{
		using TempDatabase t = new TempDatabase();
		Community.Populate(t.Store, 20);
		Assert.True(t.Database.TryOptimize(out string error), error);

		SdeDatabase readOnly = SdeDatabase.OpenReadOnly(t.Database.FilePath);
		_ = readOnly.TryOptimize(out _);

		SdeDatabase gone = SdeDatabase.OpenReadOnly(t.Database.FilePath);
		t.Dispose();
		Assert.False(gone.TryOptimize(out string missing));
		Assert.False(string.IsNullOrEmpty(missing));
	}

	[Fact]
	public void Optimize_after_the_file_moved_does_not_create_an_empty_one_at_the_old_path()
	{
		using TempDatabase t = new TempDatabase();
		string old = t.Database.FilePath;
		string moved = old + ".moved";
		File.Move(old, moved);
		Assert.False(t.Database.TryOptimize(out _));
		Assert.False(File.Exists(old));
		File.Move(moved, old);
	}

	[Fact]
	public void LoadAssessment_returns_what_LoadAssessments_does_for_the_same_id()
	{
		using TempDatabase t = new TempDatabase();
		Community.Populate(t.Store, 5);
		Guid id = t.Store.ListStructures().First(s => s.AssessmentID != null).AssessmentID.Value;

		AssessmentFile one = t.Store.LoadAssessment(id);
		AssessmentFile many = t.Store.LoadAssessments(new[] { id }).Single();

		Assert.Equal(many.Assessment.AssessmentID, one.Assessment.AssessmentID);
		Assert.Equal(many.Property.PropertyID, one.Property.PropertyID);
		Assert.Equal(many.CostAdjustments.Count, one.CostAdjustments.Count);
		Assert.Equal(many.ElementPercentages.Count, one.ElementPercentages.Count);
		Assert.Equal(many.Attachments.Count, one.Attachments.Count);
		Assert.Null(t.Store.LoadAssessment(Guid.NewGuid()));
	}
}
