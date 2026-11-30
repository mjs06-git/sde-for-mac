using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Sde.App.Services;
using Sde.App.Views;

namespace Sde.App.Tests;

/// <summary>Help › Install Command Line Tool… and the Dock menu's recent databases.</summary>
public class CommandLineToolUiTests
{
	[AvaloniaFact]
	public async Task InstallCommandLineTool_ShowsTheLine_AndCopiesIt()
	{
		using UiSession ui = new UiSession();
		await ui.Main.InstallCommandLineToolCommand.ExecuteAsync(null);
		string line = "sudo mkdir -p /usr/local/bin && sudo ln -sf '/Applications/SDE.app/Contents/Resources/bin/sde' /usr/local/bin/sde";
		Assert.Contains(line, Assert.Single(ui.Dialogs.Confirmations));
		Assert.Equal(line, Assert.Single(ui.Dialogs.Copied));
	}

	[AvaloniaFact]
	public async Task InstallCommandLineTool_InADevBuild_SaysItIsOnlyInThePackagedApp()
	{
		using UiSession ui = new UiSession();
		ui.Services.ProgramPath = "/usr/local/share/dotnet/dotnet";
		await ui.Main.InstallCommandLineToolCommand.ExecuteAsync(null);
		Assert.Contains("only in the packaged SDE app", Assert.Single(ui.Dialogs.Notifications));
		Assert.Empty(ui.Dialogs.Copied);
	}

	[Fact]
	public void TheLine_QuotesApplicationPathsWithSpaces()
	{
		Assert.Equal("/Users/me/My Apps/SDE.app/Contents/Resources/bin/sde", CommandLineTool.BundledPath("/Users/me/My Apps/SDE.app/Contents/MacOS/SDE"));
		Assert.Contains("ln -sf '/Users/me/My Apps/SDE.app/", CommandLineTool.InstallCommand("/Users/me/My Apps/SDE.app/Contents/MacOS/SDE"));
		Assert.Null(CommandLineTool.InstallCommand(null));
	}

	[AvaloniaFact]
	public void DockMenuItems_AreTheRecentDatabases()
	{
		using UiSession ui = new UiSession();
		List<NativeMenuItem> items = MainWindow.RecentItems(ui.Main);
		Assert.Equal(ui.Main.RecentDatabases.Count == 0 ? new[] { "No Recent Databases" } : ui.Main.RecentDatabases.Select(Path.GetFileName).ToArray(),
			items.Select(i => i.Header).ToArray());
	}
}
