using System.Diagnostics;
using Avalonia.Headless.XUnit;
using ClosedXML.Excel;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Data;
using Sde.Interop;

namespace Sde.App.Tests;

/// <summary>Import &amp; Export, then Import Edited Excel Export: the entry, the field-level preview, the save and Undo This Import.</summary>
public class ExcelRoundTripUiTests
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

	/// <summary>Exports everything, then changes the inspector of the first row and the base cost of the second (a Final one is skipped).</summary>
	private static (string Path, Guid Edited, Guid Final) ExportAndEdit(UiSession ui)
	{
		string path = Path.Combine(ui.Folder, "edited.xlsx");
		ExcelExport.Write(ui.Store.LoadAllAssessments(), ui.Store.Reference, path);
		using XLWorkbook wb = new XLWorkbook(path);
		IXLWorksheet ws = wb.Worksheet(1);
		Dictionary<string, int> columns = Enumerable.Range(1, 218).GroupBy(c => ws.Cell(1, c).GetString()).ToDictionary(g => g.Key, g => g.First());
		Guid edited = Guid.Parse(ws.Cell(2, columns["AssessmentID"]).GetString());
		Guid final = Guid.Parse(ws.Cell(3, columns["AssessmentID"]).GetString());
		ws.Cell(2, columns["Inspector Name"]).SetValue("Edited in Excel");
		ws.Cell(3, columns["Inspector Name"]).SetValue("Edited in Excel");
		ws.Cell(2, columns["Percent Damaged"]).SetValue("1.00");
		wb.Save();
		return (path, edited, final);
	}

	[AvaloniaFact]
	public async Task EditedExport_ShowsAFieldLevelPreview_ImportsOneBatch_AndUndoPutsItBack()
	{
		BindingErrors.Instance.Messages.Clear();
		using UiSession ui = new UiSession(height: 1200);
		ScreenTourTests.AddSamples(ui.Store);
		(string path, Guid edited, Guid final) = ExportAndEdit(ui);
		ui.Store.SetStatus(final, AssessmentStatus.Final);
		string was = ui.Store.LoadAssessment(edited).Assessment.InspectorName;
		string finalWas = ui.Store.LoadAssessment(final).Assessment.InspectorName;
		ui.Main.ShowCommand.Execute(Page.ImportExport);
		ui.Main.ImportExport.Tab = ImportExportTab.Import;

		ui.Dialogs.Answers.Enqueue(new[] { path });
		Task entry = ui.Main.ImportExport.ImportEditedExportCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is ExcelRoundTripSheetViewModel);
		ExcelRoundTripSheetViewModel sheet = (ExcelRoundTripSheetViewModel)ui.Main.Sheets.Current;

		RoundTripChangeRowViewModel change = Assert.Single(sheet.Changes);
		Assert.Equal("Inspector", change.Field);
		Assert.Equal(string.IsNullOrEmpty(was) ? "(blank)" : was, change.OldValue);
		Assert.Equal("Edited in Excel", change.NewValue);
		Assert.Contains("1 assessment will change (1 value)", sheet.Summary);
		Assert.Contains("1 Final, Letter sent or checked out will be skipped", sheet.Summary);
		Assert.Contains(sheet.NotImportedLines, l => l.StartsWith("Worked out by SDE from the other values. 45 columns", StringComparison.Ordinal));
		Assert.False(sheet.HasProblems);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		// A preview saves nothing.
		Assert.Equal(was, ui.Store.LoadAssessment(edited).Assessment.InspectorName);

		sheet.ImportCommand.Execute(null);

		Assert.StartsWith("Changed 1 assessment.", sheet.ResultText);
		Assert.Equal("Edited in Excel", ui.Store.LoadAssessment(edited).Assessment.InspectorName);
		Assert.Equal(finalWas, ui.Store.LoadAssessment(final).Assessment.InspectorName);
		Assert.False(sheet.ImportCommand.CanExecute(null));
		Assert.True(sheet.RevertCommand.CanExecute(null));

		sheet.RevertCommand.Execute(null);

		Assert.StartsWith("Put back 1 assessment.", sheet.ResultText);
		Assert.Equal(was, ui.Store.LoadAssessment(edited).Assessment.InspectorName);
		sheet.CancelCommand.Execute(null);
		await entry;
	}

	[AvaloniaFact]
	public async Task EditedExport_StaleChangesAskForANewPreviewAndDoNotCompleteTheImport()
	{
		using UiSession ui = new UiSession();
		ScreenTourTests.AddSamples(ui.Store);
		(string path, Guid edited, Guid second) = ExportAndEdit(ui);
		string before = ui.Store.LoadAssessment(second).Assessment.InspectorName;
		ui.Dialogs.Answers.Enqueue(new[] { path });
		Task entry = ui.Main.ImportExport.ImportEditedExportCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is ExcelRoundTripSheetViewModel);
		ExcelRoundTripSheetViewModel sheet = Assert.IsType<ExcelRoundTripSheetViewModel>(ui.Main.Sheets.Current);
		ui.Store.Apply(edited, f => f.Assessment.InspectorName = "Changed after preview");
		sheet.ImportCommand.Execute(null);

		Assert.Contains("Open the file again", Assert.Single(ui.Services.Errors.Shown).Message);
		Assert.False(sheet.RevertCommand.CanExecute(null));
		Assert.Equal("Changed after preview", ui.Store.LoadAssessment(edited).Assessment.InspectorName);
		Assert.Equal(before, ui.Store.LoadAssessment(second).Assessment.InspectorName);
		ui.Main.Sheets.Current.CancelCommand.Execute(null);
		sheet.CancelCommand.Execute(null);
		await entry;
	}

	[AvaloniaFact]
	public async Task ChoosingTheFileInImportInspectionsOrParcels_RoutesAnExportToThePreview()
	{
		using UiSession ui = new UiSession(height: 1200);
		ScreenTourTests.AddSamples(ui.Store);
		(string path, _, _) = ExportAndEdit(ui);
		ui.Main.ShowCommand.Execute(Page.SourceImport);

		ui.Main.SourceImport.OpenFile(path);

		await Until(ui, () => ui.Main.Sheets.Current is ExcelRoundTripSheetViewModel);
		Assert.Equal(Page.ImportExport, ui.Main.ActivePage);
		Assert.False(ui.Main.SourceImport.HasFile);
		ExcelRoundTripSheetViewModel sheet = (ExcelRoundTripSheetViewModel)ui.Main.Sheets.Current;
		Assert.Equal(2, sheet.Changes.Count);
		sheet.CancelCommand.Execute(null);
	}

	[AvaloniaFact]
	public async Task AnotherSpreadsheet_IsNotTreatedAsAnExport()
	{
		using UiSession ui = new UiSession();
		string path = Path.Combine(ui.Folder, "permits.xlsx");
		using (XLWorkbook wb = new XLWorkbook())
		{
			IXLWorksheet ws = wb.Worksheets.Add("Sheet1");
			ws.Cell(1, 1).SetValue("Record ID");
			ws.Cell(2, 1).SetValue("A-1");
			wb.SaveAs(path);
		}
		ui.Dialogs.Answers.Enqueue(new[] { path });

		await ui.Main.ImportExport.ImportEditedExportCommand.ExecuteAsync(null);

		Assert.Null(ui.Main.Sheets.Current);
		Assert.StartsWith("ERROR That isn't an SDE Excel export", Assert.Single(ui.Dialogs.Notifications));
	}
}
