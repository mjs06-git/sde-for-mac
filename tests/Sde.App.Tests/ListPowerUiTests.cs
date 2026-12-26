using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Fields;
using Sde.App.ViewModels.Sheets;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>The Structures list's sorting, filters, columns and saved views, and the sheets that change many at once.</summary>
public class ListPowerUiTests
{
	[AvaloniaFact]
	public void Sorting_IsTheOrderReportsUse()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		s.SortBy("Damaged");
		Assert.Equal(new[] { "123 River Street", "48 Mill Creek Street", "700 Riverside" }, s.Rows.Select(r => r.Address));
		Assert.Equal(s.Rows.Where(r => r.AssessmentID != null).Select(r => r.AssessmentID!.Value), s.TargetIds());
		s.SortBy("Damaged");
		Assert.Equal("700 Riverside", s.Rows[0].Address);
		s.SortBy("Address");
		Assert.Equal(new[] { "48 Mill Creek Street", "123 River Street", "700 Riverside" }, s.Rows.Select(r => r.Address));
		ui.Pump();
		DataGrid grid = ui.Window.GetVisualDescendants().OfType<DataGrid>().Single();
		// The sorted column shows a caret: up for ascending.
		StackPanel header = Assert.IsType<StackPanel>(grid.Columns.Single(c => c.SortMemberPath == "Address").Header);
		Assert.Equal("Structure", header.Children.OfType<TextBlock>().Single().Text);
		Assert.Equal("CaretUp", header.Children.OfType<Sde.App.Controls.Icon>().Single().Kind);
		Assert.Equal("Damaged", grid.Columns.Single(c => c.SortMemberPath == "Damaged").Header);
	}

	[AvaloniaFact]
	public void Filters_AreRemembered_ForThisDatabase()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		s.MinPercent = 70;
		Assert.Equal(new[] { "123 River Street" }, s.Rows.Select(r => r.Address));
		Assert.Equal("Damaged: at least 70%", Assert.Single(s.FilterChips).Label);
		s.MinPercent = null;
		s.StreetFilter = "river";
		Assert.Equal(2, s.Rows.Count);
		s.StatusFilter = 3;   // Final
		Assert.Empty(s.Rows);
		Assert.True(s.NoMatches);

		StructuresViewModel again = new StructuresViewModel(ui.Services, ui.Main);
		Assert.Equal("river", again.StreetFilter);
		Assert.Equal(3, again.StatusFilter);
		s.ClearFiltersCommand.Execute(null);
		Assert.Equal(3, s.Rows.Count);
	}

	[AvaloniaFact]
	public async Task SavedViews_KeepFiltersSortAndColumns()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		s.TypeFilter = 1;
		s.SortBy("Damaged");
		s.Columns.Single(c => c.Key == "Zip").IsVisible = true;
		ui.Pump();
		DataGrid grid = ui.Window.GetVisualDescendants().OfType<DataGrid>().Single();
		Assert.True(grid.Columns.Single(c => c.SortMemberPath == "Zip").IsVisible);

		Task save = s.SaveViewCommand.ExecuteAsync(null);
		NameSheetViewModel name = Assert.IsType<NameSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		name.Name = "Houses by damage";
		name.OkCommand.Execute(null);
		await save;
		Assert.Equal(new[] { "Houses by damage" }, s.SavedViews);

		s.TypeFilter = 0;
		s.Columns.Single(c => c.Key == "Zip").IsVisible = false;
		s.ApplyViewCommand.Execute("Houses by damage");
		Assert.Equal(1, s.TypeFilter);
		Assert.Equal("Damaged", s.SortKey);
		Assert.True(s.IsColumnVisible("Zip"));
		Assert.Equal(2, s.Rows.Count);
	}

	[AvaloniaFact]
	public void BulkEdit_SetsAFieldOnTheChecked_AndCanBeUndone()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		s.Rows[0].IsChecked = true;
		s.Rows[1].IsChecked = true;
		_ = s.BulkEditCommand.ExecuteAsync(null);
		ui.Pump();
		BulkEditSheetViewModel sheet = Assert.IsType<BulkEditSheetViewModel>(ui.Main.Sheets.Current);
		Assert.DoesNotContain(sheet.Fields, f => f.Field.PerStructure);
		sheet.SelectedField = sheet.Fields.Single(f => f.Field.Member == nameof(AssessmentRecord.InspectorName));
		TextFieldViewModel input = Assert.IsType<TextFieldViewModel>(sheet.Input);
		input.Text = "Team B";
		Assert.Contains("Sets Inspector to Team B on 2 assessments", sheet.Summary);
		ui.Pump();
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("58-bulk-edit");

		sheet.ApplyCommand.Execute(null);
		Assert.StartsWith("Changed 2", sheet.ResultText);
		List<Guid> ids = s.Rows.Where(r => r.IsChecked).Select(r => r.AssessmentID!.Value).ToList();
		Assert.All(ids, id => Assert.Equal("Team B", ui.Store.LoadAssessment(id).Assessment.InspectorName));

		sheet.RevertCommand.Execute(null);
		Assert.All(ids, id => Assert.NotEqual("Team B", ui.Store.LoadAssessment(id).Assessment.InspectorName));
	}

	[AvaloniaFact]
	public void SearchAndReplace_PreviewsThenReplaces()
	{
		using UiSession ui = WithSamples();
		_ = ui.Main.Structures.SearchReplaceCommand.ExecuteAsync(null);
		ui.Pump();
		SearchReplaceSheetViewModel sheet = Assert.IsType<SearchReplaceSheetViewModel>(ui.Main.Sheets.Current);
		Assert.Equal("Street Name", sheet.SelectedField.Label);
		sheet.Find = "creek";
		sheet.ReplaceWith = "Brook";
		Assert.Equal("Mill Brook", Assert.Single(sheet.Matches).After);
		ui.Pump();
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("59-search-replace");
		sheet.ReplaceAllCommand.Execute(null);
		Assert.Contains(ui.Store.GetProperties(), p => p.StreetName == "Mill Brook");
		Assert.Empty(sheet.Matches);
	}

	[AvaloniaFact]
	public void SearchAndReplace_Revert_KeepsWhatItCouldNotPutBack()
	{
		using UiSession ui = WithSamples();
		_ = ui.Main.Structures.SearchReplaceCommand.ExecuteAsync(null);
		SearchReplaceSheetViewModel sheet = Assert.IsType<SearchReplaceSheetViewModel>(ui.Main.Sheets.Current);
		sheet.SelectedField = sheet.Fields.Single(f => f.Field.Member == nameof(AssessmentRecord.InspectorName));
		string inspector = ui.Store.LoadAllAssessments().Select(a => a.Assessment.InspectorName).First(n => !string.IsNullOrEmpty(n));
		sheet.Find = inspector;
		sheet.ReplaceWith = "Team B";
		sheet.ReplaceAllCommand.Execute(null);
		Guid locked = ui.Store.LoadAllAssessments().First(a => a.Assessment.InspectorName == "Team B").Assessment.AssessmentID;
		ui.Store.SetStatus(locked, AssessmentStatus.Final);

		sheet.RevertCommand.Execute(null);
		Assert.Contains("Some changes involve locked assessments.", sheet.ResultText);
		Assert.True(sheet.RevertCommand.CanExecute(null));
		ui.Store.SetStatus(locked, AssessmentStatus.Draft, "Checked again");
		sheet.RevertCommand.Execute(null);
		Assert.Equal(inspector, ui.Store.LoadAssessment(locked).Assessment.InspectorName);
		Assert.False(sheet.RevertCommand.CanExecute(null));
	}

	[AvaloniaFact]
	public async Task CopyFrom_FillsTheBuildingAndCost_ButNotTheDamage()
	{
		using UiSession ui = WithSamples();
		AssessmentFile ranch = ui.Store.LoadAllAssessments().First(a => a.Property.StreetNumber == "123");
		StructureRowViewModel target = ui.Main.Structures.Rows.First(r => r.Address.StartsWith("700"));
		AssessmentFile empty = ui.Store.LoadAssessment(target.AssessmentID!.Value);
		Assert.Equal(2, empty.Property.StructureTypeID);

		Task copy = ui.Main.Structures.CopyFromCommand.ExecuteAsync(target);
		ui.Pump();
		CopyFromSheetViewModel sheet = Assert.IsType<CopyFromSheetViewModel>(ui.Main.Sheets.Current);
		sheet.Search = "123";
		sheet.Source = Assert.Single(sheet.Sources);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));
		ui.Snapshot("60-copy-from");
		sheet.CopyCommand.Execute(null);
		await copy;

		AssessmentFile copied = ui.Store.LoadAssessment(target.AssessmentID!.Value);
		Assert.Equal(1, copied.Property.StructureTypeID);
		Assert.Equal(ranch.Property.FoundationTypeID, copied.Property.FoundationTypeID);
		Assert.Equal(ranch.Assessment.BaseCost, copied.Assessment.BaseCost);
		Assert.Equal("700", copied.Property.StreetNumber);                         // location is never copied
		Assert.All(copied.ElementPercentages, e => Assert.Equal(0m, e.UserDamage));   // nor damage
		Assert.Equal(32.50m, copied.CostAdjustments.Single(c => ui.Store.Reference.LookupName(c.CostAdjustmentLookupID) == "Garage").UnitCost);
		Assert.Contains(ui.Store.GetHistory(copied.Assessment.AssessmentID), h => h.Label == "Copied from 123 River Street");
	}

	[AvaloniaFact]
	public void Snippets_FromSettings_CanBeInsertedInTheEditor()
	{
		using UiSession ui = WithSamples();
		ui.Main.Settings.AddSnippetCommand.Execute(null);
		SnippetViewModel snippet = Assert.Single(ui.Main.Settings.Snippets);
		snippet.Name = "Mud line";
		snippet.Text = "Mud line 18 in. above floor.";
		ui.Main.ShowCommand.Execute(ViewModels.Page.Settings);
		ui.Pump();
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		ui.Main.OpenAssessment(ui.Main.Structures.Rows[0].AssessmentID!.Value);
		TextFieldViewModel notes = ui.Main.Editor.Sections.SelectMany(x => x.AllFields).OfType<TextFieldViewModel>()
			.First(f => f.Member == nameof(PropertyRecord.StructureInformation));
		Assert.True(notes.HasSnippets);
		notes.Text = "Water in basement.";
		notes.InsertSnippetCommand.Execute(notes.Snippets[0]);
		Assert.Equal("Water in basement." + Environment.NewLine + "Mud line 18 in. above floor.", notes.Text);
	}

	[AvaloniaFact]
	public void RowMenu_MoveToRecentlyDeleted()
	{
		using UiSession ui = WithSamples();
		StructureRowViewModel row = ui.Main.Structures.Rows.First(r => r.Address.StartsWith("700"));
		ui.Main.Structures.TrashCommand.Execute(row);
		ui.Pump();
		Assert.Equal(2, ui.Main.Structures.Rows.Count);
		Assert.Single(ui.Store.GetDeletedItems());
	}

	[AvaloniaFact]
	public void GroupBy_OrdersRowsIntoGroups_ShowsThemInTheTable_AndIsRemembered()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		Guid river = s.Rows.First(r => r.Address.StartsWith("123", StringComparison.Ordinal)).Summary.PropertyID;
		Guid mill = s.Rows.First(r => r.Address.StartsWith("48", StringComparison.Ordinal)).Summary.PropertyID;
		ui.Store.SetStatus(s.Rows.First(r => r.Summary.PropertyID == mill).AssessmentID!.Value, AssessmentStatus.Reviewed);
		TeamRecord team = ui.Store.SaveTeam(new TeamRecord { Name = "North crew" });
		ui.Store.AssignToTeam(new[] { river }, team.TeamID);
		TagRecord tag = ui.Store.CreateTag("Revisit");
		ui.Store.AddTag(tag.TagID, new[] { river, mill });
		ui.Services.RaiseDataChanged();
		ui.Pump();
		int By(string name) => StructuresViewModel.GroupChoices.ToList().IndexOf(name);

		s.GroupByIndex = By("Status");
		Assert.Equal(new[] { "Draft", "Draft", "Reviewed" }, s.Rows.Select(r => r.Group));
		s.GroupByIndex = By("Team");
		Assert.Equal(new[] { "North crew", "No team", "No team" }, s.Rows.Select(r => r.Group));
		s.GroupByIndex = By("Tag");
		Assert.Equal(new[] { "Revisit", "Revisit", "No tag" }, s.Rows.Select(r => r.Group));
		s.GroupByIndex = By("Determination");
		Assert.Equal(s.Rows.Select(r => r.GroupSort).OrderBy(x => x), s.Rows.Select(r => r.GroupSort));
		Assert.Equal("Grouped by determination", s.GroupText);

		// The table reads the rows in groups, and the choice comes back with the database's list view.
		ui.Pump();
		DataGrid grid = ui.Window.GetVisualDescendants().OfType<DataGrid>().Single();
		Avalonia.Collections.DataGridCollectionView view = Assert.IsType<Avalonia.Collections.DataGridCollectionView>(grid.ItemsSource);
		Assert.Equal(s.Rows.Select(r => r.Group).Distinct().Count(), view.Groups.Cast<object>().Count());
		Assert.Equal("Determination", ui.Store.GetSetting<ListViewState>(StructuresViewModel.ViewSettingKey).GroupBy);
		s.DatabaseChanged();
		Assert.Equal(By("Determination"), s.GroupByIndex);

		s.GroupByIndex = 0;
		ui.Pump();
		Assert.Same(s.Rows, grid.ItemsSource);
		Assert.Null(ui.Store.GetSetting<ListViewState>(StructuresViewModel.ViewSettingKey).GroupBy);
	}

	[AvaloniaFact]
	public async Task InlineStatusAndTeam_GoThroughTheSamePathAsTheEditor_AndRespectCheckOut()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		StructureRowViewModel river = s.Rows.First(r => r.Address.StartsWith("123", StringComparison.Ordinal));
		Guid riverId = river.AssessmentID!.Value;

		// Double-click or Return shows the choices; picking one saves it, with history, and the list catches up.
		s.BeginEdit(river, "Status");
		Assert.True(river.IsEditingStatus);
		await s.ChangeStatusAsync(river, "Reviewed");
		ui.Pump();
		Assert.False(river.IsEditingStatus);
		Assert.Equal(AssessmentStatus.Reviewed, ui.Store.GetStatus(riverId).Value);
		Assert.Contains(ui.Store.GetHistory(riverId), h => h.Label == "Status: Reviewed");
		Assert.Equal("Reviewed", s.Rows.First(r => r.AssessmentID == riverId).Status);

		// A team, then none again.
		TeamRecord team = ui.Store.SaveTeam(new TeamRecord { Name = "North crew" });
		ui.Services.RaiseDataChanged();
		ui.Pump();
		river = s.Rows.First(r => r.AssessmentID == riverId);
		s.BeginEdit(river, "Team");
		Assert.Contains("North crew", s.TeamChoices);
		s.ChangeTeam(river, "North crew");
		Assert.Equal("North crew", river.Team);
		Assert.Equal(team.TeamID, Assert.Single(ui.Store.GetAssignments()).TeamID);
		s.ChangeTeam(river, "No team");
		Assert.Null(river.Team);
		Assert.Empty(ui.Store.GetAssignments());

		// A checked-out assessment is refused, as the editor's Status menu refuses it.
		Guid millId = s.Rows.First(r => r.Address.StartsWith("48", StringComparison.Ordinal)).AssessmentID!.Value;
		WorkPackages.CheckOut(ui.Store, new[] { millId }, Path.Combine(ui.Folder, "trip.sdework"), "Team 2");
		ui.Services.RaiseDataChanged();
		ui.Pump();
		await s.ChangeStatusAsync(s.Rows.First(r => r.AssessmentID == millId), "Final");
		Assert.Equal(AssessmentStatus.Draft, ui.Store.GetStatus(millId).Value);
	}

	[AvaloniaFact]
	public void NoTeam_UnderAllEvents_RemovesTheEventAssignmentTheCellShows()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		Assert.True(ui.Services.Scope.IsAll);
		EventRecord storm = ui.Store.SaveEvent(new EventRecord { Name = "Spring storm", StartDate = new DateTime(2026, 4, 2) });
		TeamRecord north = ui.Store.SaveTeam(new TeamRecord { Name = "North crew" });
		TeamRecord south = ui.Store.SaveTeam(new TeamRecord { Name = "South crew" });
		Guid riverProperty = s.Rows.First(r => r.Address.StartsWith("123", StringComparison.Ordinal)).Summary.PropertyID;
		ui.Store.AssignToTeam(new[] { riverProperty }, north.TeamID, storm.EventID);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructureRowViewModel river = s.Rows.First(r => r.Summary.PropertyID == riverProperty);
		Assert.Equal("North crew", river.Team);

		// Another team takes the storm's assignment over, rather than adding one with no event beside it.
		s.ChangeTeam(river, "South crew");
		AssignmentRecord moved = Assert.Single(ui.Store.GetAssignments());
		Assert.Equal((south.TeamID, storm.EventID), (moved.TeamID, moved.EventID));

		s.ChangeTeam(river, "No team");
		Assert.Empty(ui.Store.GetAssignments());
		Assert.Null(river.Team);
	}

	[AvaloniaFact]
	public void CheckedTotals_FollowAnEditToTheCheckedRows_AndASwapToOthersOfTheSameCount()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		// Assessments with a value and damage, each a different value, so the edit and the swap both change the text.
		Guid[] ids = ui.Store.LoadAssessmentHeaders(s.Rows.Where(r => r.AssessmentID != null).Select(r => r.AssessmentID!.Value).ToList())
			.Where(f => f.Assessment.ComputedActualCashValue > 0m && f.Assessment.ComputedDamages > 0m)
			.DistinctBy(f => f.Assessment.ComputedActualCashValue)
			.Select(f => f.Assessment.AssessmentID).Take(4).ToArray();
		Assert.True(ids.Length >= 2);
		string Expected(IEnumerable<Guid> some)
		{
			List<AssessmentFile> files = ui.Store.LoadAssessmentHeaders(some.ToList());
			System.Globalization.CultureInfo us = System.Globalization.CultureInfo.GetCultureInfo("en-US");
			return $"Actual cash value {files.Sum(f => f.Assessment.ComputedActualCashValue ?? 0m).ToString("C0", us)} · Damages {files.Sum(f => f.Assessment.ComputedDamages ?? 0m).ToString("C0", us)}";
		}

		s.CheckOnly(ids.Take(1));
		string before = s.CheckedTotalsText;
		Assert.Equal(Expected(ids.Take(1)), before);

		// The same one, edited and saved elsewhere: the list reloads with the count unchanged.
		foreach (Guid id in ids.Take(1))
		{
			AssessmentFile f = ui.Store.LoadAssessment(id);
			f.Assessment.BaseCost = (f.Assessment.BaseCost ?? 100m) * 2;
			ui.Store.SaveAssessment(f);
		}
		ui.Services.RaiseDataChanged();
		ui.Pump();
		Assert.Equal(1, s.CheckedCount);
		Assert.NotEqual(before, s.CheckedTotalsText);
		Assert.Equal(Expected(ids.Take(1)), s.CheckedTotalsText);

		// Another one instead.
		s.CheckOnly(ids.Skip(1).Take(1));
		Assert.Equal(Expected(ids.Skip(1).Take(1)), s.CheckedTotalsText);
	}

	[AvaloniaFact]
	public void CheckedRows_ShowTheirTotals_AndACellCanFilterTheListOrBeCopied()
	{
		using UiSession ui = WithSamples();
		StructuresViewModel s = ui.Main.Structures;
		Assert.Equal("", s.CheckedTotalsText);
		s.Rows[0].IsChecked = true;
		s.Rows[1].IsChecked = true;
		decimal damages = ui.Store.LoadAssessmentHeaders(s.Rows.Take(2).Select(r => r.AssessmentID!.Value)).Sum(f => f.Assessment.ComputedDamages ?? 0m);
		Assert.StartsWith("2 selected · Actual cash value $", s.CheckedText);
		Assert.EndsWith("Damages " + damages.ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("en-US")), s.CheckedText);
		s.Rows[1].IsChecked = false;
		s.Rows[0].IsChecked = false;
		Assert.Equal("", s.CheckedTotalsText);

		StructureRowViewModel row = s.Rows.First(r => !string.IsNullOrWhiteSpace(r.Inspector));
		Assert.Equal(row.Inspector, StructuresViewModel.CellText(row, "Inspector"));
		Assert.False(StructuresViewModel.CanFilterByValue(row, "Damaged"));
		Assert.Equal(row.Inspector.Trim(), s.FilterByValue(row, "Inspector"));
		Assert.Equal(row.Inspector.Trim(), s.InspectorFilter);
		Assert.All(s.Rows, r => Assert.Equal(row.Inspector.Trim(), r.Inspector.Trim()));
		Assert.Null(s.FilterByValue(row, "Updated"));
		s.FilterByValue(row, "Owner");
		Assert.Equal(row.Owner, s.Search);

		// A row has a cell for every column, hidden ones too, which is how the menu finds the clicked column.
		ui.Pump();
		DataGrid grid = ui.Window.GetVisualDescendants().OfType<DataGrid>().Single();
		DataGridRow first = grid.GetVisualDescendants().OfType<DataGridRow>().First();
		Assert.InRange(first.GetVisualDescendants().OfType<DataGridCell>().Count(), grid.Columns.Count, grid.Columns.Count + 1); // plus the filler at the end
	}
	[AvaloniaFact]
	public void CommandZ_OffTheEditor_UndoesTheLastListAction_AndRedoPutsItBack()
	{
		using UiSession ui = WithSamples();
		MainViewModel main = ui.Main;
		StructuresViewModel s = main.Structures;
		Assert.Equal("Undo", main.UndoMenuText);
		Assert.False(main.UndoMenuEnabled);
		Assert.False(main.RedoMenuEnabled);

		// Bulk edit two structures, then Command-Z puts both values back.
		s.Rows[0].IsChecked = true;
		s.Rows[1].IsChecked = true;
		List<Guid> ids = s.Rows.Where(r => r.IsChecked).Select(r => r.AssessmentID!.Value).ToList();
		Dictionary<Guid, string> before = ids.ToDictionary(id => id, id => ui.Store.LoadAssessment(id).Assessment.InspectorName);
		_ = s.BulkEditCommand.ExecuteAsync(null);
		ui.Pump();
		BulkEditSheetViewModel sheet = Assert.IsType<BulkEditSheetViewModel>(main.Sheets.Current);
		sheet.SelectedField = sheet.Fields.Single(f => f.Field.Member == nameof(AssessmentRecord.InspectorName));
		Assert.IsType<TextFieldViewModel>(sheet.Input).Text = "Team B";
		sheet.ApplyCommand.Execute(null);
		Assert.Equal("Undo Bulk Edit", main.UndoMenuText);
		Assert.True(main.UndoMenuEnabled);
		Assert.All(ids, id => Assert.Equal("Team B", ui.Store.LoadAssessment(id).Assessment.InspectorName));

		main.UndoCommand.Execute(null);
		Assert.All(ids, id => Assert.Equal(before[id], ui.Store.LoadAssessment(id).Assessment.InspectorName));
		Assert.Equal("Undo", main.UndoMenuText);
		Assert.Equal("Redo Bulk Edit", main.RedoMenuText);

		main.RedoCommand.Execute(null);
		Assert.All(ids, id => Assert.Equal("Team B", ui.Store.LoadAssessment(id).Assessment.InspectorName));
		main.UndoCommand.Execute(null);

		// Delete, then Command-Z restores it from Recently Deleted.
		StructureRowViewModel row = s.Rows.First(r => r.Address.StartsWith("700"));
		s.TrashCommand.Execute(row);
		ui.Pump();
		Assert.Single(ui.Store.GetDeletedItems());
		Assert.Equal("Undo Delete", main.UndoMenuText);
		main.UndoCommand.Execute(null);
		ui.Pump();
		Assert.Empty(ui.Store.GetDeletedItems());
		Assert.Contains(s.Rows, r => r.Address.StartsWith("700"));

		// Tag: Command-Z takes the tag off again.
		long tag = ui.Store.CreateTag("Revisit", "Blue").TagID;
		Guid property = s.Rows[0].Summary.PropertyID;
		s.AddTag(tag, new[] { property });
		Assert.Equal("Undo Tag", main.UndoMenuText);
		Assert.Single(ui.Store.GetTagsForMany(new[] { property })[property]);
		main.UndoCommand.Execute(null);
		Assert.Empty(ui.Store.GetTagsForMany(new[] { property })[property]);

		// A text box with the cursor keeps Undo on for its own typing; a new database starts empty.
		main.SetTextFocused(true);
		Assert.True(main.UndoMenuEnabled);
		main.SetTextFocused(false);
		s.AddTag(tag, new[] { property });
		ui.Services.ListUndo.Clear();
		Assert.False(main.UndoMenuEnabled);
	}
}
