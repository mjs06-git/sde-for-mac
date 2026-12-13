using Avalonia.Controls;
using Avalonia.VisualTree;
using Sde.App.ViewModels;

namespace Sde.App.Views;

/// <summary>The case file page: one structure across every event.</summary>
public partial class CaseFileView : UserControl
{
	public CaseFileView()
	{
		InitializeComponent();
		// A letter's line can be dragged out to Finder or an email (when the file is still where it was written).
		FileDragOut.Attach(this, c => c.FindAncestorOfType<Border>(includeSelf: true) is { DataContext: CaseFileLine { FilePath: string path } } && File.Exists(path) ? new[] { path } : null);
	}
}
