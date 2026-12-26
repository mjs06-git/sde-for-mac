using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Shell;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Records;
using Sde.Data;
using Page = Sde.App.ViewModels.Page;

namespace Sde.App.Tests;

/// <summary>
/// Events (v2.5, M3): the sidebar switcher scopes Structures and the Dashboard to one event and is remembered per
/// database; events are added, set and suggested from the damage date. Also writes the events screenshots.
/// </summary>
public class EventUiTests
{
	/// <summary>An event in September 2026 (the samples' damage date is in it) holding two of the three samples.</summary>
	private static EventRecord September(UiSession ui, params Guid[] members)
	{
		EventRecord e = ui.Store.SaveEvent(new EventRecord
		{
			Name = "September flood",
			Kind = "Flood",
			DRNumber = "DR-0000",
			StartDate = new DateTime(2026, 9, 1),
			EndDate = new DateTime(2026, 9, 30),
		});
		ui.Store.SetEvent(members, e.EventID);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		return e;
	}

	[AvaloniaFact]
	public async Task ExportAll_InAnEvent_ExportsOnlyThatEvent()
	{
		using UiSession ui = WithSamples();
		EventRecord e = September(ui, Row(ui, "123"), Row(ui, "48"));
		ui.Main.Events.ChooseCommand.Execute(ui.Main.Events.Events.Single(c => c.Id == e.EventID));
		ui.Pump();
		Assert.True(ui.Main.ImportExport.HasScopeNote);
		Assert.Contains("September flood", ui.Main.ImportExport.ScopeNote);

		string exports = Path.Combine(ui.Folder, "exports");
		Directory.CreateDirectory(exports);
		ui.Dialogs.Answers.Enqueue(exports);
		await ui.Main.ImportExport.ExportAllCommand.ExecuteAsync(null);
		Assert.StartsWith("Exported 2 structures and 2 assessments", ui.Main.ImportExport.LastResult);
	}

	[AvaloniaFact]
	public void ChoosingAnEvent_ScopesStructuresAndTheDashboard_AndIsRemembered()
	{
		using UiSession ui = WithSamples();
		Guid river = Row(ui, "123");
		Guid mill = Row(ui, "48");
		EventRecord e = September(ui, river, mill);

		EventChoice choice = Assert.Single(ui.Main.Events.Events, c => c.Id == e.EventID);
		Assert.Equal("September flood (DR-0000)", choice.Name);
		Assert.Contains("2 assessments", choice.Detail);
		ui.Main.Events.ChooseCommand.Execute(choice);
		ui.Pump();

		Assert.Equal(new[] { mill, river }.OrderBy(x => x), ui.Main.Structures.Rows.Select(r => r.AssessmentID!.Value).OrderBy(x => x));
		Assert.Equal(2, ui.Main.SidebarItems.Single(i => i.Page == Page.Structures).Count);
		Assert.Equal(e.EventID.ToString("D"), ui.Store.GetSetting<string>(Services.EventScope.SettingKey));

		ui.Main.ShowCommand.Execute(Page.Map);
		ui.Pump();
		Assert.Equal(2, ui.Main.Map.TotalCount);

		ui.Main.ShowCommand.Execute(Page.Dashboard);
		ui.Pump();
		DashboardViewModel d = ui.Main.Dashboard;
		Assert.False(d.IsAllEvents);
		Assert.Equal(2, d.Summary.AssessmentCount);
		Assert.Contains("September flood", d.Subtitle);
		Assert.Equal("Review status", d.ProgressTitle);
		Assert.Equal("DR-0000", d.Summary.Event.DisasterNumber);
		ui.Snapshot("88-dashboard-event");

		// A new structure started while the event is chosen joins it when first saved.
		ui.Main.Structures.NewStructureCommand.Execute("1");
		ui.Pump();
		Assert.Equal(e.Label, ui.Main.Editor.EventLabel);
		Field<TextFieldViewModel>(ui.Main.Editor, nameof(PropertyRecord.StreetName)).Text = "Bridge";
		ui.Main.ShowStructures();
		ui.Pump();
		Assert.Equal(3, ui.Main.Structures.Rows.Count);
		Guid added = ui.Main.Structures.Rows.Single(r => r.AssessmentID != river && r.AssessmentID != mill).AssessmentID!.Value;
		Assert.Equal(e.EventID, ui.Store.GetEventOf(added));

		// All events again shows everything.
		ui.Main.Events.ChooseCommand.Execute(EventChoice.All);
		ui.Pump();
		Assert.Equal(4, ui.Main.Structures.Rows.Count);
		Assert.Null(ui.Store.GetSetting<string>(Services.EventScope.SettingKey));
	}

	[AvaloniaFact]
	public async Task SetEvent_FromTheList_AndTheEditorSuggestsAnEventFromTheDamageDate()
	{
		using UiSession ui = WithSamples();
		Guid river = Row(ui, "123");
		Guid riverside = Row(ui, "700");
		EventRecord e = September(ui);

		// The editor offers the event whose dates take in the damage date.
		ui.Main.OpenAssessment(river);
		ui.Pump();
		AssessmentEditorViewModel editor = ui.Main.Editor;
		Assert.True(editor.HasEventSuggestion);
		Assert.Contains("September flood", editor.EventSuggestionText);
		ui.Snapshot("89-editor-event-suggestion");
		editor.AddToSuggestedEventCommand.Execute(null);
		Assert.Equal(e.EventID, ui.Store.GetEventOf(river));
		Assert.False(editor.HasEventSuggestion);
		Assert.Contains("September flood", editor.Subtitle);
		ui.Main.ShowStructures();
		ui.Pump();

		// Change, Set event on a checked row; then take it out again with No event.
		ui.Main.Structures.Rows.Single(r => r.AssessmentID == riverside).IsChecked = true;
		Task set = ui.Main.Structures.SetEventCommand.ExecuteAsync(null);
		ui.Pump();
		SetEventSheetViewModel sheet = Assert.IsType<SetEventSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Equal(e.EventID, sheet.Selected.Id);
		ui.Snapshot("87-set-event");
		sheet.ApplyCommand.Execute(null);
		await set;
		Assert.Equal(e.EventID, ui.Store.GetEventOf(riverside));
		Assert.Contains(ui.Store.GetHistory(riverside), h => h.Field == "Event" && h.NewValue == e.Label);

		set = ui.Main.Structures.SetEventCommand.ExecuteAsync(null);
		ui.Pump();
		sheet = Assert.IsType<SetEventSheetViewModel>(ui.Main.Sheets.Current);
		sheet.Selected = EventOption.None;
		sheet.ApplyCommand.Execute(null);
		await set;
		Assert.Null(ui.Store.GetEventOf(riverside));
	}

	[AvaloniaFact]
	public async Task NewEvent_IsChosen_ThenDeletingItGoesBackToAllEvents()
	{
		using UiSession ui = WithSamples();
		Task adding = ui.Main.NewEventCommand.ExecuteAsync(null);
		ui.Pump();
		EventSheetViewModel sheet = Assert.IsType<EventSheetViewModel>(ui.Main.Sheets.Current);
		Assert.False(sheet.SaveCommand.CanExecute(null));
		sheet.Name = "Spring storm";
		sheet.Kind = "Tornado";
		sheet.StartDate = new DateTime(2027, 4, 2);
		sheet.EndDate = new DateTime(2027, 4, 1);
		ui.Snapshot("86b-event-sheet");
		sheet.SaveCommand.Execute(null);
		Assert.Contains("can't end before it starts", sheet.Error);
		sheet.EndDate = new DateTime(2027, 4, 4);
		sheet.DatumOffset = "lots";
		sheet.SaveCommand.Execute(null);
		Assert.Contains("datum offset", sheet.Error);
		sheet.DatumOffset = "0.6";
		sheet.SaveCommand.Execute(null);
		await adding;
		ui.Pump();

		EventRecord saved = Assert.Single(ui.Store.GetEvents());
		Assert.Equal(0.6m, saved.DatumOffsetFt);
		Assert.Equal(saved.EventID, ui.Services.Scope.EventId);
		Assert.Equal("Spring storm", ui.Main.Events.Label);
		Assert.True(ui.Main.Structures.IsEmpty);
		Assert.Equal("No Structures in Spring storm", ui.Main.Structures.EmptyTitle);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		Task managing = ui.Main.ManageEventsCommand.ExecuteAsync(null);
		ui.Pump();
		ManageEventsSheetViewModel manage = Assert.IsType<ManageEventsSheetViewModel>(ui.Main.Sheets.Current);
		EventRowViewModel row = Assert.Single(manage.Rows);
		Assert.Contains("0 assessments", row.Detail);
		Task editing = row.EditCommand.ExecuteAsync(null);
		ui.Pump();
		EventSheetViewModel edit = Assert.IsType<EventSheetViewModel>(ui.Main.Sheets.Current);
		Assert.True(edit.IsExisting);
		await edit.DeleteCommand.ExecuteAsync(null);   // the test dialogs say yes
		await editing;
		Assert.True(manage.IsEmpty);
		manage.DoneCommand.Execute(null);
		await managing;
		ui.Pump();

		Assert.True(ui.Services.Scope.IsAll);
		Assert.Equal(EventChoice.All.Name, ui.Main.Events.Label);
		Assert.Equal(3, ui.Main.Structures.Rows.Count);
	}

	/// <summary>A session with one mapped structure in an event, a fake NOAA VDatum (0 ft NGVD 29 is -0.64 ft NAVD 88) and the source turned on.</summary>
	private static (UiSession Ui, EventSheetViewModel Sheet, FakeOnline Online) VdatumSession(string structureDatum, string marksDatum)
	{
		UiSession ui = WithSamples();
		Guid river = Row(ui, "123");
		EventRecord e = September(ui, river);
		PropertyRecord p = ui.Store.GetProperty(ui.Store.LoadAssessmentHeader(river).Property.PropertyID);
		p.Latitude = 39.7m;
		p.Longitude = -84.2m;
		p.Datum = structureDatum;
		ui.Store.SaveProperty(p);
		if (marksDatum != null)
		{
			ui.Store.SaveHighWaterMarks(e.EventID, new[] { new Sde.Core.Depth.HighWaterMark { Id = "1", Latitude = 39.7, Longitude = -84.2, ElevationFt = 700m, DatumName = marksDatum } }, "File: marks.csv");
		}
		FakeOnline online = new FakeOnline(uri => (System.Net.HttpStatusCode.OK, FakeOnline.Fixture("vdatum-ngvd29-navd88.json")));
		ui.Services.HttpClientFactory = () => new HttpClient(online);
		ui.Services.Settings.UseVdatum = true;
		return (ui, new EventSheetViewModel(ui.Services, e), online);
	}

	[AvaloniaFact]
	public async Task LookUpOffsetOnline_IsOffUntilTurnedOn()
	{
		(UiSession ui, EventSheetViewModel _, FakeOnline online) = VdatumSession("NAVD88", "NGVD29");
		using (ui)
		{
			ui.Services.Settings.UseVdatum = false;
			Assert.False(new EventSheetViewModel(ui.Services, null).CanLookUpOffset);
			Assert.Empty(online.Urls);
		}
		await Task.CompletedTask;
	}

	[AvaloniaFact]
	public async Task LookUpOffsetOnline_MarksInNgvd29_StructuresInNavd88_StoresTheOffsetAsIs_OnlyWhenConfirmed()
	{
		(UiSession ui, EventSheetViewModel sheet, FakeOnline online) = VdatumSession("NAVD88", "NGVD29");
		using (ui)
		{
			ui.Dialogs.Answers.Enqueue(false);
			await sheet.LookUpOffsetCommand.ExecuteAsync(null);
			Assert.Null(sheet.DatumOffset);
			string said = Assert.Single(ui.Dialogs.Confirmations);
			Assert.Contains("Marks in NGVD 29 will be lowered by 0.64 ft to match structures in NAVD 88", said);
			Assert.DoesNotContain("123", Assert.Single(online.Urls));

			ui.Dialogs.Answers.Enqueue(true);
			await sheet.LookUpOffsetCommand.ExecuteAsync(null);
			Assert.Equal("-0.64", sheet.DatumOffset);
			Assert.Single(online.Urls);   // the second answer came from the session cache
		}
	}

	[AvaloniaFact]
	public async Task LookUpOffsetOnline_MarksInNavd88_StructuresInNgvd29_ReversesTheSign()
	{
		(UiSession ui, EventSheetViewModel sheet, FakeOnline _) = VdatumSession("NGVD29", "NAVD88");
		using (ui)
		{
			await sheet.LookUpOffsetCommand.ExecuteAsync(null);
			Assert.Contains("Marks in NAVD 88 will be raised by 0.64 ft to match structures in NGVD 29", Assert.Single(ui.Dialogs.Confirmations));
			Assert.Equal("0.64", sheet.DatumOffset);
		}
	}

	[AvaloniaFact]
	public async Task LookUpOffsetOnline_WhenTheDirectionIsUnknown_AsksWhichWay()
	{
		(UiSession ui, EventSheetViewModel sheet, FakeOnline _) = VdatumSession(null, null);   // no marks, no structure datum
		using (ui)
		{
			ui.Dialogs.Answers.Enqueue(false);   // not marks NGVD 29
			ui.Dialogs.Answers.Enqueue(true);    // marks NAVD 88, structures NGVD 29
			ui.Dialogs.Answers.Enqueue(true);    // use the offset
			await sheet.LookUpOffsetCommand.ExecuteAsync(null);
			Assert.Equal(3, ui.Dialogs.Confirmations.Count);
			Assert.Equal("0.64", sheet.DatumOffset);
		}
	}

	[AvaloniaFact]
	public async Task LookUpOffsetOnline_WhenBothSidesShareADatum_SaysNoOffsetIsNeeded_AndSendsNothing()
	{
		(UiSession ui, EventSheetViewModel sheet, FakeOnline online) = VdatumSession("NAVD88", "NAVD88");
		using (ui)
		{
			await sheet.LookUpOffsetCommand.ExecuteAsync(null);
			Assert.Contains("no offset is needed", sheet.Error);
			Assert.Empty(online.Urls);
			Assert.Null(sheet.DatumOffset);
		}
	}

	[AvaloniaFact]
	public void CompareEvents_ShowsTwoEventsSideBySide_WithTheNumbersEachShowsAlone()
	{
		using UiSession ui = WithSamples();
		EventRecord september = September(ui, Row(ui, "123"), Row(ui, "48"));
		EventRecord other = ui.Store.SaveEvent(new EventRecord { Name = "October storm", Kind = "Hurricane", StartDate = new DateTime(2026, 10, 1) });
		ui.Store.SetEvent(new[] { Row(ui, "700") }, other.EventID);
		ui.Services.RaiseDataChanged();
		ui.Main.ShowCommand.Execute(Page.Dashboard);
		ui.Pump();
		DashboardViewModel d = ui.Main.Dashboard;
		Assert.True(d.CanCompare);
		Assert.Equal(d.HeadlineText, ui.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("heroHeadline")).Text);

		d.CompareA = d.CompareEvents.Single(e => e.EventID == september.EventID);
		d.CompareB = d.CompareEvents.Single(e => e.EventID == other.EventID);
		d.Comparing = true;
		ui.Pump();
		Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == september.Label && t.Classes.Contains("sheetTitle"));
		Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == other.Label && t.Classes.Contains("sheetTitle"));
		Assert.Equal(new[] { "First event to compare", "Second event to compare" },
			ui.Window.GetVisualDescendants().OfType<ComboBox>().Select(c => AutomationProperties.GetName(c)).Where(n => n != null && n.EndsWith("to compare")));
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		// The two histograms share one scale: the tallest band of either column
		Assert.Equal(d.ColumnA.Bins.Concat(d.ColumnB.Bins).Max(b => b.Count), d.ColumnA.BinMax);
		Assert.Equal(d.ColumnA.BinMax, d.ColumnB.BinMax);

		foreach ((EventRecord ev, EventColumnViewModel column) in new[] { (september, d.ColumnA), (other, d.ColumnB) })
		{
			ui.Main.Events.ChooseCommand.Execute(ui.Main.Events.Events.Single(c => c.Id == ev.EventID));
			ui.Pump();
			Assert.Equal(ev.Label, column.Heading);
			Assert.StartsWith($"{d.Structures} {($"{d.Structures}" == "1" ? "structure," : "structures,")}", column.Structures);
			Assert.Equal(d.ByResult.Select(r => (r.Label, r.Count)), column.Split.Select(r => (r.Label, r.Count)));
			Assert.Equal(d.DamageBins, column.Bins);
		}
		Assert.Equal(new[] { september.EventID, other.EventID }, new[] { d.CompareA.EventID, d.CompareB.EventID });
		ui.Snapshot("90-compare-events");

		d.Comparing = false;
		ui.Pump();
		Assert.Null(d.ColumnA);
	}

	[AvaloniaFact]
	public async Task AnExport_IsReported_EvenWhenTheSettingsCannotBeSaved()
	{
		using UiSession ui = WithSamples();
		string settings = Path.Combine(ui.Services.Settings.Folder, "app-settings.json");
		File.Delete(settings);
		Directory.CreateDirectory(settings);   // a folder in the file's place, so the save fails
		string target = Directory.CreateDirectory(Path.Combine(ui.Folder, "exports")).FullName;
		ui.Dialogs.Answers.Enqueue(target);
		await ui.Main.ImportExport.ExportAsync(null);
		Assert.StartsWith("Exported ", ui.Main.ImportExport.LastResult);
		Assert.Contains(ui.Dialogs.Notifications, n => n.StartsWith("Export complete", StringComparison.Ordinal));
	}
}
