using Avalonia.Controls;

namespace Sde.App.Views;

/// <summary>
/// Buttons, fields, chips, badges, the result card, the staff gauge and the empty state in their states, for the snapshot
/// tests and for developers. It is compiled into every build so the Release test run can snapshot it, but only a Debug
/// build opens it (<c>dotnet run --project src/Sde.App -- --gallery</c>).
/// </summary>
public partial class ComponentGalleryView : UserControl
{
	public ComponentGalleryView() => InitializeComponent();
}
