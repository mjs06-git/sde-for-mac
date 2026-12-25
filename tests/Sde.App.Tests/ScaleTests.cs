using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.Core.Assessments;

namespace Sde.App.Tests;

/// <summary>
/// A community-sized database: after a flood a co-op may assess hundreds of structures. The list must stay quick to
/// load and search, and editing must stay instant (every change recalculates). Bounds are generous; on an M-series
/// Mac the measured times are a small fraction of them.
/// </summary>
public class ScaleTests
{
	/// <summary>
	/// Loads the Structures list for <paramref name="count"/> structures, searches it and opens an assessment. Each bound is
	/// about ten times the time measured on an M-series Mac; GitHub's macOS runner is about five times slower.
	/// </summary>
	private static void ListLoadsSearchesAndOpens(int count, TimeSpan loadBound, TimeSpan searchBound, TimeSpan openBound, string snapshot = null)
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, count);

		Stopwatch sw = Stopwatch.StartNew();
		ui.Services.RaiseDataChanged();
		ui.Pump();
		TimeSpan load = sw.Elapsed;
		Assert.Equal(count, ui.Main.Structures.Rows.Count);
		Assert.True(load < loadBound, $"list load {load.TotalMilliseconds:0} ms");

		sw.Restart();
		ui.Main.Structures.Search = "1234 River";
		ui.Pump();
		TimeSpan search = sw.Elapsed;
		// The search matches inside addresses, so 11234 River matches too.
		Assert.Equal(Enumerable.Range(1001, count - 1).Count(n => n.ToString().EndsWith("1234")), ui.Main.Structures.Rows.Count);
		Assert.True(search < searchBound, $"search {search.TotalMilliseconds:0} ms");
		ui.Main.Structures.Search = "";
		ui.Pump();
		if (snapshot != null)
		{
			ui.Snapshot(snapshot);
		}

		sw.Restart();
		ui.Main.OpenAssessment(ui.Main.Structures.Rows[count / 2].AssessmentID!.Value);
		ui.Pump();
		Assert.NotNull(ui.Main.Editor);
		Assert.True(sw.Elapsed < openBound, $"open {sw.Elapsed.TotalMilliseconds:0} ms");
		TestContext.Current.TestOutputHelper?.WriteLine($"{count:N0} structures: list {load.TotalMilliseconds:0} ms, search {search.TotalMilliseconds:0} ms, open {sw.Elapsed.TotalMilliseconds:0} ms");
	}

	[AvaloniaFact]
	public void AThousandStructures_ListLoadsSearchesAndOpensQuickly() =>
		// List about 0.65 s on an M-series Mac. GitHub's macOS runner has reached 3.07 s for the list and 3.06 s to open.
		ListLoadsSearchesAndOpens(1000, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), "02-structures-1000");

	/// <summary>12 s in all on an M-series Mac, most of it filling the database.</summary>
	[AvaloniaFact]
	public void TenThousandStructures_ListLoadsSearchesAndOpens() =>
		// List 0.83 s, search 40 ms, open 0.57 s on an M-series Mac.
		ListLoadsSearchesAndOpens(10_000, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

	/// <summary>56 s in all on an M-series Mac, too slow for every CI run: <c>--filter "Category!=Slow"</c> leaves it out.</summary>
	[AvaloniaFact]
	[Trait("Category", "Slow")]
	public void FiftyThousandStructures_ListLoadsSearchesAndOpens() =>
		// List 1.25 s, search 52 ms, open 0.48 s on an M-series Mac.
		ListLoadsSearchesAndOpens(50_000, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));

	[AvaloniaFact]
	public async Task ReviewPage_ShowsLoadingWhileItReads_ThenFillsTheQueue()
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, 50);
		ui.Main.ShowCommand.Execute(ViewModels.Page.Review);
		Assert.True(ui.Main.Review.IsLoading);
		await ui.Main.Review.ReloadAsync(); // a newer load: the first stands down, this one fills the page
		Assert.False(ui.Main.Review.IsLoading);
		Assert.Equal(50, ui.Main.Review.Rows.Count);
	}

	/// <summary>Laying out every finding at once froze the window (12 s for 2,000 structures), so a card starts with its first rows.</summary>
	[AvaloniaFact]
	public void ReviewChecks_LayOutTheFirstFindings_AndShowMoreReachesTheRest()
	{
		using UiSession ui = new UiSession();
		Community.Populate(ui.Store, 300);
		ui.Services.RaiseDataChanged();
		ui.Main.ShowCommand.Execute(ViewModels.Page.Review);
		ui.Pump();
		ui.Main.Review.TabIndex = 1;
		ui.Pump();

		QaGroupViewModel Group() => ui.Main.Review.Groups.First(g => g.Findings.Count == 300);
		string rule = Group().Rule.Id;
		int RowsOnScreen() => ui.Window.GetVisualDescendants().OfType<Border>()
			.Count(b => b.Classes.Contains("cardRow") && b.DataContext is QaFindingViewModel f && f.Rule.Id == rule);
		Button More() => ui.Window.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.DataContext, Group()));

		Assert.Equal("300 open", Group().CountText);
		Assert.Equal(50, RowsOnScreen());
		Assert.Equal("Show 100 More", More().Content);

		// From the keyboard, the focus goes on to the first row that was added.
		More().Focus(NavigationMethod.Tab);
		ui.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
		ui.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
		ui.Pump();
		Assert.Equal(150, RowsOnScreen());
		Assert.Same(Group().Findings[50], ((Control)ui.Window.FocusManager!.GetFocusedElement())?.DataContext);

		// Reading the page again, as setting a finding aside does, keeps the rows that were added.
		ui.Main.Review.Reload();
		ui.Pump();
		Assert.Equal(150, RowsOnScreen());

		More().Command!.Execute(null);
		ui.Pump();
		Assert.Equal("Show 50 More", More().Content);
		More().Command!.Execute(null);
		ui.Pump();
		Assert.Equal(300, RowsOnScreen());
		Assert.Equal(Group().Findings, Group().Shown);
		Assert.False(More().IsEffectivelyVisible);
	}

	[AvaloniaFact]
	public void Editing_RecalculatesInstantly()
	{
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		AssessmentEditorViewModel e = ui.Main.Editor;

		const int edits = 200;
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < edits; i++)
		{
			e.Elements[i % e.Elements.Count].UserDamage = i % 21 * 5; // what dragging a slider does
		}
		ui.Pump();
		double perEdit = sw.Elapsed.TotalMilliseconds / edits;
		Assert.True(perEdit < 25, $"{perEdit:0.0} ms per edit");
		TestContext.Current.TestOutputHelper?.WriteLine($"{perEdit:0.00} ms per edit (recalculation included)");
		e.Save();
		Assert.Equal(e.PercentText, $"{ui.Store.LoadAssessment(f.Assessment.AssessmentID).Assessment.PercentDamage:0.0}%");
	}
}
