using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;
using Sde.Interop;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One value an edited export would change, as a line of the preview.</summary>
public sealed class RoundTripChangeRowViewModel(string address, RoundTripChange change)
{
	public string Address { get; } = address;

	public string Field { get; } = change.Label;

	public string OldValue { get; } = string.IsNullOrEmpty(change.OldValue) ? "(blank)" : change.OldValue;

	public string NewValue { get; } = string.IsNullOrEmpty(change.NewValue) ? "(blank)" : change.NewValue;

	public string Name => $"{Address}: {Field} from {OldValue} to {NewValue}";
}

/// <summary>
/// Import &amp; Export, then an edited Excel export: shows, field by field, what the file would change (assessment, field, old
/// value, new value), with counts of what is unchanged, skipped as Final, Letter sent or checked out, or not in this
/// database, and the columns that are not imported. Nothing is saved until Import Changes, which saves one batch that
/// Undo This Import puts back.
/// </summary>
public sealed partial class ExcelRoundTripSheetViewModel : SheetViewModel
{
	/// <summary>The list shows this many values; the counts cover all of them.</summary>
	public const int MaxRowsShown = 300;

	private readonly AppServices _app;
	private readonly string _path;
	private readonly RoundTripPreview _preview;

	public ExcelRoundTripSheetViewModel(AppServices app, SourceTable table, string path) : base("Import edited Excel export")
	{
		_app = app;
		_path = path;
		FileName = Path.GetFileName(path);
		_preview = ExcelRoundTrip.Preview(table, app.Store);
		foreach (RoundTripRow row in _preview.Rows.Where(r => r.Status == RoundTripStatus.Changed))
		{
			foreach (RoundTripChange change in row.Changes)
			{
				if (Changes.Count < MaxRowsShown)
				{
					Changes.Add(new RoundTripChangeRowViewModel(row.Address, change));
				}
			}
		}
		foreach (RoundTripRow row in _preview.Rows)
		{
			foreach (string problem in row.Problems)
			{
				Problems.Add($"Row {row.RowNumber}, {row.Address}: {problem}");
			}
		}
		foreach (string problem in _preview.FileProblems)
		{
			Problems.Add(problem);
		}
		NotImportedLines = _preview.NotImported.Where(c => c.NotImportedReason != null)
			.GroupBy(c => c.NotImportedReason)
			.Select(g => $"{g.Key} {g.Count()} column{(g.Count() == 1 ? "" : "s")}, such as {string.Join(", ", g.Take(3).Select(c => c.Header))}.")
			.ToList();
		Summary = BuildSummary();
		OwnerNote = _preview.OwnerDetailsLeftOut
			? "This file was exported without owner details. Its blank owner and mailing cells are left as they are, so no owner is erased; a value typed into one is imported for that row only."
			: null;
	}

	public override SheetSize Size => SheetSize.Large;

	public string FileName { get; }

	public ObservableCollection<RoundTripChangeRowViewModel> Changes { get; } = new();

	public ObservableCollection<string> Problems { get; } = new();

	public bool HasChanges => Changes.Count > 0;

	public bool HasProblems => Problems.Count > 0;

	public IReadOnlyList<string> NotImportedLines { get; }

	public bool HasNotImported => NotImportedLines.Count > 0;

	/// <summary>Said above the list of what is not imported, so the person knows the columns weren't forgotten.</summary>
	public string NotImportedHeading => $"{_preview.NotImported.Count(c => c.NotImportedReason != null):N0} columns are not imported";

	public string OwnerNote { get; }

	public bool HasOwnerNote => OwnerNote != null;

	[ObservableProperty]
	public partial string Summary { get; private set; }

	[ObservableProperty]
	public partial string ResultText { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(ImportCommand), nameof(RevertCommand))]
	public partial bool Imported { get; private set; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(RevertCommand))]
	public partial string LastBatch { get; private set; }

	private string BuildSummary()
	{
		if (_preview.FileProblems.Count > 0)
		{
			return "This file can't be imported.";
		}
		int changed = _preview.Count(RoundTripStatus.Changed);
		string text = changed == 0
			? "Nothing in this file is different from the database."
			: $"{changed:N0} assessment{(changed == 1 ? "" : "s")} will change ({_preview.ChangeCount:N0} value{(_preview.ChangeCount == 1 ? "" : "s")}).";
		text += $" {_preview.Count(RoundTripStatus.Unchanged):N0} have nothing new.";
		int locked = _preview.Count(RoundTripStatus.Locked);
		if (locked > 0)
		{
			text += $" {locked:N0} Final, Letter sent or checked out will be skipped.";
		}
		int notFound = _preview.Count(RoundTripStatus.NotFound);
		if (notFound > 0)
		{
			text += $" {notFound:N0} row{(notFound == 1 ? " has" : "s have")} an assessment ID that isn't in this database.";
		}
		int duplicate = _preview.Count(RoundTripStatus.Duplicate);
		if (duplicate > 0)
		{
			text += $" {duplicate:N0} repeat{(duplicate == 1 ? "s" : "")} an earlier row's ID and will be skipped.";
		}
		if (_preview.ProblemCount > 0)
		{
			text += $" {_preview.ProblemCount:N0} cell{(_preview.ProblemCount == 1 ? "" : "s")} can't be used and will keep {(_preview.ProblemCount == 1 ? "its" : "their")} current value.";
		}
		if (_preview.Rows.Count(r => r.Status == RoundTripStatus.Changed) > 0 && _preview.ChangeCount > MaxRowsShown)
		{
			text += $" The list shows the first {MaxRowsShown:N0} values.";
		}
		return text;
	}

	[RelayCommand(CanExecute = nameof(CanImport))]
	private void Import()
	{
		List<Guid> ids = _preview.Rows.Where(r => r.Status == RoundTripStatus.Changed).Select(r => r.AssessmentID.Value).ToList();
		RoundTripResult result;
		try
		{
			result = _app.Writes.Write(ids, () => ExcelRoundTrip.Import(_app.Store, _preview, _path));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't import the edited export", ex);
			return;
		}
		Imported = true;
		LastBatch = result.BatchId;
		ResultText = $"Changed {result.Changed:N0} assessment{(result.Changed == 1 ? "" : "s")}."
			+ (result.Locked == 0 ? "" : $" {result.Locked:N0} Final, Letter sent or checked out {(result.Locked == 1 ? "was" : "were")} left alone.")
			+ (result.BatchId == null ? "" : " Undo This Import puts them back.");
	}

	private bool CanImport() => !Imported && _preview.CanImport;

	/// <summary>Puts back what Import Changes saved (edit history's Revert for that batch).</summary>
	[RelayCommand(CanExecute = nameof(CanRevert))]
	private void Revert()
	{
		List<Guid> ids = _preview.Rows.Where(r => r.Status == RoundTripStatus.Changed).Select(r => r.AssessmentID.Value).ToList();
		try
		{
			BulkResult r = _app.Writes.Write(ids, () => _app.Store.RevertBatch(LastBatch));
			ResultText = $"Put back {r.Changed:N0} assessment{(r.Changed == 1 ? "" : "s")}."
				+ (r.ChangedSince > 0 ? $" {r.ChangedSince:N0} value{(r.ChangedSince == 1 ? " was" : "s were")} changed again since and left alone." : "")
				+ (r.Locked.Count > 0 ? " Some changes involve locked assessments. Try again after reopening or checking them in." : "");
			if (r.Locked.Count == 0)
			{
				LastBatch = null;
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't put it back", ex);
		}
	}

	private bool CanRevert() => LastBatch != null;
}
