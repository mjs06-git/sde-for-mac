using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;

namespace Sde.App.Views;

public partial class AssessmentEditorView : UserControl
{
	private AssessmentEditorViewModel _subscribed;

	public AssessmentEditorView()
	{
		InitializeComponent();
		// Photos can be dropped anywhere on the editor (the Photos step shows the drop zone).
		DragDrop.SetAllowDrop(this, true);
		AddHandler(DragDrop.DragOverEvent, OnDragOver);
		AddHandler(DragDrop.DropEvent, OnDrop);
		// Seen before the slider handles arrow keys itself.
		AddHandler(KeyDownEvent, OnSliderKey, RoutingStrategies.Tunnel);
		// Seen before the box (a one-line text box takes Return itself); date and number boxes are left to commit first.
		AddHandler(KeyDownEvent, OnEnterKey, RoutingStrategies.Tunnel);
		// Seen before a text box could use ⌘D.
		AddHandler(KeyDownEvent, OnRepeatKey, RoutingStrategies.Tunnel);
		// Paste (⌘V or Edit, Paste) in a damage box fills it and the rows below from a pasted column.
		AddHandler(TextBox.PastingFromClipboardEvent, OnPasteDamage);
		// Photos are reordered by dragging them by their handle.
		AddHandler(PointerPressedEvent, OnPhotoHandlePressed, RoutingStrategies.Tunnel);
		// A photo's picture can be dragged out to Finder or an email too (a click still opens it).
		FileDragOut.Attach(this, c => c is Image && PhotoOf(c) is PhotoViewModel p ? new[] { p.Path } : null, c => PhotoOf(c)?.Description);
	}

	/// <summary>What a photo being dragged to a new place carries (only within this window).</summary>
	internal static readonly DataFormat<PhotoViewModel> PhotoFormat = DataFormat.CreateInProcessFormat<PhotoViewModel>("sde-photo");

	/// <summary>Starts dragging a photo when its handle is pressed.</summary>
	private async void OnPhotoHandlePressed(object sender, PointerPressedEventArgs e)
	{
		if (e.Source is not Control source || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
		{
			return;
		}
		Control handle = source.Classes.Contains("dragHandle") ? source : source.FindAncestorOfType<Border>(includeSelf: false) is Border b && b.Classes.Contains("dragHandle") ? b : null;
		if (handle?.DataContext is not PhotoViewModel photo)
		{
			return;
		}
		// The handle reorders within the window, and the same drag carries the file out to Finder or an email. Reordering
		// needs Move, and Finder may move what it is given, so it always gets a copy, never the stored photo.
		await FileDragOut.StartAsync(this, e, new[] { photo.Path }, photo.Description,
			DataTransferItem.Create(PhotoFormat, photo), DragDropEffects.Move | DragDropEffects.Copy);
	}

	/// <summary>The photo whose card contains <paramref name="c"/>, if any.</summary>
	private static PhotoViewModel PhotoOf(Control c) =>
		c.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(x => x.Classes.Contains("photoCard"))?.DataContext as PhotoViewModel;

	/// <summary>The drop position for a photo being reordered in this editor, or -1.</summary>
	private int ReorderTarget(DragEventArgs e, PhotoViewModel dragged) =>
		!dragged.IsDefault && e.Source is Control control && PhotoOf(control) is PhotoViewModel target
			&& target != dragged && Vm is AssessmentEditorViewModel vm && vm.Photos.Contains(dragged)
			? vm.Photos.IndexOf(target) : -1;

	private AssessmentEditorViewModel Vm => DataContext as AssessmentEditorViewModel;

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_subscribed != null)
		{
			_subscribed.PropertyChanged -= OnVmPropertyChanged;
			_subscribed.FocusFieldRequested -= FocusField;
		}
		_subscribed = Vm;
		if (_subscribed != null)
		{
			_subscribed.PropertyChanged += OnVmPropertyChanged;
			_subscribed.FocusFieldRequested += FocusField;
		}
	}

	private void OnVmPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
	{
		if (args.PropertyName == nameof(AssessmentEditorViewModel.SelectedSection))
		{
			this.FindControl<ScrollViewer>("StepScroller")?.ScrollToHome();
		}
	}

	/// <summary>
	/// Puts the cursor in a field's input and scrolls it into view. Runs after the step has been laid out, since
	/// choosing an issue usually switches steps first.
	/// </summary>
	private void FocusField(FieldViewModel field)
	{
		Dispatcher.UIThread.Post(() =>
		{
			Control holder = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => ReferenceEquals(c.DataContext, field) && c.IsEffectivelyVisible);
			if (holder == null)
			{
				return;
			}
			Control input = holder.GetVisualDescendants().OfType<Control>()
				.FirstOrDefault(c => c.Focusable && c.IsEffectivelyEnabled && c is TextBox or ComboBox or CheckBox or NumericUpDown);
			holder.BringIntoView();
			(input ?? holder).Focus(NavigationMethod.Tab);
		}, DispatcherPriority.Background);
	}

	/// <summary>Return in a one-line box or a closed drop-down goes to the next field in the step. Notes keep Return for a new line.</summary>
	private void OnEnterKey(object sender, KeyEventArgs e)
	{
		if (e.Handled || e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || e.Source is not Control source || this.FindControl<ScrollViewer>("StepScroller") is not ScrollViewer step
			|| source.FindAncestorOfType<Controls.DateField>() != null || source.GetVisualAncestors().OfType<ComboBox>().Any(c => c.IsDropDownOpen))
		{
			return;
		}
		if (source is not (TextBox { AcceptsReturn: false } or ComboBox { IsDropDownOpen: false }))
		{
			return;
		}
		// The boxes in the step, in the order they are laid out (each field's info button is skipped).
		List<Control> stops = step.GetVisualDescendants().OfType<Control>()
			.Where(c => c is TextBox or ComboBox or CheckBox && c.Focusable && c.IsEffectivelyEnabled && c.IsEffectivelyVisible && c.FindAncestorOfType<ComboBox>() == null)
			.ToList();
		int at = stops.IndexOf(source);
		if (at >= 0 && at + 1 < stops.Count)
		{
			stops[at + 1].Focus(NavigationMethod.Tab);
			stops[at + 1].BringIntoView();
			e.Handled = true;
		}
	}

	private async void OnPasteDamage(object sender, RoutedEventArgs e)
	{
		if (e.Source is not TextBox box || box.FindAncestorOfType<NumericUpDown>()?.DataContext is not ElementRowViewModel row || Vm == null)
		{
			return;
		}
		e.Handled = true;
		string text = TopLevel.GetTopLevel(this)?.Clipboard is IClipboard clipboard ? await clipboard.TryGetTextAsync() : null;
		Vm.PasteDamage(row, text);
	}

	/// <summary>⌘D fills the focused field with the last value entered for it.</summary>
	private void OnRepeatKey(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.D || e.KeyModifiers != KeyModifiers.Meta || e.Source is not Control source || Vm == null)
		{
			return;
		}
		if (source.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<FieldViewModel>().FirstOrDefault() is FieldViewModel field)
		{
			e.Handled = Vm.RepeatLastValue(field);
		}
	}

	/// <summary>On a damage slider, 0 to 4 jump to 0, 25, 50, 75 and 100 percent.</summary>
	private void OnSliderKey(object sender, KeyEventArgs e)
	{
		if (e.KeyModifiers != KeyModifiers.None || e.Source is not Control source)
		{
			return;
		}
		Slider slider = source as Slider ?? source.FindAncestorOfType<Slider>();
		if (slider == null)
		{
			return;
		}
		int? step = e.Key switch
		{
			Key.D0 or Key.NumPad0 => 0,
			Key.D1 or Key.NumPad1 => 1,
			Key.D2 or Key.NumPad2 => 2,
			Key.D3 or Key.NumPad3 => 3,
			Key.D4 or Key.NumPad4 => 4,
			_ => null,
		};
		if (step is int n)
		{
			slider.Value = slider.Minimum + (slider.Maximum - slider.Minimum) * n / 4;
			e.Handled = true;
		}
	}

	/// <summary>The photos among the files being dragged (other files are left to the window's drop handling).</summary>
	private static string[] DraggedImages(DragEventArgs e) => (e.DataTransfer.TryGetFiles() ?? Array.Empty<IStorageItem>())
		.Select(f => f.TryGetLocalPath())
		.Where(p => p != null && AssessmentEditorViewModel.PhotoPatterns.Any(pat => p.EndsWith(pat[1..], StringComparison.OrdinalIgnoreCase)))
		.ToArray();

	private void OnDragOver(object sender, DragEventArgs e)
	{
		if (e.DataTransfer.TryGetValue(PhotoFormat) is PhotoViewModel dragged)
		{
			e.DragEffects = ReorderTarget(e, dragged) >= 0 ? DragDropEffects.Move : DragDropEffects.None;
			e.Handled = true;
			return;
		}
		if (FileDragOut.InProgress)
		{
			e.DragEffects = DragDropEffects.None;
			e.Handled = true;
			return;
		}
		// Photos are this view's (handled, so the window's overlay stays away); anything else goes on to the window.
		if (DraggedImages(e).Length > 0)
		{
			e.DragEffects = DragDropEffects.Copy;
			e.Handled = true;
		}
	}

	private async void OnDrop(object sender, DragEventArgs e)
	{
		if (e.DataTransfer.TryGetValue(PhotoFormat) is PhotoViewModel dragged)
		{
			int target = ReorderTarget(e, dragged);
			e.DragEffects = target >= 0 ? DragDropEffects.Move : DragDropEffects.None;
			e.Handled = true;
			if (target >= 0)
			{
				Vm.MovePhotoTo(dragged, target);
			}
			return;
		}
		if (FileDragOut.InProgress)
		{
			e.DragEffects = DragDropEffects.None;
			e.Handled = true;
			return;
		}
		string[] images = DraggedImages(e);
		if (images.Length == 0 || Vm == null)
		{
			return;
		}
		e.Handled = true;
		AssessmentEditorViewModel vm = Vm;
		if (images.Length > 0 && vm.Sections.OfType<PhotosSectionViewModel>().FirstOrDefault() is PhotosSectionViewModel photos)
		{
			vm.SelectedSection = photos;
		}
		await vm.AddPhotosAsync(images);
	}
}
