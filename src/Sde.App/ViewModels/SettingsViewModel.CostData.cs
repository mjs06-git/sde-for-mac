namespace Sde.App.ViewModels;

/// <summary>Settings, then Cost data (see <see cref="CostDataViewModel"/>).</summary>
public sealed partial class SettingsViewModel
{
	private CostDataViewModel _costData;

	/// <summary>The cost data sets, made when the Settings page first shows them.</summary>
	public CostDataViewModel CostData => _costData ??= new CostDataViewModel(_app);
}
