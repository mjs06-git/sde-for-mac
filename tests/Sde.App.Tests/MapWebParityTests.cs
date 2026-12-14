using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sde.App.Maps;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>What the interactive map's page asks of the app that Classic's bars and window did themselves.</summary>
public class MapWebParityTests
{
	private static void Send(MapView view, string json) => view.OnWebMessage(json);

	[AvaloniaFact]
	public async Task TheSelectionBar_PrintsReportsPutsTheSelectionOnAWebMap_AndSavesTheDrawnAreaAsAZone()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;
		map.SetModeCommand.Execute(MapMode.Select);
		map.IsPolygonSelect = true;
		ui.Pump();
		string corners = string.Join(",", new[] { (39.100, -84.515), (39.106, -84.515), (39.106, -84.508), (39.100, -84.508) }.Select(c => "{\"lat\":" + c.Item1 + ",\"lon\":" + c.Item2 + "}"));
		Send(view, "{\"type\":\"sketchChanged\",\"points\":[" + corners + "],\"finished\":true}");
		Assert.True(map.HasChecked);
		Assert.True(map.HasLastArea);

		// Save as Zone asks for a name.
		Send(view, """{"type":"saveZone"}""");
		ui.Pump();
		NameSheetViewModel name = Assert.IsType<NameSheetViewModel>(ui.Main.Sheets.Current);
		name.Cancel();
		ui.Pump();

		// Add to Web Map opens its sheet for the selected structures.
		Send(view, """{"type":"webMapOfSelection"}""");
		ui.Pump();
		WebMapSheetViewModel sheet = Assert.IsType<WebMapSheetViewModel>(ui.Main.Sheets.Current);
		sheet.Cancel();
		ui.Pump();

		// A report kind the Classic menu doesn't have is ignored; one it has prints the selected structures.
		Send(view, """{"type":"printSelection","kind":"Nonsense"}""");
		Assert.Empty(ui.Dialogs.Opened);
		string pdf = Path.Combine(ui.Folder, "selected.pdf");
		ui.Dialogs.Answers.Enqueue(pdf);
		Send(view, """{"type":"printSelection","kind":"PercentDamaged"}""");
		System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		while (!ui.Dialogs.Opened.Contains(pdf) && clock.ElapsedMilliseconds < 20000)
		{
			ui.Pump();
			await Task.Delay(50);
		}
		Assert.Contains(pdf, ui.Dialogs.Opened);
	}

	[AvaloniaFact]
	public void PositionsOutsideTheWorld_AndModesTheAppDoesntHave_AreIgnored()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		MapViewModel map = ui.Main.Map;

		// A number that parses as a MapMode but names none of them.
		map.SetModeCommand.Execute(MapMode.Select);
		Send(view, """{"type":"setMode","mode":"99"}""");
		Assert.Equal(MapMode.Select, map.Mode);

		// A drawn area with a corner past the pole selects nothing and isn't kept for Save as Zone.
		map.IsPolygonSelect = true;
		ui.Pump();
		string corners = string.Join(",", new[] { (39.100, -84.515), (139.106, -84.515), (39.106, -84.508), (39.100, -84.508) }.Select(c => "{\"lat\":" + c.Item1 + ",\"lon\":" + c.Item2 + "}"));
		Send(view, "{\"type\":\"sketchChanged\",\"points\":[" + corners + "],\"finished\":true}");
		Assert.False(map.HasChecked);
		Send(view, "{\"type\":\"areaSelected\",\"ids\":[],\"corners\":[" + corners + "]}");
		Assert.False(map.HasLastArea);

		// A dot dragged to a longitude past 180 isn't offered as a move.
		map.SetModeCommand.Execute(MapMode.SetLocation);
		Guid river = map.Visible.First(p => p.HasLocation).Id;
		Send(view, "{\"type\":\"markerDragged\",\"id\":\"" + river + "\",\"lat\":39.1,\"lon\":-284.5}");
		ui.Pump();
		Assert.Null(ui.Main.Sheets.Current);
	}

	[AvaloniaFact]
	public void ThePrintedAreaMatchesTheInteractiveMapsZoom_WhichCountsFrom512PixelTiles()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		Send(view, """{"type":"viewChanged","centerLat":39.1,"centerLon":-84.51,"zoom":15,"minLon":-84.52,"minLat":39.09,"maxLon":-84.50,"maxLat":39.11}""");
		MapPrintScene scene = ui.Main.Map.PrintScene();
		// Metres per pixel of MapLibre zoom 15 (a 512 pixel world), not of Classic's 256 pixel zoom 15 (twice as much).
		Assert.Equal(2 * 20037508.342789244 / (512 * Math.Pow(2, 15)), scene.Resolution, 6);
		Assert.Equal(15, view.Map.Zoom - 1, 6);
	}

	[AvaloniaFact]
	public void CommandShortcutsFromThePage_RunTheMenusCommands()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);
		Send(view, """{"type":"shortcut","key":"k"}""");
		Assert.True(ui.Main.Palette.IsOpen);
		ui.Main.Palette.Close();

		// The digits are the sidebar's pages, as the View menu has them. Each shortcut leaves the map, so it is shown again.
		int structures = ui.Main.SidebarItems.Single(i => i.Page == Page.Structures).Number;
		Send(view, "{\"type\":\"shortcut\",\"key\":\"" + structures + "\"}");
		Assert.True(ui.Main.IsListPage);
		view = MapTestSupport.ShowMap(ui);
		Assert.True(ui.Main.IsMapPage);

		// Find goes to the Structures search.
		Send(view, """{"type":"shortcut","key":"f"}""");
		Assert.True(ui.Main.IsListPage);
	}

	[AvaloniaFact]
	public void CommandBracketsFromThePage_GoBackAndForward_AndWithOptionStep()
	{
		using UiSession ui = new UiSession();
		MapTestSupport.SetUpPlaces(ui);
		MapView view = MapTestSupport.ShowMap(ui);

		// ⌥⌘[ is Previous Step, which does nothing outside the editor: the map stays.
		Send(view, """{"type":"shortcut","key":"[","alt":true}""");
		Assert.True(ui.Main.IsMapPage);

		// ⌘[ is Back, to Structures.
		Send(view, """{"type":"shortcut","key":"["}""");
		Assert.True(ui.Main.IsListPage);

		// ⌘] is Forward: from the map, with Structures ahead of it.
		ui.Main.ShowCommand.Execute(Page.Map);
		ui.Main.ShowCommand.Execute(Page.Structures);
		ui.Main.GoBackCommand.Execute(null);
		ui.Pump();
		view = ui.Window.GetVisualDescendants().OfType<MapView>().Single();
		Send(view, """{"type":"shortcut","key":"]","alt":true}""");
		Assert.True(ui.Main.IsMapPage);
		Send(view, """{"type":"shortcut","key":"]"}""");
		Assert.True(ui.Main.IsListPage);
	}
}
