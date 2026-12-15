using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;
using Sde.Interop.ElevationCertificates;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One certificate in a folder: the address read, the structure it matched, what would change, and a box.</summary>
public sealed partial class EcFolderRowViewModel : ObservableObject
{
	private readonly EcFolderEntry _entry;
	private readonly SdeStore _store;

	public EcFolderRowViewModel(SdeStore store, EcFolderEntry entry)
	{
		_store = store;
		_entry = entry;
		Preview = entry.Preview;
		SelectedCandidate = entry.Candidates.Count == 1 ? entry.Candidates[0] : null;
	}

	public string FileName => Path.GetFileName(_entry.PdfPath);

	public string Address => string.IsNullOrEmpty(_entry.CertificateAddress) ? "(none)" : _entry.CertificateAddress;

	/// <summary>The structures to choose from when the address matches several.</summary>
	public IReadOnlyList<EcCandidate> Candidates => _entry.Candidates;

	public bool IsAmbiguous => _entry.Candidates.Count > 1;

	/// <summary>True when another file is preferred for this structure.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Reason), nameof(IsProblem))]
	public partial bool Duplicate { get; set; }

	public EcImportPreview Preview { get; private set; }

	/// <summary>The structure picked from <see cref="Candidates"/> (the only one, when one matched).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Structure))]
	public partial EcCandidate SelectedCandidate { get; set; }

	public string Structure => SelectedCandidate?.Address ?? "";

	partial void OnSelectedCandidateChanged(EcCandidate value)
	{
		if (!IsAmbiguous)
		{
			return;
		}
		Preview = value == null ? null : EcImport.Preview(_store, value.AssessmentID, _entry.PdfPath, _entry.Read);
		OnPropertyChanged(nameof(CanInclude));
		OnPropertyChanged(nameof(ChangeCount));
		OnPropertyChanged(nameof(Details));
		OnPropertyChanged(nameof(Reason));
		OnPropertyChanged(nameof(IsProblem));
	}

	public bool CanInclude => Preview != null;

	/// <summary>How many values would change.</summary>
	public int ChangeCount => Preview?.Changes.Count(c => c.Differs) ?? 0;

	/// <summary>Why the row can't be checked, in plain English; null when it can.</summary>
	public string Reason => Preview != null ? (Duplicate ? "Another file in this folder is for the same structure. Only one can be imported." : null) : _entry.Problem;

	public bool IsProblem => Reason != null;

	/// <summary>The proposed changes, one line each.</summary>
	public IReadOnlyList<string> Details => Preview?.Changes.Where(c => c.Differs)
		.Select(c => $"{c.Label}: {(string.IsNullOrEmpty(c.Current) ? "(blank)" : c.Current)} to {c.Proposed}").ToList() ?? new List<string>();

	[ObservableProperty]
	public partial bool IsChecked { get; set; }

	public string CheckName => "Import " + FileName;
}

/// <summary>
/// Import and export, then Import a Folder of Elevation Certificates: one row per PDF with the address read, the
/// structure it matched, how many values would change and a box. The checked rows are imported in one edit history
/// batch. Closes with the <see cref="EcFolderResult"/>.
/// </summary>
public sealed partial class EcFolderSheetViewModel : SheetViewModel
{
	private readonly AppServices _app;
	private readonly string _folder;

	public EcFolderSheetViewModel(AppServices app, string folder, IReadOnlyList<EcFolderEntry> entries) : base("Elevation certificates")
	{
		_app = app;
		_folder = folder;
		Rows = entries.Select(e => new EcFolderRowViewModel(app.Store, e)).ToList();
		MarkDuplicates();
		foreach (EcFolderRowViewModel r in Rows)
		{
			r.IsChecked = r.CanInclude && r.ChangeCount > 0 && !r.Duplicate;
			r.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(EcFolderRowViewModel.SelectedCandidate))
				{
					r.IsChecked = r.CanInclude && r.ChangeCount > 0 && !SameStructure(r).Any(o => o.IsChecked);
				}
				else if (e.PropertyName == nameof(EcFolderRowViewModel.IsChecked) && r.IsChecked)
				{
					foreach (EcFolderRowViewModel o in SameStructure(r))
					{
						o.IsChecked = false;
					}
				}
				else if (e.PropertyName != nameof(EcFolderRowViewModel.IsChecked))
				{
					return;
				}
				MarkDuplicates();
				ImportCommand.NotifyCanExecuteChanged();
				OnPropertyChanged(nameof(Summary));
			};
		}
	}

	/// <summary>The other rows for the same structure. Checking one unchecks these, so one batch never applies two certificates to it.</summary>
	private IEnumerable<EcFolderRowViewModel> SameStructure(EcFolderRowViewModel row) =>
		Rows.Where(o => o != row && o.Preview != null && o.Preview.AssessmentID == row.Preview?.AssessmentID);

	/// <summary>Marks the other files for each structure, preferring the checked file or the first when none is checked.</summary>
	private void MarkDuplicates()
	{
		foreach (IGrouping<Guid?, EcFolderRowViewModel> group in Rows.GroupBy(r => r.Preview?.AssessmentID))
		{
			EcFolderRowViewModel preferred = group.FirstOrDefault(r => r.IsChecked) ?? group.First();
			foreach (EcFolderRowViewModel r in group)
			{
				r.Duplicate = group.Key.HasValue && r != preferred;
			}
		}
	}

	public override SheetSize Size => SheetSize.Large;

	public IReadOnlyList<EcFolderRowViewModel> Rows { get; }

	public string Summary
	{
		get
		{
			int matched = Rows.Count(r => r.CanInclude);
			int checkedRows = Rows.Count(r => r.IsChecked && r.CanInclude);
			return $"{Rows.Count} certificate{(Rows.Count == 1 ? "" : "s")} in {Path.GetFileName(_folder.TrimEnd(Path.DirectorySeparatorChar))}: {matched} matched to a structure, {Rows.Count - matched} not. "
				+ $"{checkedRows} checked. Final, Letter sent and checked-out assessments are skipped.";
		}
	}

	[RelayCommand(CanExecute = nameof(CanImport))]
	private async Task Import()
	{
		List<EcImportPreview> chosen = Rows.Where(r => r.IsChecked && r.CanInclude).Select(r => r.Preview).ToList();
		List<Guid> ids = chosen.Select(p => p.AssessmentID).Distinct().ToList();
		JobOutcome<EcFolderResult> outcome = await _app.Writes.WriteAsync(ids, () => _app.Jobs.RunAsync("Importing elevation certificates",
			(progress, ct) => EcFolderImport.Apply(_app.Store, chosen), "Couldn't import the certificates", canStop: false));
		if (!outcome.Completed)
		{
			return;
		}
		EcFolderResult r = outcome.Value;
		Close(r);
		_app.Dialogs.Notify("Elevation certificates imported",
			$"Imported {r.Imported} certificate{(r.Imported == 1 ? "" : "s")}; {r.Changed} value{(r.Changed == 1 ? "" : "s")} changed. "
			+ (r.Locked == 0 ? "" : $"{r.Locked} skipped because the assessment is Final, Letter sent or checked out. ")
			+ (r.Refused.Count == 0 ? "" : $"{r.Refused.Count} refused: {string.Join("; ", r.Refused)}. ")
			+ "History lists the changes as one EC import. Revert puts the values back; the PDFs stay with the structures.");
	}

	private bool CanImport() => Rows.Any(r => r.IsChecked && r.CanInclude);
}
