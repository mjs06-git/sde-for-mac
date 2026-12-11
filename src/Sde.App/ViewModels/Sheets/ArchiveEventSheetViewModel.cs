using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>What the Archive Event sheet returns: which event, and whether to move its assessments afterward.</summary>
public sealed record ArchiveRequest(Guid EventID, bool MoveToRecentlyDeleted);

/// <summary>
/// Event, Archive Event: picks the event to save as its own database file, and whether to move its assessments to
/// Recently Deleted once the archive is written and checked. Closes with an <see cref="ArchiveRequest"/>; the window
/// then asks where to save it and runs the job.
/// </summary>
public sealed partial class ArchiveEventSheetViewModel : SheetViewModel
{
	public ArchiveEventSheetViewModel(AppServices app, Guid? suggested = null) : base("Archive event")
	{
		Dictionary<Guid, int> counts = app.Store.EventCounts();
		foreach (EventRecord e in app.Store.GetEvents().Where(e => counts.GetValueOrDefault(e.EventID) > 0))
		{
			int n = counts[e.EventID];
			Options.Add(new EventOption(e.EventID, $"{e.Label}, {n:N0} assessment{(n == 1 ? "" : "s")}"));
		}
		Selected = Options.FirstOrDefault(o => o.Id == suggested && suggested != null) ?? Options.FirstOrDefault();
		HasEvents = Options.Count > 0;
	}

	public override SheetSize Size => SheetSize.Small;

	public ObservableCollection<EventOption> Options { get; } = new();

	public bool HasEvents { get; }

	public string Intro => HasEvents
		? "Saves one event as its own database file, with its structures, photos, documents, history, quality checks, letters and settings. This database is not changed."
		: "No event has assessments yet. Add assessments to an event first.";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ChooseCommand))]
	public partial EventOption Selected { get; set; }

	/// <summary>Off by default: moves the archived assessments to Recently Deleted after the archive is checked.</summary>
	[ObservableProperty]
	public partial bool MoveAfter { get; set; }

	[RelayCommand(CanExecute = nameof(CanChoose))]
	private void Choose() => Close(new ArchiveRequest(Selected.Id.Value, MoveAfter));

	private bool CanChoose() => Selected?.Id != null;
}
