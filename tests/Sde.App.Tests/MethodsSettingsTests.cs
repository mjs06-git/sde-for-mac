using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Sde.Core;
using Sde.Data;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>Settings › Methods: the limits for the quality checks and high-water-mark estimates.</summary>
public class MethodsSettingsTests
{
	private static MethodsSettingsViewModel ShowPanel(UiSession ui)
	{
		ui.Main.ShowCommand.Execute(Page.Settings);
		ui.Pump();
		ui.Main.Settings.Show(SettingsCategory.Methods);
		ui.Pump();
		return ui.Main.Settings.Methods;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference ReplaceSettings(UiSession ui, int index)
	{
		MethodsSettingsViewModel methods = ui.Main.Settings.Methods;
		WeakReference previous = new WeakReference(methods);
		ui.Services.Open(Path.Combine(ui.Folder, $"switch-{index}.sqlite"));
		return previous;
	}

	[AvaloniaFact]
	public void OldMethodsPanels_AreCollectibleAfterDatabaseSwitches()
	{
		using UiSession ui = new UiSession();
		List<WeakReference> previous = new List<WeakReference>();
		for (int i = 0; i < 3; i++)
		{
			previous.Add(ReplaceSettings(ui, i));
		}
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		Assert.All(previous, reference => Assert.False(reference.IsAlive));
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ImportingAProfile_RefreshesMethodsAndReleasesOldSettings(bool settingsVisibleWhenApplied)
	{
		using UiSession ui = new UiSession();
		// Open normally so the live File and Dock menus have a recent database command.
		ui.Services.Open(Path.Combine(ui.Folder, "profile.sqlite"));
		await ui.Services.OpeningBackup;
		SdeStore store = ui.Store;
		int handlerCount = DatabaseChangedHandlerCount(ui.Services);
		List<(WeakReference Settings, WeakReference Methods)> previous = new();
		for (int i = 0; i < 4; i++)
		{
			decimal threshold = 46m - i;
			string path = Path.Combine(ui.Folder, $"methods-{i}.sdeprofile");
			CommunityProfileFile.Write(path, new CommunityProfile
			{
				Methods = new MethodsSettings { SubstantialPercent = threshold, ClosePercent = 35m },
			});
			previous.Add(CaptureSettings(ui));
			await ImportProfile(ui, path, settingsVisibleWhenApplied);
			Assert.Same(store, ui.Store);
			Assert.Equal(threshold, store.GetMethods().SubstantialPercent);
			Assert.Equal(settingsVisibleWhenApplied ? Page.Settings : Page.ImportExport, ui.Main.ActivePage);
			AssertRecentMenusUseCurrentSettings(ui, store.Database.FilePath);
			Assert.Equal(handlerCount, DatabaseChangedHandlerCount(ui.Services));

			// The import and its sheet have finished. Give bindings and layout a dispatcher turn with the window still open.
			await Dispatcher.UIThread.InvokeAsync(ui.Pump, DispatcherPriority.ApplicationIdle);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			Assert.All(previous, old =>
			{
				Assert.False(old.Settings.IsAlive, "Old Settings view model is still reachable.");
				Assert.False(old.Methods.IsAlive, "Old Methods view model is still reachable.");
			});

			if (!settingsVisibleWhenApplied)
			{
				ShowPanel(ui);
			}
			AssertCurrentMethods(ui, threshold);
			Assert.Equal(handlerCount, DatabaseChangedHandlerCount(ui.Services));
		}
		GC.KeepAlive(ui.Window);
	}

	private static int DatabaseChangedHandlerCount(AppServices services)
	{
		FieldInfo changed = typeof(AppServices).GetField(nameof(AppServices.DatabaseChanged), BindingFlags.Instance | BindingFlags.NonPublic)!;
		return ((Action)changed.GetValue(services))?.GetInvocationList().Length ?? 0;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void AssertRecentMenusUseCurrentSettings(UiSession ui, string path)
	{
		NativeMenu file = NativeMenu.GetMenu(ui.Window).Items.OfType<NativeMenuItem>().Single(item => item.Header == "File").Menu;
		NativeMenu recent = file.Items.OfType<NativeMenuItem>().Single(item => item.Header == "Open Recent").Menu;
		foreach (NativeMenu menu in new[] { recent, NativeDock.GetMenu(Application.Current) })
		{
			NativeMenuItem item = Assert.Single(menu.Items.OfType<NativeMenuItem>(), item => Equals(item.CommandParameter, path));
			Assert.Same(ui.Main.Settings.OpenRecentCommand, item.Command);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static (WeakReference Settings, WeakReference Methods) CaptureSettings(UiSession ui)
	{
		MethodsSettingsViewModel methods = ShowPanel(ui);
		return (new WeakReference(ui.Main.Settings), new WeakReference(methods));
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void AssertCurrentMethods(UiSession ui, decimal threshold)
	{
		Assert.Same(ui.Main.Settings, ui.Main.CurrentPage);
		Assert.Null(ui.Window.FindControl<ContentControl>("PageToolbar").DataContext);
		MethodsPanel panel = ui.Window.GetVisualDescendants().OfType<MethodsPanel>().Single();
		Assert.True(panel.IsEffectivelyVisible);
		Assert.Same(ui.Main.Settings.Methods, panel.DataContext);
		NumericUpDown input = Assert.Single(panel.GetVisualDescendants().OfType<NumericUpDown>(),
			control => AutomationProperties.GetName(control) == "Substantially damaged at or above (percent)");
		Assert.Equal(threshold, input.Value);
	}

	private static async Task ImportProfile(UiSession ui, string path, bool settingsVisibleWhenApplied)
	{
		SheetHost sheets = ui.Main.Sheets;
		TaskCompletionSource<CommunityProfileSheetViewModel> opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
		void WatchSheet(object sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(SheetHost.Current) && sheets.Current is CommunityProfileSheetViewModel sheet)
			{
				opened.TrySetResult(sheet);
			}
		}
		sheets.PropertyChanged += WatchSheet;
		Task import = ui.Main.OpenExternalAsync(path);
		try
		{
			Assert.Same(opened.Task, await Task.WhenAny(opened.Task, import));
		}
		finally
		{
			sheets.PropertyChanged -= WatchSheet;
		}
		if (settingsVisibleWhenApplied)
		{
			ShowPanel(ui);
		}
		ui.Pump();
		await (await opened.Task).RunCommand.ExecuteAsync(null);
		Assert.Null(sheets.Current);
		await import;
		ui.Pump();
	}

	[AvaloniaFact]
	public void AChangedValue_IsSavedInTheDatabase_AndRestoreDefaultsPutsItBack()
	{
		using UiSession ui = new UiSession();
		BindingErrors.Instance.Messages.Clear();
		MethodsSettingsViewModel vm = ShowPanel(ui);
		Assert.True(ui.Window.GetVisualDescendants().OfType<MethodsPanel>().Single().IsEffectivelyVisible);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		Assert.Equal(5m, vm.DuplicateDistanceMeters);

		vm.DuplicateDistanceMeters = 12;
		vm.NearestCount = 3;
		MethodsSettings saved = ui.Store.GetMethods();
		Assert.Equal(12, saved.Qa.DuplicateDistanceMeters);
		Assert.Equal(3, saved.Marks.NearestCount);

		vm.RestoreDefaultsCommand.Execute(null);
		Assert.Equal(5m, vm.DuplicateDistanceMeters);
		Assert.Equal(5, ui.Store.GetMethods().Marks.NearestCount);
		Assert.Equal(5, ui.Store.GetMethods().Qa.DuplicateDistanceMeters);
		Assert.True(BindingErrors.Instance.Messages.IsEmpty, string.Join("\n", BindingErrors.Instance.Messages.Distinct().Take(20)));
	}

	[AvaloniaFact]
	public void TheCloseLine_StaysBelowTheSubstantialThreshold_AndSaysSo()
	{
		using UiSession ui = new UiSession();
		MethodsSettingsViewModel vm = ShowPanel(ui);

		vm.SubstantialPercent = 45;
		Assert.Equal(45m, ui.Store.GetMethods().SubstantialPercent);
		vm.ClosePercent = 60;
		Assert.Equal(44m, vm.ClosePercent);
		Assert.True(vm.HasMessage);
		Assert.Equal(44m, ui.Store.GetMethods().ClosePercent);
		vm.SubstantialPercent = 30;
		Assert.Equal(29m, vm.ClosePercent);
		vm.ClosePercent = 20;
		Assert.False(vm.HasMessage);
	}

	[AvaloniaFact]
	public void TheStructuresList_FollowsTheDatabasesThreshold_AndAChangeInThePanelReloadsIt()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ScreenTourTests.AddEventSpread(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructuresViewModel list = ui.Main.Structures;
		// The first sample under 50% that has a result: it becomes substantially damaged once the line is at or below it.
		StructureRowViewModel row = list.Rows.First(r => r.State is ResultState.Close or ResultState.NotSubstantial && r.Summary.PercentDamage >= 2m);
		Guid id = row.AssessmentID!.Value;
		decimal line = Math.Floor(row.Summary.PercentDamage!.Value);
		ResultState before = row.State;
		string message = row.Summary.DamageMessage;

		MethodsSettingsViewModel vm = ShowPanel(ui);
		vm.SubstantialPercent = line;
		ui.Pump();
		StructureRowViewModel now = list.Rows.First(r => r.AssessmentID == id);
		Assert.Equal(ResultState.Substantial, now.State);
		Assert.Equal("Substantially Damaged", now.Result);
		Assert.Equal(line, now.SubstantialPercent);
		Assert.Equal(message, now.Summary.DamageMessage);   // FEMA's stored result is unchanged

		vm.RestoreDefaultsCommand.Execute(null);
		ui.Pump();
		Assert.Equal(before, list.Rows.First(r => r.AssessmentID == id).State);
	}

	[AvaloniaFact]
	public void SettingsSearch_FindsTheMethodsPanel_ByAKeyword()
	{
		using UiSession ui = new UiSession();
		ui.Main.ShowCommand.Execute(Page.Settings);
		SettingsViewModel settings = ui.Main.Settings;
		settings.CategorySearch = "duplicate distance";
		ui.Pump();
		Assert.Equal(new[] { "Methods" }, settings.VisibleCategories.Select(c => c.Title));
		Assert.Equal(SettingsCategory.Methods, settings.SelectedCategory.Category);
	}
}
