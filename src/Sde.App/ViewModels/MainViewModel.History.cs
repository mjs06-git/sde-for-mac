using CommunityToolkit.Mvvm.Input;

namespace Sde.App.ViewModels;

/// <summary>
/// A place the user has been: a page, and for the editor the open assessment, for a case file its structure.
/// </summary>
public sealed record NavPlace(Page Page, Guid? Id = null);

/// <summary>
/// Back and Forward (⌘[ and ⌘]) through the pages and structures shown, like a browser's history. Going back or forward
/// shows a place without adding one. Places whose structure was deleted since are skipped.
/// </summary>
public sealed partial class MainViewModel
{
	/// <summary>How many places are kept.</summary>
	private const int MaxHistory = 50;

	private readonly List<NavPlace> _history = new();
	private int _historyAt = -1;
	private bool _navigatingHistory;

	/// <summary>The place showing now, or null when there is none to return to (a new assessment that is not saved yet).</summary>
	private NavPlace CurrentPlace() => ActivePage switch
	{
		Page.Editor when Editor != null => Editor.IsDraft ? null : new NavPlace(Page.Editor, Editor.Assessment.AssessmentID),
		Page.Editor => null,
		Page.CaseFile when CaseFilePage != null => new NavPlace(Page.CaseFile, CaseFilePage.PropertyId),
		Page.CaseFile => null,
		_ => new NavPlace(ActivePage),
	};

	/// <summary>Called after a page, assessment or case file is shown: adds the place (dropping any "forward" places), unless it is the one already there.</summary>
	private void RecordPlace()
	{
		NavPlace place = CurrentPlace();
		if (_navigatingHistory || place == null || (_historyAt >= 0 && _history[_historyAt] == place))
		{
			return;
		}
		if (_history.Count == 0 && place.Page != Page.Structures)
		{
			// The app starts on Structures, which nothing recorded.
			_history.Add(new NavPlace(Page.Structures));
			_historyAt = 0;
		}
		_history.RemoveRange(_historyAt + 1, _history.Count - _historyAt - 1);
		_history.Add(place);
		if (_history.Count > MaxHistory)
		{
			_history.RemoveAt(0);
		}
		_historyAt = _history.Count - 1;
		GoBackCommand.NotifyCanExecuteChanged();
		GoForwardCommand.NotifyCanExecuteChanged();
	}

	/// <summary>False once the structure of an editor or case file place has been deleted.</summary>
	private bool StillThere(NavPlace place) => place.Page switch
	{
		Page.Editor => place.Id is Guid id && _app.Store.AssessmentExistsActive(id),
		Page.CaseFile => place.Id is Guid id && _app.Store.GetProperty(id)?.Active == true,
		_ => true,
	};

	private bool CanGoBack() => _historyAt > 0;

	private bool CanGoForward() => _historyAt >= 0 && _historyAt < _history.Count - 1;

	/// <summary>View, then Back (⌘[).</summary>
	[RelayCommand(CanExecute = nameof(CanGoBack))]
	private void GoBack() => Step(-1);

	/// <summary>View, then Forward (⌘]).</summary>
	[RelayCommand(CanExecute = nameof(CanGoForward))]
	private void GoForward() => Step(1);

	private void Step(int direction)
	{
		int at = _historyAt + direction;
		while (at >= 0 && at < _history.Count && !StillThere(_history[at]))
		{
			// Gone: forget it, so the buttons are right about whether anywhere is left.
			_history.RemoveAt(at);
			if (direction < 0)
			{
				_historyAt--;
				at--;
			}
		}
		if (at < 0 || at >= _history.Count)
		{
			GoBackCommand.NotifyCanExecuteChanged();
			GoForwardCommand.NotifyCanExecuteChanged();
			return;
		}
		NavPlace place = _history[at];
		if (ActivePage == Page.Map && place.Page != Page.Map && Map.HasUnsavedEdits)
		{
			// The map asks about its edits first, and the place moves only once the page has: staying keeps it.
			_ = StepOnceTheMapIsLeftAsync(direction);
			return;
		}
		_historyAt = at;
		_navigatingHistory = true;
		try
		{
			switch (place.Page)
			{
				case Page.Editor:
					OpenAssessment(place.Id.Value);
					break;
				case Page.CaseFile:
					ShowCaseFile(place.Id.Value);
					break;
				default:
					Show(place.Page);
					break;
			}
		}
		finally
		{
			_navigatingHistory = false;
		}
		GoBackCommand.NotifyCanExecuteChanged();
		GoForwardCommand.NotifyCanExecuteChanged();
	}

	private async Task StepOnceTheMapIsLeftAsync(int direction)
	{
		if (await Map.ConfirmLeaveEditsAsync())
		{
			Step(direction);
		}
	}
}
