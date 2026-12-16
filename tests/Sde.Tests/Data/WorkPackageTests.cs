using Dapper;
using Microsoft.Data.Sqlite;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>Check-out and check-in between Macs (C8): a package out to the field and back.</summary>
public class WorkPackageTests
{
	private sealed class Trip : IDisposable
	{
		public Trip()
		{
			Office = new TempDatabase();
			Office.Store.UserName = "Office";
			File = SampleCases.RanchFlood(Office.Store);
			Directory.CreateDirectory(Office.Store.AttachmentsFolder);
			System.IO.File.WriteAllText(Path.Combine(Office.Store.AttachmentsFolder, "front.jpg"), "photo");
			File.Attachments.Add(new AttachmentRecord { FileName = "front.jpg", Active = true, AttachmentType = "Photo", DefaultImage = true });
			Office.Store.SaveAssessment(File);
			Office.Store.SetStatus(Id, AssessmentStatus.Reviewed);
			Office.Store.AddReviewComment(Id, "Check the basement");
			EventRecord e = Office.Store.SaveEvent(new EventRecord { Name = "September flood" });
			Office.Store.SetEvent(new[] { Id }, e.EventID);
			Field = Path.Combine(Office.Folder, "field");
			OutPath = Path.Combine(Office.Folder, "River" + WorkPackages.Extension);
			BackPath = Path.Combine(Office.Folder, "River back" + WorkPackages.Extension);
		}

		public TempDatabase Office { get; }

		public AssessmentFile File { get; }

		public Guid Id => File.Assessment.AssessmentID;

		public string Field { get; }

		public string OutPath { get; }

		public string BackPath { get; }

		public FinalSnapshotRecord CheckOutAfterReopening()
		{
			Office.Store.Clock = () => new DateTime(2026, 1, 1);
			Office.Store.SetStatus(Id, AssessmentStatus.Final);
			FinalSnapshotRecord snapshot = Assert.Single(Office.Store.GetFinalSnapshots(Id));
			Office.Store.SetStatus(Id, AssessmentStatus.Reviewed, "More work");
			WorkPackages.CheckOut(Office.Store, new[] { Id }, OutPath, "Team 1");
			return snapshot;
		}

		/// <summary>Opens the package on the "field Mac", changes the inspector name, and sends it back.</summary>
		public SdeStore WorkInTheField(Action<SdeStore> also = null)
		{
			SdeStore field = new SdeStore(SdeDatabase.Open(WorkPackages.Open(OutPath, Field))) { UserName = "Field tech" };
			field.Apply(Id, f => f.Assessment.InspectorName = "Field tech");
			also?.Invoke(field);
			WorkPackages.SendBack(field, BackPath);
			return field;
		}

		public void Dispose() => Office.Dispose();
	}

	[Fact]
	public void CheckingOut_MakesAPackage_AndTheOfficeCopyReadOnly()
	{
		using Trip trip = new Trip();
		WorkPackageManifest m = WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");

		Assert.True(File.Exists(trip.OutPath));
		Assert.Equal("Team 1", trip.Office.Store.GetCheckOut(trip.Id).CheckedOutTo);
		trip.File.Assessment.InspectorName = "Office edit";
		Assert.Throws<AssessmentCheckedOutException>(() => trip.Office.Store.SaveAssessment(trip.File));
		Assert.Throws<AssessmentCheckedOutException>(() => trip.Office.Store.SetStatus(trip.Id, AssessmentStatus.Draft));
		BulkResult bulk = trip.Office.Store.ApplyChanges(new[] { trip.Id }, new[] { new FieldChange("Assessment.InspectorName", "Bulk") }, SaveContext.Batch(SaveVia.BulkEdit));
		Assert.Equal(0, bulk.Changed);
		Assert.Throws<InvalidOperationException>(() => WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath + "2", "Team 2"));

		// The field Mac gets the assessment, its photo, its status, its comment and its event.
		SdeStore field = new SdeStore(SdeDatabase.Open(WorkPackages.Open(trip.OutPath, trip.Field)));
		Assert.Equal(m.PackageId, WorkPackages.Manifest(field).PackageId);
		AssessmentFile there = field.LoadAssessment(trip.Id);
		Assert.Equal("Inspector A", there.Assessment.InspectorName);
		Assert.True(File.Exists(field.PhotoPath(Assert.Single(there.Attachments))));
		Assert.Equal(AssessmentStatus.Reviewed, field.GetStatus(trip.Id).Value);
		Assert.Single(field.GetReviewComments(trip.Id));
		Assert.Equal("September flood", field.GetEvent(field.GetEventOf(trip.Id)!.Value).Name);
	}

	[Fact]
	public void CheckingIn_BringsTheFieldsWorkBack_WithItsHistory_Once()
	{
		using Trip trip = new Trip();
		WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");
		Guid added = Guid.Empty;
		trip.WorkInTheField(field =>
		{
			field.AddReviewComment(trip.Id, "Basement checked: 3 ft of water");
			AssessmentFile visit = field.CreateAssessment(trip.File.Property.PropertyID, applyDefaults: false);
			added = visit.Assessment.AssessmentID;
			field.SetStatus(added, AssessmentStatus.Final);
		});

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);

		Assert.Empty(result.Refused);
		Assert.Equal(1, result.CheckedIn);
		Assert.Equal(1, result.Added);
		Assert.Equal("Field tech", trip.Office.Store.LoadAssessment(trip.Id).Assessment.InspectorName);
		Assert.NotNull(trip.Office.Store.LoadAssessment(added));
		Assert.Equal("Field tech", Assert.Single(trip.Office.Store.GetFinalSnapshots(added)).CreatedBy);
		Assert.Null(trip.Office.Store.GetCheckOut(trip.Id));
		Assert.Equal(2, trip.Office.Store.GetReviewComments(trip.Id).Count);
		EditHistoryRecord change = Assert.Single(trip.Office.Store.GetBatch(result.BatchId), h => h.Field == "Assessment.InspectorName");
		Assert.Equal("Field tech", change.ChangedBy);
		Assert.Equal("Inspector A", change.OldValue);

		// Editable here again, and the same package can't be checked in twice.
		trip.File.Assessment.CostData = "After";
		trip.Office.Store.SaveAssessment(trip.Office.Store.LoadAssessment(trip.Id));
		CheckInResult again = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);
		Assert.Equal(0, again.CheckedIn);
		Assert.Contains(again.Refused, r => r.Contains("already checked in"));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CheckingIn_AFileOrHistoryFailureLeavesTheWholePackageRetryable(bool failHistory)
	{
		using Trip trip = new Trip();
		SdeStore office = trip.Office.Store;
		Guid propertyId = trip.File.Property.PropertyID;
		WorkPackages.CheckOut(office, new[] { trip.Id }, trip.OutPath, "Team 1");
		VersionStamp original = office.GetStamp(trip.Id);
		string permit = Path.Combine(trip.Office.Folder, "permit.txt");
		File.WriteAllText(permit, "Field permit");
		DocumentRecord document = null;
		trip.WorkInTheField(field =>
		{
			File.WriteAllText(Path.Combine(field.AttachmentsFolder, "front.jpg"), "Updated photo");
			File.WriteAllText(Path.Combine(field.AttachmentsFolder, "back.jpg"), "New photo");
			field.Apply(trip.Id, f => f.Attachments.Add(new AttachmentRecord { FileName = "back.jpg", Active = true, AttachmentType = "Photo" }));
			document = field.AddDocument(propertyId, permit, DocumentKinds.Permit, assessmentId: trip.Id);
			field.SetStatus(trip.Id, AssessmentStatus.Final);
		});
		string destination = office.DocumentPath(document);
		if (failHistory)
		{
			office.Database.InTransaction((c, tx) => c.Execute("""
				CREATE TRIGGER fail_history BEFORE INSERT ON EditHistory WHEN NEW.NewValue = 'Final'
				BEGIN SELECT RAISE(ABORT, 'history failed'); END
				""", transaction: tx));
			Assert.Throws<SqliteException>(() => WorkPackages.CheckIn(office, trip.BackPath));
			office.Database.InTransaction((c, tx) => c.Execute("DROP TRIGGER fail_history", transaction: tx));
		}
		else
		{
			Directory.CreateDirectory(destination);
			Assert.ThrowsAny<IOException>(() => WorkPackages.CheckIn(office, trip.BackPath));
			Directory.Delete(destination);
		}

		Assert.Equal(original, office.GetStamp(trip.Id));
		Assert.NotNull(office.GetCheckOut(trip.Id));
		Assert.Equal(AssessmentStatus.Reviewed, office.GetStatus(trip.Id).Value);
		Assert.Equal("Inspector A", office.LoadAssessment(trip.Id).Assessment.InspectorName);
		Assert.Empty(office.GetFinalSnapshots(trip.Id));
		Assert.DoesNotContain(office.GetHistory(trip.Id), h => h.Field == "Status" && h.NewValue == "Final");
		Assert.Empty(office.GetDocuments(propertyId));
		Assert.False(File.Exists(destination));
		Assert.Equal("photo", File.ReadAllText(Assert.Single(Directory.GetFiles(office.AttachmentsFolder))));

		CheckInResult result = WorkPackages.CheckIn(office, trip.BackPath);
		Assert.Empty(result.Refused);
		Assert.Equal(1, result.CheckedIn);
		Assert.Null(office.GetCheckOut(trip.Id));
		Assert.True(office.GetStamp(trip.Id).Assessment > original.Assessment);
		Assert.Equal(AssessmentStatus.Final, office.GetStatus(trip.Id).Value);
		Assert.Single(office.GetFinalSnapshots(trip.Id));
		Assert.Single(office.GetBatch(result.BatchId), h => h.Field == "Status" && h.NewValue == "Final" && h.ChangedBy == "Field tech");
		Assert.Equal("Field permit", File.ReadAllText(office.DocumentPath(Assert.Single(office.GetDocuments(propertyId)))));
		Assert.Equal("Updated photo", File.ReadAllText(Path.Combine(office.AttachmentsFolder, "front.jpg")));
		Assert.Equal("New photo", File.ReadAllText(Path.Combine(office.AttachmentsFolder, "back.jpg")));
	}

	[Fact]
	public void CheckingOut_LeavesHistoricalFinalSnapshotsAtTheOffice()
	{
		using Trip trip = new Trip();
		FinalSnapshotRecord original = trip.CheckOutAfterReopening();

		SdeStore field = new SdeStore(SdeDatabase.OpenReadOnly(WorkPackages.Open(trip.OutPath, trip.Field)));
		Assert.Equal(AssessmentStatus.Reviewed, field.GetStatus(trip.Id).Value);
		Assert.Equal(0, field.Database.Read(c => c.ExecuteScalar<int>("SELECT COUNT(*) FROM FinalSnapshot")));
		Assert.Equivalent(original, Assert.Single(trip.Office.Store.GetFinalSnapshots(trip.Id)), strict: true);
	}

	[Fact]
	public void CheckingIn_PreservesOfficeSnapshotsAndCopiesFieldSnapshotsOnce()
	{
		using Trip trip = new Trip();
		FinalSnapshotRecord original = trip.CheckOutAfterReopening();
		SdeStore field = trip.WorkInTheField(store =>
		{
			store.Clock = () => original.CreatedOn.AddDays(1);
			store.SetStatus(trip.Id, AssessmentStatus.Final);
		});
		FinalSnapshotRecord finalized = Assert.Single(field.GetFinalSnapshots(trip.Id));
		Assert.Equal(original.SnapshotID, finalized.SnapshotID);

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);

		Assert.Equal(1, result.CheckedIn);
		Assert.Empty(result.Refused);
		List<FinalSnapshotRecord> snapshots = trip.Office.Store.GetFinalSnapshots(trip.Id);
		Assert.Equal(2, snapshots.Count);
		Assert.Equivalent(original, snapshots[0], strict: true);
		Assert.NotEqual(finalized.SnapshotID, snapshots[1].SnapshotID);
		Assert.Equal(finalized.ToAuditJson(), snapshots[1].ToAuditJson());
		Assert.Equal(AssessmentStatus.Final, trip.Office.Store.GetStatus(trip.Id).Value);

		CheckInResult again = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);
		Assert.Equal(0, again.CheckedIn);
		Assert.Contains(again.Refused, r => r.Contains("already checked in"));
		Assert.Equivalent(snapshots, trip.Office.Store.GetFinalSnapshots(trip.Id), strict: true);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CheckingIn_AFinalFillsOnlyABlankOfficeDeadline(bool typed)
	{
		using Trip trip = new Trip();
		SdeStore office = trip.Office.Store;
		ComplianceCaseRecord cc = office.OpenComplianceCase(trip.Id);
		DateTime start = new DateTime(2026, 1, 15);
		if (typed)
		{
			cc.Deadline = start.AddDays(10);
			office.SaveComplianceCase(cc);
		}
		office.SetDeadlineRules(new[] { new DeadlineRule { Enabled = true, Trigger = DeadlineTriggers.AssessmentFinal } });
		WorkPackages.CheckOut(office, new[] { trip.Id }, trip.OutPath, "Team 1");
		trip.WorkInTheField(field =>
		{
			field.Clock = () => start;
			field.SetStatus(trip.Id, AssessmentStatus.Final);
		});
		Assert.Equal(1, WorkPackages.CheckIn(office, trip.BackPath).CheckedIn);
		Assert.Equal(start.AddDays(typed ? 10 : 30), office.GetComplianceCase(cc.CaseID).Deadline);
		Assert.Equal(typed ? 0 : 1, office.GetComplianceEntries(cc.CaseID).Count(e => e.Text.StartsWith("Deadline set by a rule", StringComparison.Ordinal)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LegacyFieldHistory_TakesPrecedenceOverTheOldOfficeSnapshot(bool automatic)
	{
		using Trip trip = new Trip();
		SdeStore office = trip.Office.Store;
		FinalSnapshotRecord original = trip.CheckOutAfterReopening();
		ComplianceCaseRecord cc = office.OpenComplianceCase(trip.Id);
		DeadlineRule rule = new DeadlineRule { Enabled = true, Trigger = DeadlineTriggers.AssessmentFinal };
		if (automatic)
		{
			office.SetDeadlineRules(new[] { rule });
		}
		trip.WorkInTheField(field =>
		{
			field.Clock = () => original.CreatedOn.AddDays(7);
			field.SetStatus(trip.Id, AssessmentStatus.Final);
			field.SetStatus(trip.Id, AssessmentStatus.Reviewed, "Corrected inspection");
			field.Clock = () => original.CreatedOn.AddDays(14);
			field.SetStatus(trip.Id, AssessmentStatus.Final);
			field.Clock = () => original.CreatedOn.AddDays(19);
			field.MarkLetterSent(trip.Id);
			field.Database.InTransaction((c, tx) => c.Execute("DELETE FROM FinalSnapshot", transaction: tx));
		});
		Assert.Equal(1, WorkPackages.CheckIn(office, trip.BackPath).CheckedIn);
		Assert.Single(office.GetFinalSnapshots(trip.Id));
		office.SetDeadlineRules(new[] { rule });
		Assert.Equal(automatic ? 0 : 1, office.CountDeadlineRuleMatches());
		Assert.Equal(automatic ? 0 : 1, office.RecalculateDeadlines());
		Assert.Equal(new DateTime(2026, 2, 14), office.GetComplianceCase(cc.CaseID).Deadline);
	}

	[Fact]
	public void CheckingIn_DeduplicatesOfficeSnapshotsInAPackageThatAlreadyContainsThem()
	{
		using Trip trip = new Trip();
		FinalSnapshotRecord original = trip.CheckOutAfterReopening();
		trip.WorkInTheField(field =>
		{
			// Simulate a package that included an office snapshot and a field finalization with identical contents.
			field.Database.InTransactionWithAttached(trip.Office.Database.FilePath, "office", (c, tx) =>
			{
				const string columns = "AssessmentID, CreatedOn, CreatedBy, AppVersion, TablesHash, Input, StoredResult, Result, ResultsAgree";
				c.Execute($"""
					DELETE FROM main.FinalSnapshot;
					INSERT INTO main.FinalSnapshot ({columns})
					SELECT {columns} FROM office.FinalSnapshot UNION ALL SELECT {columns} FROM office.FinalSnapshot;
					""", transaction: tx);
			});
		});

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);

		Assert.Equal(1, result.CheckedIn);
		Assert.Empty(result.Refused);
		List<FinalSnapshotRecord> snapshots = trip.Office.Store.GetFinalSnapshots(trip.Id);
		Assert.Equal(2, snapshots.Count);
		Assert.Equivalent(original, snapshots[0], strict: true);
		Assert.NotEqual(original.SnapshotID, snapshots[1].SnapshotID);
		Assert.Equal(original.ToAuditJson(), snapshots[1].ToAuditJson());
	}

	[Fact]
	public void CheckingIn_AcceptsAnOlderPackageWithoutTheSnapshotTable()
	{
		using Trip trip = new Trip();
		FinalSnapshotRecord original = trip.CheckOutAfterReopening();
		trip.WorkInTheField(field =>
		{
			using SqliteConnection c = field.Database.Connect();
			c.Execute("DROP TABLE FinalSnapshot; UPDATE SchemaInfo SET Value = 'old' WHERE Key = 'MacSchemaHash';");
		});

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);

		Assert.Equal(1, result.CheckedIn);
		Assert.Empty(result.Refused);
		Assert.Equal("Field tech", trip.Office.Store.LoadAssessment(trip.Id).Assessment.InspectorName);
		Assert.Equivalent(original, Assert.Single(trip.Office.Store.GetFinalSnapshots(trip.Id)), strict: true);
	}

	[Fact]
	public void CheckingIn_RefusesAnAssessmentChangedAtTheOffice_AndAPackageOfAnotherDatabase()
	{
		using Trip trip = new Trip();
		WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");
		// The structure changes here through another assessment of it that wasn't checked out.
		AssessmentFile sibling = trip.Office.Store.CreateAssessment(trip.File.Property.PropertyID, applyDefaults: false);
		trip.Office.Store.Apply(sibling.Assessment.AssessmentID, f => f.Property.OwnerLastName = "Changed here");
		trip.WorkInTheField();

		using TempDatabase other = new TempDatabase();
		Assert.Throws<InvalidOperationException>(() => WorkPackages.CheckIn(other.Store, trip.BackPath));
		Assert.Throws<InvalidOperationException>(() => WorkPackages.CheckIn(trip.Office.Store, trip.OutPath));

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);
		Assert.Equal(0, result.CheckedIn);
		Assert.Contains(result.Refused, r => r.Contains("changed here"));
		Assert.Equal("Inspector A", trip.Office.Store.LoadAssessment(trip.Id).Assessment.InspectorName);
		Assert.NotNull(trip.Office.Store.GetCheckOut(trip.Id));
	}

	[Fact]
	public void CheckingIn_RefusesAnAssessmentAnOlderAppChangedAtTheOffice()
	{
		using Trip trip = new Trip();
		WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");
		// SDE for Mac 2.0 knows nothing of check-outs or version numbers: it saves the row and sets LastUpdate.
		using (Microsoft.Data.Sqlite.SqliteConnection c = trip.Office.Store.Database.Connect())
		{
			Dapper.SqlMapper.Execute(c, "UPDATE Assessment SET InspectorName = 'Edited in 2.0', LastUpdate = @now WHERE AssessmentID = @id",
				new { now = new DateTime(2030, 1, 2, 3, 4, 5), id = trip.Id });
		}
		trip.WorkInTheField();

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);
		Assert.Equal(0, result.CheckedIn);
		Assert.Contains(result.Refused, r => r.Contains("changed here"));
		Assert.Equal("Edited in 2.0", trip.Office.Store.LoadAssessment(trip.Id).Assessment.InspectorName);
	}

	[Fact]
	public void TakingBackEarly_ThenCopyingChosenValuesFromThePackage()
	{
		using Trip trip = new Trip();
		WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");
		trip.WorkInTheField(field => field.Apply(trip.Id, f => f.Assessment.DepthOfFlood = 3m));
		trip.Office.Store.TakeBack(trip.Id);
		trip.Office.Store.Apply(trip.Id, f => f.Assessment.CostData = "Office");

		List<FieldDiff> differences = WorkPackages.Compare(trip.Office.Store, trip.BackPath, trip.Id);
		Assert.Contains(differences, d => d.Key == "Assessment.InspectorName" && d.NewValue == "Field tech");
		Assert.Contains(differences, d => d.Key == "Assessment.DepthOfFlood");

		WorkPackages.CopyFromPackage(trip.Office.Store, trip.BackPath, trip.Id, new[] { "Assessment.DepthOfFlood" });
		AssessmentFile now = trip.Office.Store.LoadAssessment(trip.Id);
		Assert.Equal(3m, now.Assessment.DepthOfFlood);
		Assert.Equal("Inspector A", now.Assessment.InspectorName);
		Assert.Equal("Office", now.Assessment.CostData);
		Assert.Contains(WorkPackages.CheckIn(trip.Office.Store, trip.BackPath).Refused, r => r.Contains("taken back"));
	}

	[Fact]
	public void CheckingIn_RefusesAVisitAddedToAStructureThePackageDidntHold()
	{
		using Trip trip = new Trip();
		PropertyRecord other = trip.Office.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "9", StreetName = "Other Lane", OwnerLastName = "Office owner" });
		WorkPackages.CheckOut(trip.Office.Store, new[] { trip.Id }, trip.OutPath, "Team 1");
		trip.WorkInTheField(field =>
		{
			// The package never held the other structure: the field makes a row with its ID and a visit to it.
			field.SaveProperty(new PropertyRecord { PropertyID = other.PropertyID, StructureTypeID = 1, StreetNumber = "9", StreetName = "Other Lane", OwnerLastName = "Package owner", Active = true });
			field.CreateAssessment(other.PropertyID, applyDefaults: false);
		});

		CheckInResult result = WorkPackages.CheckIn(trip.Office.Store, trip.BackPath);

		Assert.Equal(1, result.CheckedIn);
		Assert.Equal(0, result.Added);
		Assert.Contains(result.Refused, r => r.Contains("9 Other Lane") && r.Contains("didn't hold"));
		Assert.Equal("Office owner", trip.Office.Store.GetProperty(other.PropertyID).OwnerLastName);
		Assert.Empty(trip.Office.Store.Database.Read(c => Dapper.SqlMapper.Query<Guid>(c, "SELECT AssessmentID FROM Assessment WHERE PropertyID = @id", new { id = other.PropertyID.ToString("D") })));
	}
}
