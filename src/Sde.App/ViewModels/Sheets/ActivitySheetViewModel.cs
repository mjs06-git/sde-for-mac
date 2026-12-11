using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Core.Assessments;
using Sde.Core.Quality;
using Sde.Data;
using Sde.Mcp;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One batch in the Activity list.</summary>
public sealed class BatchRowViewModel(EditBatchSummary batch)
{
	public EditBatchSummary Batch { get; } = batch;

	/// <summary>What kind of change it was, in the words History uses ("Bulk edit", "Import", "AI assistant", ...).</summary>
	public string Kind => string.IsNullOrEmpty(Batch.Via) ? "Change" : Batch.Via == SaveVia.Undo ? "Revert" : Batch.Via;

	public string When => Batch.ChangedOn.ToString("MMM d, yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-US"));

	public string Detail => string.Join(" · ", new[]
	{
		string.IsNullOrWhiteSpace(Batch.ChangedBy) ? null : Batch.ChangedBy.Trim(),
		Batch.Assessments > 0 ? Plural(Batch.Assessments, "assessment") : null,
		Batch.Structures > 0 ? Plural(Batch.Structures, "structure") : null,
		Batch.Changes > 0 ? Plural(Batch.Changes, "change") : null,
	}.Where(x => x != null));

	/// <summary>"Reverted", or "" while it can still be put back.</summary>
	public string Status => Batch.Reverted ? "Reverted" : "";

	private static string Plural(int n, string noun) => $"{n:N0} {noun}{(n == 1 ? "" : "s")}";
}

/// <summary>Edit, then Activity: every batch of changes (bulk edits, imports, AI assistant calls, depth applies, merges), newest first, with what it changed and Revert.</summary>
public sealed partial class ActivitySheetViewModel : SheetViewModel
{
	/// <summary>The most rows listed for one batch; the rest are counted.</summary>
	public const int MaxChangesShown = 200;

	private const int PageSize = 100;

	private readonly AppServices _app;

	private int _limit = PageSize;

	public ActivitySheetViewModel(AppServices app) : base("Activity")
	{
		_app = app;
		Load(null);
	}

	public override SheetSize Size => SheetSize.Large;

	public ObservableCollection<BatchRowViewModel> Batches { get; } = new();

	public ObservableCollection<string> Changes { get; } = new();

	public bool HasBatches => Batches.Count > 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Note))]
	[NotifyCanExecuteChangedFor(nameof(RevertCommand))]
	public partial BatchRowViewModel Selected { get; set; }

	/// <summary>What Revert leaves as it is for the selected batch, or why it has no Revert.</summary>
	public string Note => Selected?.Batch.Reverted == true ? "This was put back." : Selected?.Batch.Note ?? "";

	[ObservableProperty]
	public partial string ResultText { get; private set; }

	/// <summary>True when there may be older batches than the ones listed.</summary>
	[ObservableProperty]
	public partial bool HasMore { get; private set; }

	partial void OnSelectedChanged(BatchRowViewModel value)
	{
		Changes.Clear();
		if (value == null)
		{
			return;
		}
		List<EditHistoryRecord> rows = _app.Store.GetBatch(value.Batch.BatchId);
		Dictionary<Guid, string> addresses = new Dictionary<Guid, string>();
		foreach (EditHistoryRecord r in rows.Take(MaxChangesShown))
		{
			string where = "";
			if (r.PropertyID is Guid pid)
			{
				if (!addresses.TryGetValue(pid, out where))
				{
					addresses[pid] = where = QaRules.Address(_app.Store.GetProperty(pid), _app.Store.Reference);
				}
				where += ": ";
			}
			FieldInfo f = r.Field == null ? null : FieldCatalog.Get(r.Field);
			string label = string.IsNullOrEmpty(r.Label) ? r.Field : r.Label;
			Changes.Add(r.Field == null ? where + label : $"{where}{label}, {Show(f, r.OldValue)} to {Show(f, r.NewValue)}");
		}
		if (rows.Count > MaxChangesShown)
		{
			Changes.Add($"and {rows.Count - MaxChangesShown:N0} more");
		}
	}

	private string Show(FieldInfo f, string value) => string.IsNullOrEmpty(value) ? "blank" : FieldCatalog.DisplayCanonical(f, value, _app.Store.Reference);

	private void Load(string keep)
	{
		Batches.Clear();
		foreach (EditBatchSummary b in _app.Store.ListBatches(_limit))
		{
			Batches.Add(new BatchRowViewModel(b));
		}
		HasMore = Batches.Count == _limit;
		OnPropertyChanged(nameof(HasBatches));
		Selected = Batches.FirstOrDefault(b => b.Batch.BatchId == keep) ?? Batches.FirstOrDefault();
	}

	[RelayCommand]
	private void ShowMore()
	{
		_limit += PageSize;
		Load(Selected?.Batch.BatchId);
	}

	private bool CanRevert() => Selected?.Batch.CanRevert == true;

	/// <summary>Puts back the selected batch the way its own Revert does, and says what it did and what it left.</summary>
	[RelayCommand(CanExecute = nameof(CanRevert))]
	private async Task Revert()
	{
		EditBatchSummary batch = Selected.Batch;
		if (!await _app.Dialogs.ConfirmAsync("Revert this batch?",
			$"{Selected.Kind} on {Selected.When}. SDE puts back the values from before. Anything changed again since is left as it is."
			+ (string.IsNullOrEmpty(batch.Note) ? "" : " " + batch.Note), "Revert"))
		{
			return;
		}
		try
		{
			BulkResult r = _app.Writes.Write(null, () => batch.Via == SaveVia.AiAssistant
				? AiAssistantSettings.Revert(_app.Store, batch.BatchId, _app.UserName)
				: _app.Store.RevertBatch(batch.BatchId));
			ResultText = $"Put back {r.Changed:N0}."
				+ (r.ChangedSince > 0 ? $" {r.ChangedSince:N0} value{(r.ChangedSince == 1 ? " was" : "s were")} changed again since and left alone." : "")
				+ (r.Locked.Count > 0 ? $" {r.Locked.Count:N0} Final, Letter sent or checked-out assessment{(r.Locked.Count == 1 ? " was" : "s were")} left alone." : "");
		}
		catch (MergeRefusedException ex)
		{
			ResultText = ex.Message;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't put it back", ex);
		}
		Load(batch.BatchId);
	}
}
