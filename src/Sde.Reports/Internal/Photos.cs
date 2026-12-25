using System.Collections.Concurrent;
using Sde.Core.Assessments;
using Sde.Core.Photos;
using Sde.Core.Records;

namespace Sde.Reports.Internal;

internal enum PhotoStatus
{
	/// <summary>The file exists and is an image (JPEG, PNG, BMP, GIF, WebP); <see cref="Photo.Path"/> holds the prepared JPEG.</summary>
	Ok,
	/// <summary>The assessment has no photo.</summary>
	None,
	/// <summary>An attachment row exists but its file is not in the photos folder.</summary>
	Missing,
	/// <summary>The file exists but cannot be read (TIFF, which SDE accepted, or a damaged file).</summary>
	Unsupported,
}

/// <summary>One photo slot on a report: a usable file, or the reason the placeholder is shown instead.</summary>
internal sealed class Photo
{
	public static readonly Photo NoPhoto = new Photo { Status = PhotoStatus.None };

	public PhotoStatus Status { get; init; }
	public string Path { get; init; }
	public int PixelWidth { get; init; }
	public int PixelHeight { get; init; }
	public string Description { get; init; }

	/// <summary>Placeholder text (FEMA's ImageNotAvailable images said "No Photo Available").</summary>
	public string PlaceholderText => Status switch
	{
		PhotoStatus.Missing => "Photo file not found",
		PhotoStatus.Unsupported => "Photo format not supported",
		_ => "No Photo Available",
	};
}

/// <summary>
/// Picks and checks the photos printed for an assessment.
/// <para>
/// Original: the summary, percent-damaged and community queries LEFT JOINed Attachment with
/// "(Attachment.DefaultImage OR Attachment.DefaultImage IS NULL)" (decomp/DAL/DAL.Services/ReportsService.cs:145,149,177,187,196),
/// so an assessment that had photos but none marked default matched no row and silently vanished from those
/// reports. The detail report took "TOP 2 … ORDER BY DefaultImage ASC, AttachmentID DESC" (line 203), which
/// relies on Jet storing True as -1. Here: the default photo if there is one, otherwise the first photo
/// (attachment order), explicitly — SQLite stores booleans as 0/1, so sorting on the column would invert it.
/// </para>
/// </summary>
internal sealed class PhotoLibrary
{
	private readonly string _folder;
	private readonly IReadOnlyDictionary<string, string> _markups;
	private readonly int _maxEdge;
	private readonly ConcurrentDictionary<string, Photo> _cache = new(StringComparer.Ordinal);

	/// <param name="markups">Markup JSON by photo file name, drawn on the printed photos; null for none.</param>
	/// <param name="maxEdge">Long edge of the prepared photos in pixels.</param>
	public PhotoLibrary(string folder, IReadOnlyDictionary<string, string> markups = null, int maxEdge = PhotoPrep.MaxEdge)
	{
		_folder = folder;
		_markups = markups;
		_maxEdge = maxEdge;
	}

	/// <summary>
	/// Prepares the first <paramref name="perAssessment"/> photos of each assessment, several at a time, so the layout
	/// (one at a time) finds them ready. At most eight at once: a PNG decodes at full size, about 50 MB for 12 MP.
	/// </summary>
	public void Prepare(IEnumerable<AssessmentFile> files, int perAssessment, CancellationToken ct = default) =>
		Parallel.ForEach(files.SelectMany(f => Ordered(f).Take(perAssessment)).DistinctBy(a => System.IO.Path.GetFileName(a.FileName)),
			new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount), CancellationToken = ct },
			a => Load(a));

	/// <summary>Active attachments, the default photo first, otherwise in their existing (AttachmentID) order.</summary>
	public static IReadOnlyList<AttachmentRecord> Ordered(AssessmentFile file) =>
		(file.Attachments ?? new List<AttachmentRecord>())
			.Where(a => a != null && a.Active && !string.IsNullOrWhiteSpace(a.FileName))
			.OrderByDescending(a => a.DefaultImage)   // stable: ties keep list order
			.ToList();

	/// <summary>The photo printed on the summary, percent-damaged and community reports (and "Default Image" on the detail report).</summary>
	public Photo Primary(AssessmentFile file) => At(file, 0);

	/// <summary>The detail report's "Additional Image": the next photo after the primary one.</summary>
	public Photo Additional(AssessmentFile file) => At(file, 1);

	/// <summary>Both the primary and additional photos for the detail report in a single pass over the attachments.</summary>
	public (Photo Primary, Photo Additional) Pair(AssessmentFile file)
	{
		IReadOnlyList<AttachmentRecord> list = Ordered(file);
		Photo primary = list.Count > 0 ? Load(list[0]) : Photo.NoPhoto;
		Photo additional = list.Count > 1 ? Load(list[1]) : Photo.NoPhoto;
		return (primary, additional);
	}

	/// <summary>Every photo of the assessment in print order (the detail report's 4 and 6 per page layouts).</summary>
	public IReadOnlyList<Photo> All(AssessmentFile file) => Ordered(file).Select(Load).ToList();

	private Photo At(AssessmentFile file, int index)
	{
		IReadOnlyList<AttachmentRecord> list = Ordered(file);
		return index < list.Count ? Load(list[index]) : Photo.NoPhoto;
	}

	private Photo Load(AttachmentRecord a)
	{
		string fileName = System.IO.Path.GetFileName(a.FileName);
		string path = string.IsNullOrEmpty(_folder) ? null : System.IO.Path.Combine(_folder, fileName);
		if (path == null)
		{
			return new Photo { Status = PhotoStatus.Missing, Description = a.Description };
		}
		if (_cache.TryGetValue(path, out Photo cached))
		{
			return string.Equals(cached.Description, a.Description, StringComparison.Ordinal)
				? cached
				: new Photo { Status = cached.Status, Path = cached.Path, PixelWidth = cached.PixelWidth, PixelHeight = cached.PixelHeight, Description = a.Description };
		}
		if (!File.Exists(path))
		{
			return new Photo { Status = PhotoStatus.Missing, Description = a.Description };
		}
		Photo photo;
		try
		{
			// Upright and print-sized (see PhotoPrep); MigraDoc takes the bytes as a "base64:" image source.
			PhotoMarkup markup = _markups != null && _markups.TryGetValue(fileName, out string json) ? PhotoMarkup.Parse(json) : null;
			photo = PhotoPrep.Prepare(path, markup, _maxEdge) is (byte[] jpeg, int w, int h)
				? new Photo { Status = PhotoStatus.Ok, Path = "base64:" + Convert.ToBase64String(jpeg), PixelWidth = w, PixelHeight = h, Description = a.Description }
				: new Photo { Status = PhotoStatus.Unsupported, Description = a.Description };
		}
		catch (Exception)
		{
			photo = new Photo { Status = PhotoStatus.Unsupported, Description = a.Description };
		}
		_cache[path] = photo;
		return photo;
	}
}
