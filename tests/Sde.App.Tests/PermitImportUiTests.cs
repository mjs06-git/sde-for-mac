using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop;

namespace Sde.App.Tests;

/// <summary>Import &amp; Export, Import Permit List: choose a file, check the columns and preview, add the matched permits.</summary>
public class PermitImportUiTests
{
	[AvaloniaFact]
	public async Task ImportPermitList_UsesTheSavedColumns_PreviewsAndAddsTheMatchedPermitsOnce()
	{
		BindingErrors.Instance.Messages.Clear();
		using UiSession ui = new UiSession();
		PropertyRecord elm = ui.Store.SaveProperty(new PropertyRecord { StreetNumber = "12", StreetName = "Elm St", ParcelNumber = "001-0001" });
		string csv = Path.Combine(ui.Folder, "permits.csv");
		File.WriteAllText(csv,
			"Permit No,Parcel,Address,Date,Work,Cost\n" +
			"BP-1,001-0001,,3/4/2021,\"Roof, new\",\"12,000\"\n" +
			"BP-2,,12 Elm St,2022-06-01,Deck,\n" +
			"BP-3,,99 Nowhere Rd,2022-06-01,Shed,500\n");
		ui.Store.SetSetting(PermitImport.MappingKey, new PermitMapping { PermitNumber = "Permit No", ParcelNumber = "Parcel", Cost = "Cost", Description = "Gone" });
		ui.Main.ShowCommand.Execute(Page.ImportExport);

		ui.Dialogs.Answers.Enqueue(new[] { csv });
		Task open = ui.Main.ImportExport.ImportPermitListCommand.ExecuteAsync(null);
		// The file is read in the background before the sheet opens, so wait for it whatever the machine's speed.
		async Task<PermitImportSheetViewModel> Opened()
		{
			System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
			while (ui.Main.Sheets.Current is not PermitImportSheetViewModel)
			{
				Assert.True(clock.ElapsedMilliseconds < 15000, "Timed out waiting for the permit sheet.");
				ui.Pump();
				await Task.Delay(10);
			}
			return (PermitImportSheetViewModel)ui.Main.Sheets.Current;
		}
		PermitImportSheetViewModel sheet = await Opened();
		Assert.Equal("Permit No", sheet.PermitColumn);                    // last choices, minus the column this file lacks
		Assert.Equal("(not imported)", sheet.DescriptionColumn);
		Assert.False(sheet.HasProblems);
		Assert.Equal(1, sheet.Matched);                                  // only the parcel column is mapped
		Assert.True(sheet.AddCommand.CanExecute(null));

		sheet.AddressColumn = "Address";
		sheet.DescriptionColumn = "Work";
		Assert.Equal(2, sheet.Matched);
		Assert.Equal(1, sheet.Unmatched);
		Assert.Equal(3, sheet.Rows.Count);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		await sheet.AddCommand.ExecuteAsync(null);
		await open;
		Assert.Equal(2, ui.Store.GetImprovementProjects(elm.PropertyID).Count);
		Assert.Equal(12000m, ui.Store.GetImprovementProjects(elm.PropertyID).Single(p => p.PermitNumber == "BP-1").Cost);
		Assert.Equal("Address", PermitImport.SavedMapping(ui.Store).Address);

		// The same file again: everything matched is already there.
		ui.Dialogs.Answers.Enqueue(new[] { csv });
		open = ui.Main.ImportExport.ImportPermitListCommand.ExecuteAsync(null);
		PermitImportSheetViewModel again = await Opened();
		Assert.Equal(0, again.Matched);
		Assert.Equal(2, again.AlreadyPresent);
		Assert.False(again.AddCommand.CanExecute(null));
		again.Cancel();
		await open;
		Assert.Equal(2, ui.Store.GetImprovementProjects(elm.PropertyID).Count);
		Assert.True(BindingErrors.Instance.Messages.IsEmpty, string.Join("\n", BindingErrors.Instance.Messages.Distinct().Take(20)));
	}
}
