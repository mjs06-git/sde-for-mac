using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Costs;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Cost data sets: Settings lists, imports and deletes them; Structures previews and applies one.</summary>
public class CostDataUiTests
{
	private static async Task Until(UiSession ui, Func<bool> done, int timeoutMs = 15000)
	{
		Stopwatch clock = Stopwatch.StartNew();
		while (!done())
		{
			Assert.True(clock.ElapsedMilliseconds < timeoutMs, "Timed out waiting for the UI.");
			ui.Pump();
			await Task.Delay(10);
		}
		ui.Pump();
	}

	[AvaloniaFact]
	public async Task CostData_ImportInSettings_ThenPreviewAndApplyFromStructures()
	{
		BindingErrors.Instance.Messages.Clear();
		using UiSession ui = new UiSession(height: 1200);
		ScreenTourTests.AddSamples(ui.Store);
		string bad = Path.Combine(ui.Folder, "bad.csv");
		string good = Path.Combine(ui.Folder, "good.csv");
		File.WriteAllText(bad, "Structure type,Cost per sq ft\nResidential,0\nShed,100\n");
		File.WriteAllText(good, "Structure type,Residence type,Stories,Structure use,Cost per sq ft\nResidential,,,,200\nNon-Residential,,,,150\n");
		CostDataViewModel costs = ui.Main.Settings.CostData;
		ui.Main.Settings.Show(SettingsCategory.CostData);
		ui.Pump();
		Assert.False(costs.HasSets);

		// A file with problems lists them by row and can't be imported.
		ui.Dialogs.Answers.Enqueue(new[] { bad });
		Task import = costs.ImportCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is ImportCostDataSheetViewModel);
		ImportCostDataSheetViewModel sheet = (ImportCostDataSheetViewModel)ui.Main.Sheets.Current;
		Assert.Equal(2, sheet.Problems.Count);
		Assert.StartsWith("Row 2:", sheet.Problems[0]);
		Assert.False(sheet.SaveCommand.CanExecute(null));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		sheet.CancelCommand.Execute(null);
		await import;
		Assert.Empty(ui.Store.GetCostDataSets());

		// A good one is named and kept.
		ui.Dialogs.Answers.Enqueue(new[] { good });
		import = costs.ImportCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is ImportCostDataSheetViewModel);
		sheet = (ImportCostDataSheetViewModel)ui.Main.Sheets.Current;
		Assert.False(sheet.HasProblems);
		sheet.Name = "County 2026";
		sheet.Year = "2026";
		sheet.Factor = "1.05";
		sheet.SaveCommand.Execute(null);
		await import;
		CostDataSetRowViewModel listed = Assert.Single(costs.Sets);
		Assert.Contains("2 rows", listed.Detail);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		// Apply it to the two checked structures; the Final one is left alone.
		StructuresViewModel s = ui.Main.Structures;
		s.Reload();
		StructureRowViewModel ranch = s.Rows.First(r => r.Address.StartsWith("123"));
		StructureRowViewModel mill = s.Rows.First(r => r.Address.StartsWith("48"));
		ranch.IsChecked = true;
		mill.IsChecked = true;
		ui.Store.SetStatus(mill.AssessmentID!.Value, AssessmentStatus.Final);
		Task apply = s.ApplyCostDataCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is ApplyCostDataSheetViewModel);
		ApplyCostDataSheetViewModel preview = (ApplyCostDataSheetViewModel)ui.Main.Sheets.Current;
		Assert.Equal(2, preview.Rows.Count);
		Assert.Contains("1 will change", preview.Summary);
		Assert.Contains("1 Final, Letter sent or checked out will be skipped", preview.Summary);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		decimal before = ui.Store.LoadAssessment(ranch.AssessmentID.Value).Assessment.BaseCost!.Value;

		preview.ApplyCommand.Execute(null);

		Assert.StartsWith("Updated 1 assessment with \"County 2026\".", preview.ResultText);
		Assert.Equal(200m, ui.Store.LoadAssessment(ranch.AssessmentID.Value).Assessment.BaseCost);
		Assert.NotEqual(200m, before);
		Assert.NotEqual(200m, ui.Store.LoadAssessment(mill.AssessmentID.Value).Assessment.BaseCost);
		preview.CancelCommand.Execute(null);
		await apply;

		// Deleting the set leaves the applied values.
		await costs.DeleteCommand.ExecuteAsync(listed);
		Assert.False(costs.HasSets);
		Assert.Equal(200m, ui.Store.LoadAssessment(ranch.AssessmentID.Value).Assessment.BaseCost);
		Assert.True(BindingErrors.Instance.Messages.IsEmpty, string.Join("\n", BindingErrors.Instance.Messages.Distinct().Take(20)));
	}
}
