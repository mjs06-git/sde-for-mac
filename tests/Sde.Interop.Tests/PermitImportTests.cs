using Sde.Core.Improvements;
using Sde.Core.Records;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.Interop.Tests;

/// <summary>Permit list import: mapped columns, matching by parcel then address, unmatched and repeated permits, the save.</summary>
public class PermitImportTests
{
	private const string Csv =
		"Permit,Parcel,Site,Issued,Work,Value\r\n"
		+ "BP-1,001-0001,,3/4/2021,\"Kitchen remodel, new roof\",\"$12,500.00\"\r\n"      // parcel match, quoted comma
		+ "BP-2,,\"12 Elm St.\",2022-06-01,Deck,\r\n"                                       // address match, blank cost
		+ "BP-3,009-9999,99 Nowhere Rd,1/1/2020,Shed,500\r\n"                                // no structure
		+ "BP-4,,40 Oak Ave,1/1/2020,Garage,900\r\n"                                         // two structures share the address
		+ ",001-0001,,1/1/2020,No number,100\r\n"
		+ "bp-1,001-0001,,3/4/2021,Same permit again,1\r\n"                                 // repeat inside the list
		+ "BP-7,001-0001,,not a date,Porch,lots\r\n";

	private static PermitMapping Mapping() => new PermitMapping
	{
		PermitNumber = "Permit", ParcelNumber = "Parcel", Address = "Site", Date = "Issued", Description = "Work", Cost = "Value",
	};

	private static (TempDatabase Db, PropertyRecord Elm, PropertyRecord Parcel) Setup(out SourceTable table)
	{
		TempDatabase t = new TempDatabase();
		PropertyRecord parcel = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "5", StreetName = "Birch", ParcelNumber = "0010001" });
		PropertyRecord elm = t.Store.SaveProperty(new PropertyRecord { StreetNumber = "12", StreetName = "Elm St", ParcelNumber = "001-0002" });
		t.Store.SaveProperty(new PropertyRecord { StreetNumber = "40", StreetName = "Oak Ave" });
		t.Store.SaveProperty(new PropertyRecord { StreetNumber = "40", StreetName = "Oak Avenue" });
		string path = Path.Combine(t.Folder, "permits.csv");
		File.WriteAllText(path, Csv);
		table = EnterpriseImport.ReadTable(path);
		return (t, elm, parcel);
	}

	[Fact]
	public void Preview_MatchesByParcelThenAddress_AndLeavesTheRestOut()
	{
		(TempDatabase t, PropertyRecord elm, PropertyRecord parcel) = Setup(out SourceTable table);
		using (t)
		{
			PermitPreview preview = PermitImport.Preview(t.Store, table, Mapping());
			Assert.Empty(preview.MappingProblems);
			Assert.Equal(new[] { PermitStatus.Matched, PermitStatus.Matched, PermitStatus.Unmatched, PermitStatus.Unmatched, PermitStatus.Unmatched, PermitStatus.AlreadyPresent, PermitStatus.Matched },
				preview.Rows.Select(r => r.Status));

			ImprovementProjectRecord a = preview.Rows[0].Project;
			Assert.Equal(parcel.PropertyID, a.PropertyID);                  // "0010001" and "001-0001" are one parcel
			Assert.Equal("Kitchen remodel, new roof", a.Description);
			Assert.Equal(12500m, a.Cost);
			Assert.Equal(new DateTime(2021, 3, 4), a.ProjectDate);

			ImprovementProjectRecord b = preview.Rows[1].Project;
			Assert.Equal(elm.PropertyID, b.PropertyID);                     // "12 Elm St." found by address
			Assert.Null(b.Cost);                                            // a blank cost stays blank
			Assert.Equal(new DateTime(2022, 6, 1), b.ProjectDate);

			Assert.Contains("No structure", preview.Rows[2].Note);
			Assert.Contains("More than one", preview.Rows[3].Note);
			Assert.Equal("No permit number", preview.Rows[4].Note);
			Assert.Equal(3, preview.Matched);
			Assert.Equal(1, preview.AlreadyPresent);
			Assert.Equal(3, preview.Unmatched);

			ImprovementProjectRecord g = preview.Rows[6].Project;
			Assert.Null(g.Cost);
			Assert.Null(g.ProjectDate);
			Assert.Contains("Cost 'lots' left blank", preview.Rows[6].Note);
			Assert.Contains("Date 'not a date' left blank", preview.Rows[6].Note);
		}
	}

	[Fact]
	public void Import_A_NegativePermitCostCannotReduceCumulativeImprovementCost()
	{
		using TempDatabase t = new TempDatabase();
		PropertyRecord property = t.Store.SaveProperty(new PropertyRecord { ParcelNumber = "0010001" });
		string path = Path.Combine(t.Folder, "permits.csv");
		File.WriteAllText(path, "Permit,Parcel,Issued,Value\nBP-1,0010001,2024-01-01,-50000\nBP-2,0010001,2025-01-01,60000\n");
		PermitMapping mapping = Mapping();
		PermitPreview preview = PermitImport.Preview(t.Store, EnterpriseImport.ReadTable(path), mapping);
		PermitRow negative = preview.Rows[0];
		Assert.Equal(PermitStatus.Matched, negative.Status);
		Assert.Null(negative.Project.Cost);
		Assert.Null(negative.Project.CostBasis);
		Assert.Contains("negative", negative.Note, StringComparison.OrdinalIgnoreCase);
		Assert.Contains("left blank", negative.Note);
		Assert.Equal(2, PermitImport.Import(t.Store, preview, mapping, "permits.csv"));

		List<ImprovementProjectRecord> saved = t.Store.GetImprovementProjects(property.PropertyID);
		Assert.Null(saved.Single(p => p.PermitNumber == "BP-1").Cost);
		ImprovementProjectRecord current = saved.Single(p => p.PermitNumber == "BP-2");
		SiResult result = ImprovementCalculator.Evaluate(current, saved, 100000m, new SiSettings { LookbackYears = 5 });
		Assert.Equal(60000m, result.CostCounted);
		Assert.True(result.IsSubstantialImprovement);
	}

	[Fact]
	public void NegativeCostAlreadyInTheDatabaseRequiresCorrectionAndRetainsTheOriginalAmount()
	{
		using TempDatabase t = new TempDatabase();
		Guid property = t.Store.SaveProperty(new PropertyRecord { ParcelNumber = "0010001" }).PropertyID;
		t.Store.SaveImprovementProject(new ImprovementProjectRecord
		{
			PropertyID = property, PermitNumber = "BP-1", Cost = -50000m, Included = true, ProjectDate = new DateTime(2024, 1, 1),
		});
		ImprovementProjectRecord current = new ImprovementProjectRecord
		{
			PropertyID = property, Cost = 60000m, ProjectDate = new DateTime(2025, 1, 1),
		};
		List<ImprovementProjectRecord> saved = t.Store.GetImprovementProjects(property);
		SiResult result = ImprovementCalculator.Evaluate(current, saved, 100000m, new SiSettings { LookbackYears = 5 });
		Assert.Equal(SiResult.CannotDetermine, result.ResultText);
		Assert.Contains(result.Explanation, s => s.Contains("Negative cost"));
		Assert.Equal(60000m, result.CostCounted);
		Assert.Null(result.Percent);
		Assert.True(ImprovementCalculator.Evaluate(current, saved, 100000m).IsSubstantialImprovement);
		Assert.False(ImprovementCalculator.Evaluate(saved.Single(), null, 100000m).CanDetermine);
		Assert.Equal(-50000m, Assert.Single(t.Store.GetImprovementProjects(property)).Cost);
	}

	[Fact]
	public void Preview_NeedsAPermitNumberAndAParcelOrAddress()
	{
		(TempDatabase t, _, _) = Setup(out SourceTable table);
		using (t)
		{
			Assert.Equal(2, PermitImport.Preview(t.Store, table, new PermitMapping()).MappingProblems.Count);
			Assert.Single(PermitImport.Preview(t.Store, table, new PermitMapping { PermitNumber = "Permit", Cost = "Value" }).MappingProblems);
			Assert.Single(PermitImport.Preview(t.Store, table, new PermitMapping { ParcelNumber = "Parcel" }).MappingProblems);
		}
	}

	[Fact]
	public void Import_SavesInOneBatch_RemembersTheMapping_AndALaterImportOfTheSameListAddsNothing()
	{
		(TempDatabase t, PropertyRecord elm, PropertyRecord parcel) = Setup(out SourceTable table);
		using (t)
		{
			Assert.Null(PermitImport.SavedMapping(t.Store));
			Assert.Equal(3, PermitImport.Import(t.Store, PermitImport.Preview(t.Store, table, Mapping()), Mapping(), "permits.csv"));

			List<ImprovementProjectRecord> onParcel = t.Store.GetImprovementProjects(parcel.PropertyID);
			Assert.Equal(new[] { "BP-1", "BP-7" }, onParcel.Select(p => p.PermitNumber).OrderBy(x => x));
			Assert.Equal("Permit list", onParcel.Single(p => p.PermitNumber == "BP-1").CostBasis);
			Assert.Single(t.Store.GetImprovementProjects(elm.PropertyID));

			List<EditHistoryRecord> added = t.Store.GetPropertyHistory(parcel.PropertyID).Where(e => e.IsEvent && e.Label.StartsWith("Improvement project added", StringComparison.Ordinal)).ToList();
			Assert.Equal(2, added.Count);
			Assert.NotNull(added[0].BatchId);
			Assert.Equal(added[0].BatchId, added[1].BatchId);

			Assert.Equal("Site", PermitImport.SavedMapping(t.Store).Address);
			PermitMapping fitted = PermitImport.FitToTable(new PermitMapping { PermitNumber = "Permit", Cost = "Gone" }, table);
			Assert.Equal("Permit", fitted.PermitNumber);
			Assert.Null(fitted.Cost);

			PermitPreview again = PermitImport.Preview(t.Store, table, Mapping());
			Assert.Equal(0, again.Matched);
			Assert.Equal(0, PermitImport.Import(t.Store, again, Mapping(), "permits.csv"));
			Assert.Equal(3, t.Store.GetAllImprovementProjects().Count);
		}
	}
}
