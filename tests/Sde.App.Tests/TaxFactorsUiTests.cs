using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;

namespace Sde.App.Tests;

/// <summary>Change, Set Tax Factors: the factor for each damage year, the preview, and the one-batch apply.</summary>
public class TaxFactorsUiTests
{
	[AvaloniaFact]
	public async Task SetTaxFactors_PreviewsThenFillsBlankFactors_AndKeepsTheTable()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructuresViewModel s = ui.Main.Structures;
		List<Guid> ids = s.Rows.Take(2).Select(r => r.AssessmentID!.Value).ToList();
		foreach (Guid id in ids)
		{
			AssessmentFile f = ui.Store.LoadAssessment(id);
			f.Assessment.ValueOfBuildingID = LookupIds.ValueAdjustedTax;
			f.Assessment.TaxAssessedValue = 100000m;
			f.Assessment.FactorAdjustment = null;
			f.Assessment.DateDamageOccurred = new DateTime(2026, 9, 14);
			ui.Store.SaveAssessment(f);
		}
		ui.Services.RaiseDataChanged();
		ui.Pump();
		foreach (StructureRowViewModel r in s.Rows.Where(r => ids.Contains(r.AssessmentID!.Value)))
		{
			r.IsChecked = true;
		}

		Task task = s.SetTaxFactorsCommand.ExecuteAsync(null);
		ui.Pump();
		TaxFactorsSheetViewModel sheet = Assert.IsType<TaxFactorsSheetViewModel>(ui.Main.Sheets.Current);
		Assert.False(sheet.CanApply);
		Assert.Equal("Nothing to fill in yet. 2 have no factor for the damage year.", sheet.Summary);

		sheet.AddYearCommand.Execute(null);
		sheet.Rows[0].Year = 2026;
		sheet.Rows[0].Factor = 1.3m;
		ui.Pump();
		Assert.Equal("Fills in the factor on 2 assessments.", sheet.Summary);
		Assert.Equal("Set Factors", sheet.ApplyText);
		Assert.Equal(2, sheet.Matches.Count);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		Assert.Null(ui.Store.LoadAssessment(ids[0]).Assessment.FactorAdjustment);

		sheet.ApplyCommand.Execute(null);
		await task;
		Assert.All(ids, id => Assert.Equal(1.3m, ui.Store.LoadAssessment(id).Assessment.FactorAdjustment));
		Assert.Equal(1.3m, ui.Store.GetTaxFactors()[2026]);
	}

	[AvaloniaFact]
	public async Task SetTaxFactors_WithNoStructures_SavesTheTableAlone()
	{
		using UiSession ui = new UiSession();
		Task task = ui.Main.Structures.SetTaxFactorsCommand.ExecuteAsync(null);
		ui.Pump();
		TaxFactorsSheetViewModel sheet = Assert.IsType<TaxFactorsSheetViewModel>(ui.Main.Sheets.Current);
		Assert.False(sheet.CanApply);
		Assert.Equal("Save Table", sheet.ApplyText);

		sheet.AddYearCommand.Execute(null);
		sheet.Rows[0].Year = 2026;
		sheet.Rows[0].Factor = 1.25m;
		Assert.True(sheet.CanApply);
		Assert.StartsWith("Nothing to fill in yet. Save Table", sheet.Summary);
		sheet.ApplyCommand.Execute(null);
		await task;
		Assert.Equal(1.25m, ui.Store.GetTaxFactors()[2026]);
		Assert.True(SetupChecklistSheetViewModel.Read(ui.Services).Single(s => s.Title == "Tax factors").IsDone);
	}
}
