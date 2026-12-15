using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.App.Views;

namespace Sde.App;

public partial class App : Application
{
	private MainViewModel _main;

	/// <summary>The application menu's About: Settings, About (the version and what's new).</summary>
	private void OnAboutClicked(object sender, EventArgs e)
	{
		_main?.ShowCommand.Execute(Page.Settings);
		_main?.Settings.Show(SettingsCategory.About);
	}

	/// <summary>The application menu's Settings…: the Settings page.</summary>
	private void OnSettingsClicked(object sender, EventArgs e) => _main?.ShowCommand.Execute(Page.Settings);

	public override void Initialize()
	{
		AvaloniaXamlLoader.Load(this);
		Appearance.ApplyDensity(this);
	}

	public override void OnFrameworkInitializationCompleted()
	{
#if DEBUG
		// "--gallery": the component gallery alone, for checking the shared controls by eye.
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { Args: { } args } gallery && args.Contains("--gallery"))
		{
			gallery.MainWindow = new Avalonia.Controls.Window { Title = "Component gallery", Width = 1200, Height = 860, Content = new ComponentGalleryView() };
			base.OnFrameworkInitializationCompleted();
			return;
		}
#endif
		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			// Startup phases for the log line written when the window opens.
			double frameworkMs = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
			long phase = System.Diagnostics.Stopwatch.GetTimestamp();
			double Lap()
			{
				double ms = System.Diagnostics.Stopwatch.GetElapsedTime(phase).TotalMilliseconds;
				phase = System.Diagnostics.Stopwatch.GetTimestamp();
				return ms;
			}
			MainWindow window = new MainWindow();
			double windowMs = Lap();
			AppServices services = new AppServices(window);
			Appearance.Apply(this, services.Settings);
			double servicesMs = Lap();
			MainViewModel main = new MainViewModel(services);
			double viewModelsMs = Lap();
			window.DataContext = main;
			_main = main;
			window.Restore(services.Settings.Window);
			bool mapEditsSettled = false;
			window.Closing += (_, e) =>
			{
				if (services.Jobs.IsExclusive)
				{
					e.Cancel = true;
					services.CanSwitchDatabase("quit SDE");
					return;
				}
				if (main.Map.HasUnsavedEdits && !mapEditsSettled)
				{
					// Unsaved map edits: ask first (save, throw away, or keep the window open), then close again.
					e.Cancel = true;
					Dispatcher.UIThread.Post(async () =>
					{
						if (await main.Map.ConfirmLeaveEditsAsync())
						{
							mapEditsSettled = true;
							window.Close();
						}
					});
					return;
				}
				main.Editor?.Save();
				main.RememberPlace();
				services.Settings.Window = window.Placement();
				services.Settings.Layout = main.CaptureLayout();
				services.Settings.Save();
				services.BackUpOnQuit();
			};
			// Marked as running until a clean quit; a marker left behind means the last session crashed.
			bool crashed = services.Settings.BeginSession();
			window.Closed += (_, _) =>
			{
				services.QuitCleanly();
				services.Settings.EndSession();
			};
			desktop.MainWindow = window;
			StartupCoordinator startup = new StartupCoordinator(main.OpenExternalAsync,
				allowRestore => main.RecoverFromCrashAsync(crashed, allowRestore), main.ShowWhatsNewIfUpdated, main.ShowSetupChecklistIfEmpty);
			// Finder: a database or community profile opened with SDE, or an sde:// link clicked.
			if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
			{
				activation.Activated += async (_, e) =>
				{
					switch (e)
					{
						case FileActivatedEventArgs files:
							await startup.ActivateBatch(files.Files.Select(f => f.TryGetLocalPath()));
							break;
						case ProtocolActivatedEventArgs link:
							await startup.Activate(link.Uri.ToString());
							break;
					}
				};
			}
			// What's New once after an update (first, as it reads whether the walkthrough was seen), then the setup checklist on an empty database.
			window.Opened += async (_, _) =>
			{
				AppLog.Write($"Startup: window shown {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms after launch (framework ready at {frameworkMs:0} ms, window {windowMs:0} ms, services and database {servicesMs:0} ms, view models {viewModelsMs:0} ms: {main.BuildTimes}, then {Lap():0} ms to open)");
				await startup.StartAsync((desktop.Args ?? []).Where(a => !a.StartsWith('-')));
			};

			// Anything not caught where it happened: logged and shown in plain English, and the app keeps running.
			Dispatcher.UIThread.UnhandledException += (_, e) =>
			{
				e.Handled = true;
				AppLog.Write("Unhandled UI exception", e.Exception);
				services.Errors.Show("Something went wrong", e.Exception);
			};
			TaskScheduler.UnobservedTaskException += (_, e) =>
			{
				AppLog.Write("Unobserved task exception", e.Exception);
				e.SetObserved();
			};
		}
		base.OnFrameworkInitializationCompleted();
	}
}
