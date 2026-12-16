using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.ViewModels;

/// <summary>One building element's damage in the structure window: "Roof" and "35%".</summary>
public sealed record StructureElementLine(string Name, string PercentText);

/// <summary>
/// A structure in a window of its own, read only: its address, its current result, its key costs, the damage entered for
/// each building element and its photos, for reading beside the main window. It holds no assessment editor (so it takes
/// no part in check-out, saving or the write coordinator) and reads the structure again whenever the editor saves,
/// something else changes or another program saves. Errors go through <see cref="AppServices.Errors"/>, so they show
/// in the main window.
/// </summary>
public sealed partial class StructureWindowViewModel : ViewModelBase, IDisposable
{
	private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

	private readonly AppServices _app;
	private string _photoKey = "";
	private bool _disposed;

	public StructureWindowViewModel(AppServices app, Guid propertyId)
	{
		_app = app;
		PropertyId = propertyId;
		_app.DataChanged += Reload;
		_app.Changes.Changed += OnExternalChanges;
		_app.EditorSaved += OnEditorSaved;
	}

	public Guid PropertyId { get; }

	/// <summary>The structure's address: the window's title.</summary>
	[ObservableProperty]
	public partial string Address { get; private set; } = "";

	[ObservableProperty]
	public partial string CityStateZip { get; private set; } = "";

	[ObservableProperty]
	public partial string Owner { get; private set; } = "";

	[ObservableProperty]
	public partial string Parcel { get; private set; } = "";

	[ObservableProperty]
	public partial string Community { get; private set; } = "";

	/// <summary>The structure was deleted (or moved to Recently deleted) while the window was open.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ShowsContent))]
	public partial bool IsGone { get; private set; }

	public bool ShowsContent => !IsGone;

	public string GoneText { get; } = "This structure was deleted or moved to Recently Deleted. Close this window.";

	[ObservableProperty]
	public partial bool HasAssessment { get; private set; }

	[ObservableProperty]
	public partial string PercentText { get; private set; } = "";

	[ObservableProperty]
	public partial bool HasPercent { get; private set; }

	[ObservableProperty]
	public partial string Verdict { get; private set; } = "";

	[ObservableProperty]
	public partial bool IsSubstantial { get; private set; }

	[ObservableProperty]
	public partial string LineText { get; private set; } = "";

	[ObservableProperty]
	public partial double PercentValue { get; private set; }

	[ObservableProperty]
	public partial double Threshold { get; private set; } = (double)Determinations.DefaultSubstantialPercent;

	/// <summary>"Inspected Sep 21, 2026 · September flood · Final", under the gauge.</summary>
	[ObservableProperty]
	public partial string LatestText { get; private set; } = "";

	[ObservableProperty]
	public partial decimal? ReplacementCost { get; private set; }

	[ObservableProperty]
	public partial decimal? ActualCashValue { get; private set; }

	[ObservableProperty]
	public partial decimal? Damages { get; private set; }

	/// <summary>The elements with damage entered, as the latest assessment has them.</summary>
	public ObservableCollection<StructureElementLine> Elements { get; } = new();

	public bool HasElements => Elements.Count > 0;

	/// <summary>The latest assessment's photos, in report order. Their previews load off the UI thread.</summary>
	public ObservableCollection<PhotoViewModel> Photos { get; } = new();

	public bool HasPhotos => Photos.Count > 0;

	/// <summary>Reads the structure. False (and the window says so) when it is gone.</summary>
	public bool Load()
	{
		try
		{
			CaseFile file = _app.Store.GetCaseFile(PropertyId);
			IsGone = false;
			Address = file.Address;
			CityStateZip = file.CityStateZip ?? "";
			Owner = string.IsNullOrWhiteSpace(file.Owner) ? "Not recorded" : file.Owner;
			Parcel = string.IsNullOrWhiteSpace(file.ParcelNumber) ? "Not recorded" : file.ParcelNumber;
			string community = string.Join(" ", new[] { file.CommunityId, file.CommunityName }.Where(x => !string.IsNullOrWhiteSpace(x)));
			Community = community.Length > 0 ? community : "Not recorded";
			Apply(file.Latest);
			return true;
		}
		catch (ArgumentException)
		{
			IsGone = true;
			return false;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show("Couldn't read the structure", ex);
			return false;
		}
	}

	private void Apply(CaseFileAssessment latest)
	{
		MethodsSettings methods = _app.Store.GetMethods();
		AssessmentRecord a = latest?.Assessment;
		HasAssessment = a != null;
		ResultState state = CaseFileViewModel.StateOf(a, methods.SubstantialPercent, methods.ClosePercent);
		Threshold = (double)methods.SubstantialPercent;
		HasPercent = a != null && state is not (ResultState.Incomplete or ResultState.Undetermined);
		PercentValue = HasPercent ? (double)Math.Clamp(a.PercentDamage ?? 0m, 0m, 100m) : 0;
		PercentText = HasPercent ? a.PercentDamage?.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "";
		Verdict = a == null ? "No assessment" : ResultLine.Verdict(a.DamageMessage, state) ?? "Data Entry Incomplete";
		IsSubstantial = state == ResultState.Substantial;
		LineText = HasPercent ? ResultLine.Describe(PercentValue, Threshold) : "";
		LatestText = latest == null ? "" : string.Join(" · ", new[]
		{
			a.DateofInspection is DateTime d ? "Inspected " + d.ToString("MMM d, yyyy", Us) : "No inspection date",
			latest.Event?.Label,
			AssessmentStatuses.Label(latest.Status.Value),
		}.Where(x => !string.IsNullOrWhiteSpace(x)));
		ReplacementCost = a?.TotalReplacementCost;
		ActualCashValue = a?.ComputedActualCashValue;
		Damages = a?.ComputedDamages;

		AssessmentFile file = a == null ? null : _app.Store.LoadAssessment(a.AssessmentID);
		Elements.Clear();
		foreach (ElementPercentageRecord e in file?.ElementPercentages.Where(e => e.UserDamage > 0) ?? Enumerable.Empty<ElementPercentageRecord>())
		{
			Elements.Add(new StructureElementLine(e.ElementName, e.UserDamage.ToString("0.##", Us) + "%"));
		}
		OnPropertyChanged(nameof(HasElements));
		LoadPhotos(file);
	}

	/// <summary>The photo cards are made again only when the photos, their order or their marks changed, so a refresh doesn't flicker.</summary>
	private void LoadPhotos(AssessmentFile file)
	{
		List<AttachmentRecord> active = file?.Attachments.Where(p => p.Active).OrderByDescending(p => p.DefaultImage).ToList() ?? new();
		Dictionary<string, string> markups = file == null ? new() : _app.Store.GetPhotoMarkups(file.Assessment.AssessmentID);
		string key = string.Join("|", active.Select(p => $"{p.AttachmentID}:{p.FileName}:{p.Description}:{markups.GetValueOrDefault(Path.GetFileName(p.FileName ?? ""))}"));
		if (key == _photoKey)
		{
			return;
		}
		_photoKey = key;
		ReleasePhotos();
		foreach (AttachmentRecord p in active)
		{
			Photos.Add(new PhotoViewModel(p, _app.Store.PhotoPath(p), () => { }, _ => { }, _ => { }, _ => { },
				Sde.Core.Photos.PhotoMarkup.Parse(markups.GetValueOrDefault(Path.GetFileName(p.FileName ?? "")))));
		}
		OnPropertyChanged(nameof(HasPhotos));
	}

	private void ReleasePhotos()
	{
		PhotoViewModel[] oldPhotos = Photos.ToArray();
		Photos.Clear();
		foreach (PhotoViewModel p in oldPhotos)
		{
			p.Dispose();
		}
	}

	private void OnEditorSaved(Guid propertyId)
	{
		if (propertyId == PropertyId)
		{
			Reload();
		}
	}

	private void OnExternalChanges(ExternalChanges changes) => Reload();

	private void Reload()
	{
		if (!_disposed)
		{
			Load();
		}
	}

	/// <summary>Stops listening (the window closed).</summary>
	public void Dispose()
	{
		_disposed = true;
		_app.DataChanged -= Reload;
		_app.Changes.Changed -= OnExternalChanges;
		_app.EditorSaved -= OnEditorSaved;
		ReleasePhotos();
	}
}
