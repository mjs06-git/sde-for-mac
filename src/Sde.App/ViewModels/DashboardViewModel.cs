using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Core.Events;
using Sde.Data;
using Sde.Interop;
using Sde.Reports;

namespace Sde.App.ViewModels;

/// <summary>A piece of a bar: how much of the full bar it fills (0 to 1) and which colour of the app's resources it uses.</summary>
public readonly record struct BarSegment(double Fraction, string ColourKey);

/// <summary>
/// One inspector's line in the calibration table: how many assessments, their mean percent damaged, and how far that is
/// from the event's mean and from other inspectors' nearby assessments (with the counts behind each, in words too).
/// </summary>
public sealed class InspectorRowViewModel(EventGroup g)
{
	public string Label { get; } = g.Label;

	/// <summary>"12" assessments with a percent damaged.</summary>
	public string Counted { get; } = g.PercentCount.ToString("N0", Us);

	public string Mean { get; } = g.MeanPercent is decimal m ? m.ToString("0.0", Us) + "%" : "none";

	public string VsEvent { get; } = Signed(g.MeanVsEvent);

	/// <summary>The mean difference from neighbors, or "none" with no neighbor to compare with.</summary>
	public string VsNeighbors { get; } = Signed(g.MeanVsNeighbors);

	/// <summary>"9 compared" or "" when nothing was.</summary>
	public string Compared { get; } = g.NeighborCompared == 0 ? "" : $"{g.NeighborCompared:N0} compared";

	public string SpokenName { get; } = $"{g.Label}: {g.PercentCount:N0} assessments with a percent, mean {(g.MeanPercent is decimal m2 ? m2.ToString("0.0", Us) + " percent" : "none")}, "
		+ $"{Words(g.MeanVsEvent)} the event's mean, {Words(g.MeanVsNeighbors)} neighbors"
		+ (g.NeighborCompared == 0 ? "" : $" ({g.NeighborCompared:N0} assessments compared with {g.NeighborsUsed:N0} neighbors)");

	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private static string Signed(decimal? d) => d is decimal v ? (v > 0m ? "+" : "") + v.ToString("0.0", Us) : "none";

	private static string Words(decimal? d) => d is decimal v ? $"{Math.Abs(v).ToString("0.0", Us)} points {(v < 0m ? "below" : "above")}" : "no comparison with";
}

/// <summary>One bar on the dashboard with its label and the numbers in words, so the bar is never the only way to read it.</summary>
public sealed class BarRowViewModel(string label, int count, string detail, IReadOnlyList<BarSegment> segments)
{
	public string Label { get; } = label;

	public int Count { get; } = count;

	/// <summary>"12 assessments, 4 substantial".</summary>
	public string Detail { get; } = detail;

	public IReadOnlyList<BarSegment> Segments { get; } = segments;

	public string SpokenName => $"{Label}: {Detail}";

	/// <summary>Shows the structures the bar counts in Structures; null for a bar the list can't filter to.</summary>
	public IRelayCommand Open { get; init; }

	public bool CanOpen => Open != null;
}

/// <summary>
/// The Event dashboard: the headline numbers for the whole database (or the event it holds), simple bars by result,
/// street, community and inspector, and the buttons that produce the one-page summary PDF and the GIS files. The
/// numbers come from <see cref="EventSummary"/>, the same ones the PDF prints.
/// </summary>
public sealed partial class DashboardViewModel : ViewModelBase
{
	private const int TopCount = 10;
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private readonly AppServices _app;
	private readonly MainViewModel _main;
	private List<AssessmentFile> _files = new();

	public DashboardViewModel(AppServices app, MainViewModel main = null)
	{
		_app = app;
		_main = main;
		app.DataChanged += () =>
		{
			if (IsActive)
			{
				Reload();
			}
		};
	}

	private bool _isActive;

	/// <summary>
	/// Set by the window while this is the page showing. Each time the page opens, Include owner names starts as
	/// Settings, then Map and GIS, says (off unless the person chose otherwise there).
	/// </summary>
	public bool IsActive
	{
		get => _isActive;
		set
		{
			if (value && !_isActive)
			{
				IncludeOwnerNames = !_app.Store.GetGisLeaveOutOwnerNames();
			}
			_isActive = value;
		}
	}

	/// <summary>The numbers behind everything on the page; null until the first <see cref="Reload"/>.</summary>
	public EventSummary Summary { get; private set; }

	public RangeObservableCollection<BarRowViewModel> ByResult { get; } = new();

	public RangeObservableCollection<BarRowViewModel> Progress { get; } = new();

	public RangeObservableCollection<BarRowViewModel> ByStreet { get; } = new();

	public RangeObservableCollection<BarRowViewModel> ByCommunity { get; } = new();

	public RangeObservableCollection<BarRowViewModel> ByInspector { get; } = new();

	/// <summary>The inspectors with how their percents compare with the event's and with their neighbors' (see <see cref="InspectorRowViewModel"/>).</summary>
	public RangeObservableCollection<InspectorRowViewModel> InspectorCalibration { get; } = new();

	public bool HasInspectorCalibration => InspectorCalibration.Count > 0;

	/// <summary>An optional name printed on the summary and kept in the GIS files' layer title.</summary>
	[ObservableProperty]
	public partial string EventName { get; set; }

	[ObservableProperty]
	public partial string Structures { get; set; }

	[ObservableProperty]
	public partial string StructuresNote { get; set; }

	[ObservableProperty]
	public partial string SubstantialText { get; set; }

	[ObservableProperty]
	public partial string SubstantialNote { get; set; }

	[ObservableProperty]
	public partial string BuildingValue { get; set; }

	/// <summary>The page's headline: "2 of 3 structures substantially damaged", or "No assessments yet".</summary>
	[ObservableProperty]
	public partial string HeadlineText { get; set; }

	/// <summary>The share of assessments that are substantially damaged, 0 to 100, for the headline's gauge.</summary>
	[ObservableProperty]
	public partial double SubstantialShare { get; set; }

	/// <summary>Whether there is any assessment to take a share of (the headline's gauge is drawn dry otherwise).</summary>
	[ObservableProperty]
	public partial bool HasAssessments { get; set; }

	[ObservableProperty]
	public partial string RepairCost { get; set; }

	/// <summary>"Damage occurred Jun 1 to Jun 3, 2026. Inspected ..." or null when no dates were entered.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasDates))]
	public partial string Dates { get; set; }

	public bool HasDates => Dates != null;

	/// <summary>"Sep 14, 2026" or "Sep 14 to Sep 16, 2026" when the damage dates were entered, else null (the Summary page's list).</summary>
	[ObservableProperty]
	public partial string DamageDates { get; private set; }

	/// <summary>The inspection dates, as <see cref="DamageDates"/>.</summary>
	[ObservableProperty]
	public partial string InspectionDates { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasAnything))]
	public partial int TotalStructures { get; set; }

	public bool HasAnything => TotalStructures > 0;

	/// <summary>The window's view model: the empty state's New Structure and Open Sample Database are its commands.</summary>
	public MainViewModel Shell => _main;

	/// <summary>Whether the GIS files carry the owners' names. Off unless ticked, because names are personal information.</summary>
	[ObservableProperty]
	public partial bool IncludeOwnerNames { get; set; }

	/// <summary>What the last export wrote.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasResult))]
	public partial string LastResult { get; set; }

	public bool HasResult => LastResult != null;

	public string OwnerWarning => "The file will contain owners' names, which are personal information. Share it only with people who are allowed to see them.";

	/// <summary>True when no event is chosen in the sidebar: the page covers the whole database and takes a typed name.</summary>
	public bool IsAllEvents => _app.Scope.IsAll;

	public string Subtitle => _app.Scope.IsAll
		? "The numbers for every structure in this database, in one place."
		: $"The numbers for {_app.Scope.Event.Label}, in one place.";

	/// <summary>The second chart: assessed and not yet assessed for the whole database; review status for one event.</summary>
	public string ProgressTitle => _app.Scope.IsAll ? "Assessed and not yet assessed" : "Review status";

	/// <summary>The name printed on the summary and used for file names: the chosen event, else the typed name.</summary>
	private string Title => _app.Scope.Event?.Label ?? (string.IsNullOrWhiteSpace(EventName) ? null : EventName.Trim());

	/// <summary>Reads the database again and rebuilds every number and bar.</summary>
	public void Reload()
	{
		(Summary, _files, List<StructureSummary> inEvent) = Compute(_app.Scope.Event, Title);
		Show(Summary);
		if (inEvent != null)
		{
			// "Not yet assessed" means nothing inside one event: every structure in it has an assessment there.
			StructuresNote = "With an assessment in this event";
			ShowStatuses(inEvent);
		}
		LoadCompare();
		LoadCompliance();
		LoadTeams();
		OnPropertyChanged(nameof(IsAllEvents));
		OnPropertyChanged(nameof(Subtitle));
		OnPropertyChanged(nameof(ProgressTitle));
	}

	/// <summary>
	/// The summary of one event (null: the whole database), the way the page shows it: each structure's latest assessment
	/// in the event, or every mapped assessment for the whole database. Compare Events uses it for each side.
	/// </summary>
	private (EventSummary Summary, List<AssessmentFile> Files, List<StructureSummary> InEvent) Compute(EventRecord ev, string title)
	{
		List<Guid> ids;
		List<StructureSummary> inEvent = null;
		if (ev == null)
		{
			ids = _app.Store.ListMapPoints().Where(r => r.AssessmentID != null).Select(r => r.AssessmentID!.Value).ToList();
		}
		else
		{
			HashSet<Guid> members = _app.Store.AssessmentsInEvent(ev.EventID);
			// Each structure's latest assessment in the event.
			inEvent = _app.Store.ListStructures().Where(r => r.AssessmentID != null && members.Contains(r.AssessmentID.Value))
				.GroupBy(r => r.PropertyID)
				.Select(g => g.OrderByDescending(r => r.DateofInspection).ThenByDescending(r => r.LastUpdate).First())
				.ToList();
			ids = inEvent.Select(r => r.AssessmentID!.Value).ToList();
		}
		List<AssessmentFile> files = _app.Store.LoadAssessmentHeaders(ids);
		Sde.Core.MethodsSettings methods = _app.Store.GetMethods();
		EventSummary summary = EventSummary.Build(files, ev == null ? _app.Store.GetPropertyPositions() : null, title, _app.Store.Reference,
			methods.SubstantialPercent, methods.ClosePercent, details: ev?.ToDetails(), qa: methods.Qa);
		return (summary, files, inEvent);
	}

	/// <summary>How far the event's assessments have got through review.</summary>
	private void ShowStatuses(List<StructureSummary> rows)
	{
		Dictionary<AssessmentStatus, int> counts = Enum.GetValues<AssessmentStatus>().ToDictionary(v => v, v => 0);
		foreach (StructureSummary r in rows)
		{
			counts[Enum.TryParse(r.Status, out AssessmentStatus st) ? st : AssessmentStatus.Draft]++;
		}
		AssessmentStatus[] order = { AssessmentStatus.Draft, AssessmentStatus.Reviewed, AssessmentStatus.Final, AssessmentStatus.LetterSent, AssessmentStatus.Appeal };
		Fill(Progress, order.Select(v => (AssessmentStatuses.Label(v), counts[v], $"{counts[v]:N0}", new[] { (counts[v], v is AssessmentStatus.Final or AssessmentStatus.LetterSent ? "Accent" : "StatusIncompleteDot") })),
			order.Select(v => Filtered(f => f.Status = v.ToString())).ToList());
	}

	private void Show(EventSummary s)
	{
		TotalStructures = s.TotalStructures;
		Structures = s.TotalStructures.ToString("N0", Us);
		StructuresNote = $"{s.AssessedStructures:N0} assessed, {s.NotYetAssessed:N0} not yet";
		int substantial = s.Count(DeterminationClass.Substantial);
		SubstantialText = substantial.ToString("N0", Us);
		SubstantialNote = s.AssessmentCount == 0 ? "No assessments yet" : $"{100.0 * substantial / s.AssessmentCount:0.#}% of assessments";
		HasAssessments = s.AssessmentCount > 0;
		SubstantialShare = s.AssessmentCount == 0 ? 0 : 100.0 * substantial / s.AssessmentCount;
		HeadlineText = s.AssessmentCount == 0 ? "No assessments yet"
			: $"{substantial.ToString("N0", Us)} of {s.AssessmentCount.ToString("N0", Us)} {(s.AssessmentCount == 1 ? "structure" : "structures")} substantially damaged";
		BuildingValue = s.TotalBuildingValue.ToString("C0", Us);
		RepairCost = s.TotalRepairCost.ToString("C0", Us);
		Dates = DateText(s);
		DamageDates = Range(s.DamageStart, s.DamageEnd);
		InspectionDates = Range(s.InspectionStart, s.InspectionEnd);

		DeterminationClass[] classes =
		{
			DeterminationClass.Substantial, DeterminationClass.Close, DeterminationClass.NotSubstantial, DeterminationClass.Undetermined, DeterminationClass.Incomplete,
		};
		// The list's Incomplete tile holds the undetermined too, so both of those bars open it.
		Fill(ByResult, classes.Select(c => (Label(c), s.Count(c), $"{s.Count(c):N0}", new[] { (s.Count(c), "Status" + c + "Dot") })),
			classes.Select(c => Filtered(f => f.Filter = c switch
			{
				DeterminationClass.Substantial => StructureFilter.Substantial,
				DeterminationClass.Close => StructureFilter.Close,
				DeterminationClass.NotSubstantial => StructureFilter.Below,
				_ => StructureFilter.Incomplete,
			})).ToList());
		Fill(Progress, new[]
		{
			("Assessed", s.AssessedStructures, $"{s.AssessedStructures:N0} structures", new[] { (s.AssessedStructures, "Accent") }),
			("Not yet assessed", s.NotYetAssessed, $"{s.NotYetAssessed:N0} structures", new[] { (s.NotYetAssessed, "StatusIncompleteDot") }),
		});
		FillGroups(ByStreet, s.ByStreet);
		FillGroups(ByCommunity, s.ByCommunity);
		FillGroups(ByInspector, s.ByInspector);
		InspectorCalibration.ReplaceAll(s.ByInspector.Take(TopCount).Select(g => new InspectorRowViewModel(g)));
		OnPropertyChanged(nameof(HasInspectorCalibration));
		ShowCharts(s);
	}

	private static string Label(DeterminationClass c) => c switch
	{
		DeterminationClass.Substantial => "Substantially damaged",
		DeterminationClass.Close => "Near threshold",
		DeterminationClass.NotSubstantial => "Not substantially damaged",
		DeterminationClass.Undetermined => "Undetermined",
		_ => "Incomplete",
	};

	/// <summary>A breakdown's top rows; each shows exactly the assessments it counts.</summary>
	private void FillGroups(RangeObservableCollection<BarRowViewModel> rows, IReadOnlyList<EventGroup> groups)
	{
		List<EventGroup> top = groups.Take(TopCount).ToList();
		Fill(rows, top.Select(Group), top.Select(g => (Action<StructuresViewModel>)(list => list.ShowMatching(null, g.AssessmentIds, $"{g.Label} · {g.Count:N0}"))).ToList());
	}

	/// <summary>A bar the structure list shows with its own filters.</summary>
	private static Action<StructuresViewModel> Filtered(Action<ListViewState> filter) => list => list.ShowMatching(filter);

	private static (string Label, int Count, string Detail, (int Part, string Colour)[] Parts) Group(EventGroup g) => (
		g.Label, g.Count,
		$"{g.Count:N0} assessment{(g.Count == 1 ? "" : "s")}" + (g.Substantial > 0 ? $", {g.Substantial:N0} substantial" : ""),
		new[] { (g.Substantial, "StatusSubstantialDot"), (g.Close, "StatusCloseDot"), (g.NotSubstantial, "StatusNotSubstantialDot"), (g.Other, "StatusIncompleteDot") });

	/// <summary>
	/// Replaces the rows of one chart. Every bar is drawn against the longest in its own chart. <paramref name="shows"/>,
	/// one per item, set up the structure list to show what a bar counts; without them the bars can't be clicked.
	/// </summary>
	private void Fill(RangeObservableCollection<BarRowViewModel> rows, IEnumerable<(string Label, int Count, string Detail, (int Part, string Colour)[] Parts)> items,
		IReadOnlyList<Action<StructuresViewModel>> shows = null)
	{
		List<(string Label, int Count, string Detail, (int Part, string Colour)[] Parts)> list = items.ToList();
		double max = Math.Max(1, list.Count == 0 ? 1 : list.Max(i => i.Count));
		List<BarRowViewModel> built = new List<BarRowViewModel>(list.Count);
		for (int i = 0; i < list.Count; i++)
		{
			(string label, int count, string detail, (int Part, string Colour)[] parts) = list[i];
			Action<StructuresViewModel> show = _main == null ? null : shows?[i];
			built.Add(new BarRowViewModel(label, count, detail, parts.Where(p => p.Part > 0).Select(p => new BarSegment(p.Part / max, p.Colour)).ToList())
			{
				Open = show == null ? null : new RelayCommand(() => ShowInStructures(show)),
			});
		}
		rows.ReplaceAll(built);
	}

	/// <summary>A bar: Structures, showing what it counts.</summary>
	private void ShowInStructures(Action<StructuresViewModel> show)
	{
		show(_main.Structures);
		_main.ShowCommand.Execute(Page.Structures);
	}

	private static string DateText(EventSummary s)
	{
		List<string> parts = new();
		if (Range(s.DamageStart, s.DamageEnd) is string damage)
		{
			parts.Add("Damage occurred " + damage);
		}
		if (Range(s.InspectionStart, s.InspectionEnd) is string inspected)
		{
			parts.Add("inspected " + inspected);
		}
		if (parts.Count == 0)
		{
			return null;
		}
		string text = string.Join(", ", parts);
		return char.ToUpperInvariant(text[0]) + text[1..];
	}

	private static string Range(DateTime? from, DateTime? to)
	{
		if (from == null || to == null)
		{
			return null;
		}
		string a = from.Value.ToString("MMM d, yyyy", Us);
		string b = to.Value.ToString("MMM d, yyyy", Us);
		return a == b ? a : $"{a} to {b}";
	}

	partial void OnEventNameChanged(string value)
	{
		if (Summary != null && IsActive)
		{
			Reload();
		}
	}

	/// <summary>What If…: one hypothetical change to every assessment counted here. Nothing is saved.</summary>
	[RelayCommand]
	private async Task WhatIf()
	{
		Reload();
		await _app.Sheets.ShowAsync(new ScenarioSheetViewModel(_app, _files.Select(f => f.Assessment.AssessmentID).ToList()));
	}

	/// <summary>Recalculate…: what a fresh calculation would change on every assessment counted here, saved only on Apply.</summary>
	[RelayCommand]
	private async Task Recalculate()
	{
		Reload();
		RecalculateSheetViewModel sheet = new RecalculateSheetViewModel(_app, _files.Select(f => f.Assessment.AssessmentID).ToList());
		await sheet.PreviewAsync();
		await _app.Sheets.ShowAsync(sheet);
	}

	// ───────────── Exports ─────────────

	/// <summary>The one-page PDF for officials, then opened in Preview.</summary>
	[RelayCommand]
	private async Task SummaryPdf()
	{
		Reload();
		string name = Title ?? "Event summary";
		string path = await _app.Dialogs.SaveFileAsync("Save the event summary", name + ".pdf", "PDF document", "pdf");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		EventSummary summary = Summary;
		EventSummaryOptions options = new EventSummaryOptions { Title = Title, Methods = _app.Store.GetMethods() };
		JobOutcome<bool> result = await _app.Jobs.RunAsync("Writing the event summary", (progress, ct) =>
		{
			EventSummaryReport.RenderToFile(summary, options, path);
			return true;
		}, "Couldn't write the event summary", resultPath: _ => path);
		if (result.Completed)
		{
			LastResult = "Saved " + Path.GetFileName(path) + ".";
			_app.Dialogs.Open(path);
		}
	}

	[RelayCommand]
	private Task GeoPackage() => ExportGis("GeoPackage for GIS", ".gpkg", "GeoPackage", (path, rows, options) => GisExport.WriteGeoPackage(path, rows, options));

	[RelayCommand]
	private Task GeoJson() => ExportGis("GeoJSON", ".geojson", "GeoJSON", (path, rows, options) => GisExport.WriteGeoJson(path, rows, options));

	private async Task ExportGis(string title, string extension, string filterName, Func<string, List<GisRow>, GisExportOptions, GisExportResult> write)
	{
		Reload();
		string baseName = Title ?? "SDE structures";
		string path = await _app.Dialogs.SaveFileAsync("Save " + title, baseName + extension, filterName, extension.TrimStart('.'));
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		List<GisRow> rows = GisRow.From(_files, _app.Store.Reference, Summary.SubstantialPercent, Summary.ClosePercent);
		GisExportOptions options = new GisExportOptions
		{
			IncludeOwnerNames = IncludeOwnerNames,
			LayerTitle = Title ?? "SDE structures",
		};
		string stylePath = Path.ChangeExtension(path, ".qml");
		JobOutcome<GisExportResult> result = await _app.Jobs.RunAsync("Writing " + title, (progress, ct) =>
		{
			GisExportResult r = write(path, rows, options);
			GisExport.WriteQgisStyle(stylePath);
			return r;
		}, "Couldn't write the file");
		if (!result.Completed)
		{
			return;
		}
		GisExportResult done = result.Value;
		string skipped = done.SkippedNoCoordinates == 0 ? "" : $" {done.SkippedNoCoordinates} had no coordinates and {(done.SkippedNoCoordinates == 1 ? "was" : "were")} left out.";
		LastResult = $"Saved {done.Features} structure{(done.Features == 1 ? "" : "s")} to {Path.GetFileName(path)}, with a QGIS style file ({Path.GetFileName(stylePath)}) beside it.{skipped}";
		_app.Dialogs.Reveal(path);
	}
}
