using Avalonia.Controls;
using Sde.App.ViewModels.Sheets;

namespace Sde.App.Views;

/// <summary>Shows the report's temporary PDF in the app's native web view (macOS only; the caller checks first).</summary>
public partial class ReportPreviewSheetView : UserControl
{
	public ReportPreviewSheetView() => InitializeComponent();

	protected override void OnDataContextChanged(EventArgs e)
	{
		base.OnDataContextChanged(e);
		if (DataContext is ReportPreviewSheetViewModel vm)
		{
			string url = vm.Url;
			Web.AllowedUrl = new Uri(url);
			Web.Navigate(url);
		}
		else if (Web != null)
		{
			Web.AllowedUrl = null;
			Web.Navigate("about:blank");
		}
	}
}
