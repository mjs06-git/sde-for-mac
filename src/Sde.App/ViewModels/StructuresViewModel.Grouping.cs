using CommunityToolkit.Mvvm.ComponentModel;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>
/// The list's groups (Group by ▾) and the Status and Team cells that change in place. A structure with several tags
/// sits under its first tag only: the table lists a row once.
/// </summary>
public sealed partial class StructuresViewModel
{
	/// <summary>Group by ▾: no groups, or the list in groups by one of these.</summary>
	public static IReadOnlyList<string> GroupChoices { get; } = new[] { "None", "Status", "Team", "Tag", "Determination" };

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsGrouped), nameof(GroupText))]
	public partial int GroupByIndex { get; set; }

	partial void OnGroupByIndexChanged(int value) => Changed();

	public bool IsGrouped => GroupByIndex > 0;

	/// <summary>The status line's mention of the groups ("Grouped by team").</summary>
	public string GroupText => IsGrouped ? "Grouped by " + GroupChoices[GroupByIndex].ToLowerInvariant() : null;

	/// <summary>The group's name and its place in the order, for each row, then the rows in group order (the sort holds within a group).</summary>
	private IEnumerable<StructureRowViewModel> GroupRows(IEnumerable<StructureRowViewModel> rows)
	{
		if (!IsGrouped)
		{
			return rows;
		}
		List<StructureRowViewModel> list = rows.ToList();
		foreach (StructureRowViewModel r in list)
		{
			(r.Group, r.GroupSort) = GroupOf(r, GroupChoices[GroupByIndex]);
		}
		return list.OrderBy(r => r.GroupSort, StringComparer.OrdinalIgnoreCase);
	}

	private static (string Name, string Sort) GroupOf(StructureRowViewModel r, string by)
	{
		switch (by)
		{
			case "Status":
				return r.AssessmentID == null ? ("No assessment", "99")
					: (AssessmentStatuses.Label(AssessmentStatuses.Parse(r.Summary.Status)), ((int)AssessmentStatuses.Parse(r.Summary.Status)).ToString("D2"));
			case "Team":
				return string.IsNullOrEmpty(r.Team) ? ("No team", "￿") : (r.Team, r.Team);
			case "Tag":
				return r.HasTags ? (r.Tags[0].Name, r.Tags[0].Name) : ("No tag", "￿");
			default:
				return r.State switch
				{
					ResultState.Substantial => ("Substantially damaged", "0"),
					ResultState.Close => ("Close to the substantial damage line", "1"),
					ResultState.NotSubstantial => ("Not substantially damaged", "2"),
					_ => ("Not determined", "3"),
				};
		}
	}

	// ───────────── Teams ─────────────

	private TeamRecord[] _teams = Array.Empty<TeamRecord>();

	/// <summary>The event of the assignment each row's team comes from, so a change under All events acts on that one.</summary>
	private Dictionary<Guid, Guid?> _teamEvents = new();

	/// <summary>The event the team column and the inline team change use: the event chosen in the sidebar, or none for every event.</summary>
	private Guid? TeamEventId => _app.Scope.IsAll ? null : _app.Scope.EventId;

	/// <summary>Reads each structure's team again (for the chosen event); true when any row's team changed.</summary>
	private bool ReadTeams()
	{
		Dictionary<Guid, string> byProperty;
		try
		{
			_teams = _app.Store.GetTeams().ToArray();
			Dictionary<Guid, string> names = _app.Store.GetTeams(activeOnly: false).ToDictionary(t => t.TeamID, t => t.Name);
			Dictionary<Guid, AssignmentRecord> shown = _app.Store.GetAssignments(null, TeamEventId).GroupBy(a => a.PropertyID)
				.ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.EventID == null).ThenByDescending(a => a.AssignedOn).First());
			byProperty = shown.ToDictionary(kv => kv.Key, kv => names.GetValueOrDefault(kv.Value.TeamID));
			_teamEvents = shown.ToDictionary(kv => kv.Key, kv => kv.Value.EventID);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Couldn't read the teams", ex);
			return false;
		}
		bool changed = false;
		foreach (StructureRowViewModel r in _all)
		{
			string team = byProperty.GetValueOrDefault(r.Summary.PropertyID);
			if (r.Team != team)
			{
				r.Team = team;
				changed = true;
			}
		}
		return changed;
	}

	// ───────────── Changing a status or team in the list ─────────────

	/// <summary>What the Status cell offers.</summary>
	public static IReadOnlyList<string> EditStatusChoices { get; } = Enum.GetValues<AssessmentStatus>().Select(AssessmentStatuses.Label).ToList();

	/// <summary>What the Team cell offers: no team, then each team.</summary>
	public IReadOnlyList<string> TeamChoices => new[] { "No team" }.Concat(_teams.Select(t => t.Name)).ToList();

	/// <summary>Shows the cell's choices (the view opens them); a structure without an assessment has no status to change.</summary>
	public void BeginEdit(StructureRowViewModel row, string column)
	{
		EndEdit();
		if (column == "Status" && row.AssessmentID == null)
		{
			_app.Dialogs.Notify("No assessment yet", "Open the structure and start its assessment to give it a status.");
			return;
		}
		OnPropertyChanged(nameof(TeamChoices));
		row.IsEditingStatus = column == "Status";
		row.IsEditingTeam = column == "Team";
	}

	/// <summary>Puts the cells back to text.</summary>
	public void EndEdit()
	{
		foreach (StructureRowViewModel r in _all.Where(r => r.IsEditingStatus || r.IsEditingTeam))
		{
			r.IsEditingStatus = false;
			r.IsEditingTeam = false;
		}
	}

	/// <summary>
	/// Sets the status the way the editor's Status menu does: Final and Letter sent ones ask why they are reopened, a
	/// checked-out assessment is refused, and the write goes through <see cref="Services.AssessmentWriteCoordinator"/> so
	/// history, versions and an open editor stay right.
	/// </summary>
	public async Task ChangeStatusAsync(StructureRowViewModel row, string choice)
	{
		EndEdit();
		if (row.AssessmentID is not Guid id || choice == null)
		{
			return;
		}
		AssessmentStatus current = AssessmentStatuses.Parse(row.Summary.Status);
		AssessmentStatus next = Enum.GetValues<AssessmentStatus>().FirstOrDefault(s => AssessmentStatuses.Label(s) == choice);
		if (next == current)
		{
			return;
		}
		string reason = null;
		if (AssessmentStatuses.IsLocked(current) && !AssessmentStatuses.IsLocked(next))
		{
			reason = await _app.Sheets.ShowAsync<string>(new ReopenSheetViewModel(row.Address, current));
			if (reason == null)
			{
				return;
			}
		}
		try
		{
			_app.Writes.Write(new[] { id }, () => _app.Store.SetStatus(id, next, reason));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't change the status", ex);
		}
	}

	/// <summary>Gives the structure to a team (or takes it off its team) for the chosen event, as Assign to team does.</summary>
	public void ChangeTeam(StructureRowViewModel row, string choice)
	{
		EndEdit();
		if (choice == null || choice == (row.Team ?? "No team"))
		{
			return;
		}
		Guid[] property = { row.Summary.PropertyID };
		Guid? eventId = TeamEventId ?? _teamEvents.GetValueOrDefault(row.Summary.PropertyID);
		try
		{
			if (choice == "No team")
			{
				if (_app.Writes.WriteForStructures(property, () => _app.Store.Unassign(property, eventId)) == 0)
				{
					_app.Dialogs.Notify("Still on its team", $"{row.Address} wasn't taken off {row.Team}: its assignment changed or was removed elsewhere.");
				}
			}
			else if (_teams.FirstOrDefault(t => t.Name == choice) is TeamRecord team)
			{
				SaveContext ctx = SaveContext.Batch(SaveVia.App, "Assign to " + team.Name);
				_app.Writes.WriteForStructures(property, () => _app.Store.AssignToTeam(property, team.TeamID, eventId, null, false, ctx));
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't change the team", ex);
			return;
		}
		if (ReadTeams())
		{
			Apply();
		}
	}
}
