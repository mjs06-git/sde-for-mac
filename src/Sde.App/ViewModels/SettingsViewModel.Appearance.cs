using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Sde.App.Services;
using Sde.App.ViewModels.Fields;

namespace Sde.App.ViewModels;

/// <summary>
/// Settings, Appearance: match the Mac, light or dark; SDE's blue or the Mac's accent colour; Increase contrast;
/// Comfortable or Compact. Each changes at once and is saved.
/// </summary>
public sealed partial class SettingsViewModel
{
	/// <summary>The theme choices, in the order of the tiles: match the Mac (no setting), light, dark.</summary>
	public static IReadOnlyList<string> ThemeChoices { get; } = new[] { "Match System", "Light", "Dark" };

	/// <summary>The one line under Density.</summary>
	public const string DensityNote = "Compact fits more rows and fields on the screen.";

	/// <summary>Applies the theme and the accent. The real one is <see cref="Appearance.Apply"/>; tests can watch the calls.</summary>
	internal Action<AppSettings> ApplyAppearance { get; set; } = settings =>
	{
		if (Application.Current is Application app)
		{
			Appearance.Apply(app, settings);
		}
	};

	/// <summary>The Mac's accent colour can only be followed on a Mac.</summary>
	public bool CanUseMacAccent => OperatingSystem.IsMacOS();

	/// <summary>Why the Mac's accent can't be chosen here, for the disabled choice's tooltip; null on a Mac.</summary>
	public string MacAccentNote => CanUseMacAccent ? "Follows the accent color chosen in System Settings" : "Only on a Mac";

	/// <summary>0 = match the Mac, 1 = light, 2 = dark.</summary>
	public int ThemeIndex
	{
		get => _app.Settings.Theme switch
		{
			Appearance.Light => 1,
			Appearance.Dark => 2,
			_ => 0,
		};
		set
		{
			string theme = value switch
			{
				1 => Appearance.Light,
				2 => Appearance.Dark,
				_ => null,
			};
			if (value < 0 || theme == _app.Settings.Theme)
			{
				return;
			}
			_app.Settings.Theme = theme;
			SaveAndApplyAppearance();
			OnPropertyChanged();
		}
	}

	/// <summary>0 = SDE's blue, 1 = the Mac's accent colour.</summary>
	public int AccentIndex
	{
		get => _app.Settings.UseMacAccent ? 1 : 0;
		set
		{
			bool mac = value == 1;
			if (value < 0 || mac == _app.Settings.UseMacAccent)
			{
				return;
			}
			_app.Settings.UseMacAccent = mac;
			SaveAndApplyAppearance();
			OnPropertyChanged();
		}
	}

	/// <summary>0 = Comfortable, 1 = Compact. Saved and applied at once.</summary>
	public int DensityIndex
	{
		get => _app.Settings.CompactDensity ? 1 : 0;
		set
		{
			bool compact = value == 1;
			if (value < 0 || compact == _app.Settings.CompactDensity)
			{
				return;
			}
			_app.Settings.CompactDensity = compact;
			_app.Settings.Save();
			if (Application.Current is Application app)
			{
				Appearance.SetDensity(app, compact);
			}
			OnPropertyChanged();
		}
	}

	/// <summary>The sizes the Text size list offers: Default, Larger (about 2 points up) and Largest (about 4).</summary>
	public IReadOnlyList<ChoiceOption> TextSizeChoices { get; } = Enum.GetValues<Services.TextSize>().Select(s => new ChoiceOption((int)s, s.ToString())).ToList();

	/// <summary>Text size: changes every text size at once and is saved.</summary>
	public ChoiceOption TextSize
	{
		get => TextSizeChoices[(int)_app.Settings.TextSize];
		set
		{
			if (value == null || (Services.TextSize)value.Id == _app.Settings.TextSize)
			{
				return;
			}
			_app.Settings.TextSize = (Services.TextSize)value.Id;
			_app.Settings.Save();
			if (Application.Current is Application app)
			{
				Appearance.SetTextSize(app, _app.Settings.TextSize);
			}
			OnPropertyChanged();
		}
	}

	/// <summary>Increase contrast: stronger borders and text, at once and saved. Also on while the Mac's Increase Contrast is.</summary>
	public bool IncreaseContrast
	{
		get => _app.Settings.IncreaseContrast;
		set
		{
			if (value == _app.Settings.IncreaseContrast)
			{
				return;
			}
			_app.Settings.IncreaseContrast = value;
			SaveAndApplyAppearance();
			OnPropertyChanged();
		}
	}

	private void SaveAndApplyAppearance()
	{
		_app.Settings.Save();
		ApplyAppearance(_app.Settings);
	}
}
