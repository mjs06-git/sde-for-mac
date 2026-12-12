using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.Data;

namespace Sde.App.ViewModels.Sheets;

/// <summary>Choose one of the database's building presets to apply (closes with the preset), or delete one.</summary>
public sealed partial class BuildingPresetSheetViewModel : SheetViewModel
{
	private readonly SdeStore _store;

	public BuildingPresetSheetViewModel(SdeStore store, string title = "Apply a building preset")
		: base(title)
	{
		_store = store;
		Presets = new System.Collections.ObjectModel.ObservableCollection<BuildingPreset>(store.GetBuildingPresets());
		Selected = Presets.FirstOrDefault();
	}

	public override SheetSize Size => SheetSize.Small;

	public System.Collections.ObjectModel.ObservableCollection<BuildingPreset> Presets { get; }

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(UseCommand), nameof(DeleteCommand))]
	public partial BuildingPreset Selected { get; set; }

	public bool IsEmpty => Presets.Count == 0;

	[RelayCommand(CanExecute = nameof(HasSelection))]
	private void Use() => Close(Selected);

	[RelayCommand(CanExecute = nameof(HasSelection))]
	private void Delete()
	{
		_store.DeleteBuildingPreset(Selected.Name);
		Presets.Remove(Selected);
		Selected = Presets.FirstOrDefault();
		OnPropertyChanged(nameof(IsEmpty));
	}

	private bool HasSelection() => Selected != null;
}
