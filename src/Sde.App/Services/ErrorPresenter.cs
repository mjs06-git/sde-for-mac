using System.Text;
using Microsoft.Data.Sqlite;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// The app's log: one file per day in ~/Library/Logs/SDE (next to the database when SDE_DATABASE is set, so tests and
/// training sessions keep their logs to themselves). Kept for 30 days.
/// </summary>
public static class AppLog
{
	private static readonly object Gate = new object();

	// Old logs are removed with the first line written each launch, not on every line (that listed the folder each time).
	private static bool _pruned;

	/// <summary>
	/// The UI tests' sessions each set this for their own async flow (it travels into the work they start), so a write
	/// from background work that outlives its test lands in that test's folder, not in whichever test runs next.
	/// </summary>
	internal static readonly AsyncLocal<string> FolderOverride = new AsyncLocal<string>();

	public static string Folder
	{
		get
		{
			if (FolderOverride.Value is string chosen)
			{
				return chosen;
			}
			string forced = Environment.GetEnvironmentVariable("SDE_DATABASE");
			if (!string.IsNullOrEmpty(forced))
			{
				return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(forced))!, "Logs");
			}
			if (OperatingSystem.IsMacOS())
			{
				return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "SDE");
			}
			return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SDE", "Logs");
		}
	}

	public static string TodayFile => Path.Combine(Folder, "sde-" + DateTime.Now.ToString("yyyy-MM-dd") + ".log");

	/// <summary>Appends a line (and the exception, if any). Never throws: a log that can't be written is skipped.</summary>
	public static void Write(string message, Exception ex = null)
	{
		try
		{
			lock (Gate)
			{
				// A test session that has ended has deleted its folder: drop its late lines rather than recreate it.
				if (FolderOverride.Value is string chosen && !Directory.Exists(Path.GetDirectoryName(chosen)))
				{
					return;
				}
				Directory.CreateDirectory(Folder);
				StringBuilder text = new StringBuilder();
				text.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("  ").AppendLine(message);
				if (ex != null)
				{
					text.AppendLine(ex.ToString());
				}
				File.AppendAllText(TodayFile, text.ToString());
				if (!_pruned)
				{
					_pruned = true;
					foreach (string old in Directory.GetFiles(Folder, "sde-*.log").Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30)))
					{
						File.Delete(old);
					}
				}
			}
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}
}

/// <summary>What to tell a person about an error: a title, a plain-English message, and the technical details.</summary>
/// <param name="Title">What failed, e.g. "Couldn't back up".</param>
/// <param name="Message">Plain English for the person.</param>
/// <param name="Details">The exception type, message and stack, and where the log is.</param>
/// <param name="GuideSection">A heading in the user guide that covers this, or null when no section matches.</param>
public sealed record ErrorDescription(string Title, string Message, string Details, string GuideSection = null);

/// <summary>
/// Turns exceptions into plain English, logs them, and shows them in an error sheet with "Show details". Every place
/// the app catches an unexpected error goes through here, as do the global handlers.
/// </summary>
public sealed class ErrorPresenter
{
	private readonly SheetHost _sheets;

	public ErrorPresenter(SheetHost sheets) => _sheets = sheets;

	/// <summary>Puts text on the clipboard (set by the app: Copy Details).</summary>
	public Func<string, Task> CopyText { get; set; }

	/// <summary>Writes the diagnostics zip (set by the main view model: Export Diagnostics).</summary>
	public Func<Task> ExportDiagnostics { get; set; }

	/// <summary>Opens the user guide at a section (set by the main view model).</summary>
	public Action<string> OpenGuide { get; set; }

	/// <summary>The errors shown so far (tests read this).</summary>
	public List<ErrorDescription> Shown { get; } = new();

	/// <summary>Logs the error and shows it. <paramref name="action"/> says what was being done, e.g. "Couldn't export".</summary>
	public void Show(string action, Exception ex, string guideSection = null)
	{
		ErrorDescription d = Describe(action, ex, guideSection);
		AppLog.Write(d.Title + ": " + d.Message, ex);
		Shown.Add(d);
		_ = _sheets.ShowAsync(new ErrorSheetViewModel(d, this));
	}

	/// <summary>A plain-English description of an exception.</summary>
	public static ErrorDescription Describe(string action, Exception ex, string guideSection = null)
	{
		Exception e = ex is AggregateException agg && agg.InnerExceptions.Count == 1 ? agg.InnerException! : ex;
		string title = string.IsNullOrWhiteSpace(action) ? "Something went wrong" : action;
		string message = e switch
		{
			AssessmentLockedException locked => locked.Message,
			CommunityProfileException profile => profile.Message,
			FileNotFoundException nf => $"The file \"{Path.GetFileName(nf.FileName ?? "")}\" isn't there any more. It may have been moved or renamed.",
			DirectoryNotFoundException => "A folder SDE needed isn't there any more. It may have been moved, renamed or disconnected.",
			UnauthorizedAccessException => "SDE isn't allowed to use that file or folder. Check its permissions, or choose a different place (for example your Documents folder).",
			PathTooLongException => "That file name or folder path is too long. Choose a shorter one.",
			SqliteException sq when sq.SqliteErrorCode is 5 or 6 => "The database is busy (another copy of SDE, or a backup, may be using it). Wait a moment and try again.",
			SqliteException sq when sq.SqliteErrorCode is 11 or 26 => "The database file is damaged or isn't an SDE database. Restore a backup (File, then Restore from Backup).",
			SqliteException sq when sq.SqliteErrorCode == 13 => "The disk is full. Free up some space and try again.",
			SqliteException => "The database couldn't be read or written.",
			IOException io when io.HResult == unchecked((int)0x80070070) || io.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase) => "The disk is full. Free up some space and try again.",
			IOException => "A file couldn't be read or written. If it's open in another app, close it and try again.",
			TimeoutException => "That took too long and was stopped. Try again.",
			OperationCanceledException => "It was stopped before it finished.",
			OutOfMemoryException => "Your Mac ran out of memory. Close other apps and try again.",
			// Our own InvalidOperation and Argument exceptions are written for people, and so are the GIS core's.
			InvalidOperationException or ArgumentException or FormatException or NotSupportedException or Sde.Gis.GisException => e.Message,
			_ when e.GetType().Name == "OnlineServiceException" => e.Message,
			_ => "Something unexpected happened. Nothing was lost; anything already saved is still there.",
		};
		string details = $"{e.GetType().FullName}: {e.Message}\n\nLog: {AppLog.TodayFile}\n\n{e}";
		return new ErrorDescription(title, message, details, guideSection);
	}
}

/// <summary>The error sheet: a message, with the technical details folded away.</summary>
public sealed partial class ErrorSheetViewModel(ErrorDescription error, ErrorPresenter presenter = null) : SheetViewModel(error.Title)
{
	/// <summary>The sheet's width (see <see cref="SheetSize"/>).</summary>
	public override SheetSize Size => SheetSize.Medium;

	public ErrorDescription Error { get; } = error;

	public string Message => Error.Message;

	public string Details => Error.Details;

	[CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
	public partial bool ShowDetails { get; set; }

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private void ToggleDetails() => ShowDetails = !ShowDetails;

	/// <summary>What Copy Details puts on the clipboard: the app version, the title and message, then the technical details.</summary>
	public string DetailsText => $"SDE for Mac {AppVersion.Running}\n{Error.Title}\n{Error.Message}\n\n{Error.Details}";

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private Task CopyDetails() => presenter?.CopyText?.Invoke(DetailsText) ?? Task.CompletedTask;

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private Task ExportDiagnostics() => presenter?.ExportDiagnostics?.Invoke() ?? Task.CompletedTask;

	public bool HasGuide => !string.IsNullOrEmpty(Error.GuideSection);

	[CommunityToolkit.Mvvm.Input.RelayCommand]
	private void OpenGuide() => presenter?.OpenGuide?.Invoke(Error.GuideSection);
}
