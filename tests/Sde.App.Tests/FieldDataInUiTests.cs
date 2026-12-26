using System.ComponentModel;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Core.Depth;
using Sde.Core.Records;
using Sde.Data;
using Sde.Gis.Analysis;
using Sde.Gis.Raster;
using Sde.Interop.ElevationCertificates;
using Sde.Interop.Tests;
using ComboBox = Avalonia.Controls.ComboBox;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Sde.App.Tests;

/// <summary>
/// Field data in (v2.5, M6): an elevation certificate read into the open assessment or typed on the entry sheet,
/// with the PDF kept with the structure. Also writes the screenshots.
/// </summary>
public class FieldDataInUiTests
{
	private static string Pdf(UiSession ui, string name, byte[] bytes)
	{
		string path = Path.Combine(ui.Folder, name);
		File.WriteAllBytes(path, bytes);
		return path;
	}

	private static async Task<EcImportSheetViewModel> WaitForCertificateSheet(UiSession ui, Task import)
	{
		// The PDF worker can finish before the UI continuation opens the sheet.
		SheetHost sheets = ui.Main.Sheets;
		TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnChanged(object sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(SheetHost.Current) && sheets.Current != null)
			{
				opened.TrySetResult();
			}
		}
		sheets.PropertyChanged += OnChanged;
		try
		{
			if (sheets.Current == null)
			{
				Task first = await Task.WhenAny(opened.Task, import).WaitAsync(TimeSpan.FromSeconds(30));
				await first;
			}
		}
		finally
		{
			sheets.PropertyChanged -= OnChanged;
		}
		ui.Pump();
		return Assert.IsType<EcImportSheetViewModel>(sheets.Current);
	}

	[AvaloniaFact]
	public async Task ElevationCertificate_TheTickedValuesReachTheEditor_AndThePdfIsKept()
	{
		using UiSession ui = WithSamples();
		Guid id = Row(ui, "123");
		ui.Main.OpenAssessment(id);
		ui.Pump();
		AssessmentEditorViewModel editor = ui.Main.Editor;
		Assert.True(editor.Sections.Single(s => s.HasElevationCertificate).AllFields.Any(f => f.Member == nameof(PropertyRecord.BFE)));

		ui.Dialogs.Answers.Enqueue(new[] { Pdf(ui, "ec.pdf", EcTestForms.Xfa(EcTestForms.Datasets(EcTestForms.FilledValues()))) });
		Task import = editor.ImportElevationCertificateCommand.ExecuteAsync(null);
		EcImportSheetViewModel sheet = await WaitForCertificateSheet(ui, import);
		Assert.True(sheet.CanRead);
		Assert.True(sheet.HasAddressWarning);   // the made-up certificate is for 123 Example Road
		EcRowViewModel bfe = Assert.Single(sheet.Rows, r => r.Key == "Property.BFE");
		Assert.True(bfe.IsChecked);
		foreach (EcRowViewModel r in sheet.Rows.Where(r => r.Key != "Property.BFE"))
		{
			r.IsChecked = false;
		}
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("64b-elevation-certificate");
		sheet.SaveCommand.Execute(null);
		await import;
		ui.Pump();

		Assert.Equal(742.5m, ui.Store.LoadAssessment(id).Property.BFE);
		Assert.Equal(742.5m, ui.Main.Editor.Property.BFE);   // the open editor shows it
		Assert.Single(ui.Store.GetDocuments(ui.Main.Editor.Property.PropertyID), d => d.Kind == DocumentKinds.ElevationCertificate);
		Assert.Contains(ui.Store.GetHistory(id), h => h.Via == SaveVia.EcImport && h.Field == "Property.BFE");
	}

	[AvaloniaFact]
	public async Task AFlatCertificate_OpensTheEntrySheet_AndARefusedValueSavesNothing()
	{
		using UiSession ui = WithSamples();
		Guid id = Row(ui, "123");
		ui.Main.OpenAssessment(id);
		ui.Pump();
		ui.Dialogs.Answers.Enqueue(new[] { Pdf(ui, "scan.pdf", EcTestForms.Plain()) });
		Task import = ui.Main.Editor.ImportElevationCertificateCommand.ExecuteAsync(null);
		EcImportSheetViewModel sheet = await WaitForCertificateSheet(ui, import);
		Assert.True(sheet.IsEntrySheet);
		Assert.Equal(EcImport.EntryKeys, sheet.Rows.Select(r => r.Key));

		sheet.Rows.Single(r => r.Key == "Property.FirstFloorElevation").Value = "not a number";
		sheet.SaveCommand.Execute(null);
		Assert.True(sheet.HasError);
		Assert.Empty(ui.Store.GetDocuments(ui.Main.Editor.Property.PropertyID));

		sheet.Rows.Single(r => r.Key == "Property.FirstFloorElevation").Value = "741.2";
		sheet.SaveCommand.Execute(null);
		await import;
		ui.Pump();
		Assert.Equal(741.2m, ui.Store.LoadAssessment(id).Property.FirstFloorElevation);
		Assert.Single(ui.Store.GetDocuments(ui.Main.Editor.Property.PropertyID));
	}

	[AvaloniaFact]
	public async Task FloodDepth_FromAMarksFile_FillsTheTickedStructures_AsTheDepthTool()
	{
		using UiSession ui = WithSamples();
		Guid id = Row(ui, "123");
		ui.Store.Apply(id, f =>
		{
			f.Property.Latitude = 39.7m;
			f.Property.Longitude = -84.2m;
			f.Property.Datum = "NAVD88";
			f.Property.FirstFloorElevation = 740m;
		});
		string csv = Path.Combine(ui.Folder, "marks.csv");
		File.WriteAllText(csv, "latitude,longitude,elev_ft,vertical_datum_name,hwm_quality_id\n39.7005,-84.2,742.5,NAVD88,2\n39.6995,-84.2,742.5,NAVD88,2\n");
		ui.Services.RaiseDataChanged();
		ui.Pump();

		ui.Main.Structures.Rows.Single(r => r.AssessmentID == id).IsChecked = true;
		Task depth = ui.Main.Structures.FloodDepthCommand.ExecuteAsync(null);
		ui.Pump();
		DepthSheetViewModel sheet = Assert.IsType<DepthSheetViewModel>(ui.Main.Sheets.Current);
		ui.Dialogs.Answers.Enqueue(new[] { csv });
		await sheet.ChooseMarksFileCommand.ExecuteAsync(null);
		ui.Pump();
		FloodDepthRowViewModel row = Assert.Single(sheet.Rows);
		Assert.True(row.IsChecked);
		Assert.Contains("742.5 ft", row.Proposed);
		Assert.Contains("2.5 ft above the floor", row.Proposed);
		Assert.Contains("2 marks", sheet.MarksSummary);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("65b-flood-depth");
		sheet.SaveCommand.Execute(null);
		await depth;

		AssessmentFile now = ui.Store.LoadAssessment(id);
		Assert.Equal(742.5m, now.Assessment.DepthOfFlood);
		Assert.Equal(2.5m, now.Assessment.DepthOfFloodAboveFFE);
		Assert.Contains(ui.Store.GetHistory(id), h => h.Via == SaveVia.DepthTool);
	}

	[AvaloniaFact]
	public async Task FloodDepth_KeepsTheLoadedMarksWithTheEvent_AndLoadsThemNextTime()
	{
		using UiSession ui = WithSamples();
		Guid id = Row(ui, "123");
		ui.Store.Apply(id, f =>
		{
			f.Property.Latitude = 39.7m;
			f.Property.Longitude = -84.2m;
			f.Property.Datum = "NAVD88";
			f.Property.FirstFloorElevation = 740m;
			f.Assessment.DepthOfFlood = 745m;
		});
		EventRecord flood = ui.Store.SaveEvent(new EventRecord { Name = "Example flood" });
		ui.Store.SetEvent(new[] { id }, flood.EventID);
		string csv = Path.Combine(ui.Folder, "marks.csv");
		File.WriteAllText(csv, "latitude,longitude,elev_ft,vertical_datum_name,hwm_quality_id\n39.7005,-84.2,742.5,NAVD88,2\n39.6995,-84.2,742.5,NAVD88,2\n");
		ui.Store.UserName = "Reviewer";
		ui.Services.RaiseDataChanged();
		ui.Pump();

		async Task<DepthSheetViewModel> OpenTool()
		{
			ui.Main.Structures.Rows.Single(r => r.AssessmentID == id).IsChecked = true;
			Task depth = ui.Main.Structures.FloodDepthCommand.ExecuteAsync(null);
			ui.Pump();
			await Task.Yield();
			return Assert.IsType<DepthSheetViewModel>(ui.Main.Sheets.Current);
		}

		DepthSheetViewModel sheet = await OpenTool();
		Assert.Equal("Keep these marks with the event", sheet.KeepMarksLabel);
		Assert.True(sheet.KeepMarks);
		Assert.False(sheet.HasStoredMarks);
		ui.Dialogs.Answers.Enqueue(new[] { csv });
		await sheet.ChooseMarksFileCommand.ExecuteAsync(null);
		ui.Pump();
		StoredHighWaterMarks kept = ui.Store.GetHighWaterMarks(flood.EventID);
		Assert.Equal(("File: marks.csv", 2), (kept.Set.Source, kept.Marks.Count));
		Assert.StartsWith("Stored with the event: File: marks.csv, 2 marks, loaded on ", sheet.StoredMarksText);
		Assert.EndsWith(" by Reviewer.", sheet.StoredMarksText);
		Assert.Equal(kept.Marks, ui.Services.HighWaterMarks.Marks);   // and for the map
		// Unticking forgets the marks just kept; ticking again keeps them.
		sheet.KeepMarks = false;
		Assert.Null(ui.Store.GetHighWaterMarks(flood.EventID));
		Assert.False(sheet.HasStoredMarks);
		sheet.KeepMarks = true;
		Assert.NotNull(ui.Store.GetHighWaterMarks(flood.EventID));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		sheet.CancelCommand.Execute(null);
		ui.Pump();

		// The Review checks use them, offline.
		Assert.Single(Sde.Core.Quality.QaRules.Check(ui.Store.LoadQaInput(new[] { id })), f => f.RuleId == Sde.Core.Quality.QaRuleIds.DepthVsHighWaterMarks);

		// Next time the tool opens for the event, they are already there.
		DepthSheetViewModel again = await OpenTool();
		Assert.True(again.HasStoredMarks);
		Assert.Contains("File: marks.csv", again.StoredMarksText);
		Assert.Contains("742.5 ft", Assert.Single(again.Rows).Proposed);
		again.RemoveStoredMarksCommand.Execute(null);
		Assert.False(again.HasStoredMarks);
		Assert.Null(ui.Store.GetHighWaterMarks(flood.EventID));
		Assert.Single(again.Rows);   // still loaded in the open sheet
		again.CancelCommand.Execute(null);
		ui.Pump();

		// Opening the database again offers no marks to the map; keeping them again does.
		ui.Services.Open(ui.Store.Database.FilePath);
		Assert.False(ui.Services.HighWaterMarks.HasMarks);
		ui.Store.SaveHighWaterMarks(flood.EventID, kept.Marks, "File: marks.csv");
		ui.Services.Open(ui.Store.Database.FilePath);
		Assert.Equal(("marks.csv", 2), (ui.Services.HighWaterMarks.Source, ui.Services.HighWaterMarks.Marks.Count));
	}

	[AvaloniaFact]
	public async Task ACertificateFolder_IsMatchedByAddress_ReviewedAndImportedInOneBatch()
	{
		using UiSession ui = WithSamples();
		string folder = Path.Combine(ui.Folder, "certificates");
		Directory.CreateDirectory(folder);
		Dictionary<string, string> mine = EcTestForms.FilledValues();
		mine["headerBuildingStreetAddress"] = "123 River Street";
		mine["headerZIP"] = ui.Store.GetProperties().Single(p => p.StreetNumber == "123").ZipCode;   // the sample's own ZIP
		Dictionary<string, string> theirs = EcTestForms.FilledValues();
		theirs["headerBuildingStreetAddress"] = "900 Nowhere Lane";
		File.WriteAllBytes(Path.Combine(folder, "a-river.pdf"), EcTestForms.Xfa(EcTestForms.Datasets(mine)));
		File.WriteAllBytes(Path.Combine(folder, "b-nowhere.pdf"), EcTestForms.Xfa(EcTestForms.Datasets(theirs)));
		File.WriteAllBytes(Path.Combine(folder, "c-scan.pdf"), EcTestForms.Plain());
		File.WriteAllText(Path.Combine(folder, "d-broken.pdf"), "not a pdf");

		ui.Main.ShowCommand.Execute(Page.ImportExport);
		ui.Dialogs.Answers.Enqueue(folder);
		Task start = ui.Main.ImportExport.ImportCertificateFolderCommand.ExecuteAsync(null);
		await Until(ui, () => ui.Main.Sheets.Current is EcFolderSheetViewModel);
		EcFolderSheetViewModel sheet = (EcFolderSheetViewModel)ui.Main.Sheets.Current;
		Assert.Equal(new[] { "a-river.pdf", "b-nowhere.pdf", "c-scan.pdf", "d-broken.pdf" }, sheet.Rows.Select(r => r.FileName));
		EcFolderRowViewModel river = sheet.Rows[0];
		Assert.Equal("123 River Street", river.Structure);
		Assert.True(river.IsChecked);
		Assert.True(river.ChangeCount > 0);
		Assert.Contains(river.Details, d => d.StartsWith("Base flood elevation", StringComparison.Ordinal));
		Assert.All(sheet.Rows.Skip(1), r =>
		{
			Assert.False(r.CanInclude);
			Assert.False(r.IsChecked);
			Assert.NotNull(r.Reason);
		});
		Assert.Contains("No structure", sheet.Rows[1].Reason);
		Assert.Contains("1 matched", sheet.Summary);
		ui.Pump();
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		await sheet.ImportCommand.ExecuteAsync(null);
		await start;
		Assert.Null(ui.Main.Sheets.Current);
		Guid id = ui.Store.LoadAllAssessments().Single(a => a.Property.StreetNumber == "123").Assessment.AssessmentID;
		Assert.Equal(742.5m, ui.Store.LoadAssessment(id).Property.BFE);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Elevation certificates imported: Imported 1 certificate;", StringComparison.Ordinal));
		string batch = ui.Store.GetHistory(id).First(h => h.Via == SaveVia.EcImport && h.Field != null).BatchId;
		ui.Store.RevertBatch(batch);
		Assert.NotEqual(742.5m, ui.Store.LoadAssessment(id).Property.BFE);
	}

	[AvaloniaTheory]
	[InlineData("P-101", "P-102")]
	[InlineData("P-101", "P-101")]
	[InlineData(null, null)]
	public void ScannedCertificate_DistinguishesStructuresAtTheSameAddressInTheChooser(string parcelA, string parcelB)
	{
		using UiSession ui = new UiSession();
		foreach (string parcel in new[] { parcelA, parcelB })
		{
			PropertyRecord property = ui.Store.SaveProperty(new PropertyRecord
			{
				StructureTypeID = 1, StreetNumber = "123", StreetName = "River Street", ZipCode = "00001", ParcelNumber = parcel,
			});
			ui.Store.CreateAssessment(property.PropertyID, applyDefaults: false);
		}
		Dictionary<string, string> values = EcTestForms.FilledValues();
		values["headerBuildingStreetAddress"] = "123 River Street";
		values["headerZIP"] = "00001";
		string pdf = Pdf(ui, "river.pdf", EcTestForms.Xfa(EcTestForms.Datasets(values)));
		EcFolderSheetViewModel sheet = new EcFolderSheetViewModel(ui.Services, ui.Folder, EcFolderImport.Scan(ui.Store, [pdf]));
		_ = ui.Main.Sheets.ShowAsync(sheet);
		ui.Pump();
		EcFolderRowViewModel row = Assert.Single(sheet.Rows);
		Assert.True(row.IsAmbiguous);
		ComboBox chooser = ui.Window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.DataContext == row);
		Assert.Equal(2, row.Candidates.Select(c => c.Label).Distinct().Count());
		foreach (EcCandidate candidate in row.Candidates)
		{
			chooser.SelectedItem = candidate;
			ui.Pump();
			PropertyRecord property = ui.Store.LoadAssessment(candidate.AssessmentID).Property;
			Assert.Contains(parcelA == parcelB ? "Structure " + property.PropertyID : "Parcel " + property.ParcelNumber, candidate.Label);
			Assert.Contains(chooser.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == candidate.Label);
			Assert.Equal(candidate.AssessmentID, row.Preview.AssessmentID);
		}
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void PickingAStructureAnotherRowAlreadyHas_KeepsTheCheckedCertificate(bool ambiguousFirst)
	{
		using UiSession ui = WithSamples();
		string folder = Path.Combine(ui.Folder, "certificates");
		Directory.CreateDirectory(folder);
		Dictionary<string, string> values = EcTestForms.FilledValues();
		values["headerBuildingStreetAddress"] = "123 River Street";
		values["headerZIP"] = ui.Store.GetProperties().Single(p => p.StreetNumber == "123").ZipCode;
		string pdf = Path.Combine(folder, "a-river.pdf");
		File.WriteAllBytes(pdf, EcTestForms.Xfa(EcTestForms.Datasets(values)));
		EcFolderEntry matched = Assert.Single(EcFolderImport.Scan(ui.Store, new[] { pdf }));
		EcCandidate river = Assert.Single(matched.Candidates);
		Guid other = ui.Store.ListStructures().First(s => s.AssessmentID != null && s.AssessmentID != river.AssessmentID).AssessmentID.Value;
		// One file whose address matched two structures, one of them the other file's.
		EcFolderEntry ambiguous = new EcFolderEntry
		{
			PdfPath = pdf,
			Read = matched.Read,
			CertificateAddress = matched.CertificateAddress,
			Candidates = new[] { new EcCandidate(other, "Other"), river },
			Problem = "More than one structure has this address. Choose one, or skip it.",
		};
		EcFolderEntry[] entries = ambiguousFirst ? new[] { ambiguous, matched } : new[] { matched, ambiguous };
		EcFolderSheetViewModel sheet = new EcFolderSheetViewModel(ui.Services, folder, entries);
		EcFolderRowViewModel choice = sheet.Rows.Single(r => r.IsAmbiguous);
		EcFolderRowViewModel checkedRow = sheet.Rows.Single(r => !r.IsAmbiguous);
		Assert.True(checkedRow.IsChecked);

		choice.SelectedCandidate = river;
		Assert.True(checkedRow.IsChecked);
		Assert.Null(checkedRow.Reason);
		Assert.False(choice.IsChecked);
		Assert.Equal("Another file in this folder is for the same structure. Only one can be imported.", choice.Reason);

		choice.IsChecked = true;
		Assert.True(choice.IsChecked);
		Assert.Null(choice.Reason);
		Assert.False(checkedRow.IsChecked);
		Assert.True(checkedRow.Duplicate);

		choice.SelectedCandidate = ambiguous.Candidates[0];
		Assert.Null(choice.Reason);
		Assert.Null(checkedRow.Reason);
		Assert.True(choice.IsChecked);
	}

	[AvaloniaFact]
	public async Task CheckingASecondCertificateForAStructure_UnchecksTheFirst_AndImportsOne()
	{
		using UiSession ui = WithSamples();
		string folder = Path.Combine(ui.Folder, "certificates");
		Directory.CreateDirectory(folder);
		Dictionary<string, string> values = EcTestForms.FilledValues();
		values["headerBuildingStreetAddress"] = "123 River Street";
		values["headerZIP"] = ui.Store.GetProperties().Single(p => p.StreetNumber == "123").ZipCode;
		string[] pdfs = { Path.Combine(folder, "a.pdf"), Path.Combine(folder, "b.pdf") };
		foreach (string pdf in pdfs)
		{
			File.WriteAllBytes(pdf, EcTestForms.Xfa(EcTestForms.Datasets(values)));
		}
		EcFolderSheetViewModel sheet = new EcFolderSheetViewModel(ui.Services, folder, EcFolderImport.Scan(ui.Store, pdfs));
		Assert.Equal(new[] { true, false }, sheet.Rows.Select(r => r.IsChecked));

		sheet.Rows[1].IsChecked = true;
		Assert.Equal(new[] { false, true }, sheet.Rows.Select(r => r.IsChecked));
		Assert.Contains("2 matched to a structure, 0 not. 1 checked.", sheet.Summary);

		await sheet.ImportCommand.ExecuteAsync(null);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Elevation certificates imported: Imported 1 certificate;", StringComparison.Ordinal));
	}

	[AvaloniaFact]
	public async Task FloodDepth_IsEstimatedAgain_WhenAnOptionTheUnitsOrADatumChanges()
	{
		using UiSession ui = WithSamples();
		Guid id = Row(ui, "123");
		Guid other = Row(ui, "48");
		foreach ((Guid a, decimal lat) in new[] { (id, 39.7m), (other, 39.7002m) })
		{
			ui.Store.Apply(a, f =>
			{
				f.Property.Latitude = lat;
				f.Property.Longitude = -84.2m;
				f.Property.Datum = "NAVD88";
				f.Property.FirstFloorElevation = 740m;
				f.Assessment.CauseofDamageID = 20;   // flood
			});
		}
		string csv = Path.Combine(ui.Folder, "marks.csv");
		File.WriteAllText(csv, "latitude,longitude,elev_ft,hwm_quality_id\n39.7003,-84.2,742.5,2\n39.6990,-84.2,748.5,2\n");
		DepthSheetViewModel sheet = new DepthSheetViewModel(ui.Services, new[] { id, other });
		sheet.LoadMarksFile(csv);
		string Proposed(Guid a) => sheet.Rows.Single(r => r.Row.AssessmentID == a).Proposed;

		// The marks don't name a datum, so the one chosen for them is used, also when it is chosen after the file.
		Assert.All(ui.Services.HighWaterMarks.Marks, m => Assert.Null(m.DatumName));
		sheet.MarksDatum = "NAVD88";
		Assert.All(ui.Services.HighWaterMarks.Marks, m => Assert.Equal("NAVD88", m.DatumName));

		// The options change what is proposed. A structure the person unticked stays unticked.
		Assert.All(sheet.Rows, r => Assert.True(r.IsChecked, r.Address + ": " + r.Note));
		sheet.Rows.Single(r => r.Row.AssessmentID == other).IsChecked = false;
		string both = Proposed(id);
		sheet.NearestCount = 1;
		Assert.NotEqual(both, Proposed(id));
		Assert.Contains("742.5 ft", Proposed(id));
		Assert.Equal(new[] { true, false }, new[] { id, other }.Select(a => sheet.Rows.Single(r => r.Row.AssessmentID == a).IsChecked));
		sheet.RadiusMeters = 5;
		Assert.DoesNotContain(sheet.Rows, r => r.CanApply);
		sheet.RadiusMeters = 1000;
		sheet.WorstQuality = 1;
		Assert.DoesNotContain(sheet.Rows, r => r.CanApply);
		sheet.WorstQuality = 6;
		// Also after a value on the way, such as a half-typed radius, that gave it no estimate.
		Assert.Equal(new[] { true, false }, new[] { id, other }.Select(a => sheet.Rows.Single(r => r.Row.AssessmentID == a).IsChecked));

		// A grid in meters: its values are feet until Metres is chosen.
		string tif = Path.Combine(ui.Folder, "surface.tif");
		GeoTiffWriter.Write(tif, DepthSurface.Compute(new[] { new HighWaterMark { Id = "1", Latitude = 39.7, Longitude = -84.2, ElevationFt = 226m, DatumName = "NAVD88" } }, -84.21, 39.69, -84.19, 39.71, 20, 20));
		sheet.IsGrid = true;
		ui.Dialogs.Answers.Enqueue(new[] { tif });
		await sheet.ChooseGridCommand.ExecuteAsync(null);
		Assert.Contains("226.0 ft", Proposed(id));
		sheet.GridInMeters = true;
		Assert.Contains("741.5 ft", Proposed(id));
		sheet.GridDatum = "Not given";
		Assert.Null(sheet.Rows.Single(r => r.Row.AssessmentID == id).Row.Estimate.DatumName);
		sheet.IsMarksFile = true;
		Assert.Contains("742.5 ft", Proposed(id));
	}
}
