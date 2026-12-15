using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop.ElevationCertificates;

namespace Sde.Interop.Tests;

/// <summary>A folder of elevation certificates: matching by address, unreadable files, skipped assessments, one batch.</summary>
public class EcFolderImportTests
{
	private static Guid AddStructure(TempDatabase t, string number, string street)
	{
		PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StreetNumber = number, StreetName = street, ZipCode = "43702", StructureTypeID = 1 });
		AssessmentFile f = t.Store.CreateAssessment(p.PropertyID, applyDefaults: false);
		t.Store.SaveAssessment(f);
		return f.Assessment.AssessmentID;
	}

	private static string WriteCertificate(TempDatabase t, string name, string address)
	{
		Dictionary<string, string> values = EcTestForms.FilledValues();
		values["headerBuildingStreetAddress"] = address;
		string path = Path.Combine(t.Folder, "certs", name);
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		File.WriteAllBytes(path, EcTestForms.Xfa(EcTestForms.Datasets(values)));
		return path;
	}

	[Fact]
	public void Scan_ContinuesAfterMalformedWholeXdp()
	{
		using TempDatabase t = new TempDatabase();
		AddStructure(t, "123", "Example");
		string good = WriteCertificate(t, "b.pdf", "123 Example Road");
		string bad = Path.Combine(t.Folder, "certs", "a.pdf");
		File.WriteAllBytes(bad, EcTestForms.WholeXdp("<broken>"));
		List<EcFolderEntry> entries = EcFolderImport.Scan(t.Store, new[] { bad, good });
		Assert.NotNull(entries[0].Problem);
		Assert.NotNull(entries[1].Preview);
	}

	[Fact]
	public void Certificates_AreMatchedByAddress_OneNoneOrSeveral_AndUnreadableFilesAreListed()
	{
		using TempDatabase t = new TempDatabase();
		Guid road = AddStructure(t, "123", "Example");
		AddStructure(t, "9", "Elm Street");
		AddStructure(t, "9", "Elm St");
		WriteCertificate(t, "a.pdf", "123 Example Road");
		WriteCertificate(t, "b.pdf", "9 Elm Street");
		WriteCertificate(t, "c.pdf", "700 Nowhere Lane");
		File.WriteAllBytes(Path.Combine(t.Folder, "certs", "d.pdf"), EcTestForms.Plain());
		File.WriteAllText(Path.Combine(t.Folder, "certs", "e.pdf"), "not a pdf");
		File.WriteAllText(Path.Combine(t.Folder, "certs", "notes.txt"), "ignored");

		List<string> pdfs = EcFolderImport.PdfsIn(Path.Combine(t.Folder, "certs"));
		Assert.Equal(new[] { "a.pdf", "b.pdf", "c.pdf", "d.pdf", "e.pdf" }, pdfs.Select(Path.GetFileName));
		List<EcFolderEntry> entries = EcFolderImport.Scan(t.Store, pdfs);

		EcFolderEntry one = entries[0];
		Assert.Equal(road, Assert.Single(one.Candidates).AssessmentID);
		Assert.Null(one.Problem);
		Assert.Contains(one.Preview.Changes, c => c.Key == "Property.BFE" && c.Differs);
		Assert.Equal(2, entries[1].Candidates.Count);
		Assert.Null(entries[1].Preview);
		Assert.Contains("More than one", entries[1].Problem);
		Assert.Empty(entries[2].Candidates);
		Assert.Contains("No structure", entries[2].Problem);
		Assert.NotNull(entries[3].Problem);   // a scan: no values to read
		Assert.NotNull(entries[4].Problem);   // not a PDF
		Assert.All(entries.Skip(1), e => Assert.Null(e.Preview));
	}

	[Fact]
	public void TheCheckedCertificates_AreOneBatch_AndRevertPutsTheValuesBack_ButLockedAndCheckedOutAreSkipped()
	{
		using TempDatabase t = new TempDatabase();
		Guid good = AddStructure(t, "123", "Example");
		Guid second = AddStructure(t, "45", "Oak Street");
		Guid final = AddStructure(t, "7", "Pine Street");
		Guid away = AddStructure(t, "8", "Birch Street");
		List<string> pdfs = new List<string>
		{
			WriteCertificate(t, "1.pdf", "123 Example Road"), WriteCertificate(t, "2.pdf", "45 Oak Street"),
			WriteCertificate(t, "3.pdf", "7 Pine Street"), WriteCertificate(t, "4.pdf", "8 Birch Street"),
		};
		List<EcFolderEntry> entries = EcFolderImport.Scan(t.Store, pdfs);
		Assert.All(entries, e => Assert.NotNull(e.Preview));
		t.Store.SetStatus(final, AssessmentStatus.Final);
		WorkPackages.CheckOut(t.Store, new[] { away }, Path.Combine(t.Folder, "out" + WorkPackages.Extension), "Team 1");

		EcFolderResult result = EcFolderImport.Apply(t.Store, entries.Select(e => e.Preview).ToList());

		Assert.Equal(2, result.Imported);
		Assert.Equal(2, result.Locked);
		Assert.Empty(result.Refused);
		Assert.True(result.Changed >= 2);
		Assert.Equal(742.5m, t.Store.LoadAssessment(good).Property.BFE);
		Assert.Equal(742.5m, t.Store.LoadAssessment(second).Property.BFE);
		Assert.Null(t.Store.LoadAssessment(final).Property.BFE);
		Assert.Null(t.Store.LoadAssessment(away).Property.BFE);
		List<EditHistoryRecord> batch = t.Store.GetBatch(result.BatchId).Where(h => h.Field != null).ToList();
		Assert.Equal(result.Changed, batch.Count);
		Assert.All(batch, h => Assert.Equal(SaveVia.EcImport, h.Via));
		Assert.Equal(2, batch.Select(h => h.AssessmentID).Distinct().Count());

		t.Store.RevertBatch(result.BatchId);

		Assert.Null(t.Store.LoadAssessment(good).Property.BFE);
		Assert.Null(t.Store.LoadAssessment(second).Property.BFE);
		Assert.Single(t.Store.GetDocuments(t.Store.LoadAssessment(good).Property.PropertyID));   // the PDF stays
		Assert.Empty(t.Store.GetDocuments(t.Store.LoadAssessment(final).Property.PropertyID));
	}

	[Fact]
	public void APdfDeletedBetweenScanAndApply_IsRefused_AndItsStructureIsUnchanged()
	{
		using TempDatabase t = new TempDatabase();
		Guid kept = AddStructure(t, "123", "Example");
		Guid gone = AddStructure(t, "45", "Oak Street");
		List<string> pdfs = new List<string> { WriteCertificate(t, "1.pdf", "123 Example Road"), WriteCertificate(t, "2.pdf", "45 Oak Street") };
		List<EcFolderEntry> entries = EcFolderImport.Scan(t.Store, pdfs);
		File.Delete(pdfs[1]);

		EcFolderResult result = EcFolderImport.Apply(t.Store, entries.Select(e => e.Preview).ToList());

		Assert.Equal(1, result.Imported);
		Assert.Contains("2.pdf", Assert.Single(result.Refused));
		Assert.Equal(742.5m, t.Store.LoadAssessment(kept).Property.BFE);
		AssessmentFile untouched = t.Store.LoadAssessment(gone);
		Assert.Null(untouched.Property.BFE);
		Assert.Empty(t.Store.GetDocuments(untouched.Property.PropertyID));
		Assert.All(t.Store.GetBatch(result.BatchId), h => Assert.Equal(kept, h.AssessmentID ?? kept));
	}
}
