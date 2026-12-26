using Avalonia.Headless.XUnit;
using Sde.App.ViewModels;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Data;

namespace Sde.App.Tests;

/// <summary>The Structures list after a save: reading only the saved structures must leave the list a full reload would give.</summary>
public class StructureListRefreshTests
{
	private sealed record Snapshot(string Rows, int Total, int Substantial, int Close, int Below, int Incomplete, int Checked, string Selected, int Everything);

	private static string Describe(StructureRowViewModel r) =>
		$"{r.Summary}|{r.IsChecked}|{r.TagsText}|{r.State}";

	private static Snapshot Take(StructuresViewModel s) => new Snapshot(
		string.Join("\n", s.Rows.Select(Describe).OrderBy(x => x, StringComparer.Ordinal)),
		s.TotalCount, s.SubstantialCount, s.CloseCount, s.BelowCount, s.IncompleteCount, s.CheckedCount,
		s.Selected?.Summary.ToString(), s.Everything.Count);

	/// <summary>Brings the list up to date with <see cref="StructuresViewModel.Refresh"/>, then reads it all again and checks nothing differs.</summary>
	private static void RefreshAndCompare(UiSession ui, bool expectDelta)
	{
		StructuresViewModel s = ui.Main.Structures;
		List<StructureRowViewModel> before = s.Rows.ToList();
		s.Refresh();
		Snapshot patched = Take(s);
		// A delta keeps the rows of structures nobody saved; a full read makes every row new.
		Assert.Equal(expectDelta, s.Rows.Any(r => before.Contains(r)));
		s.Reload();
		Assert.Equal(Take(s), patched);
	}

	[AvaloniaFact]
	public void Refresh_AfterAMixOfChanges_GivesTheListAFullReloadGives()
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, 8);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructuresViewModel s = ui.Main.Structures;
		Assert.Equal(8, s.Rows.Count);
		List<Guid> ids = s.Rows.Select(r => r.AssessmentID!.Value).ToList();
		TagRecord tag = ui.Store.CreateTag("Revisit", TagColours.Amber);
		ui.Store.SetTags(s.Rows[2].Summary.PropertyID, new[] { tag.TagID });
		s.Reload();
		// Tied update times can put rows in a different order after a full reload.
		StructureRowViewModel Row(Guid id) => s.Rows.Single(r => r.AssessmentID == id);
		Row(ids[1]).IsChecked = true;
		Row(ids[4]).IsChecked = true;
		s.Selected = Row(ids[3]);
		Guid selected = s.Selected.Summary.PropertyID;

		// An edit and save, as the editor does it.
		AssessmentFile f = ui.Store.LoadAssessment(ids[1]);
		f.Property.OwnerLastName = "Edited";
		f.Assessment.InspectorName = "Lee";
		ui.Store.SaveAssessment(f);
		RefreshAndCompare(ui, true);
		Assert.Contains(s.Rows, r => r.Summary.Owner.EndsWith("Edited", StringComparison.Ordinal) && r.IsChecked);

		ui.Store.SaveProperty(new PropertyRecord { StreetNumber = "5", StreetName = "Elm", StructureTypeID = 1 });
		RefreshAndCompare(ui, true);
		Assert.Equal(9, s.Rows.Count);

		ui.Store.SetStatus(ids[5], AssessmentStatus.Reviewed);
		ui.Store.TrashAssessment(ids[7]);
		RefreshAndCompare(ui, true);
		Assert.Contains(s.Rows, r => r.AssessmentID == ids[5] && r.Summary.Status == nameof(AssessmentStatus.Reviewed));
		Assert.DoesNotContain(s.Rows, r => r.AssessmentID == ids[7]);

		// Another program's save, through a second connection to the same file.
		SdeStore other = new SdeStore(SdeDatabase.Open(ui.Store.Database.FilePath));
		AssessmentFile g = other.LoadAssessment(ids[0]);
		g.Assessment.InspectorName = "From elsewhere";
		other.SaveAssessment(g);
		RefreshAndCompare(ui, true);
		Assert.Contains(s.Rows, r => r.AssessmentID == ids[0] && r.Summary.InspectorName == "From elsewhere");

		Assert.Equal(2, s.CheckedCount);
		Assert.True(Row(ids[1]).IsChecked);
		Assert.True(Row(ids[4]).IsChecked);
		Assert.Equal(selected, s.Selected.Summary.PropertyID);
		Assert.Equal("Revisit", Assert.Single(s.Rows, r => r.HasTags).TagsText);
	}

	[AvaloniaFact]
	public void Refresh_ReadsTheWholeList_WhenSomethingTheSavesDoNotVersionChanged()
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, 4);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructuresViewModel s = ui.Main.Structures;
		TagRecord tag = ui.Store.CreateTag("Revisit", TagColours.Amber);
		ui.Store.SetTags(s.Rows[0].Summary.PropertyID, new[] { tag.TagID });
		RefreshAndCompare(ui, false);
		Assert.Single(s.Rows, r => r.HasTags);
	}

	[AvaloniaFact]
	public void ATick_OnAStructureWithNoAssessment_StaysAfterASaveAndAFullRead()
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, 3);
		PropertyRecord bare = ui.Store.SaveProperty(new PropertyRecord { StreetNumber = "5", StreetName = "Elm", StructureTypeID = 1 });
		ui.Services.RaiseDataChanged();
		ui.Pump();
		StructuresViewModel s = ui.Main.Structures;
		s.Rows.Single(r => r.Summary.PropertyID == bare.PropertyID).IsChecked = true;

		bare.OwnerLastName = "Edited";
		ui.Store.SaveProperty(bare);
		RefreshAndCompare(ui, true);
		Assert.Equal(bare.PropertyID, Assert.Single(s.Rows, r => r.IsChecked).Summary.PropertyID);
		Assert.Equal(1, s.CheckedCount);
	}
}
