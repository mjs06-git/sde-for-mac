using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Editor;
using Sde.Core;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Interop;

namespace Sde.App.ViewModels;

/// <summary>Saved profiles for the import: listing, loading, saving, deleting, importing and applying them.</summary>
public sealed partial class SourceImportViewModel
{
	// ───────────── Profiles ─────────────

	public ObservableCollection<string> SavedProfiles { get; } = new();

	[ObservableProperty]
	public partial string SelectedProfile { get; set; }

	/// <summary>The name the profile is saved under (on import, or with Save profile).</summary>
	[ObservableProperty]
	public partial string ProfileName { get; set; } = ImportProfiles.DefaultName;

	[ObservableProperty]
	public partial string ProfileNotes { get; set; }

	public string ProfilesFolder => _app.ImportProfiles.Folder;

	/// <summary>The example profiles that come with SDE (see <see cref="ShippedProfiles"/>).</summary>
	public IReadOnlyList<string> ExampleProfiles { get; }

	/// <summary>Picking an example applies it to the open file; importing (or Save profile) keeps a copy under its name.</summary>
	[ObservableProperty]
	public partial string SelectedExample { get; set; }

	partial void OnSelectedExampleChanged(string value)
	{
		if (!_suspend && value != null && _raw != null && ShippedProfiles.Get(value) is SourceProfile p)
		{
			ApplyProfile(p);
			ProfileNotes = $"Started from the example “{value}”. Check each column against your file; the profile is saved under its name when you import.";
		}
	}

	partial void OnSelectedProfileChanged(string value)
	{
		if (!_suspend && value != null && _raw != null && LoadProfile(value) is SourceProfile p)
		{
			ApplyProfile(p);
		}
	}

	partial void OnProfileNameChanged(string value)
	{
		if (!_suspend)
		{
			_profile.Name = value;
		}
	}

	public void ReloadProfiles()
	{
		_suspend = true;
		SavedProfiles.Clear();
		foreach (string n in _app.ImportProfiles.Names())
		{
			SavedProfiles.Add(n);
		}
		_suspend = false;
	}

	private SourceProfile LoadProfile(string name)
	{
		try
		{
			SourceProfile p = _app.ImportProfiles.Load(name, out List<string> warnings);
			ProfileNotes = warnings.Count > 0 ? string.Join(" ", warnings) : null;
			return p;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
		{
			_app.Dialogs.Notify("Can't read that profile", ex.Message, isError: true);
			return null;
		}
	}

	[RelayCommand]
	private void SaveProfile()
	{
		string name = SaveCurrentProfile();
		_app.Dialogs.Notify("Profile saved", $"“{name}” will be used for the next file you open with the same record ID column.");
	}

	private string SaveCurrentProfile()
	{
		_profile.Name = ProfileName;
		string name = _app.ImportProfiles.Save(_profile.Clone());
		_app.Settings.LastImportProfile = name;
		_app.Settings.Save();
		ReloadProfiles();
		_suspend = true;
		ProfileName = name;
		SelectedProfile = name;
		_suspend = false;
		return name;
	}

	[RelayCommand]
	private async Task DeleteProfile()
	{
		if (SelectedProfile is not string name || !await _app.Dialogs.ConfirmAsync("Delete this profile?", name, "Delete", destructive: true))
		{
			return;
		}
		_app.ImportProfiles.Delete(name);
		ReloadProfiles();
		_suspend = true;
		SelectedProfile = null;
		_suspend = false;
	}

	[RelayCommand]
	private async Task ImportProfile()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Choose an import profile someone shared", false, "Import profile", "*.json");
		if (files.Count != 1)
		{
			return;
		}
		try
		{
			string name = _app.ImportProfiles.Import(files[0], out List<string> warnings);
			ReloadProfiles();
			ProfileNotes = warnings.Count > 0 ? string.Join(" ", warnings) : null;
			SelectedProfile = name;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
		{
			_app.Dialogs.Notify("Can't use that profile", ex.Message, isError: true);
		}
	}

	[RelayCommand]
	private void ShowProfilesFolder()
	{
		Directory.CreateDirectory(ProfilesFolder);
		_app.Dialogs.Reveal(ProfilesFolder);
	}

	/// <summary>Shows a profile on screen and works out the export with it.</summary>
	private void ApplyProfile(SourceProfile p)
	{
		_profile = p;
		_suspend = true;
		ProfileName = p.Name;
		SelectedProfile = SavedProfiles.Contains(p.Name) ? p.Name : null;
		SelectedExample = null;
		SourceName = p.SourceName;
		ModeIndex = (int)p.Mode;
		MatchByIndex = (int)p.MatchBy;
		ParcelIgnoreLeadingZeros = p.ParcelIgnoreLeadingZeros;
		AddressMatchUnit = p.AddressMatchUnit;
		LayoutIndex = (int)p.Layout;
		RecordIdColumn = Choice(p.RecordIdColumn);
		InspectionIdColumn = Choice(p.InspectionIdColumn);
		ItemColumn = Choice(p.ItemColumn);
		ValueColumn = Choice(p.ValueColumn);
		FilterColumn = Choice(p.FilterColumn);
		UseDefaultValues = p.UseDefaultValues;
		RecordIdCustomField = p.RecordIdCustomField;
		_suspend = false;
		Reshape();
		_suspend = true;
		ShowSplit(p);
		foreach (SourceFieldRowViewModel r in AllRows)
		{
			SourceFieldMap m = p.Fields.GetValueOrDefault(r.Info.Key);
			r.Column = m?.Column is string c && FieldColumnChoices.Contains(c) ? c : SourceFieldRowViewModel.NotImported;
			r.Constant = m?.Constant;
			if (r.HasModes)
			{
				int mode = r.Info.Property switch
				{
					EnterpriseField.OwnerFirstName => (int)p.FirstNameParsing,
					EnterpriseField.OwnerLastName => (int)p.LastNameParsing,
					EnterpriseField.StreetNumber => (int)p.StreetNumberParsing,
					EnterpriseField.StreetName => (int)p.StreetNameParsing,
					_ => (int)p.SuffixParsing,
				};
				if (mode == 0 && r.Info.Property == EnterpriseField.StreetName)
				{
					mode = (int)StreetNameParsing.Name; // "as is" is the plain name
				}
				r.Mode = r.Modes.FirstOrDefault(o => o.Value == mode) ?? r.Modes[0];
			}
		}
		_suspend = false;
		foreach (SourceFieldRowViewModel r in AllRows)
		{
			WriteField(r);
		}
		foreach (SourceFieldGroupViewModel g in Groups)
		{
			g.Refresh();
			g.IsExpanded = g.Rows.Any(r => r.IsMapped);
		}
		ShowGroupsForMode();
		SchedulePreview();
	}
}
