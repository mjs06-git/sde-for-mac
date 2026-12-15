using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Data;
using Sde.Reports;

namespace Sde.App.ViewModels;

public sealed partial class MainViewModel
{
	private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

	/// <summary>
	/// The print or report action of the page showing, or null when it has none: the open assessment's Summary report,
	/// the structure list's Percent Damaged List, the map, the case file, the Summary page's PDF.
	/// </summary>
	private (System.Windows.Input.ICommand Command, object Parameter)? PageReport() => ActivePage switch
	{
		Page.Editor when Editor != null => (Editor.PrintCommand, "Summary"),
		Page.Structures => (Structures.PrintCommand, "PercentDamaged"),
		Page.Map => (Map.PrintMapCommand, null),
		Page.CaseFile when CaseFilePage != null => (CaseFilePage.PrintCommand, null),
		Page.Dashboard => (Dashboard.SummaryPdfCommand, null),
		_ => null,
	};

	private bool CanPrintPage() => PageReport() is { } r && r.Command.CanExecute(r.Parameter);

	/// <summary>File, then Print… (⌘P): the page's own print or report action, as its toolbar or menu offers.</summary>
	[RelayCommand(CanExecute = nameof(CanPrintPage))]
	private void PrintPage()
	{
		if (PageReport() is { } r)
		{
			r.Command.Execute(r.Parameter);
		}
	}

	/// <summary>
	/// Renders one of FEMA's reports to a PDF and opens it in Preview, where it can be printed. Where the app can show a PDF itself
	/// (<see cref="IDialogs.CanPreviewPdf"/>) it renders to a temporary file and shows it in a sheet first, which saves it on request;
	/// otherwise it asks where to save before rendering.
	/// <paramref name="kind"/> is a ReportKind name, optionally with "-NoPhotos" (the original's "without photos" layouts)
	/// or "-Explained" (the Detail report with a "Why This Number" page).
	/// </summary>
	private async Task PrintReportAsync(string kind, IReadOnlyList<Guid> assessmentIds)
	{
		if (_app.Jobs.IsExclusive)
		{
			return;
		}
		if (assessmentIds.Count == 0)
		{
			_app.Dialogs.Notify("Nothing to print", "There are no assessments in the list. Add a structure, or clear the search.");
			return;
		}
		bool noPhotos = kind.EndsWith("-NoPhotos", StringComparison.Ordinal);
		bool explained = kind.EndsWith("-Explained", StringComparison.Ordinal);
		ReportKind reportKind = Enum.Parse<ReportKind>(kind.Split('-')[0]);

		SdeStore store = _app.Store;
		string suggested = ReportFileName(store, reportKind, assessmentIds);
		// Where the PDF can be shown in the app, render it first and let the preview sheet ask where to save.
		bool preview = _app.Dialogs.CanPreviewPdf;
		string path = preview
			// Its own folder, so the report keeps its real name if it is opened in Preview and printed or saved from there.
			? Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "SDE preview " + Guid.NewGuid().ToString("N"))).FullName, suggested)
			: await _app.Dialogs.SaveFileAsync("Save the report", suggested, "PDF document", "pdf");
		if (path == null || _app.Jobs.IsExclusive)
		{
			return;
		}

		if (!ReferenceEquals(store, _app.Store))
		{
			_app.Dialogs.Notify("The Database Changed", "Choose Print again in the open database.");
			return;
		}
		if (Editor?.TrySave() == false)
		{
			if (preview)
			{
				TryDelete(path, withFolder: true);
			}
			return;
		}
		bool existed = File.Exists(path);
		JobOutcome<bool> outcome = await _app.Jobs.RunAsync("Creating the report", (_, _) =>
		{
			// Print in the order the user sees (the store returns them in database order).
			Sde.Core.MethodsSettings methods = store.GetMethods();
			Dictionary<Guid, int> order = assessmentIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
			List<AssessmentFile> files = store.LoadAssessments(assessmentIds).OrderBy(f => order[f.Assessment.AssessmentID]).ToList();
			ReportRequest request = new ReportRequest
			{
				Kind = reportKind,
				Assessments = files,
				SubstantialPercent = methods.SubstantialPercent,
				IncludePhotos = !noPhotos,
				IncludeExplanation = explained,
				DetailLayout = Sde.Reports.DetailLayout.Load(store),
				Methods = methods,
				LeaveOutOwnerDetails = store.GetExportsLeaveOutOwnerDetails(),
				PhotosFolder = store.AttachmentsFolder,
				// Photos print with their markup (water lines, arrows, labels); the photo files never change.
				PhotoMarkups = noPhotos ? null : store.GetPhotoMarkups(assessmentIds),
			};
			ReportGenerator.RenderToFile(request, store.Reference, path);
			return true;
		}, "Couldn't create the report", canStop: false);
		if (!outcome.Completed)
		{
			if (preview || (outcome.Kind == JobOutcomeKind.Failed && !existed))
			{
				TryDelete(path, preview);
			}
			return;
		}
		if (!preview)
		{
			_app.Dialogs.Open(path);
			return;
		}
		ReportPreviewSheetViewModel sheet = null;
		try
		{
			// Saving closes the sheet with the new path; opening it in Preview matches what saving did before.
			sheet = new ReportPreviewSheetViewModel(_app.Dialogs, _app.Errors, path, suggested);
			if (await _app.Sheets.ShowAsync(sheet) is string saved)
			{
				_app.Dialogs.Open(saved);
			}
		}
		finally
		{
			// Preview may still have the file open; macOS clears the temporary folder later.
			if (sheet?.OpenedInPreview != true)
			{
				TryDelete(path, withFolder: true);
			}
		}
	}

	/// <summary>Deletes the file, or with <paramref name="withFolder"/> the preview's own temporary folder holding it.</summary>
	private static void TryDelete(string path, bool withFolder = false)
	{
		try
		{
			if (withFolder)
			{
				Directory.Delete(Path.GetDirectoryName(path), recursive: true);
			}
			else
			{
				File.Delete(path);
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	/// <summary>e.g. "Summary report – 123 Main St.pdf" for one assessment, "Community report – 12 structures.pdf" for many.</summary>
	private static string ReportFileName(SdeStore store, ReportKind kind, IReadOnlyList<Guid> ids)
	{
		string name = kind switch
		{
			ReportKind.Summary => "Summary report",
			ReportKind.Detail => "Detailed report",
			ReportKind.PercentDamaged => "Percent damaged list",
			_ => "Community report",
		};
		string what = ids.Count == 1 && store.LoadAssessmentHeader(ids[0]) is AssessmentFile f && AssessmentEditorViewModel.Address(f.Property, store.Reference, empty: null) is string a
			? a
			: $"{ids.Count} assessment{(ids.Count == 1 ? "" : "s")}";
		string file = $"{name} – {what}.pdf";
		return string.Concat(file.Split(InvalidFileNameChars)).Replace(':', '-');
	}
}
