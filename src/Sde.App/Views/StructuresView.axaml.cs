using Avalonia.Collections;
using Avalonia.Controls.Templates;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.Layout;
using Sde.App.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sde.App.ViewModels;

namespace Sde.App.Views;

public partial class StructuresView : UserControl
{
	private StructuresViewModel _subscribed;

	/// <summary>Each column's header text, as written in the view (the sorted one also shows a caret).</summary>
	private readonly Dictionary<DataGridColumn, string> _headers = new();
	/// <summary>The right-aligned header template of each numeric column (it is dropped while the column shows the sorted caret).</summary>
	private readonly Dictionary<DataGridColumn, IDataTemplate> _numericHeaders = new();

	public StructuresView()
	{
		InitializeComponent();
		// A right-click selects the row first, so the row menu acts on the row that was clicked.
		Grid.AddHandler(PointerPressedEvent, OnGridPointerPressed, RoutingStrategies.Tunnel);
	}

	/// <summary>The column and row of the cell last right-clicked, for the cell commands in the row menu.</summary>
	private string _cellKey;

	private StructureRowViewModel _cellRow;

	private string CellText => StructuresViewModel.CellText(_cellRow, _cellKey);

	private StructuresViewModel Vm => (StructuresViewModel)DataContext;

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (_subscribed != null)
		{
			_subscribed.FocusSearchRequested -= FocusSearch;
			_subscribed.ColumnsChanged -= ApplyColumns;
			_subscribed.PropertyChanged -= OnVmPropertyChanged;
			_subscribed.FilterEditRequested -= OpenChipEditor;
		}
		_subscribed = DataContext as StructuresViewModel;
		if (_subscribed != null)
		{
			_subscribed.FocusSearchRequested += FocusSearch;
			_subscribed.ColumnsChanged += ApplyColumns;
			_subscribed.PropertyChanged += OnVmPropertyChanged;
			_subscribed.FilterEditRequested += OpenChipEditor;
			ApplyColumns();
			ApplyGroups();
		}
	}

	private void OnVmPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(StructuresViewModel.SortKey) or nameof(StructuresViewModel.SortDescending))
		{
			ApplyColumns();
		}
		else if (e.PropertyName == nameof(StructuresViewModel.IsGrouped))
		{
			ApplyGroups();
		}
	}

	/// <summary>Grouped: the table reads the rows through a collection view that groups them by the row's Group; otherwise it reads the rows as they are.</summary>
	private void ApplyGroups()
	{
		if (Vm.IsGrouped)
		{
			DataGridCollectionView view = new DataGridCollectionView(Vm.Rows);
			view.GroupDescriptions.Add(new DataGridPathGroupDescription(nameof(StructureRowViewModel.Group)));
			Grid.ItemsSource = view;
		}
		else
		{
			Grid.Bind(DataGrid.ItemsSourceProperty, new Avalonia.Data.Binding(nameof(StructuresViewModel.Rows)));
		}
	}

	/// <summary>Shows the chosen columns and marks the sorted one with a caret (up for ascending, down for descending).</summary>
	private void ApplyColumns()
	{
		if (Vm == null)
		{
			return;
		}
		foreach (DataGridColumn c in Grid.Columns)
		{
			string key = c.SortMemberPath;
			if (key == null)
			{
				continue;
			}
			c.IsVisible = Vm.IsColumnVisible(key);
			if (!_headers.TryGetValue(c, out string text))
			{
				text = c.Header as string;
				_headers[c] = text;
				if (c.HeaderTemplate != null)
				{
					_numericHeaders[c] = c.HeaderTemplate;
				}
			}
			bool sorted = Vm.SortKey == key;
			bool numeric = _numericHeaders.TryGetValue(c, out IDataTemplate numericHeader);
			c.HeaderTemplate = sorted ? null : numericHeader;
			c.Header = sorted ? SortedHeader(text, Vm.SortDescending, numeric) : text;
		}
	}

	/// <summary>A sorted column's header: its text and a caret in the accent colour.</summary>
	private static Control SortedHeader(string text, bool descending, bool numeric) => new StackPanel
	{
		HorizontalAlignment = numeric ? HorizontalAlignment.Right : HorizontalAlignment.Left,
		Orientation = Orientation.Horizontal,
		Spacing = 4,
		Children =
		{
			new TextBlock { Text = text, Classes = { "sortedHeader" }, VerticalAlignment = VerticalAlignment.Center },
			new Icon { Kind = descending ? "CaretDown" : "CaretUp", Size = 12, Classes = { "accent" }, VerticalAlignment = VerticalAlignment.Center },
		},
	};

	/// <summary>Header clicks sort in the view model (so the list's order is also the order reports print in).</summary>
	private void OnSorting(object sender, DataGridColumnEventArgs e)
	{
		e.Handled = true;
		if (e.Column.SortMemberPath is string key)
		{
			Vm.SortBy(key);
		}
	}

	/// <summary>⌘F: the toolbar's search field (it filters this list).</summary>
	private void FocusSearch()
	{
		TextBox box = TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "SearchBox");
		box?.Focus();
		box?.SelectAll();
	}

	private void OnGridPointerPressed(object sender, PointerPressedEventArgs e)
	{
		if (!e.GetCurrentPoint(Grid).Properties.IsRightButtonPressed || e.Source is not Control source)
		{
			return;
		}
		DataGridRow gridRow = source.FindAncestorOfType<DataGridRow>(includeSelf: true);
		if (gridRow?.DataContext is StructureRowViewModel row)
		{
			Vm.Selected = row;
		}
		_cellRow = Vm.Selected;
		_cellKey = ColumnKeyOf(gridRow, source.FindAncestorOfType<DataGridCell>(includeSelf: true));
		foreach (MenuItem item in Grid.ContextMenu!.Items.OfType<MenuItem>())
		{
			if (item.Name == "FilterByValueItem")
			{
				item.IsEnabled = StructuresViewModel.CanFilterByValue(_cellRow, _cellKey);
			}
			else if (item.Name == "CopyCellItem")
			{
				item.IsEnabled = CellText.Length > 0;
			}
		}
	}

	/// <summary>The sort key of the column a cell is in: a row has a cell for every column (hidden ones too), in column order.</summary>
	private string ColumnKeyOf(DataGridRow row, DataGridCell cell)
	{
		if (row == null || cell == null)
		{
			return null;
		}
		List<DataGridCell> cells = row.GetVisualDescendants().OfType<DataGridCell>().ToList();
		List<DataGridColumn> columns = Grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
		int index = cells.IndexOf(cell);
		return index >= 0 && index < columns.Count ? columns[index].SortMemberPath : null;
	}

	private void OnFilterByValue(object sender, RoutedEventArgs e) => Vm.FilterByValue(_cellRow, _cellKey);

	private async void OnCopyCell(object sender, RoutedEventArgs e)
	{
		if (CellText is { Length: > 0 } text && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
		{
			await clipboard.SetTextAsync(text);
		}
	}

	private void OnRowDoubleTapped(object sender, TappedEventArgs e)
	{
		if (Vm.Selected != null && e.Source is Control c && c.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) == null)
		{
			// The Status and Team cells change in place; any other cell opens the structure.
			if (c.FindAncestorOfType<ComboBox>(includeSelf: true) != null)
			{
				return;
			}
			string column = c.GetSelfAndVisualAncestors().OfType<Panel>().Select(p => p.Tag as string).FirstOrDefault(t => t is "Status" or "Team");
			if (column != null)
			{
				BeginEdit(Vm.Selected, column);
				return;
			}
			Vm.OpenCommand.Execute(Vm.Selected);
		}
	}

	/// <summary>Shows the cell's choices and opens them.</summary>
	private void BeginEdit(StructureRowViewModel row, string column)
	{
		Vm.BeginEdit(row, column);
		Dispatcher.UIThread.Post(() =>
		{
			ComboBox box = Grid.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(b => b.DataContext == row && b.IsVisible);
			if (box != null)
			{
				if (column == "Team")
				{
					box.ItemsSource = Vm.TeamChoices;
				}
				box.Focus();
				box.IsDropDownOpen = true;
			}
		}, DispatcherPriority.Background);
	}

	private void OnStatusChosen(object sender, SelectionChangedEventArgs e)
	{
		if (sender is ComboBox { DataContext: StructureRowViewModel row } box && e.AddedItems.Count == 1)
		{
			string choice = (string)e.AddedItems[0];
			box.SelectedItem = null;
			_ = Vm.ChangeStatusAsync(row, choice);
		}
	}

	private void OnTeamChosen(object sender, SelectionChangedEventArgs e)
	{
		if (sender is ComboBox { DataContext: StructureRowViewModel row } box && e.AddedItems.Count == 1)
		{
			string choice = (string)e.AddedItems[0];
			box.SelectedItem = null;
			Vm.ChangeTeam(row, choice);
		}
	}

	/// <summary>The choices closed without one picked (Escape, or a click elsewhere): the cell is text again.</summary>
	private void OnChoiceClosed(object sender, EventArgs e) => Vm.EndEdit();

	/// <summary>Add Filter, then a field: the menu closes (the new chip's editor opens instead).</summary>
	private void OnAddFilterClick(object sender, RoutedEventArgs e) => AddFilterButton.Flyout?.Hide();

	/// <summary>Opens the editor under a filter's chip (after Add Filter made it).</summary>
	private void OpenChipEditor(string key)
	{
		Dispatcher.UIThread.Post(() =>
		{
			Button label = FilterChipList.GetVisualDescendants().OfType<Button>()
				.FirstOrDefault(b => b.Classes.Contains("filterChipLabel") && (b.DataContext as FilterChipViewModel)?.Key == key);
			label?.Flyout?.ShowAt(label);
		}, DispatcherPriority.Background);
	}

	private static string ChipKey(object sender) => ((sender as FlyoutBase)?.Target?.DataContext as FilterChipViewModel)?.Key;

	/// <summary>A chip's editor opened: the chip stays while it is edited.</summary>
	private void OnChipEditorOpened(object sender, EventArgs e)
	{
		if (ChipKey(sender) is string key)
		{
			Vm?.BeginEditFilter(key);
		}
	}

	/// <summary>A chip's editor closed: a chip left with no value goes.</summary>
	private void OnChipEditorClosed(object sender, EventArgs e)
	{
		if (ChipKey(sender) is string key)
		{
			Vm?.DropPendingFilter(key);
		}
	}

	/// <summary>Add Tag opened: the cursor goes in its name box, ready to type.</summary>
	private void OnAddTagOpened(object sender, EventArgs e)
	{
		Dispatcher.UIThread.Post(() =>
		{
			TextBox box = ((sender as Flyout)?.Content as Control)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()
				?? (sender as Flyout)?.Content as TextBox;
			box?.Focus();
		}, DispatcherPriority.Background);
	}

	/// <summary>Return in Add Tag's box: the one tag that matches, or a new tag with that name.</summary>
	private void OnTagQueryKeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter || Vm == null)
		{
			return;
		}
		if (Vm.CanCreateTag)
		{
			Vm.CreateTagForSelectedCommand.Execute(null);
		}
		else if (Vm.TagSuggestions.Count > 0)
		{
			Vm.AddTagToSelectedCommand.Execute(Vm.TagSuggestions[0]);
		}
		e.Handled = true;
	}

	private void OnListKeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Enter && Vm.Selected != null && e.Source is not ComboBox)
		{
			// Return changes the Status or Team cell the keyboard is on; anywhere else it opens the structure.
			if (Grid.CurrentColumn?.SortMemberPath is "Status" or "Team")
			{
				BeginEdit(Vm.Selected, Grid.CurrentColumn.SortMemberPath);
			}
			else
			{
				Vm.OpenCommand.Execute(Vm.Selected);
			}
			e.Handled = true;
		}
	}
}
