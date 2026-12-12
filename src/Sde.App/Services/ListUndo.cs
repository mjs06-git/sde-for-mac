using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// One list action this person made in this session that Command-Z can take back: <paramref name="Undo"/> does it and
/// says in a sentence what it did; <paramref name="Redo"/> puts it back again (null when it can't be redone).
/// </summary>
public sealed record ListUndoEntry(string Label, Func<string> Undo, Func<string> Redo);

/// <summary>
/// Command-Z off the editor: a short in-memory stack of the list actions (bulk edit, delete, merge, tag) made in this
/// session. It holds nothing from other people or other Macs and is emptied when another database opens. The undoing
/// itself reuses what each action already has: a batch's revert, Recently Deleted's restore, a merge's undo.
/// </summary>
public sealed class ListUndo(AppServices app)
{
	public const int Capacity = 20;

	private readonly List<ListUndoEntry> _undo = new();
	private readonly List<ListUndoEntry> _redo = new();

	/// <summary>Raised when the stacks change (the Edit menu's text and enabled state follow).</summary>
	public event Action Changed;

	/// <summary>"Bulk Edit" for the next Undo, or null when there is nothing to undo.</summary>
	public string UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;

	public string RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

	/// <summary>A new action replaces anything that could have been redone.</summary>
	public void Push(ListUndoEntry entry)
	{
		_redo.Clear();
		_undo.Add(entry);
		if (_undo.Count > Capacity)
		{
			_undo.RemoveAt(0);
		}
		Changed?.Invoke();
	}

	public void Clear()
	{
		_undo.Clear();
		_redo.Clear();
		Changed?.Invoke();
	}

	/// <summary>A batch of field changes (a bulk edit): undo is its revert, redo reverts that revert.</summary>
	public ListUndoEntry ForBatch(string label, string batchId, IReadOnlyCollection<Guid> assessmentIds)
	{
		string revertId = null;
		return new ListUndoEntry(label,
			() =>
			{
				BulkResult r = app.Writes.Write(assessmentIds, () => app.Store.RevertBatch(batchId));
				revertId = r.Changed > 0 ? r.BatchId : null;
				return $"Put back {r.Changed:N0} change{(r.Changed == 1 ? "" : "s")}."
					+ (r.ChangedSince > 0 ? $" {r.ChangedSince:N0} value{(r.ChangedSince == 1 ? " was" : "s were")} changed again since and left alone." : "");
			},
			() =>
			{
				if (revertId == null)
				{
					return "There was nothing to put back.";
				}
				BulkResult r = app.Writes.Write(assessmentIds, () => app.Store.RevertBatch(revertId));
				return $"Applied {r.Changed:N0} change{(r.Changed == 1 ? "" : "s")} again.";
			});
	}

	/// <summary>Command-Z: takes back the newest action (or <paramref name="entry"/>, from a toast's Undo).</summary>
	public void Undo(ListUndoEntry entry = null)
	{
		entry ??= _undo.Count > 0 ? _undo[^1] : null;
		if (entry == null || !_undo.Remove(entry))
		{
			return;
		}
		if (Run(entry, "Undid", entry.Undo) && entry.Redo != null)
		{
			_redo.Add(entry);
		}
		Changed?.Invoke();
	}

	public void Redo()
	{
		if (_redo.Count == 0)
		{
			return;
		}
		ListUndoEntry entry = _redo[^1];
		_redo.RemoveAt(_redo.Count - 1);
		if (Run(entry, "Redid", entry.Redo))
		{
			_undo.Add(entry);
		}
		Changed?.Invoke();
	}

	/// <summary>Runs one step and says what it did; a step that is refused or fails says why and the action is dropped.</summary>
	private bool Run(ListUndoEntry entry, string verb, Func<string> step)
	{
		try
		{
			app.Dialogs.Notify($"{verb} {entry.Label.ToLowerInvariant()}", step());
			return true;
		}
		catch (MergeRefusedException ex)
		{
			app.Dialogs.Notify($"Couldn't undo the {entry.Label.ToLowerInvariant()}", string.Join(" ", ex.Reasons), isError: true);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			app.Errors.Show($"Couldn't {(verb == "Undid" ? "undo" : "redo")} the {entry.Label.ToLowerInvariant()}", ex);
		}
		return false;
	}
}
