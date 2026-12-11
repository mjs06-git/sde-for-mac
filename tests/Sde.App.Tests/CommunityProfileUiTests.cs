using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Import &amp; Export, the community profile: the export sheet, the import sheet with its preview, and a refused file.</summary>
public class CommunityProfileUiTests
{
	private static async Task<CommunityProfileSheetViewModel> NextSheet(UiSession ui)
	{
		Stopwatch clock = Stopwatch.StartNew();
		while (ui.Main.Sheets.Current is not CommunityProfileSheetViewModel)
		{
			Assert.True(clock.ElapsedMilliseconds < 15000, "Timed out waiting for the sheet.");
			ui.Pump();
			await Task.Delay(10);
		}
		ui.Pump();
		return (CommunityProfileSheetViewModel)ui.Main.Sheets.Current;
	}

	[AvaloniaFact]
	public async Task ExportTheSections_ThenImportOnlySomeOfThem_ReplacingThoseAndLeavingTheRest()
	{
		BindingErrors.Instance.Messages.Clear();
		using UiSession ui = new UiSession(height: 1000);
		ImportExportViewModel page = ui.Main.ImportExport;
		ui.Store.SetTaxFactors(new Dictionary<int, decimal> { [2025] = 1.3m });
		ui.Store.SaveView("Zone AE", "{\"Search\":\"AE\"}");
		string path = Path.Combine(ui.Folder, "community.sdeprofile");

		// Export: every section is listed and checked.
		ui.Dialogs.Answers.Enqueue(path);
		Task export = page.ExportCommunityProfileCommand.ExecuteAsync(null);
		CommunityProfileSheetViewModel exportSheet = await NextSheet(ui);
		Assert.Equal(6, exportSheet.Rows.Count);
		Assert.All(exportSheet.Rows, r => Assert.True(r.IsChecked));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		await exportSheet.RunCommand.ExecuteAsync(null);
		await export;
		Assert.True(File.Exists(path));
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Community profile saved", StringComparison.Ordinal));

		// Change what this Mac has, then import only two of the sections.
		ui.Store.SetTaxFactors(new Dictionary<int, decimal> { [2020] = 2m });
		ui.Store.DeleteView("Zone AE");
		ui.Store.SaveView("Mine", "{\"Search\":\"mine\"}");
		ui.Dialogs.Answers.Enqueue((IReadOnlyList<string>)new[] { path });
		Task import = page.ImportCommunityProfileCommand.ExecuteAsync(null);
		CommunityProfileSheetViewModel sheet = await NextSheet(ui);

		Assert.True(sheet.IsImport);
		Assert.Equal(6, sheet.Rows.Count);
		Assert.Contains("Replaces 1 year (2020) with 1 (2025).", sheet.Rows.Single(r => r.Section == ProfileSection.TaxFactors).Detail);
		Assert.Contains("Replaces 1 view (Mine) with 1 (Zone AE).", sheet.Rows.Single(r => r.Section == ProfileSection.SavedViews).Detail);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		foreach (ProfileSectionRowViewModel row in sheet.Rows.Where(r => r.Section is not (ProfileSection.SavedViews or ProfileSection.TaxFactors)))
		{
			row.IsChecked = false;
		}
		await sheet.RunCommand.ExecuteAsync(null);
		await import;
		ui.Pump();

		Assert.Equal(new[] { 2025 }, ui.Store.GetTaxFactors().Keys.ToArray());
		Assert.Equal(new[] { "Zone AE" }, ui.Store.GetSavedViews().Select(v => v.Name).ToArray());
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Community profile imported: Imported from the community profile. Tax factors: 1 year. Saved views: 1 view.", StringComparison.Ordinal));
		Assert.Contains(new BackupService(ui.Store.Database).List(), b => b.Reason == "before profile import");
	}

	[AvaloniaFact]
	public async Task AFileFromANewerSde_IsRefusedWithAMessage_AndNoSheetOpens()
	{
		using UiSession ui = new UiSession();
		string path = Path.Combine(ui.Folder, "newer.sdeprofile");
		File.WriteAllText(path, "{\"Format\":\"SDE community profile\",\"FormatVersion\":7,\"TaxFactors\":{\"2025\":1.3}}");
		ui.Dialogs.Answers.Enqueue((IReadOnlyList<string>)new[] { path });

		await ui.Main.ImportExport.ImportCommunityProfileCommand.ExecuteAsync(null);
		ui.Pump();

		Assert.Null(ui.Main.Sheets.Current);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("ERROR Can't use that file: That profile uses format version 7", StringComparison.Ordinal));
		Assert.Empty(ui.Store.GetTaxFactors());
	}
}
