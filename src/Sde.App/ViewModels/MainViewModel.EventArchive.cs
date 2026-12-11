using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>Event, Archive Event: saves one event as its own database file, as a job that can be stopped.</summary>
public sealed partial class MainViewModel
{
	/// <summary>
	/// Asks which event and where to save it, writes and checks the archive, and only then (if asked) moves the
	/// event's assessments to Recently Deleted. A stopped or failed archive leaves no file and changes nothing here.
	/// </summary>
	[RelayCommand]
	private async Task ArchiveEvent()
	{
		if (await Sheets.ShowAsync(new ArchiveEventSheetViewModel(_app, _app.Scope.EventId)) is not ArchiveRequest request)
		{
			return;
		}
		EventRecord ev = _app.Store.GetEvent(request.EventID);
		if (ev == null)
		{
			return;
		}
		string name = string.Concat((ev.Label + " archive").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch));
		string path = await _app.Dialogs.SaveFileAsync("Archive " + ev.Name, name + ".sqlite", "SDE database", "sqlite");
		if (string.IsNullOrEmpty(path))
		{
			return;
		}
		Editor?.Save();
		SdeStore store = _app.Store;
		JobOutcome<EventArchiveResult> outcome = await _app.Jobs.RunAsync("Archiving " + ev.Name,
			(progress, ct) => EventArchive.Write(store, request.EventID, path,
				new Progress<(int Done, int Total, string Step)>(p => progress.Report(new JobProgress(p.Done, p.Total, p.Step))), ct),
			"Couldn't archive the event");
		if (!outcome.Completed)
		{
			if (outcome.Kind == JobOutcomeKind.Stopped)
			{
				_app.Dialogs.Notify("Archive stopped", "Nothing was saved and nothing here changed.");
			}
			return;
		}
		EventArchiveResult r = outcome.Value;
		string summary = $"{Path.GetFileName(path)} holds {Plural(r.Assessments, "assessment")}, {Plural(r.Structures, "structure")}, "
			+ $"{Plural(r.Photos, "photo")}, {Plural(r.Documents, "document")} and {Plural(r.HistoryRows, "history row")}. It passed its check.";
		if (request.MoveToRecentlyDeleted)
		{
			EventArchiveMove move = _app.Writes.Write(r.AssessmentIds, () => EventArchive.MoveToRecentlyDeleted(store, r.AssessmentIds));
			summary += $" {Plural(move.Moved, "assessment")} moved to Recently Deleted.";
			if (move.Left.Count > 0)
			{
				summary += $" {Plural(move.Left.Count, "assessment")} stayed: " + string.Join(" ", move.Left.Take(3));
			}
		}
		_app.Dialogs.Notify("Event archived", summary);
		_app.Dialogs.Reveal(path);
	}

	private static string Plural(int n, string noun) => $"{n:N0} {noun}{(n == 1 ? "" : "s")}";
}
