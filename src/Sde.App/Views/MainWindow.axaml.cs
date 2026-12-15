using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Styling;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sde.App.Controls;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Shell;
using Sde.App.ViewModels.Sheets;

namespace Sde.App.Views;

/// <summary>
/// The main window; also provides the app's dialogs: file pickers, confirmations (a sheet over the window) and
/// notifications (toasts at the bottom of the window).
/// </summary>
public partial class MainWindow : Window, IDialogs
{
	/// <summary>How many View menu items and ⌘ number keys come from the sidebar (⌘1 to ⌘9).</summary>
	private const int MaxPageShortcuts = 9;

	private readonly List<NativeMenuItem> _pageMenuItems = new();
	private readonly List<KeyBinding> _pageKeys = new();

	public MainWindow()
	{
		InitializeComponent();
		// Styles animate only under this class, so Reduce Motion (and the off-screen tests) get none.
		if (Motion.Enabled)
		{
			Classes.Add(Motion.Class);
		}
		this.FindControl<ItemsControl>("ToastList").ItemsSource = Toasts.Items;
		// The Mac sends no appearance change for Differentiate Without Color, so read it again on coming back from System Settings
		Activated += (_, _) => DifferentiateWithoutColor.Refresh();
		SetUpWindowDrops();
		SetUpSidebarReorder();
		AddHandler(KeyDownEvent, (_, e) =>
		{
			if (DataContext is MainViewModel { Jobs.IsExclusive: true })
			{
				e.Handled = true;
			}
		}, RoutingStrategies.Tunnel);
		// Tab always moves on; a sheet or the palette keeps Tab inside it and gives focus back when it closes.
		KeyboardFocus.Attach(this, "SheetLayer", "SheetCard", "PaletteLayer");
		ContentControl pages = this.FindControl<ContentControl>("PageHost");
		pages.TemplateApplied += (_, _) =>
		{
			if (pages.Presenter is Avalonia.Controls.Presenters.ContentPresenter presenter)
			{
				presenter.PropertyChanged += (_, e) =>
				{
					if (e.Property == Avalonia.Controls.Presenters.ContentPresenter.ChildProperty)
					{
						ShowPageToolbar(pages.Content, presenter.Child);
						FadeIn(presenter.Child);
					}
				};
			}
		};
	}

	/// <summary>Puts the open page's toolbar items (<see cref="PageChrome"/>) in the window's toolbar.</summary>
	private void ShowPageToolbar(object page, Control view)
	{
		ContentControl bar = this.FindControl<ContentControl>("PageToolbar");
		Control toolbar = view is null ? null : PageChrome.GetToolbar(view);
		bar.Content = null;
		bar.DataContext = toolbar == null ? null : page;
		bar.Content = toolbar;
	}

	/// <summary>The structures open in windows of their own (Open in New Window); set once the window has its view model.</summary>
	public StructureWindowHost StructureWindows { get; private set; }

	/// <summary>A page that opens fades in over the MotionFast time (only with motion on).</summary>
	private void FadeIn(Control view)
	{
		if (view is null || !Classes.Contains(Motion.Class) || !IsLoaded || this.FindResource("MotionFast") is not TimeSpan duration)
		{
			return;
		}
		Animation fade = new Animation
		{
			Duration = duration,
			Easing = new CubicEaseOut(),
			Children =
			{
				new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
				new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
			},
		};
		_ = fade.RunAsync(view);
	}

	/// <summary>The toasts shown at the bottom of the window (<see cref="Notify(string, string, bool)"/> adds one).</summary>
	public ToastHost Toasts { get; } = new ToastHost();

	// ───────────── Shell: the sidebar, the palette ─────────────

	/// <summary>
	/// Shows or hides the sidebar. With motion on, its width slides between nothing and its full width (the host clips
	/// it); otherwise, and in the tests, it simply appears or goes.
	/// </summary>
	private async void ShowSidebar(MainViewModel main, bool animate)
	{
		Panel host = this.FindControl<Panel>("SidebarHost");
		bool visible = main.IsSidebarVisible;
		if (!animate || !Classes.Contains(Motion.Class) || !IsLoaded || this.FindResource("MotionStandard") is not TimeSpan slideTime)
		{
			host.IsVisible = visible;
			return;
		}
		double full = main.SidebarWidth;
		Animation slide = new Animation
		{
			Duration = slideTime,
			Easing = new CubicEaseOut(),
			Children =
			{
				new KeyFrame { Cue = new Cue(0), Setters = { new Setter(WidthProperty, visible ? 0d : full) } },
				new KeyFrame { Cue = new Cue(1), Setters = { new Setter(WidthProperty, visible ? full : 0d) } },
			},
		};
		host.IsVisible = true;
		await slide.RunAsync(host);
		host.IsVisible = main.IsSidebarVisible;
	}

	/// <summary>A click outside the command palette closes it.</summary>
	private void OnPaletteScrimPressed(object sender, PointerPressedEventArgs e) => (DataContext as MainViewModel)?.Palette.Close();

	// ───────────── Files dropped anywhere on the window ─────────────

	/// <summary>The overlay shown while files are dragged over the window (added over everything, never hit-tested).</summary>
	private readonly DropOverlay _dropOverlay = new DropOverlay
	{
		IsVisible = false,
		Name = "DropOverlay",
		DataContext = new DropPlan(DropKind.None, "", "", Array.Empty<string>()),
	};

	/// <summary>The overlay, for tests.</summary>
	public DropOverlay DropOverlayView => _dropOverlay;

	/// <summary>
	/// Files can be dropped anywhere: while they are dragged over the window an overlay says what a drop would do, and a
	/// drop goes to <see cref="DropRouter"/>. Page drop zones (Import &amp; Export, Import Inspections or Parcels, the
	/// editor's photos) mark their events handled, so they take their own drops and the overlay stays out of their way.
	/// Nothing is taken while a sheet or the command palette shows.
	/// </summary>
	private void SetUpWindowDrops()
	{
		((Panel)Content).Children.Add(_dropOverlay);
		DragDrop.SetAllowDrop(this, true);
		AddHandler(DragDrop.DragEnterEvent, OnWindowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
		AddHandler(DragDrop.DragOverEvent, OnWindowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
		AddHandler(DragDrop.DragLeaveEvent, (_, _) => HideDropOverlay(), RoutingStrategies.Bubble, handledEventsToo: true);
		AddHandler(DragDrop.DropEvent, OnWindowDrop, RoutingStrategies.Bubble, handledEventsToo: true);
	}

	/// <summary>What a pinned structure or saved view being dragged to a new place carries (only within this window).</summary>
	private static readonly DataFormat<object> SidebarRowFormat = DataFormat.CreateInProcessFormat<object>("sde-sidebar-row");

	/// <summary>
	/// Pinned structures and saved views are reordered by dragging a row onto another of its kind (the row menu's Move Up
	/// and Move Down do the same from the keyboard). A press that moves past a few pixels is a drag, so a click still opens it.
	/// </summary>
	private void SetUpSidebarReorder()
	{
		DragDrop.SetAllowDrop(SourceList, true);
		static object RowUnder(object source) =>
			(source as Visual)?.FindAncestorOfType<Button>(includeSelf: true)?.DataContext is PinnedRowViewModel or SavedViewRowViewModel ? ((source as Visual).FindAncestorOfType<Button>(includeSelf: true)).DataContext : null;
		FileDragOut.AttachDragHandler(SourceList, RowUnder, async (row, press) =>
		{
			DataTransfer data = new DataTransfer();
			data.Add(DataTransferItem.Create(SidebarRowFormat, row));
			await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
		});
		SourceList.AddHandler(DragDrop.DragOverEvent, (_, e) =>
		{
			if (e.DataTransfer.TryGetValue(SidebarRowFormat) is object dragged)
			{
				object target = RowUnder(e.Source);
				e.DragEffects = target != null && target.GetType() == dragged.GetType() && !ReferenceEquals(target, dragged) ? DragDropEffects.Move : DragDropEffects.None;
				e.Handled = true;
			}
		});
		SourceList.AddHandler(DragDrop.DropEvent, (_, e) =>
		{
			if (e.DataTransfer.TryGetValue(SidebarRowFormat) is object dragged)
			{
				(DataContext as MainViewModel)?.MoveSidebarRow(dragged, RowUnder(e.Source));
				e.Handled = true;
			}
		});
	}

	/// <summary>The local paths of the files being dragged (none for text, or for files without a path).</summary>
	private static IReadOnlyList<string> DraggedPaths(DragEventArgs e) =>
		e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

	/// <summary>True when a sheet, the command palette or a database transition blocks window-level drops.</summary>
	private static bool DropsBlocked(MainViewModel main) => main.Sheets.HasSheet || main.Palette.IsOpen || main.Jobs.IsExclusive;

	private void OnWindowDragOver(object sender, DragEventArgs e)
	{
		if (FileDragOut.InProgress)
		{
			// Keep the editor's answer when a photo handle is dragged to another card.
			if (!e.Handled || e.DragEffects != DragDropEffects.Move || !e.DataTransfer.Contains(AssessmentEditorView.PhotoFormat))
			{
				e.DragEffects = DragDropEffects.None;
			}
			HideDropOverlay();
			return;
		}
		if (DataContext is not MainViewModel main || e.Handled)
		{
			// A page's own drop zone has it (its tint shows instead).
			HideDropOverlay();
			return;
		}
		e.Handled = true;
		IReadOnlyList<string> paths = DraggedPaths(e);
		DropPlan plan = DropsBlocked(main) || paths.Count == 0 ? null : main.Drops.Plan(paths);
		if (plan == null || plan.Kind == DropKind.None)
		{
			e.DragEffects = DragDropEffects.None;
			HideDropOverlay();
			return;
		}
		e.DragEffects = plan.CanDrop ? DragDropEffects.Copy : DragDropEffects.None;
		_dropOverlay.DataContext = plan;
		_dropOverlay.IsVisible = true;
	}

	/// <summary>Hides the overlay. Its plan stays, so its bindings never see the window's view model.</summary>
	private void HideDropOverlay() => _dropOverlay.IsVisible = false;

	private async void OnWindowDrop(object sender, DragEventArgs e)
	{
		HideDropOverlay();
		if (FileDragOut.InProgress || e.Handled || DataContext is not MainViewModel main || DropsBlocked(main))
		{
			return;
		}
		e.Handled = true;
		IReadOnlyList<string> paths = DraggedPaths(e);
		if (paths.Count > 0)
		{
			await main.Drops.DropAsync(paths);
		}
	}

	// ───────────── Edit menu: acts on the text box that has the cursor ─────────────

	private TextBox FocusedTextBox => FocusManager?.GetFocusedElement() as TextBox;

	private void OnUndo(object sender, EventArgs e)
	{
		if (FocusedTextBox is TextBox box && box.CanUndo)
		{
			box.Undo();
		}
		else
		{
			(DataContext as MainViewModel)?.UndoCommand.Execute(null);
		}
	}

	private void OnRedo(object sender, EventArgs e)
	{
		if (FocusedTextBox is TextBox box && box.CanRedo)
		{
			box.Redo();
		}
		else
		{
			(DataContext as MainViewModel)?.RedoCommand.Execute(null);
		}
	}

	private void OnCut(object sender, EventArgs e) => FocusedTextBox?.Cut();

	private void OnCopy(object sender, EventArgs e) => FocusedTextBox?.Copy();

	private void OnPaste(object sender, EventArgs e) => FocusedTextBox?.Paste();

	private void OnSelectAll(object sender, EventArgs e) => FocusedTextBox?.SelectAll();

	// ───────────── Window menu ─────────────

	private void OnMinimize(object sender, EventArgs e) => WindowState = WindowState.Minimized;

	private void OnZoom(object sender, EventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

	/// <summary>Window, then Bring All to Front. Avalonia's menu has no built-in item for it, so this raises the app's own windows.</summary>
	private void OnBringAllToFront(object sender, EventArgs e)
	{
		foreach (Window w in (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Windows ?? new[] { this }.ToList())
		{
			w.Activate();
		}
		Activate();
	}

	// ───────────── File, then Open Recent ─────────────

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (DataContext is MainViewModel main)
		{
			AddPageShortcuts(main);
			ShowSidebar(main, animate: false);
			Closed += (_, _) =>
			{
				main.CancelLayoutSave();
				main.Editor?.Photos.Clear();
			};
			// Structure windows share these services; they close with this window and when another database replaces the open one.
			StructureWindows = new StructureWindowHost(main.Services);
			main.StructureWindowOpener = id => StructureWindows.Open(id);
			main.Services.DatabaseChanged += StructureWindows.CloseAll;
			Closed += (_, _) => StructureWindows.CloseAll();
			// The Edit menu leaves Undo on while a text box has the cursor (it undoes its own typing).
			GotFocus += (_, _) => main.SetTextFocused(FocusedTextBox != null);
			// Others' saves are checked for while the window is active (and at once when it becomes active).
			Activated += (_, _) => main.WindowActivated(true);
			Deactivated += (_, _) => main.WindowActivated(false);
			main.PropertyChanged += (_, args) =>
			{
				if (args.PropertyName == nameof(MainViewModel.RecentDatabases))
				{
					RebuildRecent(main);
				}
				else if (args.PropertyName == nameof(MainViewModel.IsSidebarVisible))
				{
					ShowSidebar(main, animate: true);
				}
			};
			RebuildRecent(main);
		}
	}

	/// <summary>
	/// View › the sidebar's pages, in its order, with ⌘1 to ⌘9 (also as key bindings, for where there is no menu bar), so
	/// the menu and the keys always match the sidebar.
	/// </summary>
	private void AddPageShortcuts(MainViewModel main)
	{
		NativeMenu view = NativeMenu.GetMenu(this)?.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == "View")?.Menu;
		foreach (NativeMenuItem old in _pageMenuItems)
		{
			view?.Items.Remove(old);
		}
		foreach (KeyBinding old in _pageKeys)
		{
			KeyBindings.Remove(old);
		}
		_pageMenuItems.Clear();
		_pageKeys.Clear();
		int at = 0;
		foreach (NavItemViewModel item in main.SidebarItems.Where(i => i.Number is >= 1 and <= MaxPageShortcuts))
		{
			KeyGesture gesture = new KeyGesture((Key)((int)Key.D0 + item.Number), KeyModifiers.Meta);
			NativeMenuItem menuItem = new NativeMenuItem(item.Title) { Gesture = gesture, Command = main.ShowCommand, CommandParameter = item.Page };
			view?.Items.Insert(at++, menuItem);
			_pageMenuItems.Add(menuItem);
			KeyBinding key = new KeyBinding { Gesture = gesture, Command = main.ShowCommand, CommandParameter = item.Page };
			KeyBindings.Add(key);
			_pageKeys.Add(key);
		}
		if (view != null && at > 0)
		{
			NativeMenuItemSeparator separator = new NativeMenuItemSeparator();
			view.Items.Insert(at, separator);
			_pageMenuItems.Add(separator);
		}
	}

	/// <summary>The recent databases as menu items, for File, then Open Recent and for the Dock icon's menu.</summary>
	internal static List<NativeMenuItem> RecentItems(MainViewModel main)
	{
		List<NativeMenuItem> items = main.RecentDatabases
			.Select(path =>
			{
				NativeMenuItem item = new NativeMenuItem(Path.GetFileName(path)) { CommandParameter = path, ToolTip = path };
				// Imports replace Settings without rebuilding the recent databases menus.
				item.Bind(NativeMenuItem.CommandProperty, new Binding($"{nameof(MainViewModel.Settings)}.{nameof(SettingsViewModel.OpenRecentCommand)}") { Source = main });
				return item;
			})
			.ToList();
		if (items.Count == 0)
		{
			items.Add(new NativeMenuItem("No Recent Databases") { IsEnabled = false });
		}
		return items;
	}

	private void RebuildRecent(MainViewModel main)
	{
		// The Dock icon's menu (macOS) lists the same databases, and is kept in step with them.
		if (Application.Current != null)
		{
			// Refilled in place: setting a second menu makes Avalonia's macOS exporter throw ("The menu being updated
			// does not match") on every database switch.
			NativeMenu dock = NativeDock.GetMenu(Application.Current);
			if (dock == null)
			{
				dock = new NativeMenu();
				NativeDock.SetMenu(Application.Current, dock);
			}
			dock.Items.Clear();
			RecentItems(main).ForEach(dock.Items.Add);
		}
		NativeMenu menu = NativeMenu.GetMenu(this)?.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == "File")?.Menu?
			.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == "Open Recent")?.Menu;
		if (menu == null)
		{
			return;
		}
		menu.Items.Clear();
		RecentItems(main).ForEach(menu.Items.Add);
	}

	// ───────────── Remembering where the window was ─────────────

	/// <summary>Puts the window where it was last time, if that is still on a screen.</summary>
	public void Restore(WindowPlacement placement)
	{
		if (placement == null || placement.Width < MinWidth || placement.Height < MinHeight)
		{
			return;
		}
		PixelPoint at = new PixelPoint(placement.X, placement.Y);
		bool onScreen = Screens.All.Any(screen => screen.WorkingArea.Contains(at));
		Width = placement.Width;
		Height = placement.Height;
		if (onScreen)
		{
			WindowStartupLocation = WindowStartupLocation.Manual;
			Position = at;
		}
		if (placement.Maximized)
		{
			WindowState = WindowState.Maximized;
		}
	}

	public WindowPlacement Placement() => new WindowPlacement
	{
		X = Position.X,
		Y = Position.Y,
		Width = Bounds.Width,
		Height = Bounds.Height,
		Maximized = WindowState == WindowState.Maximized,
	};

	public async Task<IReadOnlyList<string>> PickFilesAsync(string title, bool multiple, string filterName, params string[] patterns)
	{
		IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = title,
			AllowMultiple = multiple,
			FileTypeFilter = patterns.Length == 0 ? null : new[] { new FilePickerFileType(filterName) { Patterns = patterns } },
		});
		return files.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToList();
	}

	public async Task<string> PickFolderAsync(string title)
	{
		IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
		return folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
	}

	public async Task<string> SaveFileAsync(string title, string suggestedName, string filterName, string extension)
	{
		IStorageFile file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = title,
			SuggestedFileName = suggestedName,
			DefaultExtension = extension,
			FileTypeChoices = new[] { new FilePickerFileType(filterName) { Patterns = new[] { "*." + extension } } },
		});
		return file?.TryGetLocalPath();
	}

	/// <summary>Asks a question in a small sheet over the window; true when the user confirms.</summary>
	public async Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive = false)
	{
		if (DataContext is not MainViewModel main)
		{
			return false;
		}
		object answer = await main.Sheets.ShowAsync(new ConfirmSheetViewModel(title, message, confirmText, destructive));
		return answer is true;
	}

	/// <summary>A toast at the bottom of the window: a few seconds for news, longer for an error.</summary>
	public void Notify(string title, string message, bool isError = false) =>
		Toasts.Show(title, message, isError ? Tone.Danger : Tone.Success);

	/// <summary>A toast with a button (such as Undo) that runs <paramref name="action"/>.</summary>
	public void Notify(string title, string message, string actionText, Action action, bool isError = false) =>
		Toasts.Show(title, message, isError ? Tone.Danger : Tone.Success, actionText, action);

	public void Open(string path) => Process.Start(new ProcessStartInfo("open") { ArgumentList = { path }, UseShellExecute = false });

	public bool CanPreviewPdf => Controls.MacWebView.IsSupportedFor(this);

	public void Reveal(string path) => Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", path }, UseShellExecute = false });

	public Task CopyTextAsync(string text) => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
}

/// <summary>Small converters for the window's sheets.</summary>
public static class SheetConverters
{
	public static readonly IValueConverter DetailsToggle = new FuncValueConverter<bool, string>(shown => shown ? "Hide details" : "Show details");

	/// <summary>True when the sheet size equals the parameter ("Small", "Medium" or "Large"), for the sheet chrome's width class.</summary>
	public static readonly IValueConverter IsSize = new FuncValueConverter<SheetSize, string, bool>((size, name) => size.ToString() == name);

	/// <summary>True for the setup checklist and What's New, which show their own large title in place of the chrome's.</summary>
	public static readonly IValueConverter IsWelcome = new FuncValueConverter<SheetViewModel, bool>(sheet => sheet is SetupChecklistSheetViewModel or WhatsNewSheetViewModel);

	/// <summary>True when both values are the same object (a walkthrough page and the page being read).</summary>
	public static readonly IMultiValueConverter Same = new FuncMultiValueConverter<object, bool>(values =>
	{
		List<object> all = values.ToList();
		return all.Count == 2 && all[0] != null && ReferenceEquals(all[0], all[1]);
	});

	/// <summary>An item's place in its list, counting from 1 ("" when it is not in it): the walkthrough's step numbers.</summary>
	public static readonly IMultiValueConverter Number = new FuncMultiValueConverter<object, string>(values =>
	{
		List<object> all = values.ToList();
		int index = all.Count == 2 && all[1] is System.Collections.IList list ? list.IndexOf(all[0]) : -1;
		return index < 0 ? "" : (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
	});
}
