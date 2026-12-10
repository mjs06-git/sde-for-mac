using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sde.App.Services;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Costs;

namespace Sde.App.ViewModels;

/// <summary>One cost data set in the Settings list.</summary>
public sealed class CostDataSetRowViewModel(CostDataSetRecord set, IAsyncRelayCommand<CostDataSetRowViewModel> delete)
{
	public CostDataSetRecord Set { get; } = set;

	public string Name { get; } = set.Name;

	public string Detail { get; } = CostDataText.Detail(set);

	public string DeleteName { get; } = "Delete " + set.Name;

	public IAsyncRelayCommand<CostDataSetRowViewModel> Delete { get; } = delete;
}

/// <summary>
/// Settings, then Cost data: the sets of base costs this database has, with Import from a CSV file and Delete. Applying
/// a set (Structures, then Change) copies its values into the assessments, so deleting a set changes no result.
/// </summary>
public sealed partial class CostDataViewModel : ObservableObject
{
	private readonly AppServices _app;

	public CostDataViewModel(AppServices app)
	{
		_app = app;
		Refresh();
	}

	public ObservableCollection<CostDataSetRowViewModel> Sets { get; } = new();

	public bool HasSets => Sets.Count > 0;

	[ObservableProperty]
	public partial string Message { get; private set; }

	/// <summary>Reads the sets again (another Mac or the command line may have changed them).</summary>
	public void Refresh()
	{
		Sets.Clear();
		foreach (CostDataSetRecord s in _app.Store.GetCostDataSets())
		{
			Sets.Add(new CostDataSetRowViewModel(s, DeleteCommand));
		}
		OnPropertyChanged(nameof(HasSets));
	}

	/// <summary>Choose a CSV file, review its problems by row, then keep it as a set.</summary>
	[RelayCommand]
	private async Task Import()
	{
		IReadOnlyList<string> files = await _app.Dialogs.PickFilesAsync("Choose a cost data file", false, "CSV file", "*.csv", "*.txt");
		if (files == null || files.Count == 0)
		{
			return;
		}
		if (await _app.Sheets.ShowAsync(new ImportCostDataSheetViewModel(_app, files[0])) is CostDataSetRecord saved)
		{
			Message = $"Imported \"{saved.Name}\" ({saved.RowCount:N0} row{(saved.RowCount == 1 ? "" : "s")}).";
		}
		Refresh();
	}

	[RelayCommand]
	private async Task Delete(CostDataSetRowViewModel row)
	{
		if (row != null && await _app.Dialogs.ConfirmAsync($"Delete \"{row.Name}\"?",
			"Assessments it was applied to keep their values. You can import the file again later.", "Delete set", destructive: true))
		{
			_app.Store.DeleteCostDataSet(row.Set.SetID);
			Message = $"Deleted \"{row.Name}\".";
			Refresh();
		}
	}
}
