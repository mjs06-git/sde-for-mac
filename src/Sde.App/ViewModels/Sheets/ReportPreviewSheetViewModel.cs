using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;

namespace Sde.App.ViewModels.Sheets;

/// <summary>
/// A report PDF rendered to a temporary file, shown before it is saved. Save… asks where and copies it there (the
/// sheet closes with the saved path), Open in Preview opens the temporary file, and Close discards it. The caller
/// deletes the temporary file once the sheet has closed.
/// </summary>
public sealed partial class ReportPreviewSheetViewModel : SheetViewModel
{
	private readonly IDialogs _dialogs;
	private readonly ErrorPresenter _errors;
	private readonly string _suggestedName;

	public ReportPreviewSheetViewModel(IDialogs dialogs, ErrorPresenter errors, string tempPath, string suggestedName) : base("Preview")
	{
		_dialogs = dialogs;
		_errors = errors;
		TempPath = tempPath;
		_suggestedName = suggestedName;
	}

	public override SheetSize Size => SheetSize.Large;

	public string TempPath { get; }

	/// <summary>The file:// address the web view shows.</summary>
	public string Url => new Uri(TempPath).AbsoluteUri;

	[RelayCommand]
	private async Task Save()
	{
		string path = await _dialogs.SaveFileAsync("Save the report", _suggestedName, "PDF document", "pdf");
		if (path == null)
		{
			return;
		}
		try
		{
			File.Copy(TempPath, path, overwrite: true);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_errors.Show("Couldn't save the report", ex);
			return;
		}
		Close(path);
	}

	[RelayCommand]
	private void OpenInPreview()
	{
		OpenedInPreview = true;
		_dialogs.Open(TempPath);
	}

	/// <summary>True once Preview was given the temporary file, which then isn't deleted while Preview may hold it.</summary>
	public bool OpenedInPreview { get; private set; }
}
