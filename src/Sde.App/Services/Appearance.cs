using Avalonia.Controls;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;

namespace Sde.App.Services;

/// <summary>
/// Settings, Appearance: light or dark, SDE's accent or the Mac's, Increase Contrast, and the Comfortable or Compact
/// sizes. All of them change at once: the sizes are looked up as DynamicResource, so open pages resize too.
/// </summary>
public static class Appearance
{
	public const string Light = "Light";
	public const string Dark = "Dark";

	private static readonly Uri CompactSource = new Uri("avares://SDE/Styles/Density.Compact.axaml");

	/// <summary>Start with the Compact sizes. Set before the app's styles load (Program, and the tests that look at Compact).</summary>
	public static bool StartCompact { get; set; }

	/// <summary>True while the Compact sizes are merged in.</summary>
	public static bool IsCompact { get; private set; }

	/// <summary>The density SDE starts with. Called once, straight after the app's XAML loads.</summary>
	public static void ApplyDensity(Application app) => SetDensity(app, StartCompact);

	/// <summary>Merges the Compact sizes over the tokens, or takes them out again for Comfortable.</summary>
	public static void SetDensity(Application app, bool compact)
	{
		IList<IResourceProvider> merged = app.Resources.MergedDictionaries;
		IResourceProvider current = merged.FirstOrDefault(d => d is ResourceInclude r && r.Source == CompactSource);
		if (compact && current == null)
		{
			merged.Add(new ResourceInclude(new Uri("avares://SDE/")) { Source = CompactSource });
		}
		else if (!compact && current != null)
		{
			merged.Remove(current);
		}
		IsCompact = compact;
	}

	/// <summary>The theme a setting stands for: "Light", "Dark", anything else matches the Mac.</summary>
	public static ThemeVariant ThemeOf(string setting) => setting switch
	{
		Light => ThemeVariant.Light,
		Dark => ThemeVariant.Dark,
		_ => ThemeVariant.Default,
	};

	/// <summary>Applies the theme, the accent choice and Increase Contrast now.</summary>
	public static void Apply(Application app, AppSettings settings)
	{
		app.RequestedThemeVariant = ThemeOf(settings.Theme);
		HighContrast.Apply(app, settings.IncreaseContrast);
		if (settings.UseMacAccent && OperatingSystem.IsMacOS())
		{
			SystemAccent.Follow(app);
		}
		else
		{
			SystemAccent.UseBrand(app);
		}
	}
}
