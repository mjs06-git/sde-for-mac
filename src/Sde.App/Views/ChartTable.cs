using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;

namespace Sde.App.Views;

/// <summary>
/// A chart's data as a plain table, for people who would rather read the figures than see bars (and for VoiceOver):
/// column headings, then one row for each of the chart's <see cref="ChartBase.Rows"/>. It takes the place of the chart
/// while the chart's "Show as Table" button is on, and scrolls when the chart has more rows than fit.
/// </summary>
public sealed class ChartTable : ScrollViewer
{
	public static readonly StyledProperty<ChartBase> SourceProperty =
		AvaloniaProperty.Register<ChartTable, ChartBase>(nameof(Source));

	/// <summary>The chart whose rows are shown.</summary>
	public ChartBase Source
	{
		get => GetValue(SourceProperty);
		set => SetValue(SourceProperty, value);
	}

	protected override Type StyleKeyOverride => typeof(ScrollViewer);

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);
		if (change.Property == SourceProperty)
		{
			if (change.OldValue is ChartBase old)
			{
				old.DataChanged -= Rebuild;
			}
			if (change.NewValue is ChartBase source)
			{
				source.DataChanged += Rebuild;
			}
			Rebuild(this, EventArgs.Empty);
		}
		else if (change.Property == IsVisibleProperty && IsVisible)
		{
			Rebuild(this, EventArgs.Empty);
		}
	}

	/// <summary>Fills the table from the chart's rows as they are now.</summary>
	private void Rebuild(object sender, EventArgs e)
	{
		ChartBase source = Source;
		if (source == null || !IsVisible)
		{
			return;
		}
		IReadOnlyList<string> headers = source.Headers;
		Grid grid = new Grid { ColumnSpacing = Space("Space20"), RowSpacing = Space("Space4"), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
		for (int c = 0; c < headers.Count; c++)
		{
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
		}
		grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		for (int c = 0; c < headers.Count; c++)
		{
			grid.Children.Add(Cell(headers[c], 0, c, "secondary"));
		}
		IReadOnlyList<ChartRow> rows = source.Rows;
		for (int r = 0; r < rows.Count; r++)
		{
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
			grid.Children.Add(Cell(rows[r].Label, r + 1, 0));
			for (int c = 0; c < rows[r].Cells.Count; c++)
			{
				grid.Children.Add(Cell(rows[r].Cells[c], r + 1, c + 1, "num"));
			}
		}
		Content = grid;
	}

	private double Space(string key) => this.TryFindResource(key, out object value) && value is double d ? d : 8;

	private static TextBlock Cell(string text, int row, int column, string style = null)
	{
		TextBlock cell = new TextBlock { Text = text };
		if (style != null)
		{
			cell.Classes.Add(style);
		}
		Grid.SetRow(cell, row);
		Grid.SetColumn(cell, column);
		return cell;
	}
}
