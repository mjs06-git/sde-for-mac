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

	private static string MethodsFile(UiSession ui)
	{
		string path = Path.Combine(ui.Folder, "methods.sdeprofile");
		CommunityProfileFile.Write(path, new CommunityProfile
		{
			Methods = new Sde.Core.MethodsSettings { SubstantialPercent = 43m, ClosePercent = 35m },
		});
		return path;
	}

	[AvaloniaFact]
	public async Task ApplyAfterOpenRecent_LeavesBothDatabasesAndTheirBackupsAlone()
	{
		using UiSession ui = new UiSession();
		using TempDatabase other = new TempDatabase();
		ui.Services.Open(Path.Combine(ui.Folder, "first.sqlite"));
		await ui.Services.OpeningBackup;
		SdeStore source = ui.Store;
		BackupService backups = ui.Services.Backups;
		Task import = ui.Main.ImportExport.ImportCommunityProfileFrom(MethodsFile(ui));
		CommunityProfileSheetViewModel sheet = await NextSheet(ui);
		await ui.Main.Settings.OpenRecentCommand.ExecuteAsync(other.Database.FilePath);
		await ui.Services.OpeningBackup;
		Assert.NotSame(source, ui.Store);
		await sheet.RunCommand.ExecuteAsync(null);
		await import;
		Assert.Equal(50m, source.GetMethods().SubstantialPercent);
		Assert.Equal(50m, ui.Store.GetMethods().SubstantialPercent);
		Assert.DoesNotContain(backups.List().Concat(ui.Services.Backups.List()), b => b.Reason == "before profile import");
		Assert.Contains(ui.Dialogs.Notifications, n => n.Contains("Database Changed"));
	}

	[AvaloniaFact]
	public async Task OnceBackupStarts_CancelAndEscapeCannotSkipRefreshOrAllowASwitch()
	{
		using UiSession ui = new UiSession();
		using TempDatabase other = new TempDatabase();
		ui.Services.Open(Path.Combine(ui.Folder, "source.sqlite"));
		await ui.Services.OpeningBackup;
		ui.Services.SetSecondBackupFolder(Directory.CreateDirectory(Path.Combine(ui.Folder, "second")).FullName);
		using ManualResetEventSlim release = new ManualResetEventSlim();
		TaskCompletionSource backup = new(TaskCreationOptions.RunContinuationsAsynchronously);
		ui.Services.Backups.SecondCopied = _ =>
		{
			backup.TrySetResult();
			release.Wait(TimeSpan.FromSeconds(15));
		};
		Task import = ui.Main.ImportExport.ImportCommunityProfileFrom(MethodsFile(ui));
		CommunityProfileSheetViewModel sheet = await NextSheet(ui);
		ui.Main.ShowCommand.Execute(Page.Settings);
		ui.Main.Settings.Show(SettingsCategory.Methods);
		bool refreshedWhileBusy = false;
		ui.Services.DataChanged += () => refreshedWhileBusy = ui.Services.Jobs.IsBusy && ui.Main.Settings.Methods.SubstantialPercent == 43m;
		Task applying = sheet.RunCommand.ExecuteAsync(null);
		try
		{
			await backup.Task.WaitAsync(TimeSpan.FromSeconds(10));
			sheet.CancelCommand.Execute(null);
			ui.Main.Sheets.CancelCurrentCommand.Execute(null);
			Assert.False(sheet.CanCancel);
			Assert.Same(sheet, ui.Main.Sheets.Current);
			Assert.False(import.IsCompleted);
			Assert.False(ui.Services.Open(other.Database.FilePath));
		}
		finally
		{
			release.Set();
		}
		await applying;
		await import;
		Assert.True(refreshedWhileBusy);
		Assert.Equal(43m, ui.Store.GetMethods().SubstantialPercent);
		Assert.Same(ui.Main.Settings, ui.Main.CurrentPage);
		Assert.Equal(43m, ui.Main.Settings.Methods.SubstantialPercent);
		Assert.Single(ui.Dialogs.Notifications, n => n.StartsWith("Community profile imported", StringComparison.Ordinal));
		Assert.Single(ui.Services.Backups.List(), b => b.Reason == "before profile import");
		Assert.False(ui.Main.Sheets.HasSheet);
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
