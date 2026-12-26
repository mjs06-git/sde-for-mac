using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Gis.Formats;
using Sde.TestSupport;

namespace Sde.Tests.Data;

/// <summary>Event archive: one event saved as its own database, with its Mac-only rows, leaving this database alone.</summary>
public class EventArchiveTests
{
	private sealed class Setup : IDisposable
	{
		public Setup()
		{
			Office = new TempDatabase();
			SdeStore s = Office.Store;
			s.UserName = "Office";
			s.SetTaxFactors(new Dictionary<int, decimal> { [2026] = 1.07m });
			Ranch = SampleCases.RanchFlood(s);
			Mill = SampleCases.RanchFlood(s);
			Other = SampleCases.RanchFlood(s);
			// Ranch's structure also has a second visit that belongs to the other event.
			Visit = s.CreateAssessment(Ranch.Property.PropertyID, applyDefaults: false);
			Flood = s.SaveEvent(new EventRecord { Name = "September flood" });
			Storm = s.SaveEvent(new EventRecord { Name = "October storm" });
			s.SetEvent(new[] { Ranch.Assessment.AssessmentID, Mill.Assessment.AssessmentID }, Flood.EventID);
			s.SetEvent(new[] { Other.Assessment.AssessmentID, Visit.Assessment.AssessmentID }, Storm.EventID);
			Directory.CreateDirectory(s.AttachmentsFolder);
			File.WriteAllText(Path.Combine(s.AttachmentsFolder, "front.jpg"), "photo");
			File.WriteAllText(Path.Combine(s.AttachmentsFolder, "other.jpg"), "photo");
			Ranch.Attachments.Add(new AttachmentRecord { FileName = "front.jpg", Active = true, AttachmentType = "Photo", DefaultImage = true });
			s.SaveAssessment(Ranch);
			Other.Attachments.Add(new AttachmentRecord { FileName = "other.jpg", Active = true, AttachmentType = "Photo", DefaultImage = true });
			s.SaveAssessment(Other);
			string pdf = Path.Combine(Office.Folder, "ec.pdf");
			File.WriteAllText(pdf, "ec");
			s.AddDocument(Ranch.Property.PropertyID, pdf, "ElevationCertificate", "Ranch EC");
			s.AddDocument(Other.Property.PropertyID, pdf, "Permit", "Other permit");
			s.SetStatus(Ranch.Assessment.AssessmentID, AssessmentStatus.Reviewed);
			s.AddReviewComment(Ranch.Assessment.AssessmentID, "Check the basement");
			s.AddReviewComment(Other.Assessment.AssessmentID, "Other comment");
			Target = Path.Combine(Office.Folder, "archive", "September flood.sqlite");
		}

		public TempDatabase Office { get; }
		public AssessmentFile Ranch { get; }
		public AssessmentFile Mill { get; }
		public AssessmentFile Other { get; }
		public AssessmentFile Visit { get; }
		public EventRecord Flood { get; }
		public EventRecord Storm { get; }
		public string Target { get; }
		public Guid RanchId => Ranch.Assessment.AssessmentID;

		public void Dispose() => Office.Dispose();
	}

	private static int Count(SdeStore s, string sql) => s.Database.Read(c => Dapper.SqlMapper.ExecuteScalar<int>(c, sql));

	[Fact]
	public void Archive_HoldsTheEventAndItsMacOnlyRows_AndGivesTheSameResults()
	{
		using Setup t = new Setup();
		EventArchiveResult r = EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target);

		Assert.True(File.Exists(t.Target));
		Assert.False(File.Exists(t.Target + ".partial"));
		Assert.Equal((2, 2, 1, 1), (r.Assessments, r.Structures, r.Photos, r.Documents));
		Assert.True(r.HistoryRows > 0);

		SdeStore archive = new SdeStore(SdeDatabase.Open(t.Target));
		Assert.Equal("ok", BackupService.Check(t.Target));
		Assert.Equal(new[] { t.RanchId, t.Mill.Assessment.AssessmentID }.OrderBy(x => x), archive.LoadAllAssessments().Select(f => f.Assessment.AssessmentID).OrderBy(x => x));
		Assert.Null(archive.LoadAssessment(t.Other.Assessment.AssessmentID));
		Assert.Equal(new[] { t.Flood.EventID }, archive.GetEvents().Select(e => e.EventID));
		Assert.Equal(AssessmentStatus.Reviewed, archive.GetStatus(t.RanchId).Value);
		Assert.Single(archive.GetReviewComments(t.RanchId));
		Assert.Empty(archive.GetReviewComments(t.Other.Assessment.AssessmentID));
		Assert.Equal(1, Count(archive, "SELECT COUNT(*) FROM Document"));
		Assert.Equal(Count(t.Office.Store, $"SELECT COUNT(*) FROM EditHistory WHERE AssessmentID = '{t.RanchId}' OR AssessmentID = '{t.Mill.Assessment.AssessmentID}'"),
			Count(archive, "SELECT COUNT(*) FROM EditHistory WHERE AssessmentID IS NOT NULL"));
		Assert.True(File.Exists(Path.Combine(archive.AttachmentsFolder, "front.jpg")));
		Assert.False(File.Exists(Path.Combine(archive.AttachmentsFolder, "other.jpg")));
		Assert.Equal(1, Directory.GetFiles(archive.Database.DocumentsFolder).Length);

		// The settings that affect results come along, so the same numbers come out on their own.
		Assert.Equal(1.07m, archive.GetTaxFactors()[2026]);
		foreach (Guid id in new[] { t.RanchId, t.Mill.Assessment.AssessmentID })
		{
			decimal? before = t.Office.Store.LoadAssessment(id).Assessment.PercentDamage;
			AssessmentFile again = archive.LoadAssessment(id);
			archive.Calculator.Recalculate(again);
			Assert.Equal(before, again.Assessment.PercentDamage);
		}
	}

	[Fact]
	public void Archive_KeepsNoOtherEventsData_InCustomFieldsSettingsOrFreePages()
	{
		using Setup t = new Setup();
		SdeStore s = t.Office.Store;
		t.Other.Property.OwnerLastName = "Quillfeather";
		s.SaveAssessment(t.Other);
		Guid field = Guid.NewGuid();
		string ranchBatch = s.Database.Read(c => Dapper.SqlMapper.ExecuteScalar<string>(c,
			"SELECT BatchId FROM EditHistory WHERE AssessmentID = @id AND BatchId IS NOT NULL LIMIT 1", new { id = t.RanchId }))
			?? throw new InvalidOperationException("The sample has no batch on Ranch.");
		s.Database.InTransaction((c, tx) => Dapper.SqlMapper.Execute(c, """
			INSERT INTO CustomField (CustomFieldID, CustomField) VALUES (@field, 'Permit');
			INSERT INTO CustomField_Results (ObjectIdentifier, CustomFieldID, Result, ResultType)
				VALUES (@ranch, @field, 'P-1', 'property'), (@other, @field, 'P-2 Quillfeather', 'property'), (@otherVisit, @field, 'P-3', 'assessment');
			INSERT INTO MacSetting (Key, Value) VALUES ('Merge.elsewhere', @merge), ('Reverted.elsewhere', ''), ('Reverted.' || @ranchBatch, '');
			""", new
		{
			field, ranch = t.Ranch.Property.PropertyID, other = t.Other.Property.PropertyID, otherVisit = t.Other.Assessment.AssessmentID,
			merge = "{\"MergePropertyID\":\"" + t.Other.Property.PropertyID + "\",\"Owner\":\"Quillfeather\"}", ranchBatch,
		}, tx));
		s.Database.Read(c => Dapper.SqlMapper.Execute(c, "PRAGMA wal_checkpoint(TRUNCATE)"));
		string source = Path.Combine(t.Office.Folder, "source.sqlite");
		s.Database.Read(c => Dapper.SqlMapper.Execute(c, "VACUUM INTO @source", new { source }));

		EventArchive.Write(s, t.Flood.EventID, t.Target);

		SdeStore archive = new SdeStore(SdeDatabase.Open(t.Target));
		Assert.Equal(new[] { "P-1" }, archive.Database.Read(c => Dapper.SqlMapper.Query<string>(c, "SELECT Result FROM CustomField_Results")));
		Assert.Equal(new[] { "Reverted." + ranchBatch }, archive.Database.Read(c => Dapper.SqlMapper.Query<string>(c,
			"SELECT Key FROM MacSetting WHERE Key LIKE 'Merge.%' OR Key LIKE 'Reverted.%'")));
		Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
		Assert.DoesNotContain("Quillfeather", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(t.Target)));
		Assert.True(new FileInfo(t.Target).Length < new FileInfo(source).Length);
	}

	[Fact]
	public void Archive_CopiesASharedStructure_AndLeavesItHere()
	{
		using Setup t = new Setup();
		Guid shared = t.Ranch.Property.PropertyID;
		EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target);

		SdeStore archive = new SdeStore(SdeDatabase.Open(t.Target));
		Assert.NotNull(archive.GetProperty(shared));
		Assert.Null(archive.LoadAssessment(t.Visit.Assessment.AssessmentID));   // the other event's visit is not copied
		Assert.NotNull(t.Office.Store.GetProperty(shared));
		Assert.NotNull(t.Office.Store.LoadAssessment(t.Visit.Assessment.AssessmentID));
	}

	[Fact]
	public void Archive_KeepsOnlyTheEventsAssignmentsAndAllEventAssignments()
	{
		using Setup t = new Setup();
		SdeStore s = t.Office.Store;
		Guid shared = t.Ranch.Property.PropertyID;
		TeamRecord team = s.SaveTeam(new TeamRecord { Name = "Team" });
		AssignmentRecord flood = Assert.Single(s.AssignToTeam(new[] { shared }, team.TeamID, eventId: t.Flood.EventID));
		AssignmentRecord storm = Assert.Single(s.AssignToTeam(new[] { shared }, team.TeamID, eventId: t.Storm.EventID));
		AssignmentRecord all = Assert.Single(s.AssignToTeam(new[] { shared }, team.TeamID));

		EventArchive.Write(s, t.Flood.EventID, t.Target);

		SdeStore archive = new SdeStore(SdeDatabase.Open(t.Target));
		Assert.Null(archive.GetAssignment(storm.AssignmentID));
		Assert.Equal(t.Flood.EventID, archive.GetAssignment(flood.AssignmentID).EventID);
		Assert.Null(archive.GetAssignment(all.AssignmentID).EventID);
		Assert.Equal(t.Storm.EventID, s.GetAssignment(storm.AssignmentID).EventID);
	}

	[Fact]
	public void Archive_OwnsADistinctIdentityForLayersAndBackups()
	{
		using Setup t = new Setup();
		SdeDatabase source = t.Office.Database;
		Guid sourceId = source.DatabaseId;
		LayersStore liveLayers = LayersStore.Open(source.LayersPath, sourceId);
		liveLayers.SetMetadata("label", "Test map");
		string path = Path.Combine(Path.GetDirectoryName(t.Target)!, Path.GetFileName(source.FilePath));

		EventArchive.Write(t.Office.Store, t.Flood.EventID, path);

		SdeDatabase archive = SdeDatabase.Open(path);
		Guid archiveId = archive.DatabaseId;
		Assert.NotEqual(Guid.Empty, archiveId);
		Assert.NotEqual(sourceId, archiveId);
		Assert.Equal(sourceId, SdeDatabase.Open(source.FilePath).DatabaseId);
		string backups = Path.Combine(t.Office.Folder, "backups");
		Assert.NotEqual(new BackupService(source, folder: backups).BackupsFolder, new BackupService(archive, folder: backups).BackupsFolder);
		LayersStore layers = LayersStore.Open(archive.LayersPath, archiveId);
		Assert.Equal(archiveId, layers.StoredDatabaseId);
		Assert.Equal("Test map", layers.GetMetadata("label"));
		Assert.Equal(sourceId.ToString("D"), liveLayers.GetMetadata(LayersStore.DatabaseIdKey));
	}

	[Fact]
	public void Archive_DropsCrossEventUiSettings()
	{
		using Setup t = new Setup();
		SdeStore s = t.Office.Store;
		Guid[] pins = { t.Ranch.Property.PropertyID, t.Other.Property.PropertyID };
		s.SetSetting("Ui.Event", t.Storm.EventID.ToString("D"));
		s.SetSetting("Ui.EventScope", t.Storm.EventID.ToString("D"));
		s.SetSetting("Ui.RevertedAiChanges", new[] { "other-event-batch" });
		s.SetSetting("Pinned.Structures", pins);
		s.SetSetting("Ui.PinnedStructures", pins);

		EventArchive.Write(s, t.Flood.EventID, t.Target);

		SdeStore archive = new SdeStore(SdeDatabase.Open(t.Target));
		Assert.Equal(0, Count(archive, """
			SELECT COUNT(*) FROM MacSetting WHERE Key IN ('Ui.Event', 'Ui.EventScope',
			'Ui.RevertedAiChanges', 'Pinned.Structures', 'Ui.PinnedStructures')
			"""));
		Assert.Equal(pins, s.GetSetting<Guid[]>("Pinned.Structures"));
		Assert.Equal(t.Storm.EventID.ToString("D"), s.GetSetting<string>("Ui.Event"));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Archive_RefusesTheLiveDatabaseFolder(bool alias)
	{
		if (alias && OperatingSystem.IsWindows())
		{
			return;
		}
		using Setup t = new Setup();
		string folder = t.Office.Folder;
		if (alias)
		{
			folder = Path.Combine(folder, "alias");
			Directory.CreateSymbolicLink(folder, t.Office.Folder);
		}
		string path = Path.Combine(folder, "archive.sqlite");

		IOException ex = Assert.Throws<IOException>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, path));

		Assert.Contains("own folder", ex.Message);
		Assert.False(File.Exists(path));
		Assert.False(File.Exists(path + ".partial"));
		Assert.Equal(2, t.Office.Store.AssessmentsInEvent(t.Flood.EventID).Count);
	}

	[Fact]
	public void Archive_RefusesAFolderAlreadyUsedByAnotherDatabase()
	{
		using Setup t = new Setup();
		SdeDatabase other = SdeDatabase.Create(Path.Combine(Path.GetDirectoryName(t.Target)!, "other.sqlite"));

		IOException ex = Assert.Throws<IOException>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target));

		Assert.Contains("own folder", ex.Message);
		Assert.False(File.Exists(t.Target));
		Assert.Empty(Directory.GetFiles(other.AttachmentsFolder));
	}

	[Fact]
	public void Archive_LeavesThisDatabaseUnchanged_WithoutTheMoveOption()
	{
		using Setup t = new Setup();
		(int, int) counts = t.Office.Store.Counts();
		int history = Count(t.Office.Store, "SELECT COUNT(*) FROM EditHistory");
		EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target);

		Assert.Equal(counts, t.Office.Store.Counts());
		Assert.Equal(history, Count(t.Office.Store, "SELECT COUNT(*) FROM EditHistory"));
		Assert.Empty(t.Office.Store.GetDeletedItems());
		Assert.Equal(2, t.Office.Store.AssessmentsInEvent(t.Flood.EventID).Count);
	}

	[Fact]
	public void MovingToRecentlyDeleted_CanBeUndone_AndSkipsFinalAssessments()
	{
		using Setup t = new Setup();
		t.Office.Store.SetStatus(t.Mill.Assessment.AssessmentID, AssessmentStatus.Final);
		EventArchiveResult r = EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target);

		EventArchiveMove move = EventArchive.MoveToRecentlyDeleted(t.Office.Store, r.AssessmentIds);

		Assert.Equal(1, move.Moved);
		Assert.Single(move.Left);
		DeletedItemRecord item = Assert.Single(t.Office.Store.GetDeletedItems());
		Assert.Equal(t.RanchId, item.AssessmentID);
		Assert.NotNull(t.Office.Store.GetProperty(t.Ranch.Property.PropertyID));   // structures stay
		t.Office.Store.Restore(item.ItemKey);
		Assert.NotNull(t.Office.Store.LoadAssessment(t.RanchId));
		Assert.Empty(t.Office.Store.GetDeletedItems());
	}

	[Fact]
	public void AFailedWrite_LeavesNoFileAndChangesNothing()
	{
		using Setup t = new Setup();
		(int, int) counts = t.Office.Store.Counts();
		string blocker = Path.Combine(t.Office.Folder, "blocker");
		File.WriteAllText(blocker, "a file where a folder should be");

		Assert.ThrowsAny<Exception>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, Path.Combine(blocker, "archive.sqlite")));
		Assert.Equal(counts, t.Office.Store.Counts());
		Assert.Empty(t.Office.Store.GetDeletedItems());
		Assert.Equal(new[] { "blocker" }, Directory.GetFileSystemEntries(t.Office.Folder).Select(Path.GetFileName).Where(n => n == "blocker"));
	}

	[Fact]
	public void AStoppedWrite_RemovesWhatItWrote()
	{
		using Setup t = new Setup();
		using CancellationTokenSource stop = new CancellationTokenSource();
		Progress stopAtFiles = new Progress(stop);

		Assert.Throws<OperationCanceledException>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target, stopAtFiles, stop.Token));
		Assert.False(File.Exists(t.Target));
		Assert.False(File.Exists(t.Target + ".partial"));
		Assert.Empty(Directory.GetFiles(Path.Combine(t.Office.Folder, "archive"), "*", SearchOption.AllDirectories));
	}

	[Fact]
	public void ALayersFileFromAnEarlierArchive_IsRefusedAndLeftAlone()
	{
		using Setup t = new Setup();
		LayersStore.Open(t.Office.Database.LayersPath, t.Office.Database.DatabaseId).SetMetadata("label", "Test map");
		string earlier = t.Target + ".layers.gpkg";
		Directory.CreateDirectory(Path.GetDirectoryName(t.Target)!);
		File.WriteAllText(earlier, "an earlier archive's layers");

		IOException ex = Assert.Throws<IOException>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target));
		Assert.Contains(earlier, ex.Message);
		Assert.Equal("an earlier archive's layers", File.ReadAllText(earlier));
		Assert.False(File.Exists(t.Target));
	}

	[Fact]
	public void ArchiveOfAnEmptyEvent_Refuses_AndAnExistingFileIsNeverReplaced()
	{
		using Setup t = new Setup();
		EventRecord empty = t.Office.Store.SaveEvent(new EventRecord { Name = "Empty" });
		Assert.Throws<InvalidOperationException>(() => EventArchive.Write(t.Office.Store, empty.EventID, t.Target));
		Directory.CreateDirectory(Path.GetDirectoryName(t.Target)!);
		File.WriteAllText(t.Target, "mine");
		Assert.Throws<IOException>(() => EventArchive.Write(t.Office.Store, t.Flood.EventID, t.Target));
		Assert.Equal("mine", File.ReadAllText(t.Target));
	}

	/// <summary>Asks to stop as soon as the files start copying.</summary>
	private sealed class Progress(CancellationTokenSource stop) : IProgress<(int Done, int Total, string Step)>
	{
		public void Report((int Done, int Total, string Step) value)
		{
			if (value.Step.StartsWith("Checking", StringComparison.Ordinal) || value.Total > 0)
			{
				stop.Cancel();
			}
		}
	}
}
