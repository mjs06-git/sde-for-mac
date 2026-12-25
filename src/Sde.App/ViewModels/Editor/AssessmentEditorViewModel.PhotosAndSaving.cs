using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Calculation.Models;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Calculation;
using Sde.Core.Photos;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels.Editor;

/// <summary>The editor's square footage shapes, photos, and saving, switching and deleting.</summary>
public sealed partial class AssessmentEditorViewModel
{
	// ───────────── Square footage ─────────────

	[RelayCommand]
	private void AddShape(string type)
	{
		ShapeRecord s = new ShapeRecord { PropertyID = Property.PropertyID, ShapeType = type, StoriesA = type == "c" ? null : 1, StoriesB = type is "l" or "t" or "u" ? 1 : null, StoriesC = type == "u" ? 1 : null };
		Shapes.Add(new ShapeViewModel(s, ShapesEdited, RemoveShape));
		ShapesEdited();
	}

	private void RemoveShape(ShapeViewModel shape)
	{
		Shapes.Remove(shape);
		ShapesEdited();
	}

	// ───────────── Photos ─────────────

	/// <summary>Releases thumbnails after their cards have left the view. A reorder keeps the same cards.</summary>
	private sealed class EditorPhotos : ObservableCollection<PhotoViewModel>
	{
		protected override void RemoveItem(int index)
		{
			PhotoViewModel removed = this[index];
			base.RemoveItem(index);
			removed.Dispose();
		}

		protected override void SetItem(int index, PhotoViewModel item)
		{
			PhotoViewModel previous = this[index];
			base.SetItem(index, item);
			if (!ReferenceEquals(previous, item))
			{
				previous.Dispose();
			}
		}

		protected override void ClearItems()
		{
			PhotoViewModel[] removed = this.ToArray();
			base.ClearItems();
			foreach (PhotoViewModel photo in removed)
			{
				photo.Dispose();
			}
		}
	}

	private void LoadPhotos()
	{
		Photos.Clear();
		Dictionary<string, string> markups = _app.Store.GetPhotoMarkups(Assessment.AssessmentID);
		// The report order: the starred photo first, then the others in their stored order (see MovePhoto).
		foreach (AttachmentRecord a in File.Attachments.Where(a => a.Active).OrderByDescending(a => a.DefaultImage))
		{
			Photos.Add(NewPhotoVm(a, PhotoMarkup.Parse(markups.GetValueOrDefault(Path.GetFileName(a.FileName ?? "")))));
		}
		RefreshPhotoPositions();
	}

	private PhotoViewModel NewPhotoVm(AttachmentRecord a, PhotoMarkup markup = null) =>
		new(a, _app.Store.PhotoPath(a), Edited, MakeDefaultPhoto, RemovePhoto, OpenPhoto, markup) { Mover = MovePhoto, MarkUpAction = MarkUpPhotoAsync };

	/// <summary>
	/// A photo's Mark up…: the markup sheet for it (a new photo is saved with the assessment first, so its marks have a
	/// photo to belong to). A locked assessment's marks can be looked at but not changed.
	/// </summary>
	private async Task MarkUpPhotoAsync(PhotoViewModel photo)
	{
		if (IsDraft)
		{
			_dirty = true;
		}
		Save();
		if (IsDraft || SaveState != "Saved")
		{
			return;
		}
		if (await _app.Sheets.ShowAsync(new PhotoMarkupSheetViewModel(_app, photo.Path, IsLocked)) is PhotoMarkup saved)
		{
			photo.SetMarkup(saved);
		}
	}

	public static readonly string[] PhotoPatterns = { "*.jpg", "*.jpeg", "*.png", "*.heic", "*.gif", "*.bmp", "*.tif", "*.tiff" };

	/// <summary>
	/// A photo's Open in Preview. The stored name can come from an import or work package, so only a picture is handed
	/// to the Mac, never a script or app.
	/// </summary>
	private void OpenPhoto(PhotoViewModel p)
	{
		if (!PhotoPatterns.Contains("*" + Path.GetExtension(p.Path).ToLowerInvariant()) || !System.IO.File.Exists(p.Path))
		{
			_app.Dialogs.Notify("Couldn't open the photo", "This photo's file is missing or isn't a picture.", isError: true);
			return;
		}
		_app.Dialogs.Open(p.Path);
	}

	[RelayCommand]
	private async Task ChoosePhotos()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Add photos", true, "Images", PhotoPatterns);
		await AddPhotosAsync(files);
	}

	[ObservableProperty]
	public partial bool IsAddingPhotos { get; private set; }

	/// <summary>
	/// Copies photos into the database's attachments folder and attaches them (also used by drag and drop). Converting
	/// and copying happen off the UI thread, so a batch of large phone photos doesn't freeze the window.
	/// </summary>
		public async Task AddPhotosAsync(IEnumerable<string> paths)
	{
		if (!IsCurrent || !ReferenceEquals(_store, _app.Store) || IsLocked)
		{
			return;
		}
		List<string> selected = paths.Where(System.IO.File.Exists).ToList();
		if (selected.Count == 0)
		{
			return;
		}
		Guid assessmentId = Assessment.AssessmentID;
		await _app.Jobs.RunWithUiAsync("Adding photos", async (_, _) =>
		{
			IsAddingPhotos = true;
			try
			{
				List<(AttachedPhoto Photo, string Error)> copied = await Task.Run(() =>
					selected.AsParallel().AsOrdered().WithDegreeOfParallelism(PhotoConversion.AtOnce).Select(path => ImportPhoto(assessmentId, path)).ToList());
				foreach (string error in copied.Where(x => x.Error != null).Select(x => x.Error))
				{
					_app.Dialogs.Notify("Photo not added", error, isError: true);
				}
				List<AttachedPhoto> photos = copied.Where(x => x.Photo != null).Select(x => x.Photo).ToList();
				if (photos.Count > 0)
				{
					AttachImportedPhotos(assessmentId, photos);
				}
				return true;
			}
			finally
			{
				IsAddingPhotos = false;
			}
		}, "Couldn't add the photos", canStop: false);
	}

	private (AttachedPhoto Photo, string Error) ImportPhoto(Guid assessmentId, string path)
	{
		string stored = path;
		try
		{
			Sde.Interop.Photos.PhotoInfo details = ReadDetails(path);
			stored = PhotoConversion.Compatible(path, Path.Combine(Path.GetTempPath(), "sde-photos"));
			AttachmentRecord attachment = _store.ImportPhoto(assessmentId, stored, Path.GetFileNameWithoutExtension(path));
			return (new AttachedPhoto(assessmentId, attachment, new PhotoInfoRecord
			{
				FileName = attachment.FileName,
				AssessmentID = assessmentId,
				TakenOn = details.TakenOn,
				Latitude = details.Latitude,
				Longitude = details.Longitude,
				OriginalName = Path.GetFileName(path),
			}), null);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
		{
			return (null, ex.Message);
		}
		finally
		{
			if (stored != path)
			{
				DeletePhotoCopy(stored);
			}
		}
	}

	private void AttachImportedPhotos(Guid assessmentId, List<AttachedPhoto> photos)
	{
		if (IsCurrent && !IsLocked)
		{
			foreach (AttachedPhoto p in photos)
			{
				AttachmentRecord a = p.Attachment;
				a.DefaultImage = !File.Attachments.Any(x => x.Active);
				File.Attachments.Add(a);
				Photos.Add(NewPhotoVm(a));
			}
			RefreshPhotoPositions();
			Edited();
			AfterPhotosAdded(photos);
			return;
		}
		// A save from another program may have replaced the editor during the copy. Attach to its latest version.
		BulkResult result = null;
		try
		{
			_app.Writes.Write(new[] { assessmentId }, () => result = _store.AttachPhotos(photos, SaveContext.App));
		}
		finally
		{
			if (result?.Changed is not > 0)
			{
				foreach (AttachedPhoto p in photos)
				{
					DeletePhotoCopy(_store.PhotoPath(p.Attachment));
				}
			}
		}
	}

	private static void DeletePhotoCopy(string path)
	{
		try
		{
			System.IO.File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			AppLog.Write("Couldn't remove an unused photo copy", ex);
		}
	}

	private void MakeDefaultPhoto(PhotoViewModel photo)
	{
		foreach (PhotoViewModel p in Photos)
		{
			p.Attachment.DefaultImage = ReferenceEquals(p, photo);
			p.RefreshDefault();
		}
		MoveReportPhotoFirst(photo);
		Edited();
	}

	/// <summary>Moves a photo to Recently deleted: it stays on the assessment, inactive, until restored or emptied.</summary>
	private void RemovePhoto(PhotoViewModel photo)
	{
		photo.Attachment.Active = false;
		Photos.Remove(photo);
		RefreshPhotoPositions();
		if (photo.IsDefault)
		{
			photo.Attachment.DefaultImage = false;
			if (Photos.FirstOrDefault() is PhotoViewModel first)
			{
				first.Attachment.DefaultImage = true;
				first.RefreshDefault();
			}
		}
		Edited();
	}

	// ───────────── Saving, switching, deleting ─────────────

	/// <summary>
	/// Saves immediately (also called when leaving the editor) when there is something to save: a draft nobody has
	/// edited, or an assessment only looked at, isn't saved. When someone else saved the assessment since this copy was
	/// loaded, the save is refused and this editor's changes are put onto their copy instead.
	/// </summary>
	[RelayCommand]
	public void Save() => TrySave();

	internal bool TrySave(bool preserveConflicts = false)
	{
		_saveTimer.Stop();
		if (!ReferenceEquals(_store, _app.Store))
		{
			return false;
		}
		if (preserveConflicts && Conflict != null)
		{
			_app.Dialogs.Notify("Resolve the Assessment Edits", "Choose which values to keep, then switch databases again.");
			return false;
		}
		if (!IsDirty)
		{
			if (!IsDraft)
			{
				SaveState = "Saved";
				_inBurst = false;
			}
			return true;
		}
		try
		{
			// The assessment and the square-footage shapes in one transaction (a new structure gets its ID first).
			Stamp = _store.SaveAssessment(File, SaveContext.App.Expecting(Stamp), _shapesChanged ? Shapes.Select(s => s.Shape).ToList() : null);
			_shapesChanged = false;
			SaveState = "Saved";
			_saveErrorShown = false;
			_inBurst = false;
			_lastSaved = Snapshot();
			if (IsDraft)
			{
				IsDraft = false;
				JoinChosenEvent();
				LoadOtherAssessments();
				OnPropertyChanged(nameof(HasOtherAssessments));
				OnPropertyChanged(nameof(CanCompareAssessments));
				OnPropertyChanged(nameof(CompareAssessmentsTip));
				_app.RaiseDataChanged();
			}
			_app.RaiseEditorSaved(Property.PropertyID);
			// The damage date may now fall in an event.
			RefreshEvent();
			return true;
		}
		catch (ConcurrencyException)
		{
			return ResolveConflict(preserveConflicts);
		}
		catch (AssessmentLockedException ex)
		{
			SaveState = "Not saved: Final";
			if (!_saveErrorShown)
			{
				_saveErrorShown = true;
				_app.Dialogs.Notify("Not saved", ex.Message, isError: true);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			SaveState = "Not saved";
			// Autosave runs after every pause in typing; say so once, not after every keystroke.
			if (!_saveErrorShown)
			{
				_saveErrorShown = true;
				_app.Errors.Show("Couldn't save this assessment", ex);
			}
			else
			{
				AppLog.Write("Save failed again", ex);
			}
		}
		return false;
	}

	/// <summary>
	/// Someone else saved this assessment (or its structure) since this copy was loaded. Their copy is loaded, this
	/// editor's own changes (since its last save) are put onto it, and the result is saved and shown. Values both sides
	/// changed keep theirs, and a banner offers "Keep mine". Undo steps are dropped: they hold whole copies from before
	/// the other change.
	/// </summary>
	private bool ResolveConflict(bool preserveConflicts)
	{
		Guid id = Assessment.AssessmentID;
		AssessmentFile baseline = UndoService.Read(_lastSaved);
		string mine = UndoService.Snapshot(File);
		List<ShapeRecord> shapes = _shapesChanged ? Shapes.Select(s => s.Shape).ToList() : null;
		for (int attempt = 0; attempt < 3; attempt++)
		{
			(AssessmentFile theirs, VersionStamp stamp) = _store.LoadAssessmentWithStamp(id);
			if (theirs == null || !theirs.Assessment.Active || !theirs.Property.Active)
			{
				SaveState = "Not saved";
				_app.Dialogs.Notify("Not saved", "This assessment was deleted somewhere else while it was open, so your changes couldn't be saved.", isError: true);
				if (!preserveConflicts)
				{
					_main.ReplaceEditor(null, null);
				}
				return false;
			}
			MergeResult merged = AssessmentMerge.Merge(baseline, UndoService.Read(mine), theirs, Reference, _calculator);
			if (preserveConflicts && merged.Conflicts.Count > 0)
			{
				SaveState = "Not saved";
				_app.Dialogs.Notify("Resolve the Assessment Edits", "Save this assessment and choose which values to keep, then switch databases again.");
				return false;
			}
			try
			{
				VersionStamp saved = _store.SaveAssessment(merged.Merged, SaveContext.App.Expecting(stamp), shapes);
				_app.Undo.Forget(id);
				EditConflict conflict = merged.Conflicts.Count == 0 ? null : new EditConflict(merged.Conflicts, mine);
				_main.ReplaceEditor(merged.Merged, saved, conflict);
				_app.RaiseDataChanged();
				return true;
			}
			catch (ConcurrencyException)
			{
				// Saved again in the meantime: merge onto that.
			}
			catch (AssessmentLockedException ex)
			{
				_app.Undo.Forget(id);
				_app.Dialogs.Notify("Not saved", "Someone else made this assessment " + Sde.Data.AssessmentStatuses.Label(ex.Status) + " while it was open, so your changes couldn't be saved.", isError: true);
				if (!preserveConflicts)
				{
					_main.ReplaceEditor(theirs, stamp);
				}
				return false;
			}
		}
		SaveState = "Not saved";
		_app.Dialogs.Notify("Not saved", "This assessment keeps changing somewhere else. Your changes weren't saved; try again in a moment.", isError: true);
		return false;
	}

	/// <summary>The banner's "Use theirs": their values stay.</summary>
	[RelayCommand]
	private void UseTheirs() => Conflict = null;

	/// <summary>The banner's "Keep mine": puts this editor's values back for the fields both sides changed, and saves.</summary>
	[RelayCommand]
	private void KeepMine()
	{
		EditConflict conflict = Conflict;
		Save();
		if (conflict == null || !IsCurrent)
		{
			return;
		}
		Guid id = Assessment.AssessmentID;
		AssessmentFile next = UndoService.Read(UndoService.Snapshot(File));
		AssessmentMerge.ApplyValues(next, UndoService.Read(conflict.MineSnapshot), conflict.Changes.Select(c => c.Key).ToList(), Reference, _calculator);
		try
		{
			VersionStamp saved = _app.Store.SaveAssessment(next, SaveContext.App.Expecting(Stamp));
			_app.Undo.Push(id, _lastSaved);
			_main.ReplaceEditor(next, saved);
			_app.RaiseDataChanged();
		}
		catch (ConcurrencyException)
		{
			_app.Dialogs.Notify("Not saved", "Someone else changed this assessment again. It now shows their change; make yours again if it's still needed.");
			_main.RefreshEditor();
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't save this assessment", ex);
		}
	}

	private void LoadOtherAssessments()
	{
		OtherAssessments.Clear();
		foreach (AssessmentRecord a in _app.Store.GetAssessmentsForProperty(Property.PropertyID))
		{
			string label = (a.DateofInspection?.ToString("MMM d, yyyy") ?? "No date") + (a.PercentDamage is decimal p ? $" · {p:0.0}%" : "");
			OtherAssessments.Add(new AssessmentChoice(a.AssessmentID, label, SwitchToCommand));
		}
	}

	public bool HasOtherAssessments => OtherAssessments.Count > 1;

	[RelayCommand]
	private void SwitchTo(AssessmentChoice choice)
	{
		if (choice.Id != Assessment.AssessmentID)
		{
			Save();
			_main.OpenAssessment(choice.Id);
		}
	}

	[RelayCommand]
	private void NewAssessmentForStructure()
	{
		Save();
		if (IsDraft)
		{
			return;     // this one hasn't been started yet
		}
		_main.OpenDraftForStructure(Property.PropertyID);
	}

	[RelayCommand]
	private void DeleteAssessment()
	{
		if (IsDraft)
		{
			_saveTimer.Stop();
			_dirty = false;
			_main.ShowStructures(saveEditor: false);
			return;
		}
		int count = OtherAssessments.Count;
		Save();
		_saveTimer.Stop();
		try
		{
			if (count > 1)
			{
				_app.Store.TrashAssessment(Assessment.AssessmentID);
			}
			else
			{
				_app.Store.TrashProperty(Property.PropertyID);
			}
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't delete", ex);
			return;
		}
		string what = count > 1 ? "This assessment" : "This structure";
		_app.Dialogs.Notify("Moved to Recently Deleted", $"{what} can be restored from Recently Deleted for {_app.Store.GetTrashKeepDays()} days.");
		_app.RaiseDataChanged();
		_main.ShowStructures(saveEditor: false);
	}

	[RelayCommand]
	private void Close() => _main.ShowStructures();
}
