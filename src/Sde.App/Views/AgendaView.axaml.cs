using Avalonia.Controls;
using Avalonia.Input;
using Sde.App.ViewModels;

namespace Sde.App.Views;

/// <summary>The Agenda page: what is overdue and coming up, by week and month, each row opening its case or assessment.</summary>
public partial class AgendaView : UserControl
{
	public AgendaView() => InitializeComponent();

	/// <summary>A click on a row shows it in the inspector; a double-click opens it.</summary>
	private void OnEntryDoubleTapped(object sender, TappedEventArgs e)
	{
		if (sender is Control { DataContext: AgendaEntryViewModel row } && row.Open.CanExecute(row))
		{
			row.Open.Execute(row);
		}
	}
}
