using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Controls;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>One assessment in the review queue: its result, status, open quality findings and open comment threads.</summary>
public sealed partial class ReviewRowViewModel : ObservableObject
{
	public ReviewRowViewModel(StructureSummary summary, ReferenceData reference, AssessmentStatus status, int findings, int errors, int warnings, int comments, MethodsSettings methods = null)
	{
		methods ??= new MethodsSettings();
		Structure = new StructureRowViewModel(summary, reference) { SubstantialPercent = methods.SubstantialPercent, ClosePercent = methods.ClosePercent };
		StatusValue = status;
		FindingCount = findings;
		ErrorCount = errors;
		WarningCount = warnings;
		CommentCount = comments;
	}

	/// <summary>The same row as on Structures (address, result and its colours).</summary>
	public StructureRowViewModel Structure { get; }

	public StructureSummary Summary => Structure.Summary;

	public Guid AssessmentID => Summary.AssessmentID!.Value;

	public string Address => Structure.Address;

	/// <summary>The owner and source record, for the address's tooltip.</summary>
	public string Detail => Structure.Detail;

	public AssessmentStatus StatusValue { get; }

	public string Status => AssessmentStatuses.Label(StatusValue);

	/// <summary>Where the status is in the review workflow, for sorting: Draft, Appeal, Reviewed, Final, Letter sent.</summary>
	public int StatusOrder => StatusValue switch
	{
		AssessmentStatus.Draft => 0,
		AssessmentStatus.Appeal => 1,
		AssessmentStatus.Reviewed => 2,
		AssessmentStatus.Final => 3,
		_ => 4,
	};

	public bool IsLocked => AssessmentStatuses.IsLocked(StatusValue);

	public string Inspected => Structure.Inspected;

	public DateTime InspectedOn => Summary.DateofInspection ?? DateTime.MinValue;

	public string Inspector => Structure.Inspector;

	public ResultState State => Structure.State;

	public string PercentText => Structure.PercentText;

	/// <summary>The percent damaged for sorting (-1 when there is none).</summary>
	public decimal PercentSort => Structure.HasPercent ? Summary.PercentDamage ?? -1 : -1;

	public string Result => Structure.Result;

	/// <summary>Whether there is a percent damaged to show in the inspector's hero.</summary>
	public bool HasPercent => Structure.HasPercent;

	/// <summary>True when the assessment is substantially damaged (the hero's verdict in red).</summary>
	public bool IsSubstantial => Structure.State == ResultState.Substantial;

	/// <summary>The percent damaged for the hero's gauge, 0 to 100.</summary>
	public double PercentValue => Structure.HasPercent ? (double)Math.Clamp(Summary.PercentDamage ?? 0m, 0m, 100m) : 0;

	/// <summary>Where the figure stands against the 50 percent line, for the hero.</summary>
	public string LineText => Structure.HasPercent ? ResultLine.Describe((double)(Summary.PercentDamage ?? 0m), Structure.Threshold) : "";

	public double Threshold => Structure.Threshold;

	/// <summary>Open (not set aside) quality findings about this assessment or its structure.</summary>
	public int FindingCount { get; }

	public int ErrorCount { get; }

	public int WarningCount { get; }

	public bool HasFindings => FindingCount > 0;

	/// <summary>Whether any open check is an error (the Checks column adds "1 error" in red).</summary>
	public bool HasErrors => ErrorCount > 0;

	/// <summary>"1 error", "2 errors".</summary>
	public string ErrorText => ErrorCount == 1 ? "1 error" : $"{ErrorCount:N0} errors";

	public string FindingText => FindingCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"));

	/// <summary>Red when one of the findings is an error, amber for warnings, grey for notes.</summary>
	public Tone FindingTone => ErrorCount > 0 ? Tone.Danger : WarningCount > 0 ? Tone.Warning : Tone.Neutral;

	public string FindingTip => FindingCount == 1 ? "1 open check" : $"{FindingCount} open checks" + (ErrorCount > 0 ? $", {ErrorCount} of them errors" : "");

	/// <summary>Open comment threads.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasComments), nameof(CommentText))]
	public partial int CommentCount { get; set; }

	public bool HasComments => CommentCount > 0;

	public string CommentText => CommentCount.ToString("N0", CultureInfo.GetCultureInfo("en-US"));

	[ObservableProperty]
	public partial bool IsChecked { get; set; }

	public string AccessibleCheck => "Include " + Address;
}

/// <summary>One quality finding, with what can be done about it: open the assessment at its field, set it aside, bring it back.</summary>
public sealed class QaFindingViewModel(QaFinding finding, string address)
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	/// <summary>Opens the assessment at the finding's field (the Review page's command).</summary>
	public IRelayCommand<QaFindingViewModel> Open { get; init; }

	/// <summary>Sets the finding aside with a reason.</summary>
	public IAsyncRelayCommand<QaFindingViewModel> Dismiss { get; init; }

	/// <summary>Brings a finding that was set aside back.</summary>
	public IRelayCommand<QaFindingViewModel> BringBack { get; init; }

	/// <summary>Opens the merge sheet for a duplicate finding (the Review page's command).</summary>
	public IAsyncRelayCommand<QaFindingViewModel> Merge { get; init; }

	public bool IsError => Finding.Severity == QaSeverity.Error;

	public bool IsWarning => Finding.Severity == QaSeverity.Warning;

	public bool IsNote => Finding.Severity == QaSeverity.Info;

	/// <summary>The icon beside the finding, by its severity.</summary>
	public string Icon => Finding.Severity switch
	{
		QaSeverity.Error => "ErrorCircle",
		QaSeverity.Warning => "Warning",
		_ => "Info",
	};

	public QaFinding Finding { get; } = finding;

	public QaRuleInfo Rule { get; } = QaRules.Rule(finding.RuleId);

	/// <summary>The structure's address, or the event's name for a finding about a whole event.</summary>
	public string Address { get; } = address;

	public string Message => Finding.Message;

	public bool IsDismissed => Finding.IsDismissed;

	public bool IsOpen => !IsDismissed;

	/// <summary>"Set aside by Reviewer A on Oct 22, 2026: two units on one parcel".</summary>
	public string DismissedText
	{
		get
		{
			QaDismissalRecord d = Finding.Dismissal;
			if (d == null)
			{
				return null;
			}
			string who = string.IsNullOrWhiteSpace(d.DismissedBy) ? "" : " by " + d.DismissedBy.Trim();
			string when = d.DismissedOn is DateTime on ? " on " + on.ToString("MMM d, yyyy", Us) : "";
			return $"Set aside{who}{when}: {d.Reason}";
		}
	}

	public bool CanDismiss => Rule?.CanDismiss == true && !IsDismissed;

	public bool CanOpen => Finding.AssessmentId != null;

	/// <summary>The checks that find two records of one building: their findings can be merged.</summary>
	public static bool IsDuplicateRule(string ruleId) =>
		ruleId is QaRuleIds.DuplicateParcel or QaRuleIds.DuplicateAddress or QaRuleIds.DuplicateLocation;

	/// <summary>
	/// The other structure of a duplicate finding: the first of the structures its detail names (the detail lists the
	/// other structures' PropertyIDs), or null for a finding that is not about duplicates.
	/// </summary>
	public Guid? OtherPropertyId
	{
		get
		{
			if (!IsDuplicateRule(Finding.RuleId) || string.IsNullOrEmpty(Finding.Detail))
			{
				return null;
			}
			foreach (string part in Finding.Detail.Split(','))
			{
				if (Guid.TryParseExact(part.Trim(), "N", out Guid id) && id != Finding.PropertyId)
				{
					return id;
				}
			}
			return null;
		}
	}

	/// <summary>Whether Merge… is offered: an open duplicate finding with another structure to merge with.</summary>
	public bool CanMerge => Merge != null && !IsDismissed && Finding.PropertyId != null && OtherPropertyId != null;

	public string AccessibleMerge => $"Merge {Address} with its duplicate";

	public string FieldLabel => FieldCatalog.Get(Finding.FieldKey)?.Label;

	public bool HasField => FieldLabel != null;

	/// <summary>"Go to field" when the finding names a field, else "Open".</summary>
	public string OpenText => HasField ? "Go to field" : "Open";

	public string OpenTip => HasField ? $"Open the assessment at {FieldLabel}" : "Open the assessment";

	public string AccessibleOpen => HasField ? $"Go to {FieldLabel} of {Address}" : "Open " + Address;

	public string AccessibleDismiss => $"Set aside {Rule?.Title ?? Finding.RuleId} for {Address}";

	public string AccessibleBringBack => $"Bring back {Rule?.Title ?? Finding.RuleId} for {Address}";
}

/// <summary>The findings of one quality check, under its title, severity and description.</summary>
public sealed class QaGroupViewModel(QaRuleInfo rule, IReadOnlyList<QaFindingViewModel> findings)
{
	public QaRuleInfo Rule { get; } = rule;

	public IReadOnlyList<QaFindingViewModel> Findings { get; } = findings;

	public string Title => Rule.Title;

	public string Description => Rule.Description;

	public string SeverityText => Rule.Severity switch
	{
		QaSeverity.Error => "Error",
		QaSeverity.Warning => "Warning",
		_ => "Note",
	};

	public Tone Tone => Rule.Severity switch
	{
		QaSeverity.Error => Tone.Danger,
		QaSeverity.Warning => Tone.Warning,
		_ => Tone.Info,
	};

	/// <summary>The icon before the check's title, by its severity (the same as its findings').</summary>
	public string Icon => Rule.Severity switch
	{
		QaSeverity.Error => "ErrorCircle",
		QaSeverity.Warning => "Warning",
		_ => "Info",
	};

	public bool IsError => Rule.Severity == QaSeverity.Error;

	public bool IsWarning => Rule.Severity == QaSeverity.Warning;

	public bool IsNote => Rule.Severity == QaSeverity.Info;

	/// <summary>"3 open, 1 set aside".</summary>
	public string CountText
	{
		get
		{
			int open = Findings.Count(f => f.IsOpen);
			int aside = Findings.Count - open;
			return $"{open} open" + (aside > 0 ? $", {aside} set aside" : "");
		}
	}

	/// <summary>Said under checks that block Final and so can't be set aside.</summary>
	public string NoDismissNote => Rule.CanDismiss ? null : "This check can't be set aside. Fix it instead.";

	public bool HasNoDismissNote => NoDismissNote != null;
}

/// <summary>A quality check that could not run for lack of data, with Check Online where a lookup can supply it.</summary>
public sealed class QaNotCheckedViewModel(QaNotChecked item)
{
	public QaNotChecked Item { get; } = item;

	public string Title => Item.Title;

	/// <summary>"Not checked: no stored flood lookup."</summary>
	public string Message => Item.Message;

	/// <summary>Opens the online lookup for the structures it needs (the Review page's command).</summary>
	public IAsyncRelayCommand<QaNotCheckedViewModel> CheckOnline { get; init; }

	public bool CanCheckOnline => Item.CanCheckOnline && CheckOnline != null;

	public string AccessibleCheckOnline => "Check online for " + Title;
}

/// <summary>
/// The Review page: the assessments waiting for review (Draft and Reviewed unless another status is chosen) with their
/// results, open quality findings and comment threads; the quality findings grouped by check, to open, set aside or
/// bring back; the selected assessment's comments; and Mark reviewed. It follows the event chosen in the sidebar.
/// </summary>
public sealed partial class ReviewViewModel : ViewModelBase
{
	/// <summary>The status filter's choices; the first is the default.</summary>
	public static IReadOnlyList<string> StatusChoices { get; } = new[] { "Draft and Reviewed", "Draft", "Reviewed", "Appeal", "Final", "Letter sent", "Every status" };

	/// <summary>The severity filter's choices on the Quality checks tab.</summary>
	public static IReadOnlyList<string> SeverityChoices { get; } = new[] { "Every check", "Errors and warnings", "Errors only" };

	private const int EveryStatus = 6;
	private const int ErrorsOnly = 2;
	private static readonly Dictionary<string, int> RuleOrder = QaRules.Catalog
		.Select((r, i) => (r.Id, i))
		.ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);

	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private List<ReviewRowViewModel> _all = new();
	private List<QaFinding> _findings = new();
	private Dictionary<Guid, string> _addresses = new();
	private HashSet<Guid> _only;
	private bool _filling;
	private Dictionary<Guid, ReviewSampleRecord> _samples = new();

	public ReviewViewModel(AppServices app, MainViewModel main)
	{
		_app = app;
		_main = main;
	}

	/// <summary>Set by the window while this is the page showing (it then reloads when the data changes).</summary>
	public bool IsActive { get; set; }

	/// <summary>The queue: the assessments that pass the filters, problems first.</summary>
	public RangeObservableCollection<ReviewRowViewModel> Rows { get; } = new();

	/// <summary>The quality findings that pass the filters, by check.</summary>
	public RangeObservableCollection<QaGroupViewModel> Groups { get; } = new();

	/// <summary>The selected assessment's open findings, beside the queue.</summary>
	public RangeObservableCollection<QaFindingViewModel> SelectedFindings { get; } = new();

	/// <summary>Every finding of the last run, open and set aside.</summary>
	public IReadOnlyList<QaFinding> Findings => _findings;

	/// <summary>The checks that could not run for the assessments in scope, shown as a quiet group under the findings.</summary>
	public ObservableCollection<QaNotCheckedViewModel> NotChecked { get; } = new();

	public bool HasNotChecked => NotChecked.Count > 0;

	/// <summary>The findings list is empty but some checks could not run: one grey line says so above them.</summary>
	public bool ShowsNoFindingsLine => ChecksEmpty && HasNotChecked;

	/// <summary>Nothing at all to show on the Checks tab: the empty state.</summary>
	public bool ShowsChecksEmptyState => ChecksEmpty && !HasNotChecked;

	/// <summary>The page's shell, for the shared inspector width and the inspector switch.</summary>
	public MainViewModel Shell => _main;

	/// <summary>The edit history batch of the last merge made here, which Undo in its toast undoes.</summary>
	public string LastMergeBatchId { get; private set; }

	/// <summary>0 = the queue, 1 = the quality checks.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsQueueTab), nameof(IsChecksTab))]
	public partial int TabIndex { get; set; }

	public bool IsQueueTab => TabIndex == 0;

	public bool IsChecksTab => TabIndex == 1;

	/// <summary>Which statuses the queue shows (an index into <see cref="StatusChoices"/>).</summary>
	[ObservableProperty]
	public partial int StatusFilter { get; set; }

	/// <summary>Which checks are listed (an index into <see cref="SeverityChoices"/>).</summary>
	[ObservableProperty]
	public partial int SeverityFilter { get; set; }

	/// <summary>Whether findings someone set aside are listed too.</summary>
	[ObservableProperty]
	public partial bool ShowDismissed { get; set; }

	/// <summary>Whether only the assessments picked for second review are listed (of any status).</summary>
	[ObservableProperty]
	public partial bool SampleOnly { get; set; }

	/// <summary>"12 of 20 sampled reviewed": how much of the sample in scope is done.</summary>
	[ObservableProperty]
	public partial string SampleProgress { get; private set; }

	/// <summary>Some assessment in scope was picked for second review.</summary>
	[ObservableProperty]
	public partial bool HasSample { get; private set; }

	partial void OnStatusFilterChanged(int value) => FillRows();

	partial void OnSampleOnlyChanged(bool value) => FillRows();

	partial void OnSeverityFilterChanged(int value) => FillGroups();

	partial void OnShowDismissedChanged(bool value) => FillGroups();

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(MarkReviewedCommand), nameof(OpenSelectedCommand))]
	[NotifyPropertyChangedFor(nameof(SelectedTitle), nameof(SelectedDetail))]
	public partial ReviewRowViewModel Selected { get; set; }

	partial void OnSelectedChanged(ReviewRowViewModel value) => LoadSelected();

	/// <summary>The selected assessment's comment threads (null when none is selected).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelection))]
	public partial CommentThreadsViewModel SelectedComments { get; private set; }

	public bool HasSelection => SelectedComments != null;

	/// <summary>The selected assessment's address, for the panel beside the queue.</summary>
	public string SelectedTitle => Selected?.Address;

	/// <summary>"Draft · Substantially Damaged".</summary>
	public string SelectedDetail => Selected == null ? null : Selected.Status + " · " + Selected.Result;

	public bool HasSelectedFindings => SelectedFindings.Count > 0;

	/// <summary>"Showing only the 2 assessments being exported", while the lists are limited to some assessments.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasOnly))]
	public partial string OnlyLabel { get; private set; }

	public bool HasOnly => OnlyLabel != null;

	// ───────────── Headline numbers ─────────────

	/// <summary>Draft and Reviewed assessments in scope.</summary>
	[ObservableProperty]
	public partial int WaitingCount { get; private set; }

	[ObservableProperty]
	public partial int OpenFindingCount { get; private set; }

	[ObservableProperty]
	public partial int ErrorCount { get; private set; }

	/// <summary>Open comment threads on the assessments in scope.</summary>
	[ObservableProperty]
	public partial int OpenCommentCount { get; private set; }

	public string QueueTabText => $"Queue ({Rows.Count:N0})";

	public string ChecksTabText => $"Quality checks ({OpenFindingCount:N0})";

	public string Subtitle => _app.Scope.IsAll
		? "Check assessments before they are final: the queue, the quality checks and reviewers' comments."
		: $"Check the assessments in {_app.Scope.Event.Label} before they are final.";

	public string CountText => Rows.Count == 1 ? "1 assessment" : $"{Rows.Count:N0} assessments";

	public bool HasRows => Rows.Count > 0;

	/// <summary>Nothing to review at all in scope.</summary>
	public bool IsQueueEmpty => _all.Count == 0;

	/// <summary>There are assessments, but the filters hide every one.</summary>
	public bool NoRowsMatch => _all.Count > 0 && Rows.Count == 0;

	public string QueueEmptyTitle => _app.Scope.IsAll ? "No Assessments to Review" : $"Nothing in {_app.Scope.Event.Label}";

	public string QueueEmptyText => null;

	public bool HasGroups => Groups.Count > 0;

	public bool ChecksEmpty => Groups.Count == 0;

	public string ChecksEmptyTitle => _findings.Count == 0 ? "No Problems Found" : "No Matches";

	public string ChecksEmptyText => _findings.Count == 0 ? null : "Show every check, or the ones set aside.";

	public int CheckedCount => _all.Count(r => r.IsChecked);

	public bool HasChecked => CheckedCount > 0;

	public string CheckedText => CheckedCount == 1 ? "1 checked" : $"{CheckedCount:N0} checked";

	/// <summary>The sidebar's count: Draft and Reviewed assessments in the chosen event (or the whole database).</summary>
	public static int CountWaiting(AppServices app) =>
		app.Store.ActiveAssessmentStatuses().Count(s => s.Value is AssessmentStatus.Draft or AssessmentStatus.Reviewed && app.Scope.Includes(s.Key));

	/// <summary>What <see cref="Read"/> found: the assessments in scope, the check results, the comment counts and the statuses.</summary>
	private sealed record ReviewData(List<StructureSummary> List, List<QaFinding> Findings, List<QaNotChecked> NotChecked, Dictionary<Guid, int> Comments, Dictionary<Guid, AssessmentStatus> Statuses, Dictionary<Guid, ReviewSampleRecord> Samples);

	/// <summary>True while <see cref="ReloadAsync"/> is reading (the page shows "Loading…").</summary>
	[ObservableProperty]
	public partial bool IsLoading { get; private set; }

	/// <summary>True when the last background read failed (the page shows an error state with Try Again).</summary>
	[ObservableProperty]
	public partial bool LoadFailed { get; private set; }

	/// <summary>Tests set this to run (or fail) first inside the background read.</summary>
	internal Action BeforeRead { get; set; }

	private int _loadId;

	/// <summary>Reads the assessments in scope and runs the quality checks. Touches no page state, so it can run off the UI thread.</summary>
	private ReviewData Read()
	{
		BeforeRead?.Invoke();
		(int Version, long Commits) stamp = _app.Quality.Stamp;
		List<StructureSummary> list = _app.Store.ListStructures().Where(s => s.AssessmentID != null && _app.Scope.Includes(s.AssessmentID)).ToList();
		List<Guid> ids = list.Select(s => s.AssessmentID!.Value).ToList();
		List<QaFinding> findings;
		List<QaNotChecked> notChecked;
		try
		{
			// The background run's findings when nothing changed since it began; otherwise one read for both what the
			// checks found and which could not run, kept for the sidebar's count.
			QaResult result = _app.Quality.IsCurrent ? _app.Quality.Latest
				: ids.Count == 0 ? new QaResult(new List<QaFinding>(), new List<QaNotChecked>()) : QaRules.CheckWithStatus(_app.Store.LoadQaInput(ids));
			Dispatcher.UIThread.Post(() => _app.Quality.Publish(result, stamp));
			findings = result.Findings.ToList();
			notChecked = result.NotChecked.ToList();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't run the quality checks", ex);
			findings = new List<QaFinding>();
			notChecked = new List<QaNotChecked>();
		}
		return new ReviewData(list, findings, notChecked, _app.Store.OpenCommentCounts(), _app.Store.ActiveAssessmentStatuses(), _app.Store.GetReviewSamples());
	}

	/// <summary>Reads the assessments in scope, runs the quality checks and counts the comments again.</summary>
	public void Reload()
	{
		_loadId++;
		IsLoading = false;
		LoadFailed = false;
		Apply(Read());
	}

	/// <summary>
	/// <see cref="Reload"/> for when the page is first shown: the slow reading and checking runs in the background while the
	/// page says "Loading…", then the rows are filled on the UI thread. A newer load (or a plain Reload) makes this one stand down.
	/// </summary>
	public async Task ReloadAsync()
	{
		int id = ++_loadId;
		IsLoading = true;
		LoadFailed = false;
		ReviewData data;
		try
		{
			data = await Task.Run(Read);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't read the review queue", ex);
			if (id == _loadId)
			{
				IsLoading = false;
				LoadFailed = true;
			}
			return;
		}
		if (id == _loadId)
		{
			IsLoading = false;
			Apply(data);
		}
	}

	/// <summary>The error state's Try Again.</summary>
	[RelayCommand]
	private Task Retry() => ReloadAsync();

	/// <summary>Shows what <see cref="Read"/> found, keeping the checked and selected assessments.</summary>
	private void Apply(ReviewData data)
	{
		HashSet<Guid> checkedIds = new HashSet<Guid>();
		foreach (ReviewRowViewModel old in _all)
		{
			old.PropertyChanged -= OnRowChanged;
			if (old.IsChecked)
			{
				checkedIds.Add(old.AssessmentID);
			}
		}
		Guid? selected = Selected?.AssessmentID;
		ReferenceData reference = _app.Store.Reference;
		MethodsSettings methods = _app.Store.GetMethods();
		List<StructureSummary> list = data.List;
		_findings = data.Findings;
		List<QaNotChecked> notChecked = data.NotChecked;
		NotChecked.Clear();
		foreach (QaNotChecked n in notChecked)
		{
			NotChecked.Add(new QaNotCheckedViewModel(n) { CheckOnline = CheckOnlineCommand });
		}
		OnPropertyChanged(nameof(HasNotChecked));
		_addresses = list.GroupBy(s => s.PropertyID).ToDictionary(g => g.Key, g => new StructureRowViewModel(g.First()).Address);
		Dictionary<Guid, int> comments = data.Comments;
		ILookup<Guid, QaFinding> open = _findings.Where(f => !f.IsDismissed && f.AssessmentId != null).ToLookup(f => f.AssessmentId!.Value);
		Dictionary<Guid, AssessmentStatus> statuses = data.Statuses;
		_samples = data.Samples ?? new Dictionary<Guid, ReviewSampleRecord>();
		_all = list.Select(s =>
		{
			Guid id = s.AssessmentID!.Value;
			List<QaFinding> mine = open[id].ToList();
			return new ReviewRowViewModel(s, reference, statuses.GetValueOrDefault(id), mine.Count, mine.Count(f => f.Severity == QaSeverity.Error),
				mine.Count(f => f.Severity == QaSeverity.Warning), comments.GetValueOrDefault(id), methods) { IsChecked = checkedIds.Contains(id) };
		}).ToList();
		int waiting = 0;
		int openComments = 0;
		for (int i = 0; i < _all.Count; i++)
		{
			ReviewRowViewModel r = _all[i];
			r.PropertyChanged += OnRowChanged;
			if (r.StatusValue is AssessmentStatus.Draft or AssessmentStatus.Reviewed)
			{
				waiting++;
			}
			openComments += r.CommentCount;
		}
		int openFindings = 0;
		int errors = 0;
		for (int i = 0; i < _findings.Count; i++)
		{
			QaFinding f = _findings[i];
			if (!f.IsDismissed)
			{
				openFindings++;
				if (f.Severity == QaSeverity.Error)
				{
					errors++;
				}
			}
		}

		int sampled = _all.Count(r => _samples.ContainsKey(r.AssessmentID));
		int sampledReviewed = _all.Count(r => _samples.TryGetValue(r.AssessmentID, out ReviewSampleRecord sample) && sample.IsReviewed);
		HasSample = sampled > 0;
		SampleProgress = $"{sampledReviewed:N0} of {sampled:N0} sampled reviewed";
		if (!HasSample)
		{
			SampleOnly = false;
		}
		WaitingCount = waiting;
		OpenFindingCount = openFindings;
		ErrorCount = errors;
		OpenCommentCount = openComments;
		_loadedFor = null;
		FillRows();
		FillGroups();
		Selected = selected is Guid keep ? Rows.FirstOrDefault(r => r.AssessmentID == keep) : null;
		// FillRows usually selects the row again, which loads it already: don't read its comments twice.
		if (Selected == null || !ReferenceEquals(_loadedFor, Selected))
		{
			LoadSelected();
		}
		OnPropertyChanged(nameof(Subtitle));
		OnPropertyChanged(nameof(QueueEmptyTitle));
		OnPropertyChanged(nameof(ChecksTabText));
		RefreshChecked();
	}

	private void OnRowChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(ReviewRowViewModel.IsChecked) && !_filling)
		{
			RefreshChecked();
		}
	}

	private void RefreshChecked()
	{
		OnPropertyChanged(nameof(CheckedCount));
		OnPropertyChanged(nameof(HasChecked));
		OnPropertyChanged(nameof(CheckedText));
		MarkReviewedCommand.NotifyCanExecuteChanged();
	}

	/// <summary>The rows that pass the status filter (and the "only" limit), problems first, then by address.</summary>
	private void FillRows()
	{
		IEnumerable<ReviewRowViewModel> rows = _all.Where(r => (SampleOnly ? _samples.ContainsKey(r.AssessmentID) : StatusMatches(r.StatusValue))
			&& (_only == null || _only.Contains(r.AssessmentID)));
		Guid? selected = Selected?.AssessmentID;
		_filling = true;
		Rows.ReplaceAll(rows.OrderByDescending(r => r.ErrorCount).ThenByDescending(r => r.FindingCount).ThenByDescending(r => r.CommentCount)
			.ThenBy(r => r.Address, StringComparer.OrdinalIgnoreCase));
		_filling = false;
		if (selected is Guid id && Rows.FirstOrDefault(r => r.AssessmentID == id) is ReviewRowViewModel again)
		{
			Selected = again;
		}
		OnPropertyChanged(nameof(HasRows));
		OnPropertyChanged(nameof(IsQueueEmpty));
		OnPropertyChanged(nameof(NoRowsMatch));
		OnPropertyChanged(nameof(CountText));
		OnPropertyChanged(nameof(QueueTabText));
	}

	private bool StatusMatches(AssessmentStatus s) => StatusFilter switch
	{
		0 => s is AssessmentStatus.Draft or AssessmentStatus.Reviewed,
		1 => s == AssessmentStatus.Draft,
		2 => s == AssessmentStatus.Reviewed,
		3 => s == AssessmentStatus.Appeal,
		4 => s == AssessmentStatus.Final,
		5 => s == AssessmentStatus.LetterSent,
		_ => true,
	};

	/// <summary>The findings that pass the severity filter (and the "only" limit), grouped by check in the catalog's order.</summary>
	private void FillGroups()
	{
		IEnumerable<QaFinding> shown = _findings.Where(f => (ShowDismissed || !f.IsDismissed)
			&& (SeverityFilter == 0 || f.Severity == QaSeverity.Error || SeverityFilter == 1 && f.Severity == QaSeverity.Warning)
			&& (_only == null || f.AssessmentId is Guid id && _only.Contains(id)));
		List<QaGroupViewModel> groups = new List<QaGroupViewModel>();
		foreach (IGrouping<string, QaFinding> g in shown.GroupBy(f => f.RuleId).OrderBy(g => RuleOrder.TryGetValue(g.Key, out int idx) ? idx : -1))
		{
			QaRuleInfo rule = QaRules.Rule(g.Key);
			if (rule != null)
			{
				groups.Add(new QaGroupViewModel(rule, g.OrderBy(f => f.IsDismissed).Select(Describe).ToList()));
			}
		}
		Groups.ReplaceAll(groups);
		OnPropertyChanged(nameof(HasGroups));
		OnPropertyChanged(nameof(ChecksEmpty));
		OnPropertyChanged(nameof(ChecksEmptyTitle));
		OnPropertyChanged(nameof(ChecksEmptyText));
		OnPropertyChanged(nameof(ShowsNoFindingsLine));
		OnPropertyChanged(nameof(ShowsChecksEmptyState));
	}

	private QaFindingViewModel Describe(QaFinding f)
	{
		string where = f.PropertyId is Guid p && _addresses.TryGetValue(p, out string address) ? address
			: f.PropertyId == null ? _app.Store.GetEvent(f.ObjectId)?.Label ?? "This event"
			: "(no address)";
		return new QaFindingViewModel(f, where) { Open = OpenFindingCommand, Dismiss = DismissFindingCommand, BringBack = BringBackCommand, Merge = MergeFindingCommand };
	}

	/// <summary>The row <see cref="LoadSelected"/> last loaded the findings and comments of.</summary>
	private ReviewRowViewModel _loadedFor;

	/// <summary>The selected assessment's comments and open findings, for the panel beside the queue.</summary>
	private void LoadSelected()
	{
		_loadedFor = Selected;
		if (SelectedComments != null)
		{
			SelectedComments.Changed -= OnCommentsChanged;
		}
		SelectedFindings.Clear();
		if (Selected == null)
		{
			SelectedComments = null;
			OnPropertyChanged(nameof(HasSelectedFindings));
			return;
		}
		Guid id = Selected.AssessmentID;
		SelectedFindings.ReplaceAll(_findings.Where(f => f.AssessmentId == id && !f.IsDismissed).Select(Describe));
		SelectedComments = new CommentThreadsViewModel(_app, id);
		SelectedComments.Changed += OnCommentsChanged;
		OnPropertyChanged(nameof(HasSelectedFindings));
	}

	/// <summary>A comment was added, answered or resolved beside the queue: its counts follow.</summary>
	private void OnCommentsChanged()
	{
		if (Selected != null && SelectedComments != null)
		{
			Selected.CommentCount = SelectedComments.OpenCount;
			OpenCommentCount = _all.Sum(r => r.CommentCount);
		}
	}

	// ───────────── Filters and the headline tiles ─────────────

	/// <summary>The Waiting tile: the queue with its default filter.</summary>
	[RelayCommand]
	private void ShowWaiting()
	{
		ClearOnly();
		StatusFilter = 0;
		TabIndex = 0;
	}

	/// <summary>The Open checks tile: every open finding.</summary>
	[RelayCommand]
	private void ShowAllFindings()
	{
		ClearOnly();
		SeverityFilter = 0;
		ShowDismissed = false;
		TabIndex = 1;
	}

	/// <summary>The Errors tile: only findings of error severity.</summary>
	[RelayCommand]
	private void ShowErrors()
	{
		ClearOnly();
		SeverityFilter = ErrorsOnly;
		ShowDismissed = false;
		TabIndex = 1;
	}

	/// <summary>The Comments tile: the assessments (of any status) with open comment threads.</summary>
	[RelayCommand]
	private void ShowCommented()
	{
		List<Guid> ids = _all.Where(r => r.HasComments).Select(r => r.AssessmentID).ToList();
		SetOnly(ids, ids.Count == 1 ? "Showing the 1 assessment with open comments" : $"Showing the {ids.Count:N0} assessments with open comments");
		StatusFilter = EveryStatus;
		TabIndex = 0;
	}

	/// <summary>
	/// Shows the error findings of these assessments (from the question before an export): the Review page, the
	/// Quality checks tab, errors only, limited to them.
	/// </summary>
	public void ShowErrorsFor(IReadOnlyCollection<Guid> assessmentIds)
	{
		_main.ShowCommand.Execute(Page.Review);
		SetOnly(assessmentIds, assessmentIds.Count == 1 ? "Showing the 1 assessment being exported with errors" : $"Showing the {assessmentIds.Count:N0} assessments being exported with errors");
		SeverityFilter = ErrorsOnly;
		ShowDismissed = false;
		StatusFilter = EveryStatus;
		TabIndex = 1;
	}

	private void SetOnly(IEnumerable<Guid> ids, string label)
	{
		_only = ids.ToHashSet();
		OnlyLabel = label;
		FillRows();
		FillGroups();
	}

	/// <summary>The chip's close button: every assessment in scope again.</summary>
	[RelayCommand]
	private void ClearOnly()
	{
		if (_only == null)
		{
			return;
		}
		_only = null;
		OnlyLabel = null;
		FillRows();
		FillGroups();
	}

	[RelayCommand]
	private void ClearChecked()
	{
		foreach (ReviewRowViewModel r in _all)
		{
			r.IsChecked = false;
		}
	}

	/// <summary>Check again: reads everything and runs the checks again.</summary>
	[RelayCommand]
	private void RunChecks() => Reload();

	// ───────────── Opening, setting aside, marking reviewed ─────────────

	/// <summary>Opens an assessment from the queue; closing it comes back here.</summary>
	[RelayCommand]
	private void Open(ReviewRowViewModel row)
	{
		if (row != null)
		{
			_main.OpenAssessmentFrom(row.AssessmentID, Page.Review);
		}
	}

	[RelayCommand(CanExecute = nameof(CanOpenSelected))]
	private void OpenSelected() => Open(Selected);

	private bool CanOpenSelected() => Selected != null;

	/// <summary>
	/// Opens the next assessment still waiting for review (Draft or Appeal) after the open one, or after the selected row
	/// when none is open, and starts over at the top of the queue after the last.
	/// </summary>
	[RelayCommand]
	private void NextUnreviewed()
	{
		if (Rows.Count == 0 && !IsActive)
		{
			Reload();
		}
		Guid? current = _main.Editor?.Assessment?.AssessmentID ?? Selected?.AssessmentID;
		int at = current is Guid id ? Rows.ToList().FindIndex(r => r.AssessmentID == id) : -1;
		ReviewRowViewModel next = Rows.Skip(at + 1).Concat(Rows.Take(Math.Max(at, 0)))
			.FirstOrDefault(r => r.StatusValue is AssessmentStatus.Draft or AssessmentStatus.Appeal && r.AssessmentID != current);
		if (next == null)
		{
			_app.Dialogs.Notify("Nothing else to review", "No other assessment in the queue is waiting for review.");
			return;
		}
		Selected = next;
		Open(next);
	}

	/// <summary>Opens the assessment a finding is about, at its field when it names one.</summary>
	[RelayCommand]
	private void OpenFinding(QaFindingViewModel finding)
	{
		if (finding?.Finding.AssessmentId is not Guid id)
		{
			return;
		}
		_main.OpenAssessmentFrom(id, Page.Review);
		if (finding.Finding.FieldKey != null && _main.Editor?.Assessment.AssessmentID == id)
		{
			_main.Editor.GoToField(finding.Finding.FieldKey);
		}
	}

	/// <summary>Sets a finding aside with a reason (asked in a small sheet), recorded in edit history.</summary>
	[RelayCommand]
	private async Task DismissFinding(QaFindingViewModel finding)
	{
		if (finding == null || !finding.CanDismiss)
		{
			return;
		}
		string reason = await _app.Sheets.ShowAsync<string>(new DismissFindingSheetViewModel(finding.Finding, finding.Address));
		if (reason == null)
		{
			return;
		}
		QaDismissalRecord dismissal;
		try
		{
			dismissal = _app.Store.DismissQaFinding(finding.Finding, reason);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't set the check aside", ex);
			return;
		}
		Reload();
		_app.Dialogs.Notify("Check set aside", $"{finding.Rule?.Title ?? finding.Finding.RuleId}: {finding.Address}.", "Undo",
			() => BringBackDismissal(dismissal.RuleId, dismissal.ObjectID, dismissal.Detail));
	}

	/// <summary>Brings a finding that was set aside back into the open list (recorded in edit history).</summary>
	[RelayCommand]
	private void BringBack(QaFindingViewModel finding)
	{
		if (finding?.Finding.Dismissal is QaDismissalRecord d)
		{
			BringBackDismissal(d.RuleId, d.ObjectID, d.Detail);
		}
	}

	private void BringBackDismissal(string ruleId, Guid objectId, string detail)
	{
		try
		{
			_app.Store.RemoveQaDismissal(ruleId, objectId, detail);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't bring the check back", ex);
			return;
		}
		Reload();
	}

	/// <summary>
	/// Sets the checked assessments (or the selected one, when none are checked) to Reviewed. Final and Letter sent
	/// assessments are left alone, and Reviewed ones stay as they are.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanMarkReviewed))]
	private void MarkReviewed()
	{
		List<ReviewRowViewModel> targets = _all.Where(r => r.IsChecked).ToList();
		if (targets.Count == 0 && Selected != null)
		{
			targets.Add(Selected);
		}
		if (targets.Count == 0)
		{
			return;
		}
		List<ReviewRowViewModel> change = targets.Where(r => r.StatusValue is AssessmentStatus.Draft or AssessmentStatus.Appeal).ToList();
		int locked = targets.Count(r => r.IsLocked);
		int already = targets.Count(r => r.StatusValue == AssessmentStatus.Reviewed);
		List<string> problems = new();
		int marked = 0;
		ClearChecked();
		if (change.Count > 0)
		{
			_app.Writes.Write(change.Select(r => r.AssessmentID).ToList(), () =>
			{
				foreach (ReviewRowViewModel r in change)
				{
					try
					{
						_app.Store.SetStatus(r.AssessmentID, AssessmentStatus.Reviewed);
						marked++;
					}
					catch (Exception ex) when (ex is not OutOfMemoryException)
					{
						problems.Add($"{r.Address}: {ErrorPresenter.Describe(null, ex).Message}");
					}
				}
				return marked;
			});
		}
		// A sampled assessment that already is Reviewed gets no new status, so its second review is recorded here.
		if (_app.Store.MarkSamplesReviewed(targets.Where(r => r.StatusValue == AssessmentStatus.Reviewed).Select(r => r.AssessmentID).ToList()) > 0)
		{
			Reload();
		}
		List<string> parts = new() { marked == 1 ? "Marked 1 assessment reviewed." : $"Marked {marked:N0} assessments reviewed." };
		if (already > 0)
		{
			parts.Add(already == 1 ? "1 already was." : $"{already:N0} already were.");
		}
		if (locked > 0)
		{
			parts.Add(locked == 1 ? "1 Final or Letter sent assessment was left alone." : $"{locked:N0} Final or Letter sent assessments were left alone.");
		}
		if (problems.Count > 0)
		{
			parts.Add("Not marked: " + string.Join(" ", problems));
		}
		_app.Dialogs.Notify("Marked reviewed", string.Join(" ", parts), isError: problems.Count > 0);
	}

	private bool CanMarkReviewed() => HasChecked || Selected != null;

	// ───────────── Second review sample ─────────────

	/// <summary>
	/// Pick a Sample…: asks for a share, then picks that share of each inspector's assessments in this scope (the event
	/// chosen in the sidebar, or the whole database) for second review. Each is reviewed when it is next marked Reviewed or Final.
	/// </summary>
	[RelayCommand]
	private async Task PickSample()
	{
		List<Guid> ids = _all.Select(r => r.AssessmentID).ToList();
		string scope = _app.Scope.IsAll ? "this database" : _app.Scope.Event.Label;
		decimal? share = await _app.Sheets.ShowAsync<decimal?>(new PickSampleSheetViewModel(_app.Store.SampleCandidates(ids), scope));
		if (share == null)
		{
			return;
		}
		List<ReviewSampleRecord> picked;
		try
		{
			picked = _app.Store.PickReviewSample(ids, _app.Scope.EventId, share.Value);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't pick the sample", ex);
			return;
		}
		Reload();
		if (picked.Count > 0)
		{
			SampleOnly = true;
		}
		_app.Dialogs.Notify("Sample picked", picked.Count == 0 ? "There was nothing to pick." : $"{picked.Count:N0} assessment{(picked.Count == 1 ? "" : "s")} picked for second review. The Sample filter lists them.");
	}

	// ───────────── Merging duplicates ─────────────

	/// <summary>
	/// Merge… on a duplicate finding: the merge sheet for its structure and the duplicate it names. After a merge the
	/// lists and the sidebar catch up, and the toast's Undo puts both structures back.
	/// </summary>
	[RelayCommand]
	private async Task MergeFinding(QaFindingViewModel finding)
	{
		if (finding?.Finding.PropertyId is not Guid first || finding.OtherPropertyId is not Guid second)
		{
			return;
		}
		MergeStructuresSheetViewModel sheet;
		try
		{
			sheet = new MergeStructuresSheetViewModel(_app, first, second);
		}
		catch (ArgumentException ex)
		{
			_app.Dialogs.Notify("Not found", ex.Message, isError: true);
			Reload();
			return;
		}
		if (await _app.Sheets.ShowAsync<MergePropertiesResult>(sheet) is not MergePropertiesResult result)
		{
			return;
		}
		LastMergeBatchId = result.BatchId;
		string kept = sheet.Keep.Address;
		string merged = sheet.Other.Address;
		AfterChange();
		ListUndoEntry entry = new("Merge", () =>
		{
			_app.Store.UndoMerge(result.BatchId);
			if (LastMergeBatchId == result.BatchId)
			{
				LastMergeBatchId = null;
			}
			AfterChange();
			return "Both structures are back as they were.";
		}, null);
		_app.ListUndo.Push(entry);
		_app.Dialogs.Notify("Structures merged", $"{merged} was merged into {kept}.", "Undo", () => _app.ListUndo.Undo(entry));
	}

	/// <summary>Undoes a merge made here (the toast's Undo); refused, it says why and changes nothing.</summary>
	[RelayCommand]
	private void UndoMerge(string batchId)
	{
		if (string.IsNullOrEmpty(batchId))
		{
			return;
		}
		try
		{
			_app.Store.UndoMerge(batchId);
		}
		catch (MergeRefusedException ex)
		{
			_app.Dialogs.Notify("Couldn't undo the merge", string.Join(" ", ex.Reasons), isError: true);
			return;
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
		{
			_app.Dialogs.Notify("Couldn't undo the merge", ex.Message, isError: true);
			return;
		}
		if (LastMergeBatchId == batchId)
		{
			LastMergeBatchId = null;
		}
		AfterChange();
		_app.Dialogs.Notify("Merge undone", "Both structures are back as they were.");
	}

	/// <summary>Something changed the structures: every list and the sidebar's counts read again (this page too, if it isn't showing).</summary>
	private void AfterChange()
	{
		_app.RaiseDataChanged();
		if (!IsActive)
		{
			Reload();
		}
	}

	// ───────────── Checks that could not run ─────────────

	/// <summary>
	/// Check Online on a check that could not run: the flood map check opens the online flood data lookup for the
	/// structures in scope; the high-water mark check opens the flood depth sheet (USGS marks or a marks file) for them.
	/// Nothing changes on the structures until the person applies what was found, but what the flood map said and the
	/// marks loaded are kept, so the checks run afterwards.
	/// </summary>
	[RelayCommand]
	private async Task CheckOnline(QaNotCheckedViewModel item)
	{
		List<Guid> ids = _all.Where(r => _only == null || _only.Contains(r.AssessmentID)).Select(r => r.AssessmentID).ToList();
		if (item == null || !item.Item.CanCheckOnline || ids.Count == 0)
		{
			return;
		}
		if (item.Item.Reason == QaNotCheckedReason.NoHighWaterMarks)
		{
			if (await _app.Sheets.ShowAsync(new DepthSheetViewModel(_app, ids)) is DepthApplyResult result)
			{
				_app.Dialogs.Notify("Flood depths saved", result.Changed == 1 ? "1 assessment changed." : $"{result.Changed:N0} assessments changed.");
				AfterChange();
			}
			// Marks kept with the event in the sheet turn the check on, whether or not depths were saved.
			Reload();
			return;
		}
		await _main.Structures.LookUpFloodDataFor(ids);
		Reload();
	}
}
