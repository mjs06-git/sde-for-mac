namespace Sde.App.ViewModels;

/// <summary>Settings, then Methods (see <see cref="MethodsSettingsViewModel"/>).</summary>
public sealed partial class SettingsViewModel
{
	private MethodsSettingsViewModel _methods;

	public MethodsSettingsViewModel Methods => _methods ??= new MethodsSettingsViewModel(_app);
}
