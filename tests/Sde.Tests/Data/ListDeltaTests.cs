using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.Tests.Data;

/// <summary>
/// The Structures list's delta refresh: reading only the structures saved since the last look must give the list a full
/// read gives, or say it can't (null, or a changed fingerprint of what saves don't version) so the caller reads it all.
/// </summary>
public class ListDeltaTests
{
	/// <summary>What a caller does with a delta: swap its rows for the saved structures' rows.</summary>
	private static List<StructureSummary> Patch(List<StructureSummary> list, StructureDelta delta) =>
		list.Where(s => !delta.Properties.Contains(s.PropertyID)).Concat(delta.Rows).ToList();

	private static string Key(StructureSummary s) => $"{s.PropertyID}/{s.AssessmentID}";

	private static void AssertSameRows(List<StructureSummary> expected, List<StructureSummary> actual)
	{
		Assert.Equal(expected.OrderBy(Key).ToList(), actual.OrderBy(Key).ToList());
	}

	/// <summary>Three structures with an assessment each, and a fourth with none.</summary>
	private sealed class Setup : IDisposable
	{
		public TempDatabase T { get; } = new TempDatabase();
		public SdeStore Store => T.Store;
		public AssessmentFile A { get; }
		public AssessmentFile B { get; }
		public AssessmentFile C { get; }
		public PropertyRecord Bare { get; }

		public Setup()
		{
			A = SampleCases.RanchFlood(Store);
			B = SampleCases.RanchFlood(Store);
			C = SampleCases.RanchFlood(Store);
			Bare = Store.SaveProperty(new PropertyRecord { StreetNumber = "9", StreetName = "Oak", StructureTypeID = 1 });
		}

		public void Dispose() => T.Dispose();
	}

	[Theory]
	[InlineData("Edit", true)]
	[InlineData("NewStructure", true)]
	[InlineData("Status", true)]
	[InlineData("TrashAssessment", true)]
	[InlineData("TrashStructure", true)]
	[InlineData("Restore", true)]
	[InlineData("Merge", true)]
	[InlineData("DeleteAssessment", false)]
	[InlineData("LinkAnUnchangedStructure", false)]
	[InlineData("Tag", false)]
	[InlineData("CheckOut", false)]
	[InlineData("TakeBack", false)]
	public void AfterAChange_TheDeltaGivesTheFullList_OrAsksForIt(string change, bool takesTheDelta)
	{
		using Setup s = new Setup();
		SdeStore store = s.Store;
		if (change == "Restore")
		{
			store.TrashAssessment(s.B.Assessment.AssessmentID);
		}
		if (change == "TakeBack")
		{
			WorkPackages.CheckOut(store, new[] { s.B.Assessment.AssessmentID }, Path.Combine(s.T.Folder, "pkg"), "Team 1");
		}
		List<StructureSummary> list = store.ListStructures();
		ListMark mark = store.GetListMark();

		switch (change)
		{
			case "Edit":
				AssessmentFile f = store.LoadAssessment(s.A.Assessment.AssessmentID);
				f.Property.OwnerLastName = "Edited";
				f.Assessment.InspectorName = "Lee";
				store.SaveAssessment(f);
				break;
			case "NewStructure":
				store.SaveProperty(new PropertyRecord { StreetNumber = "5", StreetName = "Elm", StructureTypeID = 1 });
				break;
			case "Status":
				store.SetStatus(s.A.Assessment.AssessmentID, AssessmentStatus.Reviewed);
				break;
			case "TrashAssessment":
				store.TrashAssessment(s.A.Assessment.AssessmentID);
				break;
			case "TrashStructure":
				store.TrashProperty(s.A.Property.PropertyID);
				break;
			case "Restore":
				store.Restore("A:" + s.B.Assessment.AssessmentID.ToString("D"));
				break;
			case "Merge":
				store.MergeProperties(s.Bare.PropertyID, s.C.Property.PropertyID);
				break;
			case "DeleteAssessment":
				store.DeleteAssessment(s.A.Assessment.AssessmentID);
				break;
			case "LinkAnUnchangedStructure":
				store.SaveStructureImport(new[] { new ImportedStructure { Property = store.GetProperty(s.Bare.PropertyID), Link = new StructureLinkRecord { Source = "Test", RecordId = "P-1" } } });
				break;
			case "Tag":
				store.SetTags(s.A.Property.PropertyID, new[] { store.CreateTag("Revisit", TagColours.Amber).TagID });
				break;
			case "CheckOut":
				WorkPackages.CheckOut(store, new[] { s.A.Assessment.AssessmentID }, Path.Combine(s.T.Folder, "pkg"), "Team 1");
				break;
			case "TakeBack":
				store.TakeBack(s.B.Assessment.AssessmentID);
				break;
		}

		List<StructureSummary> full = store.ListStructures();
		StructureDelta delta = store.ListStructuresChangedSince(mark.Seq, 500);
		bool usable = delta != null && delta.Mark.Inputs == mark.Inputs;
		Assert.Equal(takesTheDelta, usable);
		if (usable)
		{
			AssertSameRows(full, Patch(list, delta));
			Assert.NotEmpty(delta.Properties);
		}
	}

	[Fact]
	public void AMixOfChanges_OneAfterAnother_StaysEqualToTheFullList()
	{
		using Setup s = new Setup();
		SdeStore store = s.Store;
		List<StructureSummary> list = store.ListStructures();
		ListMark mark = store.GetListMark();

		void Step(Action change)
		{
			change();
			StructureDelta delta = store.ListStructuresChangedSince(mark.Seq, 500);
			Assert.NotNull(delta);
			Assert.Equal(mark.Inputs, delta.Mark.Inputs);
			list = Patch(list, delta);
			mark = delta.Mark;
			AssertSameRows(store.ListStructures(), list);
		}

		Step(() =>
		{
			AssessmentFile f = store.LoadAssessment(s.A.Assessment.AssessmentID);
			f.Property.OwnerLastName = "Edited";
			store.SaveAssessment(f);
		});
		Step(() => store.SaveProperty(new PropertyRecord { StreetNumber = "5", StreetName = "Elm", StructureTypeID = 1 }));
		Step(() => store.SetStatus(s.B.Assessment.AssessmentID, AssessmentStatus.Reviewed));
		Step(() => store.TrashAssessment(s.C.Assessment.AssessmentID));
		// Another connection's save, as another program or another Mac makes it.
		SdeStore other = new SdeStore(SdeDatabase.Open(s.T.Database.FilePath));
		Step(() =>
		{
			AssessmentFile f = other.LoadAssessment(s.B.Assessment.AssessmentID);
			f.Assessment.InspectorName = "From elsewhere";
			other.SaveAssessment(f);
		});
		Step(() => store.TrashProperty(s.A.Property.PropertyID));
		// Nothing changed: nothing to read.
		StructureDelta none = store.ListStructuresChangedSince(mark.Seq, 500);
		Assert.Empty(none.Properties);
		Assert.Empty(none.Rows);
	}

	[Fact]
	public void MoreChangedStructuresThanTheLimit_AsksForTheFullList()
	{
		using Setup s = new Setup();
		long seq = s.Store.GetListMark().Seq;
		s.Store.TrashAssessment(s.A.Assessment.AssessmentID);
		s.Store.TrashAssessment(s.B.Assessment.AssessmentID);
		Assert.Null(s.Store.ListStructuresChangedSince(seq, 1));
		Assert.NotNull(s.Store.ListStructuresChangedSince(seq, 2));
	}
}
