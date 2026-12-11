using Avalonia.Headless.XUnit;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>Opening a database that another Mac has open asks first, and offers Open Anyway or Cancel.</summary>
public class OtherMacWarningTests
{
	[AvaloniaFact]
	public async Task OpeningADatabaseAnotherMacHasOpen_AsksFirst_AndCancelStops()
	{
		using UiSession ui = new UiSession();
		string path = ui.Store.Database.FilePath;
		Assert.True(await ui.Services.ConfirmOpenAsync(path));
		Assert.Empty(ui.Dialogs.Confirmations);

		using MacHeartbeat other = new MacHeartbeat(path, "Pat", "4.0", "OTHER-MAC", "Pat's Studio");
		other.Beat();
		ui.Dialogs.Answers.Enqueue(false);
		Assert.False(await ui.Services.ConfirmOpenAsync(path));
		Assert.Contains("Pat's Studio", ui.Dialogs.Confirmations.Single());
		Assert.Contains("lose or damage work", ui.Dialogs.Confirmations.Single());

		ui.Dialogs.Answers.Enqueue(true);
		Assert.True(await ui.Services.ConfirmOpenAsync(path));
	}
}
