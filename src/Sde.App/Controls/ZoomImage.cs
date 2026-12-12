using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Sde.App.Controls;

/// <summary>
/// A picture fitted to its box that can be zoomed: <see cref="Zoom"/> 1 is "fit", larger scales it up and the scroll
/// view pans it (scroll wheel, trackpad, scroll bars). A pinch (on a touch screen or a trackpad) zooms and a double-click toggles fit and 100%.
/// Photo markup is baked into the bitmap, so the marks zoom with the photo and stay aligned.
/// shortcut: zooming keeps the scroll offset rather than the point under the pointer; anchor it if that feels off.
/// </summary>
public sealed class ZoomImage : ScrollViewer
{
	/// <summary>The most the picture is magnified, relative to fit.</summary>
	public const double MaxZoom = 8;

	public static readonly StyledProperty<IImage> SourceProperty = AvaloniaProperty.Register<ZoomImage, IImage>(nameof(Source));

	public static readonly StyledProperty<double> ZoomProperty = AvaloniaProperty.Register<ZoomImage, double>(nameof(Zoom), 1, coerce: (_, v) => Math.Clamp(v, 1, MaxZoom));

	private readonly Image _image = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
	private readonly LayoutTransformControl _box = new LayoutTransformControl();
	private double _pinchBase = double.NaN;

	static ZoomImage()
	{
		SourceProperty.Changed.AddClassHandler<ZoomImage>((z, _) => z._image.Source = z.Source);
		ZoomProperty.Changed.AddClassHandler<ZoomImage>((z, _) => z._box.LayoutTransform = new ScaleTransform(z.Zoom, z.Zoom));
	}

	public ZoomImage()
	{
		_box.Child = _image;
		Content = _box;
		HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
		VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		GestureRecognizers.Add(new PinchGestureRecognizer());
		AddHandler(PinchEvent, OnPinch);
		AddHandler(PinchEndedEvent, (_, _) => _pinchBase = double.NaN);
		// A Mac trackpad's pinch comes as a magnify gesture, not a touch pinch
		AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => Zoom *= 1 + e.Delta.X);
		AddHandler(DoubleTappedEvent, (_, _) => ToggleActualSize());
	}

	/// <summary>The picture; its name for VoiceOver is the one set on this control.</summary>
	public IImage Source
	{
		get => GetValue(SourceProperty);
		set => SetValue(SourceProperty, value);
	}

	/// <summary>1 is fit; up to <see cref="MaxZoom"/>.</summary>
	public double Zoom
	{
		get => GetValue(ZoomProperty);
		set => SetValue(ZoomProperty, value);
	}

	public void ZoomBy(double factor) => Zoom *= factor;

	public void Fit()
	{
		Zoom = 1;
		Offset = default;
	}

	/// <summary>The zoom at which one picture pixel is one point on screen (never below fit).</summary>
	private double ActualSizeZoom
	{
		get
		{
			if (_image.Source is not Bitmap bitmap || Bounds.Width <= 0 || Bounds.Height <= 0)
			{
				return 1;
			}
			double fit = Math.Min(Bounds.Width / bitmap.PixelSize.Width, Bounds.Height / bitmap.PixelSize.Height);
			return Math.Max(1, 1 / fit);
		}
	}

	/// <summary>Fit when zoomed, otherwise 100%: what a double-click does.</summary>
	public void ToggleActualSize()
	{
		if (Zoom > 1)
		{
			Fit();
		}
		else
		{
			Zoom = ActualSizeZoom;
		}
	}

	private void OnPinch(object sender, PinchEventArgs e)
	{
		if (double.IsNaN(_pinchBase))
		{
			_pinchBase = Zoom;
		}
		Zoom = _pinchBase * e.Scale;
	}

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == BoundsProperty)
		{
			// The picture is laid out at fit size; the scale transform then grows it past the box and the scroll view pans.
			_image.Width = Bounds.Width;
			_image.Height = Bounds.Height;
		}
	}
}
