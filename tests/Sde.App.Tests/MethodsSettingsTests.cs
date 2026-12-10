using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.Views;
using Sde.Core;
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
