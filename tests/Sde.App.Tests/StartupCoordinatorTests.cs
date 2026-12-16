using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.Tests;

public class StartupCoordinatorTests
{
	[AvaloniaTheory]
	[InlineData("A setup checklist")]
	[InlineData("Activity lists")]
	public async Task ActivationDuringWhatsNewWaitsForTheRealFollowOnSheet(string item)
	{
		using UiSession ui = new UiSession();
		using TempDatabase target = new TempDatabase();
		int opens = 0;
		ui.Services.DatabaseChanged += () => opens++;
		StartupCoordinator startup = new StartupCoordinator(ui.Main.OpenExternalAsync,
			_ => Task.CompletedTask, ui.Main.ShowWhatsNew, ui.Main.ShowSetupChecklist);
		Task starting = startup.StartAsync([]);
		WhatsNewSheetViewModel news = Assert.IsType<WhatsNewSheetViewModel>(ui.Main.Sheets.Current);
		await startup.Activate(target.Database.FilePath);
		news.Groups.SelectMany(g => g.Items).Single(i => i.Text.StartsWith(item, StringComparison.Ordinal)).ShowMeCommand.Execute(null);
		ui.Pump();
		Assert.Single(ui.Main.Sheets.Open);
		if (item == "A setup checklist")
		{
			Assert.IsType<SetupChecklistSheetViewModel>(ui.Main.Sheets.Current);
		}
		else
		{
			Assert.IsType<ActivitySheetViewModel>(ui.Main.Sheets.Current);
		}
		Assert.False(starting.IsCompleted);
		Assert.Equal(0, opens);
		ui.Main.Sheets.CancelCurrentCommand.Execute(null);
		await starting.WaitAsync(TimeSpan.FromSeconds(10));
		await ui.Services.OpeningBackup;
		Assert.Equal(1, opens);
		Assert.Equal(target.Database.FilePath, ui.Store.Database.FilePath);
		Assert.False(ui.Main.Sheets.HasSheet);
		Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.Contains("Close the sheet that is open"));
	}

	[Fact]
	public async Task ASecondWarmActivationFollowsTheWholeFirstSelection()
	{
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		List<string> calls = new();
		StartupCoordinator startup = new StartupCoordinator(async target =>
		{
			calls.Add(target);
			if (target == "first")
			{
				await release.Task;
			}
		}, _ => Task.CompletedTask, () => Task.CompletedTask, () => Task.CompletedTask);
		await startup.StartAsync([]);
		Task running = startup.ActivateBatch(new[] { "first", "second" });
		await startup.Activate("third");
		release.SetResult();
		await running;
		Assert.Equal(new[] { "first", "second", "third" }, calls);
	}

	[AvaloniaFact]
	public async Task ColdLinkWinsOverSavedPlaceAndOptionalSheets()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		Guid id = ui.Main.Structures.Rows.First().Summary.PropertyID;
		ui.Services.Settings.SetPlace(ui.Store.Database.FilePath, new PlaceState { Page = nameof(Page.Review) });
		int optional = 0;
		StartupCoordinator startup = new StartupCoordinator(ui.Main.OpenExternalAsync,
			allowRestore => ui.Main.RecoverFromCrashAsync(false, allowRestore),
			() => { optional++; return Task.CompletedTask; }, () => { optional++; return Task.CompletedTask; });
		startup.Activate($"sde://structure/{id}");
		await startup.StartAsync([]);
		Assert.Equal(Page.CaseFile, ui.Main.ActivePage);
		Assert.Equal(0, optional);
	}

	[AvaloniaFact]
	public async Task ActivationDuringCrashRecoveryWaitsAndPreventsReopen()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		Guid id = ui.Main.Structures.Rows.First().Summary.PropertyID;
		ui.Services.Settings.SetPlace(ui.Store.Database.FilePath, new PlaceState { Page = nameof(Page.Review) });
		StartupCoordinator startup = new StartupCoordinator(ui.Main.OpenExternalAsync,
			allowRestore => ui.Main.RecoverFromCrashAsync(true, allowRestore), () => Task.CompletedTask, () => Task.CompletedTask);
		Task running = startup.StartAsync([]);
		CrashRecoverySheetViewModel sheet = Assert.IsType<CrashRecoverySheetViewModel>(ui.Main.Sheets.Current);
		startup.Activate($"sde://structure/{id}");
		Assert.Same(sheet, ui.Main.Sheets.Current);
		sheet.ReopenCommand.Execute(null);
		await running;
		Assert.Equal(Page.CaseFile, ui.Main.ActivePage);
		Assert.Null(ui.Main.Sheets.Current);
	}

	[AvaloniaFact]
	public async Task ColdProfileOpensItsSheetWithoutStartupSheets()
	{
		using UiSession ui = new UiSession();
		string path = Path.Combine(ui.Folder, "community.sdeprofile");
		CommunityProfileFile.Write(path, new CommunityProfile { TaxFactors = new Dictionary<int, decimal> { [2025] = 1.2m } });
		int optional = 0;
		StartupCoordinator startup = new StartupCoordinator(ui.Main.OpenExternalAsync,
			allowRestore => ui.Main.RecoverFromCrashAsync(false, allowRestore),
			() => { optional++; return Task.CompletedTask; }, () => { optional++; return Task.CompletedTask; });
		await startup.Activate(path);
		Task running = startup.StartAsync([]);
		for (int i = 0; i < 300 && ui.Main.Sheets.Current == null; i++)
		{
			ui.Pump();
			await Task.Delay(10);
		}
		CommunityProfileSheetViewModel sheet = Assert.IsType<CommunityProfileSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Single(ui.Main.Sheets.Open);
		Assert.Equal(Page.ImportExport, ui.Main.ActivePage);
		sheet.Cancel();
		await running;
		Assert.Equal(0, optional);
		Assert.DoesNotContain(ui.Dialogs.Notifications, n => n.Contains("Close the sheet that is open"));
	}

	[Fact]
	public async Task ActivationDuringOptionalSheetWaitsAndSuppressesLaterSheets()
	{
		List<string> calls = new List<string>();
		TaskCompletionSource gate = new TaskCompletionSource();
		StartupCoordinator startup = new StartupCoordinator(target => { calls.Add(target); return Task.CompletedTask; },
			_ => { calls.Add("recovery"); return Task.CompletedTask; },
			async () => { calls.Add("news"); await gate.Task; },
			() => { calls.Add("setup"); return Task.CompletedTask; });
		Task running = startup.StartAsync([]);
		await startup.Activate("file.sdeprofile");
		Assert.Equal(new[] { "recovery", "news" }, calls);
		gate.SetResult();
		await running;
		Assert.Equal(new[] { "recovery", "news", "file.sdeprofile" }, calls);
	}

	[Fact]
	public async Task StartupSerializesMultipleTargetsAndSkipsOptionalSheets()
	{
		List<string> calls = new List<string>();
		TaskCompletionSource gate = new TaskCompletionSource();
		StartupCoordinator startup = new StartupCoordinator(async target => { calls.Add(target); if (target == "first") await gate.Task; },
			_ => { calls.Add("recovery"); return Task.CompletedTask; },
			() => { calls.Add("news"); return Task.CompletedTask; }, () => { calls.Add("setup"); return Task.CompletedTask; });
		startup.Activate("first");
		Task running = startup.StartAsync([]);
		startup.Activate("second");
		Assert.Equal(new[] { "recovery", "first" }, calls);
		gate.SetResult();
		await running;
		Assert.Equal(new[] { "recovery", "first", "second" }, calls);
	}
}
