using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.Core.Assessments;

namespace Sde.App.Tests;

/// <summary>Settings, Depth tables: Export to CSV and Import from CSV for the table being edited.</summary>
public class DepthTableCsvUiTests
{
	[AvaloniaFact]
	public async Task ExportToCsv_ThenImportFromCsv_ReplacesTheRows_AndABadFileChangesNothing()
	{
		using UiSession ui = new UiSession();
		ui.Main.Settings.Show(SettingsCategory.DepthTables);
		ui.Pump();
		DepthTablesViewModel tables = ui.Main.Settings.DepthTables;
		tables.NewTableCommand.Execute(null);
		ui.Pump();
		Assert.True(tables.ExportCsvCommand.CanExecute(null));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		string element = tables.ElementNames[0];
		string good = Path.Combine(ui.Folder, "table.csv");
		string bad = Path.Combine(ui.Folder, "bad.csv");
		File.WriteAllText(good, $"Depth (ft),\"{element}\"\n0,5\n1.5,25\n4,90\n");
		File.WriteAllText(bad, $"Depth (ft),\"{element}\"\n0,5\n0,25\n");

		ui.Dialogs.Answers.Enqueue((IReadOnlyList<string>)new[] { good });
		await tables.ImportCsvCommand.ExecuteAsync(null);
		ui.Pump();
		Assert.Equal(3, tables.Rows.Count);
		DepthDamageTable saved = ui.Services.DepthTables.Load(tables.SelectedName);
		Assert.Equal(new[] { 0m, 1.5m, 4m }, saved.Rows.Select(r => r.DepthFt).ToArray());
		Assert.Equal(90m, saved.Rows[2].Percents[element]);

		ui.Dialogs.Answers.Enqueue((IReadOnlyList<string>)new[] { bad });
		await tables.ImportCsvCommand.ExecuteAsync(null);
		Assert.Equal(3, tables.Rows.Count);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("ERROR Can't import that file: Row 3: depths must increase", StringComparison.Ordinal));

		string exported = Path.Combine(ui.Folder, "out.csv");
		ui.Dialogs.Answers.Enqueue(exported);
		await tables.ExportCsvCommand.ExecuteAsync(null);
		string[] lines = File.ReadAllLines(exported);
		Assert.StartsWith("Depth (ft),", lines[0]);
		Assert.Equal(4, lines.Length);
	}
}
