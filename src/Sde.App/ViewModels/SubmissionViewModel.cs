using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;
using Sde.Reports;

namespace Sde.App.ViewModels;

/// <summary>
/// Export ▾ → Submission folder on the Structures page: a sheet with the options, then a progress bar while the
/// folder is written (one PDF per assessment, the two lists, the FEMA SDE package and results.csv). Wraps
/// Sde.Reports.SubmissionFolder.
/// </summary>
public sealed partial class SubmissionViewModel(AppServices app, MainViewModel main) : ObservableObject
{
	private IReadOnlyList<Guid> _ids = Array.Empty<Guid>();
	private SdeStore _source;
	private int _ready;
	private int _incomplete;
	private CancellationTokenSource _cancel;

	[ObservableProperty]
	public partial bool IsOpen { get; set; }

	/// <summary>0 = Summary report, 1 = Detailed report.</summary>
	[ObservableProperty]
	public partial int ReportIndex { get; set; }

	[ObservableProperty]
	public partial bool IncludePhotos { get; set; } = true;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanWrite), nameof(Count))]
	public partial bool IncludeIncomplete { get; set; }

	/// <summary>Also write a copy of each marked-up photo with its marks drawn on (FEMA's package keeps the originals).</summary>
	[ObservableProperty]
	public partial bool IncludeMarkedUpCopies { get; set; }

	/// <summary>Also copy the owner letters written for these assessments ("Letters").</summary>
	[ObservableProperty]
	public partial bool IncludeLetters { get; set; }

	/// <summary>Also copy the documents kept with these structures ("Documents").</summary>
	[ObservableProperty]
	public partial bool IncludeDocuments { get; set; }

	/// <summary>Also write the compliance report of these structures' cases.</summary>
	[ObservableProperty]
	public partial bool IncludeComplianceReport { get; set; }

	/// <summary>Also write the event summary of these assessments.</summary>
	[ObservableProperty]
	public partial bool IncludeEventSummary { get; set; }

	/// <summary>Also write each structure's case file ("Case files").</summary>
	[ObservableProperty]
	public partial bool IncludeCaseFiles { get; set; }

	/// <summary>Leave out owner details: shared with the Excel export, the lists and the reports.</summary>
	public Sde.App.Services.ExportPrivacy Privacy => app.ExportPrivacy;

	/// <summary>The labels of the five extra options, for the panel's check boxes (sentence case, as the app's check boxes are).</summary>
	public const string LettersLabel = "Owner letters";
	public const string DocumentsLabel = "Documents kept with the structures";
	public const string ComplianceReportLabel = "Compliance report";
	public const string EventSummaryLabel = "Event summary";
	public const string CaseFilesLabel = "Case files";

	/// <summary>What the last folder written could not include (a letter or document whose file is missing), one line each; shown in the sheet after a run.</summary>
	public System.Collections.ObjectModel.ObservableCollection<string> Warnings { get; } = new();

	public bool HasWarnings => Warnings.Count > 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CanWrite), nameof(CancelText))]
	public partial bool IsWriting { get; set; }

	/// <summary>0–100.</summary>
	[ObservableProperty]
	public partial double ProgressValue { get; set; }

	[ObservableProperty]
	public partial string ProgressText { get; set; }

	/// <summary>"3 assessments: 2 ready, 1 incomplete (left out)".</summary>
	public string Count
	{
		get
		{
			int total = _ready + _incomplete;
			string head = total == 1 ? "1 assessment" : $"{total} assessments";
			if (_incomplete == 0)
			{
				return head;
			}
			return $"{head}: {_ready} ready, {_incomplete} incomplete" + (IncludeIncomplete ? " (included)" : " (left out)");
		}
	}

	public bool CanWrite => !IsWriting && (_ready > 0 || (IncludeIncomplete && _incomplete > 0));

	public string CancelText => IsWriting ? "Stop" : "Close";

	/// <summary>Opens the panel for these assessments (the checked ones, or the whole list).</summary>
	public void Open(IReadOnlyList<Guid> assessmentIds, IEnumerable<StructureRowViewModel> rows)
	{
		_source = app.Store;
		_ids = assessmentIds.ToArray();
		HashSet<Guid> ids = assessmentIds.ToHashSet();
		List<StructureRowViewModel> chosen = rows.Where(r => r.AssessmentID is Guid id && ids.Contains(id)).ToList();
		_incomplete = chosen.Count(r => r.Summary.DamageMessage is null or "" or "Data Entry Incomplete");
		_ready = chosen.Count - _incomplete;
		ProgressText = null;
		ProgressValue = 0;
		Warnings.Clear();
		OnPropertyChanged(nameof(HasWarnings));
		IsOpen = true;
		OnPropertyChanged(nameof(Count));
		OnPropertyChanged(nameof(CanWrite));
	}

	[RelayCommand]
	private async Task Write()
	{
		SdeStore store = _source;
		IReadOnlyList<Guid> ids = _ids;
		bool StillCurrent() => IsOpen && !app.Jobs.IsExclusive && ReferenceEquals(ids, _ids) && ReferenceEquals(store, app.Store);
		if (!CanWrite || !StillCurrent() || !await SampleWarning.ConfirmAsync(app, "a submission folder") || !StillCurrent())
		{
			return;
		}
		string parent = await app.Dialogs.PickFolderAsync("Choose where to put the submission folder");
		if (parent == null || !StillCurrent() || main.Editor?.TrySave() == false)
		{
			return;
		}
		if (!await ExportWarnings.ConfirmNotFinalAsync(app, ids.ToList()) || !StillCurrent()
			|| !await ExportWarnings.ConfirmQaAsync(app, ids.ToList(), main.Review.ShowErrorsFor) || !StillCurrent())
		{
			return;
		}
		SubmissionOptions options = BuildOptions();
		Warnings.Clear();
		OnPropertyChanged(nameof(HasWarnings));
		_cancel = new CancellationTokenSource();
		CancellationToken token = _cancel.Token;
		Progress<SubmissionProgress> progress = new(p =>
		{
			ProgressValue = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
			ProgressText = p.Step;
		});
		IsWriting = true;
		ProgressText = "Starting…";
		SubmissionResult result;
		try
		{
			JobOutcome<SubmissionResult> outcome = await app.Jobs.RunWithUiAsync("Writing the submission folder",
				(_, stop) => Task.Run(() => SubmissionFolder.Write(store, ids, parent, options, progress, stop)),
				"Couldn't write the submission folder", canStop: true, stop: token);
			if (!outcome.Completed)
			{
				ProgressText = outcome.Kind == JobOutcomeKind.Stopped ? "Stopped. Nothing was left behind." : null;
				return;
			}
			result = outcome.Value;
		}
		finally
		{
			IsWriting = false;
			_cancel.Dispose();
			_cancel = null;
		}
		app.Settings.LastExportFolder = parent;
		app.Settings.Save();
		foreach (string warning in result.Warnings)
		{
			Warnings.Add(warning);
		}
		OnPropertyChanged(nameof(HasWarnings));
		if (Warnings.Count == 0)
		{
			IsOpen = false;
		}
		else
		{
			// The sheet stays, showing what couldn't be added, until it is closed.
			ProgressText = $"Written to “{Path.GetFileName(result.Folder)}”.";
		}
		string message = $"{result.Assessments} report{(result.Assessments == 1 ? "" : "s")}, the percent damaged list, the community report, the FEMA SDE package (SDE_1) and results.csv are in “{Path.GetFileName(result.Folder)}”."
			+ (result.Skipped.Count > 0 ? $"\n\nLeft out because they're incomplete: {string.Join(", ", result.Skipped.Take(5))}{(result.Skipped.Count > 5 ? $" and {result.Skipped.Count - 5} more" : "")}." : "")
			+ (result.MissingPhotos.Count > 0 ? $"\n\n{result.MissingPhotos.Count} photo file{(result.MissingPhotos.Count == 1 ? " was" : "s were")} missing." : "")
			+ (result.Warnings.Count > 0 ? "\n\n" + string.Join("\n", result.Warnings.Take(10)) + (result.Warnings.Count > 10 ? $"\n…and {result.Warnings.Count - 10} more" : "") : "");
		app.Dialogs.Notify("Submission folder written", message);
		app.Dialogs.Reveal(result.Folder);
	}

	/// <summary>The folder's options as chosen in the panel.</summary>
	public SubmissionOptions BuildOptions() => new SubmissionOptions
	{
		PerAssessmentReport = ReportIndex == 1 ? ReportKind.Detail : ReportKind.Summary,
		IncludePhotos = IncludePhotos,
		IncludeIncomplete = IncludeIncomplete,
		IncludeMarkedUpCopies = IncludeMarkedUpCopies,
		IncludeLetters = IncludeLetters,
		IncludeDocuments = IncludeDocuments,
		IncludeComplianceReport = IncludeComplianceReport,
		IncludeEventSummary = IncludeEventSummary,
		IncludeCaseFiles = IncludeCaseFiles,
		LeaveOutOwnerDetails = app.ExportPrivacy.LeaveOutOwnerDetails,
	};

	/// <summary>Stops writing (the partly written folder is removed), or closes the panel.</summary>
	[RelayCommand]
	private void Cancel()
	{
		if (IsWriting)
		{
			_cancel?.Cancel();
			ProgressText = "Stopping…";
		}
		else
		{
			IsOpen = false;
		}
	}
}
