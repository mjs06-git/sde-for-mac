using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Sde.App.Controls;
using Sde.App.ViewModels.Sheets;

namespace Sde.App.Views;

/// <summary>
/// Quick Look: the photo on a dark stage as tall as the window allows. Left and Right step through the photos and Space
/// closes (Esc closes too, as for every sheet); the arrows are taken before a focused button sees them, and Space on a
/// focused button clicks it.
/// </summary>
public partial class QuickLookSheetView : UserControl
{
	/// <summary>The room the window keeps above and below the stage: the title band, the sheet's margins, title and footer.</summary>
	private const double Chrome = 250;

	/// <summary>The extra room the filmstrip takes when there is one: its thumbnails and the gap above them.</summary>
	private const double FilmstripRoom = 88;

	private TopLevel _top;
	private ZoomImage _active;
	private bool _commandDown;

	public QuickLookSheetView()
	{
		InitializeComponent();
		AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
		// A thumbnail click shows that photo; with Command held it goes beside the current one instead.
		AddHandler(PointerPressedEvent, (_, e) => _commandDown = e.KeyModifiers.HasFlag(KeyModifiers.Meta), RoutingStrategies.Tunnel);
		AddHandler(Button.ClickEvent, OnThumbnailClick);
		// The zoom keys act on the picture the pointer last entered; the first one until then.
		QuickLookImage.PointerEntered += (_, _) => _active = QuickLookImage;
		QuickLookCompareImage.PointerEntered += (_, _) => _active = QuickLookCompareImage;
	}

	private QuickLookSheetViewModel Vm => DataContext as QuickLookSheetViewModel;

	protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnAttachedToVisualTree(e);
		_top = TopLevel.GetTopLevel(this);
		if (_top != null)
		{
			_top.PropertyChanged += OnTopChanged;
			FitStage();
		}
		Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Background);
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		if (_top != null)
		{
			_top.PropertyChanged -= OnTopChanged;
			_top = null;
		}
		base.OnDetachedFromVisualTree(e);
	}

	private void OnTopChanged(object sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property == BoundsProperty || e.Property == TopLevel.ClientSizeProperty)
		{
			FitStage();
		}
	}

	/// <summary>The stage takes the window's height less its chrome, so the photo is as large as the window allows.</summary>
	private void FitStage()
	{
		if (_top != null)
		{
			Stage.Height = Math.Max(Stage.MinHeight, _top.ClientSize.Height - Chrome - (Vm?.HasFilmstrip == true ? FilmstripRoom : 0));
		}
	}

	private void OnThumbnailClick(object sender, RoutedEventArgs e)
	{
		if (e.Source is Button { DataContext: FilmstripItem item } && Vm is { } vm)
		{
			bool compare = _commandDown;
			// Used up by this click: Enter or Space on a thumbnail later picks it.
			_commandDown = false;
			if (compare)
			{
				vm.CompareWithCommand.Execute(item);
			}
			else
			{
				vm.PickCommand.Execute(item);
			}
			e.Handled = true;
		}
	}

	/// <summary>Command-plus, Command-minus and Command-0 (fit) zoom the picture in use.</summary>
	private bool TryZoomKey(KeyEventArgs e)
	{
		ZoomImage zoom = _active is { IsVisible: true } ? _active : QuickLookImage;
		switch (e.Key)
		{
			case Key.OemPlus or Key.Add:
				zoom.ZoomBy(1.25);
				return true;
			case Key.OemMinus or Key.Subtract:
				zoom.ZoomBy(0.8);
				return true;
			case Key.D0 or Key.NumPad0:
				zoom.Fit();
				return true;
			default:
				return false;
		}
	}

	private void OnKey(object sender, KeyEventArgs e)
	{
		QuickLookSheetViewModel vm = Vm;
		if (vm != null && e.KeyModifiers == KeyModifiers.Meta && TryZoomKey(e))
		{
			e.Handled = true;
			return;
		}
		if (vm == null || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox)
		{
			return;
		}
		switch (e.Key)
		{
			case Key.Left:
				vm.PreviousCommand.Execute(null);
				e.Handled = true;
				break;
			case Key.Right:
				vm.NextCommand.Execute(null);
				e.Handled = true;
				break;
			case Key.Space when e.Source is not Button:
				vm.Cancel();
				e.Handled = true;
				break;
		}
	}
}
