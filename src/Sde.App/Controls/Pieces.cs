using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Sde.App.Controls;

/// <summary>
/// The colour family of a badge, banner or toast. Each one uses a pair of tokens (for example DangerFg on
/// DangerBg), so it reads in both themes.
/// </summary>
public enum Tone
{
	Neutral,
	Accent,
	Success,
	Warning,
	Danger,
	Info,
	/// <summary>The fifth status hue (results that are undetermined).</summary>
	Violet,
}

/// <summary>Sets one pseudo-class per <see cref="Tone"/> (":neutral", ":danger"…) so control themes can colour by tone.</summary>
internal static class TonePseudoClasses
{
	public static void Apply(IPseudoClasses classes, Tone tone)
	{
		foreach (Tone t in Enum.GetValues<Tone>())
		{
			classes.Set(":" + t.ToString().ToLowerInvariant(), t == tone);
		}
	}
}

/// <summary>A small rounded label: a count in the sidebar, a status, "Suggested". <c>&lt;c:Badge Text="3" Tone="Danger" /&gt;</c></summary>
public class Badge : TemplatedControl
{
	public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<Badge, string>(nameof(Text));

	public static readonly StyledProperty<Tone> ToneProperty = AvaloniaProperty.Register<Badge, Tone>(nameof(Tone));

	static Badge() => ToneProperty.Changed.AddClassHandler<Badge>((c, _) => TonePseudoClasses.Apply(c.PseudoClasses, c.Tone));

	public Badge() => TonePseudoClasses.Apply(PseudoClasses, Tone.Neutral);

	public string Text
	{
		get => GetValue(TextProperty);
		set => SetValue(TextProperty, value);
	}

	public Tone Tone
	{
		get => GetValue(ToneProperty);
		set => SetValue(ToneProperty, value);
	}
}

/// <summary>
/// A message across the top of a page or card: the sample database, a locked assessment, "Changed elsewhere". The
/// content (usually buttons) sits on the right, or under the text with <c>Classes="stacked"</c>.
/// <c>&lt;c:Banner Tone="Warning" Text="…"&gt;&lt;Button…/&gt;&lt;/c:Banner&gt;</c>
/// </summary>
public class Banner : ContentControl
{
	public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<Banner, string>(nameof(Text));

	public static readonly StyledProperty<Tone> ToneProperty = AvaloniaProperty.Register<Banner, Tone>(nameof(Tone), Tone.Info);

	/// <summary>The icon's kind; by default one that suits the tone (Info, Warning, ErrorCircle, CheckCircle).</summary>
	public static readonly StyledProperty<string> IconProperty = AvaloniaProperty.Register<Banner, string>(nameof(Icon));

	public Banner()
	{
		TonePseudoClasses.Apply(PseudoClasses, Tone.Info);
		SetCurrentValue(IconProperty, DefaultIcon(Tone.Info));
	}

	public string Text
	{
		get => GetValue(TextProperty);
		set => SetValue(TextProperty, value);
	}

	public Tone Tone
	{
		get => GetValue(ToneProperty);
		set => SetValue(ToneProperty, value);
	}

	public string Icon
	{
		get => GetValue(IconProperty);
		set => SetValue(IconProperty, value);
	}

	/// <summary>The icon a tone uses when none is given.</summary>
	public static string DefaultIcon(Tone tone) => tone switch
	{
		Tone.Warning => "Warning",
		Tone.Danger => "ErrorCircle",
		Tone.Success => "CheckCircle",
		_ => "Info",
	};

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == ToneProperty)
		{
			TonePseudoClasses.Apply(PseudoClasses, Tone);
			if (!IsSet(IconProperty) || Icon == DefaultIcon((Tone)change.OldValue))
			{
				SetCurrentValue(IconProperty, DefaultIcon(Tone));
			}
		}
	}
}

/// <summary>
/// A short message that appears at the bottom of the window and goes away by itself ("Backup saved"), with an
/// optional action such as Undo. Shown by the window's toast list (MainWindow.Toasts).
/// </summary>
public class Toast : TemplatedControl
{
	public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<Toast, string>(nameof(Title));

	public static readonly StyledProperty<string> MessageProperty = AvaloniaProperty.Register<Toast, string>(nameof(Message));

	public static readonly StyledProperty<Tone> ToneProperty = AvaloniaProperty.Register<Toast, Tone>(nameof(Tone), Tone.Success);

	/// <summary>The action button's text, such as "Undo"; no button when empty.</summary>
	public static readonly StyledProperty<string> ActionTextProperty = AvaloniaProperty.Register<Toast, string>(nameof(ActionText));

	public static readonly StyledProperty<ICommand> ActionCommandProperty = AvaloniaProperty.Register<Toast, ICommand>(nameof(ActionCommand));

	public static readonly StyledProperty<ICommand> CloseCommandProperty = AvaloniaProperty.Register<Toast, ICommand>(nameof(CloseCommand));

	static Toast() => ToneProperty.Changed.AddClassHandler<Toast>((c, _) => TonePseudoClasses.Apply(c.PseudoClasses, c.Tone));

	public Toast() => TonePseudoClasses.Apply(PseudoClasses, Tone.Success);

	public string Title
	{
		get => GetValue(TitleProperty);
		set => SetValue(TitleProperty, value);
	}

	public string Message
	{
		get => GetValue(MessageProperty);
		set => SetValue(MessageProperty, value);
	}

	public Tone Tone
	{
		get => GetValue(ToneProperty);
		set => SetValue(ToneProperty, value);
	}

	public string ActionText
	{
		get => GetValue(ActionTextProperty);
		set => SetValue(ActionTextProperty, value);
	}

	public ICommand ActionCommand
	{
		get => GetValue(ActionCommandProperty);
		set => SetValue(ActionCommandProperty, value);
	}

	public ICommand CloseCommand
	{
		get => GetValue(CloseCommandProperty);
		set => SetValue(CloseCommandProperty, value);
	}
}

/// <summary>
/// What a page or list shows when there is nothing in it: an icon, a title, a sentence saying what will appear here,
/// and optional buttons (the content).
/// </summary>
public class EmptyState : ContentControl
{
	public static readonly StyledProperty<string> IconProperty = AvaloniaProperty.Register<EmptyState, string>(nameof(Icon));

	public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<EmptyState, string>(nameof(Title));

	public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<EmptyState, string>(nameof(Text));

	public string Icon
	{
		get => GetValue(IconProperty);
		set => SetValue(IconProperty, value);
	}

	public string Title
	{
		get => GetValue(TitleProperty);
		set => SetValue(TitleProperty, value);
	}

	public string Text
	{
		get => GetValue(TextProperty);
		set => SetValue(TextProperty, value);
	}
}

/// <summary>
/// <see cref="EmptyState"/> for a list that could not be read: the same title, short sentence and buttons (such as
/// "Try Again"), in the error colour. It has its own theme (Themes.axaml).
/// </summary>
public class ErrorState : EmptyState
{
}

/// <summary>
/// A few grey bars the height of a table row, shown while a page's list is first read in the background. It pulses
/// under the window's "motion" class and is still otherwise. A screen reader hears "Loading" once, not each bar.
/// </summary>
public class SkeletonRows : TemplatedControl
{
	public SkeletonRows()
	{
		AutomationProperties.SetName(this, "Loading");
		AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
	}
}
