using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Interop.ElevationCertificates;

namespace Sde.App.ViewModels;

/// <summary>Import a folder of elevation certificates, matched to structures by address.</summary>
public sealed partial class ImportExportViewModel
{
	/// <summary>
	/// Picks a folder of certificates, reads each PDF and matches its address to a structure, then shows the matches
	/// for review. Nothing is changed until the checked ones are imported.
	/// </summary>
	[RelayCommand]
	private async Task ImportCertificateFolder()
	{
		string folder = await _app.Dialogs.PickFolderAsync("Choose a folder of elevation certificates");
		if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
		{
			return;
		}
		List<string> pdfs = EcFolderImport.PdfsIn(folder);
		if (pdfs.Count == 0)
		{
			_app.Dialogs.Notify("No certificates found", "That folder has no PDFs in it.");
			return;
		}
		JobOutcome<List<EcFolderEntry>> outcome = await _app.Jobs.RunAsync("Reading elevation certificates",
			(progress, ct) => EcFolderImport.Scan(_app.Store, pdfs, (done, total, step) => progress.Report(new JobProgress(done, total, step)), ct),
			"Couldn't read the certificates");
		if (outcome.Completed)
		{
			await _app.Sheets.ShowAsync(new EcFolderSheetViewModel(_app, folder, outcome.Value));
		}
	}
}
