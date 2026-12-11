using Sde.Core.Records;

namespace Sde.Interop.Tests;

/// <summary>Stopping the Enterprise Import and the coordinates spreadsheet leaves the database as it was.</summary>
public class ImportCancellationTests
{
	private static CancellationToken Cancelled()
	{
		CancellationTokenSource cancel = new CancellationTokenSource();
		cancel.Cancel();
		return cancel.Token;
	}

	[Fact]
	public void EnterpriseImport_Cancelled_CreatesNoStructures()
	{
		using TempDatabase t = new TempDatabase();
		string path = Path.Combine(t.Folder, "parcels.csv");
		File.WriteAllText(path, "Address,Sq Ft\r\n12 Elm St,1200\r\n14 Elm St,900\r\n");
		EnterpriseMapping mapping = new EnterpriseMapping { StreetNumberParsing = StreetNumberParsing.NumberNameSuffix };
		mapping[EnterpriseField.StreetNumber] = "Address";
		mapping[EnterpriseField.TotalSquareFootage] = "Sq Ft";
		EnterprisePreview preview = EnterpriseImport.Preview(EnterpriseImport.ReadTable(path), mapping, t.Store.Reference);
		Assert.Equal(2, preview.ValidCount);

		Assert.Throws<OperationCanceledException>(() => EnterpriseImport.Import(t.Store, preview, Cancelled()));

		Assert.Empty(t.Store.GetProperties());
		Assert.All(preview.Rows, r => Assert.Null(r.ImportedPropertyID));
		Assert.Equal(2, EnterpriseImport.Import(t.Store, preview));
	}

	[Fact]
	public void LatLongSpreadsheet_Cancelled_ReadsNothingAndSavesNothing()
	{
		using TempDatabase t = new TempDatabase();
		PropertyRecord p = t.Store.SaveProperty(new PropertyRecord { StructureTypeID = 1, StreetNumber = "9", StreetName = "Elm", StateID = 36 });
		string path = Path.Combine(t.Folder, "latlong.csv");
		File.WriteAllText(path, $"{LatLongSpreadsheet.IdHeader},Latitude,Longitude\r\n{p.PropertyID},39.5,-84.4\r\n");

		Assert.Throws<OperationCanceledException>(() => LatLongSpreadsheet.Read(t.Store, path, Cancelled()));

		List<LatLongRow> rows = LatLongSpreadsheet.Read(t.Store, path);
		Assert.True(rows.Single().Selected);
		Assert.Throws<OperationCanceledException>(() => LatLongSpreadsheet.Apply(t.Store, rows, Cancelled()));
		Assert.Null(t.Store.GetProperty(p.PropertyID).Latitude);
		Assert.Equal(1, LatLongSpreadsheet.Apply(t.Store, rows));
		Assert.Equal(39.5m, t.Store.GetProperty(p.PropertyID).Latitude);
	}
}
