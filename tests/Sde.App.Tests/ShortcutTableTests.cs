using System.Text.RegularExpressions;
using Avalonia.Input;
using Sde.App.Services;

namespace Sde.App.Tests;

/// <summary>The shortcuts table and MainWindow.axaml agree: every bound key is listed, and every listed key is bound.</summary>
public class ShortcutTableTests
{
	private static (Key, KeyModifiers) Parse(string gesture)
	{
		KeyGesture g = KeyGesture.Parse(gesture);
		return (g.Key, g.KeyModifiers);
	}

	private static HashSet<(Key, KeyModifiers)> XamlGestures()
	{
		string xaml = File.ReadAllText(Path.Combine(TestPaths.Root, "src", "Sde.App", "Views", "MainWindow.axaml"));
		return Regex.Matches(xaml, "\\b(?:Input)?Gesture=\"([^\"{]+)\"").Select(m => Parse(m.Groups[1].Value)).ToHashSet();
	}

	[Fact]
	public void EveryGestureInTheWindow_IsInTheTable_AndTheOtherWayRound()
	{
		HashSet<(Key, KeyModifiers)> xaml = XamlGestures();
		HashSet<(Key, KeyModifiers)> table = ShortcutTable.All.Where(e => e.Gesture != null).Select(e => Parse(e.Gesture)).ToHashSet();
		Assert.Empty(xaml.Except(table));
		Assert.Empty(table.Except(xaml));
	}

	[Fact]
	public void NoTwoEntriesShareKeys_AndKeysReadLikeAMacMenu()
	{
		Assert.Equal(ShortcutTable.All.Count, ShortcutTable.All.Select(e => e.Keys).Distinct().Count());
		Assert.Equal("⇧⌘N", ShortcutTable.KeysFor("New non-residential structure"));
		Assert.Equal("⌘S", ShortcutTable.All.First(e => e.Gesture == "Cmd+S").Keys);
		Assert.Null(ShortcutTable.KeysFor("Manage tags…"));
	}
}
