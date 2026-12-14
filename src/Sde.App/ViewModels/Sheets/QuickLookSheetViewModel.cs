using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core.Photos;
using Sde.Reports;

namespace Sde.App.ViewModels.Sheets;

/// <summary>
/// Quick Look: one of the assessment's photos large on a dark stage, with its description and "3 of 12". Left and Right
/// (or the chevrons) step through the photos, Esc or Space closes, and Mark Up opens the markup sheet for the photo. A
/// marked-up photo shows its marks, as its thumbnail does. Each photo is decoded off the UI thread at most
/// <see cref="MaxEdge"/> pixels on its long side, so a large photo doesn't hold the app up; the picture is let go when
/// the next one replaces it and when the sheet closes. With more than one photo a filmstrip of thumbnails sits under the
/// photo (click to pick), and Side by Side shows a second photo next to the first (Command-click a thumbnail, or its
/// Compare With menu item, to choose it).
/// </summary>
public sealed partial class QuickLookSheetViewModel : SheetViewModel
{
	/// <summary>The long edge of the decoded picture: twice the stage's width, so it stays sharp on a Retina screen.</summary>
	public const int MaxEdge = 1600;

	private readonly IReadOnlyList<PhotoViewModel> _photos;
	private readonly Func<PhotoViewModel, Task> _markUp;
	private int _generation;
	private int _compareGeneration;

	/// <param name="markUp">Opens the markup sheet for a photo (the editor's own Mark up).</param>
	public QuickLookSheetViewModel(IReadOnlyList<PhotoViewModel> photos, int index, Func<PhotoViewModel, Task> markUp) : base("Quick Look")
	{
		_photos = photos;
		_markUp = markUp;
		Index = Math.Clamp(index, 0, Math.Max(0, photos.Count - 1));
		Filmstrip = photos.Select((p, i) => new FilmstripItem(p, i + 1, photos.Count)).ToList();
		SyncFilmstrip();
		Closing += _ => Release();
		Loaded = LoadAsync();
	}

	public override SheetSize Size => SheetSize.Large;

	/// <summary>The photo showing, 0-based.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Current), nameof(PositionText), nameof(Caption), nameof(HasCaption), nameof(CaptionText), nameof(FileName), nameof(AccessibleName), nameof(MarkUpText))]
	[NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
	public partial int Index { get; private set; }

	public int Count => _photos.Count;

	/// <summary>One entry per photo for the strip of thumbnails under the picture.</summary>
	public IReadOnlyList<FilmstripItem> Filmstrip { get; }

	/// <summary>The strip is only worth showing when there is more than one photo.</summary>
	public bool HasFilmstrip => Count > 1;

	/// <summary>The second photo of Side by Side, 0-based, or -1 when the view is single.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsComparing), nameof(CompareText), nameof(CompareName))]
	public partial int CompareIndex { get; private set; } = -1;

	public bool IsComparing => CompareIndex >= 0;

	/// <summary>The label of the toggle.</summary>
	public string CompareText => IsComparing ? "Single Photo" : "Side by Side";

	/// <summary>What VoiceOver reads for the second picture.</summary>
	public string CompareName => IsComparing ? $"Photo {CompareIndex + 1} of {Count}, compared" : "";

	/// <summary>The second picture, or null when the view is single or it is still loading.</summary>
	[ObservableProperty]
	public partial Bitmap CompareImage { get; private set; }

	public PhotoViewModel Current => _photos.Count == 0 ? null : _photos[Index];

	/// <summary>"3 of 12".</summary>
	public string PositionText => $"{Index + 1} of {Count}";

	/// <summary>The photo's description.</summary>
	public string Caption => Current?.Description;

	public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);

	/// <summary>The description under the photo, or "No description".</summary>
	public string CaptionText => HasCaption ? Caption : "No description";

	public string FileName => Current?.FileName ?? "";

	/// <summary>What VoiceOver reads for the picture.</summary>
	public string AccessibleName => $"Photo {PositionText}" + (HasCaption ? ": " + Caption : "");

	public string MarkUpText => Current?.HasMarkup == true ? "Change Marks…" : "Mark Up…";

	/// <summary>The decoded picture (with its marks drawn on), or null while it loads or when it can't be read.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasImage), nameof(IsUnreadable))]
	public partial Bitmap Image { get; private set; }

	public bool HasImage => Image != null;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsUnreadable))]
	public partial bool IsLoading { get; private set; }

	/// <summary>The photo couldn't be decoded (not a picture this Mac reads); its file name is shown instead.</summary>
	public bool IsUnreadable => !IsLoading && Image == null;

	/// <summary>True when the marked-up picture was drawn (for the tests: the marks are on what is shown).</summary>
	public bool ShowsMarkup { get; private set; }

	/// <summary>Completes when the photo showing has been decoded (or found unreadable).</summary>
	public Task Loaded { get; private set; }

	private bool CanGoPrevious => Index > 0;

	private bool CanGoNext => Index < Count - 1;

	[RelayCommand(CanExecute = nameof(CanGoPrevious))]
	private void Previous() => Go(Index - 1);

	[RelayCommand(CanExecute = nameof(CanGoNext))]
	private void Next() => Go(Index + 1);

	private void Go(int index)
	{
		if (index < 0 || index >= Count || index == Index || IsClosed)
		{
			return;
		}
		if (index == CompareIndex)
		{
			// The photo picked is the one beside it: swap them.
			SetCompare(Index);
		}
		Index = index;
		SyncFilmstrip();
		Loaded = LoadAsync();
	}

	/// <summary>A thumbnail in the strip: shows that photo.</summary>
	[RelayCommand]
	private void Pick(FilmstripItem item) => Go(item.Position - 1);

	/// <summary>Side by Side on or off. On, the second photo is the next one (the one before when this is the last).</summary>
	[RelayCommand(CanExecute = nameof(HasFilmstrip))]
	private void ToggleCompare()
	{
		SetCompare(IsComparing ? -1 : (Index + 1 < Count ? Index + 1 : Index - 1));
	}

	/// <summary>Compare With: the thumbnail's photo goes beside the current one.</summary>
	[RelayCommand]
	private void CompareWith(FilmstripItem item)
	{
		if (item.Position - 1 != Index)
		{
			SetCompare(item.Position - 1);
		}
	}

	private void SetCompare(int index)
	{
		CompareIndex = index;
		SyncFilmstrip();
		int generation = ++_compareGeneration;
		Bitmap old = CompareImage;
		CompareImage = null;
		old?.Dispose();
		CompareLoaded = LoadCompareAsync(index, generation);
	}

	/// <summary>Completes when the second photo has been decoded (or at once when the view is single).</summary>
	public Task CompareLoaded { get; private set; } = Task.CompletedTask;

	private async Task LoadCompareAsync(int index, int generation)
	{
		if (index < 0)
		{
			return;
		}
		PhotoViewModel photo = _photos[index];
		string path = photo.Path;
		PhotoMarkup markup = photo.HasMarkup ? photo.Markup : null;
		Bitmap decoded = await Task.Run(() => Decode(path, markup));
		if (generation != _compareGeneration || IsClosed)
		{
			decoded?.Dispose();
			return;
		}
		CompareImage = decoded;
	}

	private void SyncFilmstrip()
	{
		foreach (FilmstripItem item in Filmstrip)
		{
			item.IsCurrent = item.Position - 1 == Index;
			item.IsCompare = item.Position - 1 == CompareIndex;
		}
	}

	/// <summary>Mark Up…: the markup sheet over this one; the picture is drawn again with the new marks when it closes.</summary>
	[RelayCommand]
	private async Task MarkUp()
	{
		if (Current == null || _markUp == null)
		{
			return;
		}
		await _markUp(Current);
		if (!IsClosed)
		{
			OnPropertyChanged(nameof(MarkUpText));
			Loaded = LoadAsync();
		}
	}

	private async Task LoadAsync()
	{
		PhotoViewModel photo = Current;
		int generation = ++_generation;
		if (photo == null)
		{
			return;
		}
		IsLoading = true;
		string path = photo.Path;
		PhotoMarkup markup = photo.HasMarkup ? photo.Markup : null;
		Bitmap decoded = await Task.Run(() => Decode(path, markup));
		if (generation != _generation || IsClosed)
		{
			// Another photo was asked for meanwhile, or the sheet closed: this one isn't wanted.
			decoded?.Dispose();
			return;
		}
		Bitmap old = Image;
		Image = decoded;
		ShowsMarkup = decoded != null && markup != null;
		IsLoading = false;
		old?.Dispose();
	}

	/// <summary>Reads the photo upright and at most <see cref="MaxEdge"/> pixels long, with its marks drawn on; null when it can't be read.</summary>
	private static Bitmap Decode(string path, PhotoMarkup markup)
	{
		try
		{
			if (!File.Exists(path) || PhotoMarkupRenderer.Render(path, markup, MaxEdge) is not (byte[] jpeg, _, _))
			{
				return null;
			}
			return new Bitmap(new MemoryStream(jpeg));
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			AppLog.Write("Quick Look couldn't read a photo", ex);
			return null;
		}
	}

	private void Release()
	{
		_generation++;
		_compareGeneration++;
		CompareImage?.Dispose();
		CompareImage = null;
		Bitmap old = Image;
		Image = null;
		old?.Dispose();
	}
}

/// <summary>One thumbnail of the filmstrip: its photo, where it is in the list and whether it is the one showing.</summary>
public sealed partial class FilmstripItem : ObservableObject
{
	public FilmstripItem(PhotoViewModel photo, int position, int count)
	{
		Photo = photo;
		Position = position;
		Name = $"Photo {position} of {count}: " + (string.IsNullOrWhiteSpace(photo.Description) ? photo.FileName : photo.Description);
	}

	public PhotoViewModel Photo { get; }

	/// <summary>1-based.</summary>
	public int Position { get; }

	/// <summary>What VoiceOver reads: "Photo 2 of 7: Front wall".</summary>
	public string Name { get; }

	[ObservableProperty]
	public partial bool IsCurrent { get; set; }

	[ObservableProperty]
	public partial bool IsCompare { get; set; }
}
