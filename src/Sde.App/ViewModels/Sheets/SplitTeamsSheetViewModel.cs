using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core.Field;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One team in the split sheet: whether it takes part, and what it would get.</summary>
public sealed partial class SplitTeamRow(TeamRecord team, Action changed) : ObservableObject
{
	public TeamRecord Team { get; } = team;

	public string Name => Team.Name;

	[ObservableProperty]
	public partial bool IsChecked { get; set; } = true;

	/// <summary>"12 structures" (or "Not used").</summary>
	[ObservableProperty]
	public partial string CountText { get; set; }

	/// <summary>"about 3.2 miles" in a straight line.</summary>
	[ObservableProperty]
	public partial string RouteText { get; set; }

	public string CheckName => "Use " + Name;

	partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>
/// Assignments, then Split Among Teams: shares a set of structures between the chosen teams so each team's structures
/// are close together and the counts differ by at most one. Shows each team's count and route length first, then assigns
/// (one batch in edit history) and puts each team's route in order. Closes with a message.
/// </summary>
public sealed partial class SplitTeamsSheetViewModel : SheetViewModel
{
	private readonly AppServices _app;
	private readonly IReadOnlyList<RouteStop> _stops;
	private readonly Guid? _eventId;
	private IReadOnlyList<IReadOnlyList<RouteStop>> _groups = Array.Empty<IReadOnlyList<RouteStop>>();
	private RoutePlan _plan;

	/// <param name="app">The app's services.</param>
	/// <param name="stops">The structures to share out; each stop's Id is its PropertyID.</param>
	/// <param name="eventId">The event the assignments are for (null: no event).</param>
	/// <param name="source">What the structures are, for the heading ("3 checked structures").</param>
	public SplitTeamsSheetViewModel(AppServices app, IReadOnlyList<RouteStop> stops, Guid? eventId, string source) : base("Split among teams")
	{
		_app = app;
		_stops = stops;
		_eventId = eventId;
		Source = source;
		foreach (TeamRecord t in app.Store.GetTeams())
		{
			Teams.Add(new SplitTeamRow(t, Refresh));
		}
		Ready = PlanAsync();
	}

	/// <summary>Completes when the stops are ordered into one route and the preview is showing (tests await it).</summary>
	public Task Ready { get; }

	/// <summary>
	/// Orders all the stops into one route off the UI thread, once. Up to <see cref="RouteOrder.MatrixLimit"/> stops it has
	/// no time limit, so the groups never depend on the machine; beyond that it stops after the interactive budget.
	/// Choosing teams then only cuts that route, which is quick.
	/// </summary>
	private async Task PlanAsync()
	{
		TimeSpan? budget = _stops.Count(s => s.HasPosition) > RouteOrder.MatrixLimit ? RouteOrder.InteractiveBudget : null;
		_plan = await Task.Run(() => RouteOrder.Plan(_stops, budget: budget));
		Refresh();
	}

	public override SheetSize Size => SheetSize.Small;

	/// <summary>"12 unassigned structures".</summary>
	public string Source { get; }

	public string Intro => $"Share {Source} between the teams you choose, each getting structures close together.";

	public ObservableCollection<SplitTeamRow> Teams { get; } = new();

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProblem))]
	public partial string Problem { get; set; }

	public bool HasProblem => Problem != null;

	private bool CanAssign => _plan != null && Teams.Any(t => t.IsChecked) && _stops.Count > 0;

	private void Refresh()
	{
		if (_plan == null)
		{
			return;
		}
		List<SplitTeamRow> chosen = Teams.Where(t => t.IsChecked).ToList();
		_groups = chosen.Count == 0 ? Array.Empty<IReadOnlyList<RouteStop>>() : RouteOrder.Cut(_plan, chosen.Count);
		foreach (SplitTeamRow row in Teams)
		{
			int at = chosen.IndexOf(row);
			if (at < 0)
			{
				row.CountText = "Not used";
				row.RouteText = null;
				continue;
			}
			IReadOnlyList<RouteStop> group = _groups[at];
			row.CountText = group.Count == 1 ? "1 structure" : $"{group.Count:N0} structures";
			double miles = RouteOrder.Length(group.Where(s => s.HasPosition).ToList()) / 1609.344;
			row.RouteText = group.Count(s => s.HasPosition) < 2 ? "No route yet"
				: "about " + miles.ToString(miles < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " miles";
		}
		AssignCommand.NotifyCanExecuteChanged();
	}

	[RelayCommand(CanExecute = nameof(CanAssign))]
	private void Assign()
	{
		List<SplitTeamRow> chosen = Teams.Where(t => t.IsChecked).ToList();
		try
		{
			SaveContext ctx = SaveContext.Batch(SaveVia.App, "Split among teams");
			List<Guid> ids = _stops.Select(s => s.Id).ToList();
			List<(Guid, IReadOnlyList<Guid>)> groups = chosen.Select((t, i) => (t.Team.TeamID, (IReadOnlyList<Guid>)_groups[i].Select(s => s.Id).ToList())).ToList();
			_app.Writes.WriteForStructures(ids, () =>
			{
				_app.Store.AssignGroupsToTeams(groups, _eventId, ctx);
				return 0;
			});
			Close(_stops.Count == 1 ? $"Gave 1 structure to {chosen[0].Name}."
				: $"Split {_stops.Count:N0} structures among {chosen.Count} {(chosen.Count == 1 ? "team" : "teams")}.");
		}
		catch (ArgumentException ex)
		{
			Problem = ex.Message;
		}
	}
}
