using System.Reflection;
using Sde.App.ViewModels;

namespace Sde.App.Services;

/// <summary>
/// Where a "Show me" link goes: a page, a Settings category (Settings opens at it), or an action on the main view model.
/// Set only the one it is.
/// </summary>
public sealed record WhatsNewTarget(Page? Page = null, SettingsCategory? Settings = null, Func<MainViewModel, Task> Run = null)
{
	public static WhatsNewTarget ToPage(Page page) => new(Page: page);

	public static WhatsNewTarget ToSettings(SettingsCategory category) => new(Settings: category);

	public static WhatsNewTarget ToCommand(Func<MainViewModel, Task> run) => new(Run: run);
}

/// <summary>One line of a What's New group: the change in plain English, no full stop, and where "Show me" goes (null for no link).</summary>
public sealed record WhatsNewItem(string Text, WhatsNewTarget Target = null)
{
	public static implicit operator WhatsNewItem(string text) => new(text);
}

/// <summary>One group of the What's New sheet: a heading, its icon and one short line for each change.</summary>
/// <param name="Heading">The card's heading, in sentence case.</param>
/// <param name="Icon">An icon from Styles/Icons.axaml (without the "Icon" prefix).</param>
/// <param name="Items">One line each, plain English, no full stops.</param>
public sealed record WhatsNewGroup(string Heading, string Icon, IReadOnlyList<WhatsNewItem> Items);

/// <summary>
/// What changed in this version, for Help, then What's New in SDE (and Settings, About). This is the one place it is
/// written: the release step updates <see cref="Version"/> and <see cref="Groups"/> (docs/RELEASING.md). Keep it short,
/// a few groups of one line each, in the house style: plain English, short, no em dashes.
/// </summary>
public static class WhatsNew
{
	/// <summary>The version these notes are for, as the heading shows it ("What's new in SDE 4.0").</summary>
	public const string Version = "4.0";

	/// <summary>The sheet's large heading.</summary>
	public const string Heading = "What's new in SDE " + Version;

	public static IReadOnlyList<WhatsNewGroup> Groups { get; } = new[]
	{
		new WhatsNewGroup("Results and methods", "Result", new WhatsNewItem[]
		{
			"Why this number, and how far a result is from the line",
			new("A stricter substantial damage threshold for each database", WhatsNewTarget.ToSettings(SettingsCategory.Methods)),
			new("Recalculate an event, with a preview of what would change", WhatsNewTarget.ToPage(Page.Dashboard)),
			new("Your community's cost data, applied with a preview", WhatsNewTarget.ToSettings(SettingsCategory.CostData)),
			"A snapshot kept when an assessment goes Final",
		}),
		new WhatsNewGroup("Review and quality", "Review", new WhatsNewItem[]
		{
			new("Seven new checks, run in the background", WhatsNewTarget.ToPage(Page.Review)),
			new("Pick a sample for second review, and step to the next unreviewed", WhatsNewTarget.ToPage(Page.Review)),
			new("Compare inspectors, and compare two events", WhatsNewTarget.ToPage(Page.Dashboard)),
			"Photos taken far from their structure are flagged",
		}),
		new WhatsNewGroup("Field work and the phone", "Phone", new WhatsNewItem[]
		{
			new("The phone form keeps your work when the signal drops", WhatsNewTarget.ToSettings(SettingsCategory.PhoneForm)),
			new("An optional HTTPS mode for the phone form", WhatsNewTarget.ToSettings(SettingsCategory.PhoneForm)),
			"Navigate to a stop, and mark the water line on a photo",
			new("Split an event's stops evenly among teams", WhatsNewTarget.ToPage(Page.Assignments)),
			"Read scanned elevation certificates, or a whole folder of them",
		}),
		new WhatsNewGroup("Safer data and sharing", "History", new WhatsNewItem[]
		{
			new("Check Database, and a way back after a crash", WhatsNewTarget.ToCommand(m => m.CheckDatabaseCommand.ExecuteAsync(null))),
			new("Activity lists every batch of changes, with Revert", WhatsNewTarget.ToCommand(m => m.ShowActivityCommand.ExecuteAsync(null))),
			new("A second backups folder, and a storage page", WhatsNewTarget.ToSettings(SettingsCategory.Backups)),
			new("Bring an edited Excel export back in", WhatsNewTarget.ToPage(Page.ImportExport)),
			new("Carry a community's settings between Macs in one file", WhatsNewTarget.ToPage(Page.ImportExport)),
		}),
		new WhatsNewGroup("Faster to use", "Command", new WhatsNewItem[]
		{
			"Command-Z undoes the last list action",
			"Back and Forward, and Command-P to print the page",
			"Return moves to the next field, and Command-D repeats a value",
			"Group the structure list, and change status or team in place",
			"Open a structure in a window of its own",
			new("A setup checklist replaces the walkthrough", WhatsNewTarget.ToCommand(m => m.ShowSetupChecklist())),
		}),
	};
}

/// <summary>The running app's name and version, as Settings, About shows it and the update check sends it.</summary>
public static class AppVersion
{
	/// <summary>The app's name in a User-Agent.</summary>
	public const string Name = "SDE-for-Mac";

	/// <summary>The running version, such as "4.0.0" (the project's Version, without any build suffix).</summary>
	public static string Running { get; } =
		typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1";
}
