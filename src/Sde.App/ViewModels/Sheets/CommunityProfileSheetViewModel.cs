using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>One section in the community profile sheet: a box, its name, and what it holds or would replace.</summary>
public sealed partial class ProfileSectionRowViewModel(ProfileSection section, string name, string detail) : ObservableObject
{
	public ProfileSection Section { get; } = section;

	public string Name { get; } = name;

	public string Detail { get; } = detail;

	public string BoxName => "Include " + Name;

	[ObservableProperty]
	public partial bool IsChecked { get; set; } = true;
}

/// <summary>What importing a profile did: each section's line, the backup, and a note about files set aside.</summary>
public sealed record ProfileImported(IReadOnlyList<string> Lines, string Note);

/// <summary>
/// Export Community Profile and Import Community Profile. To export, the sections are listed with what this Mac has,
/// all checked; Save Profile asks where. To import, the file has already been read and checked; the sections in it are
/// listed with what each would replace here, and Import Sections backs up, then replaces each checked section.
/// </summary>
public sealed partial class CommunityProfileSheetViewModel : SheetViewModel
{
	private readonly AppServices _app;
	private readonly CommunityProfileService _service;
	private readonly CommunityProfile _profile;

	/// <summary>Export: lists this Mac's sections. Pass the profile read from a file to import instead.</summary>
	public CommunityProfileSheetViewModel(AppServices app, CommunityProfile profile = null, string fileName = null)
		: base(profile == null ? "Export community profile" : "Import community profile")
	{
		_app = app;
		_service = app.CommunityProfiles;
		_profile = profile;
		IReadOnlyList<ProfileSectionPreview> previews = profile == null
			? CommunityProfileService.AllSections.Select(s => new ProfileSectionPreview(s, CommunityProfile.Label(s), _service.Describe(s))).ToList()
			: _service.Preview(profile);
		foreach (ProfileSectionPreview p in previews)
		{
			ProfileSectionRowViewModel row = new ProfileSectionRowViewModel(p.Section, p.Name, p.Detail);
			row.PropertyChanged += (_, _) => RefreshCanRun();
			Rows.Add(row);
		}
		Intro = profile == null
			? "Saves what you choose to one file, to open on another Mac. Letter templates are included in the file."
			: $"{fileName}, saved by SDE {profile.AppVersion} on {profile.WrittenOn:MMMM d, yyyy}" + (string.IsNullOrWhiteSpace(profile.CommunityName) ? "." : $" for {profile.CommunityName}.")
				+ " Each section you check replaces yours, it isn't added to it. SDE backs up the database first.";
		RefreshCanRun();
	}

	public override SheetSize Size => SheetSize.Medium;

	public bool IsImport => _profile != null;

	public string Intro { get; }

	public string PrimaryText => IsImport ? "Import Sections" : "Save Profile…";

	public ObservableCollection<ProfileSectionRowViewModel> Rows { get; } = new();

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(RunCommand))]
	public partial bool CanRun { get; private set; }

	private void RefreshCanRun() => CanRun = Rows.Any(r => r.IsChecked);

	private List<ProfileSection> Chosen() => Rows.Where(r => r.IsChecked).Select(r => r.Section).ToList();

	[RelayCommand(CanExecute = nameof(CanRun))]
	private async Task Run()
	{
		List<ProfileSection> chosen = Chosen();
		try
		{
			if (IsImport)
			{
				ProfileApplyResult result = await Task.Run(() => _service.Apply(_profile, chosen));
				Close(new ProfileImported(result.Lines, result.ReplacedFolderNote));
				return;
			}
			string path = await _app.Dialogs.SaveFileAsync("Save the community profile", "Community profile." + CommunityProfile.Extension, "SDE community profile", CommunityProfile.Extension);
			if (path == null)
			{
				return;
			}
			await Task.Run(() => _service.Export(path, chosen));
			Close(path);
		}
		catch (CommunityProfileException ex)
		{
			_app.Dialogs.Notify(IsImport ? "Couldn't import the profile" : "Couldn't save the profile", ex.Message, isError: true);
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			_app.Errors.Show(IsImport ? "Couldn't import the profile" : "Couldn't save the profile", ex);
		}
	}
}
