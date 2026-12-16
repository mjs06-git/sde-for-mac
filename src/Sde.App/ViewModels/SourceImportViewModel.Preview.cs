using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;
using Sde.Interop;

namespace Sde.App.ViewModels;

/// <summary>The preview of what each record will do, and running the import.</summary>
public sealed partial class SourceImportViewModel
{
	// ───────────── Preview ─────────────

	public ObservableCollection<SourcePreviewRowViewModel> PreviewRows { get; } = new();

	[ObservableProperty]
	public partial string PreviewSummary { get; set; }

	[ObservableProperty]
	public partial string MappingProblems { get; set; }

	/// <summary>Notes from combining checklist rows (e.g. an item answered twice) and about fields the mode doesn't use.</summary>
	[ObservableProperty]
	public partial string ShapeNotes { get; set; }

	[ObservableProperty]
	public partial bool IsBusy { get; set; }

	[ObservableProperty]
	public partial bool CanImport { get; set; }

	[ObservableProperty]
	public partial string ImportText { get; set; } = "Import";

	/// <summary>Lets a test hold a completed background read before it reaches the UI.</summary>
	internal Action AfterPreview { get; set; }

	private void CancelPreview()
	{
		_previewTimer.Stop();
		_previewCancel?.Cancel();
		_previewCancel = null;
		_preview = null;
		CanImport = false;
	}

	private void SchedulePreview()
	{
		if (_suspend || _shaped == null)
		{
			return;
		}
		CancelPreview();
		IsBusy = true;
		_previewTimer.Start();
	}

	/// <summary>Works out every record with the current settings (in the background) and shows the result.</summary>
	public Task RefreshPreviewAsync() => ReadPreviewAsync(_app.Store);

	private async Task<SourcePreview> ReadPreviewAsync(SdeStore store)
	{
		CancelPreview();
		if (_shaped == null)
		{
			return null;
		}
		CancellationTokenSource cancel = _previewCancel = new CancellationTokenSource();
		SourceProfile profile = _profile.Clone();
		SourceShaped shaped = _shaped;
		IsBusy = true;
		SourcePreview preview;
		MethodsSettings methods;
		try
		{
			(preview, methods) = await Task.Run(() =>
			{
				SourcePreview result = SourceImport.Preview(shaped, profile, store, cancel.Token);
				MethodsSettings settings = store.GetMethods();
				AfterPreview?.Invoke();
				return (result, settings);
			}, cancel.Token);
		}
		catch (OperationCanceledException) when (cancel.IsCancellationRequested)
		{
			return null;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			if (cancel == _previewCancel && ReferenceEquals(store, _app.Store))
			{
				AppLog.Write("Couldn't work out the import preview", ex);
				IsBusy = false;
				MappingProblems = "Couldn't work out the import: " + ex.Message;
			}
			return null;
		}
		if (cancel != _previewCancel || !ReferenceEquals(store, _app.Store))
		{
			return null;
		}
		IsBusy = false;
		ShowPreview(preview, methods, store.Reference);
		return preview;
	}

	private void ShowPreview(SourcePreview preview, MethodsSettings methods, ReferenceData reference)
	{
		_preview = preview;
		PreviewRows.Clear();
		foreach (ImportRow r in preview.Rows.Take(MaxPreviewRows))
		{
			SourcePreviewRowViewModel vm = new SourcePreviewRowViewModel(r, reference, methods);
			vm.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(SourcePreviewRowViewModel.Include))
				{
					UpdateImportText();
				}
			};
			PreviewRows.Add(vm);
		}
		List<string> problems = preview.MappingProblems.ToList();
		MappingProblems = problems.Count > 0 ? string.Join("\n", problems) : null;
		List<string> notes = preview.Notes.Concat(preview.Shaped.Warnings.Take(10)).ToList();
		if (preview.Shaped.Warnings.Count > 10)
		{
			notes.Add($"…and {preview.Shaped.Warnings.Count - 10} more");
		}
		ShapeNotes = notes.Count > 0 ? string.Join("\n", notes) : null;
		BuildingValueQuestion = preview.NeedsBuildingValueConfirmation
			? $"Is {preview.BuildingValueSource} the value of the building only, without the land?"
			: null;
		List<string> parts = new();
		void Part(ImportRowStatus s, string one, string many)
		{
			int n = preview.Count(s);
			if (n > 0)
			{
				parts.Add(n == 1 ? "1 " + one : $"{n} {many}");
			}
		}
		Part(ImportRowStatus.NewStructure, "new structure", "new structures");
		Part(ImportRowStatus.NewInspection, "new inspection of a known structure", "new inspections of known structures");
		if (IsStructuresMode)
		{
			Part(ImportRowStatus.Attach, "linked to an existing structure", "linked to existing structures");
		}
		else
		{
			Part(ImportRowStatus.Attach, "added to an existing structure", "added to existing structures");
		}
		int locked = preview.LockedCount;
		int updates = preview.Count(ImportRowStatus.Update) - locked;
		if (updates > 0)
		{
			parts.Add(updates == 1 ? "1 update" : $"{updates} updates");
		}
		if (locked > 0)
		{
			parts.Add(locked == 1 ? "1 Final, won't change" : $"{locked} Final, won't change");
		}
		Part(ImportRowStatus.Unchanged, "unchanged", "unchanged");
		Part(ImportRowStatus.Ambiguous, "ambiguous match", "ambiguous matches");
		Part(ImportRowStatus.Problem, "can't be imported", "can't be imported");
		PreviewSummary = (parts.Count == 0 ? (IsStructuresMode ? "No structures" : "No inspections") : string.Join(" · ", parts))
			+ (preview.Rows.Count > MaxPreviewRows ? $" · showing the first {MaxPreviewRows}" : "");
		ShowGroups(preview);
		ShowValues(preview);
		UpdateImportText();
	}

	private void UpdateImportText()
	{
		if (_preview == null || _preview.MappingProblems.Count > 0)
		{
			CanImport = false;
			ImportText = "Import";
			return;
		}
		int shown = PreviewRows.Count(r => r.Include && r.CanInclude);
		int beyond = _preview.Rows.Skip(MaxPreviewRows).Count(r => r.Selected && r.CanImport && r.Status != ImportRowStatus.Unchanged);
		int n = shown + beyond;
		CanImport = n > 0;
		ImportText = n == 0 ? "Nothing to import" : $"Import {n} {Plural(n, RecordWord)}";
	}

	/// <summary>Set when the building value needs the person's word that it excludes the land (see <see cref="ConfirmBuildingValue"/>).</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NeedsBuildingValueConfirmation))]
	public partial string BuildingValueQuestion { get; set; }

	public bool NeedsBuildingValueConfirmation => BuildingValueQuestion != null;

	/// <summary>
	/// Flag 4: asks whether the value used as the building value (Adj. Tax Assessed Value) is the building only. FEMA's
	/// market value never includes the land, and an assessor's total value would make every percentage too low.
	/// </summary>
	[RelayCommand]
	private async Task ConfirmBuildingValue()
	{
		if (_preview is not { NeedsBuildingValueConfirmation: true } preview)
		{
			return;
		}
		bool yes = await _app.Dialogs.ConfirmAsync("Is this the building value only?",
			$"SDE will use {preview.BuildingValueSource} as the value of the building (Adj. Tax Assessed Value). FEMA counts the "
			+ "building only, never the land, so a total of land and building would make every percent damaged too low. "
			+ "Choose “Building only” only if it is the building (improvement) value.", "Building only");
		if (!yes || preview != _preview)
		{
			return;
		}
		_profile.ValueIsBuildingOnly = true;
		await RefreshPreviewAsync();
	}

	[RelayCommand]
	private async Task Import()
	{
		SdeStore store = _app.Store;
		if (_preview == null && await ReadPreviewAsync(store) == null)
		{
			return;
		}
		if (_preview is { NeedsBuildingValueConfirmation: true })
		{
			await ConfirmBuildingValue();
		}
		if (_preview == null || !CanImport || !ReferenceEquals(store, _app.Store))
		{
			return;
		}
		// Keyed by the row in the file and the building: the buildings of a split row share the row number.
		Dictionary<(int Row, int Building), bool> include = new();
		foreach (SourcePreviewRowViewModel r in PreviewRows)
		{
			include[RowKey(r.Row)] = r.Include && r.CanInclude;
		}
		int created = _preview.Rows.Count(r => r.Selected && r.CanImport && include.GetValueOrDefault(RowKey(r), true) && r.Status is not (ImportRowStatus.Update or ImportRowStatus.Unchanged));
		int updated = _preview.Rows.Count(r => r.Selected && r.CanImport && include.GetValueOrDefault(RowKey(r), true) && r.Status == ImportRowStatus.Update);
		string what = IsStructuresMode ? "structure" : "assessment";
		string message = string.Join(" and ", new[]
		{
			created > 0 ? $"{created} {Plural(created, IsStructuresMode ? "structure" : "new assessment")} will be {(IsStructuresMode ? "created or linked" : "created")}" : null,
			updated > 0 ? $"{updated} {Plural(updated, what)} will be updated with what changed in {_profile.EffectiveSourceName}" : null,
		}.Where(x => x != null)) + ".";
		SourcePreview proposed = _preview;
		if (!await _app.Dialogs.ConfirmAsync(IsStructuresMode ? "Import structures?" : "Import inspections?", message, "Import")
			|| proposed != _preview || !ReferenceEquals(store, _app.Store))
		{
			return;
		}
		string source = FilePath;
		JobOutcome<SourceImportResult> outcome = await _app.Writes.WriteAsync(null, async () =>
		{
			// The editor has just been saved: work the preview out again so nothing it saved is overwritten.
			SourcePreview preview = await ReadPreviewAsync(store);
			if (preview == null || preview != _preview || !ReferenceEquals(store, _app.Store) || preview.MappingProblems.Count > 0)
			{
				return new JobOutcome<SourceImportResult>(JobOutcomeKind.Stopped, null, null);
			}
			foreach (SourcePreviewRowViewModel r in PreviewRows)
			{
				r.Row.Selected = include.GetValueOrDefault(RowKey(r.Row), r.Include) && r.CanInclude;
			}
			return await _app.Jobs.RunAsync($"Importing {Path.GetFileName(source)}",
				(_, _) => SourceImport.Import(store, preview, source), "Couldn't import (nothing was changed)", canStop: false);
		});
		if (!outcome.Completed || !ReferenceEquals(store, _app.Store))
		{
			return;
		}
		SourceImportResult result = outcome.Value;
		SaveCurrentProfile();
		LastImportIds = IsStructuresMode ? result.StructureIds : result.AssessmentIds;
		LastResult = string.Join(" · ", new[]
		{
			result.Created > 0 ? $"{result.Created} created" : null,
			result.Linked > 0 ? $"{result.Linked} linked" : null,
			result.Updated > 0 ? $"{result.Updated} updated" : null,
			result.Unchanged > 0 ? $"{result.Unchanged} unchanged" : null,
			result.Locked > 0 ? $"{result.Locked} Final, not changed" : null,
		}.Where(x => x != null)) + $" from {FileName}.";
		_main.RefreshStatus();
		_app.Dialogs.Notify("Import complete", LastResult);
		await RefreshPreviewAsync();
	}
}
