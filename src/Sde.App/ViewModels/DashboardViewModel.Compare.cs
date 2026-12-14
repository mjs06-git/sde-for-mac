using CommunityToolkit.Mvvm.ComponentModel;
using Sde.Core.Assessments;
using Sde.Core.Events;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>One event's side of Compare Events: its counts, determination split and damage distribution.</summary>
public sealed class EventColumnViewModel(string heading, string structures, IReadOnlyList<BarRowViewModel> split, IReadOnlyList<HistogramBin> bins, int binMax, double line)
{
	/// <summary>The event's name, the column's heading.</summary>
	public string Heading { get; } = heading;

	/// <summary>"12 structures, 10 assessed".</summary>
	public string Structures { get; } = structures;

	/// <summary>The determination classes, drawn against the longest bar of both columns.</summary>
	public IReadOnlyList<BarRowViewModel> Split { get; } = split;

	public IReadOnlyList<HistogramBin> Bins { get; } = bins;

	/// <summary>The tallest band of both columns, so the two histograms share one scale.</summary>
	public int BinMax { get; } = binMax;

	public double Line { get; } = line;

	public bool HasDistribution => Bins.Any(b => b.Count > 0);
}

/// <summary>Compare Events on the Summary: two events side by side, each worked out the way the page works out one.</summary>
public sealed partial class DashboardViewModel
{
	/// <summary>The events to pick from; Compare Events is offered only with two or more.</summary>
	public RangeObservableCollection<EventRecord> CompareEvents { get; } = new();

	public bool CanCompare => CompareEvents.Count >= 2;

	[ObservableProperty]
	public partial EventRecord CompareA { get; set; }

	[ObservableProperty]
	public partial EventRecord CompareB { get; set; }

	/// <summary>Whether the page shows the two events side by side instead of the usual cards.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NotComparing))]
	public partial bool Comparing { get; set; }

	public bool NotComparing => !Comparing;

	[ObservableProperty]
	public partial EventColumnViewModel ColumnA { get; private set; }

	[ObservableProperty]
	public partial EventColumnViewModel ColumnB { get; private set; }

	partial void OnCompareAChanged(EventRecord value) => ShowColumns();

	partial void OnCompareBChanged(EventRecord value) => ShowColumns();

	partial void OnComparingChanged(bool value) => ShowColumns();

	/// <summary>Reads the events again, keeping the picks that still exist (as the new copies of them), and rebuilds the columns when on.</summary>
	private void LoadCompare()
	{
		List<EventRecord> events = _app.Store.GetEvents();
		// Taken before the list is replaced: the pickers clear their selection when it is.
		Guid? a = CompareA?.EventID;
		Guid? b = CompareB?.EventID;
		_loading = true;
		CompareEvents.ReplaceAll(events);
		OnPropertyChanged(nameof(CanCompare));
		CompareA = events.FirstOrDefault(e => e.EventID == a) ?? events.ElementAtOrDefault(0);
		CompareB = events.FirstOrDefault(e => e.EventID == b) ?? events.ElementAtOrDefault(1);
		_loading = false;
		if (Comparing && !CanCompare)
		{
			Comparing = false;
		}
		ShowColumns();
	}

	private bool _loading;

	private void ShowColumns()
	{
		if (_loading || !Comparing || CompareA == null || CompareB == null)
		{
			ColumnA = ColumnB = null;
			return;
		}
		(EventSummary sa, List<AssessmentFile> fa, _) = Compute(CompareA, CompareA.Label);
		(EventSummary sb, List<AssessmentFile> fb, _) = Compute(CompareB, CompareB.Label);
		int max = Math.Max(1, Math.Max(Counts(sa).Max(), Counts(sb).Max()));
		IReadOnlyList<HistogramBin> ba = Bins(sa, fa);
		IReadOnlyList<HistogramBin> bb = Bins(sb, fb);
		int binMax = ba.Concat(bb).Select(x => x.Count).DefaultIfEmpty().Max();
		ColumnA = Column(CompareA, sa, ba, max, binMax);
		ColumnB = Column(CompareB, sb, bb, max, binMax);
	}

	private static readonly DeterminationClass[] Classes =
	{
		DeterminationClass.Substantial, DeterminationClass.Close, DeterminationClass.NotSubstantial, DeterminationClass.Undetermined, DeterminationClass.Incomplete,
	};

	private static IEnumerable<int> Counts(EventSummary s) => Classes.Select(s.Count);

	private static IReadOnlyList<HistogramBin> Bins(EventSummary s, List<AssessmentFile> files) =>
		BuildBins(files.Where(f => f?.Assessment != null).Select(f => f.Assessment), s.SubstantialPercent, s.ClosePercent);

	private static EventColumnViewModel Column(EventRecord e, EventSummary s, IReadOnlyList<HistogramBin> bins, int max, int binMax)
	{
		List<BarRowViewModel> split = Classes.Select(c => new BarRowViewModel(Label(c), s.Count(c), $"{s.Count(c):N0}",
			s.Count(c) == 0 ? new List<BarSegment>() : new List<BarSegment> { new((double)s.Count(c) / max, "Status" + c + "Dot") })).ToList();
		string structures = s.TotalStructures == 1 ? "structure" : "structures";
		return new EventColumnViewModel(e.Label, $"{s.TotalStructures:N0} {structures}, {s.AssessedStructures:N0} assessed", split, bins, binMax, (double)s.SubstantialPercent);
	}
}
