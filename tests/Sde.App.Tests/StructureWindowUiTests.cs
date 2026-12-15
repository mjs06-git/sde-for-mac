using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Sde.App.Controls;
using Sde.App.ViewModels;
using Sde.App.ViewModels.Editor;
using Sde.App.Views;
using Sde.Core.Assessments;
using Sde.Data;
using Sde.TestSupport;

namespace Sde.App.Tests;

/// <summary>
/// Open in New Window (item 71): a structure's result, damage and photos in a read-only window of their own, over the
/// same services, that follows the main editor's saves and closes with the main window.
/// </summary>
public class StructureWindowUiTests
{
	private static (AssessmentFile File, StructureWindow Window, StructureWindowViewModel Vm) OpenRanchWindow(UiSession ui)
	{
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Services.RaiseDataChanged();
		ui.Pump();
		ui.Main.OpenInNewWindowCommand.Execute(f.Property.PropertyID);
		ui.Pump();
		StructureWindow window = Assert.Single(ui.Window.StructureWindows.Windows);
		return (f, window, Assert.IsType<StructureWindowViewModel>(window.DataContext));
	}

	[AvaloniaFact]
	public async Task TheWindow_ShowsTheStructure_ItsResult_ItsDamage_AndItsPhotos()
	{
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		string jpg = Path.Combine(ui.Folder, "front.jpg");
		File.WriteAllBytes(jpg, FieldPhotos.Jpeg(SKColors.SteelBlue));
		await ui.Main.Editor.AddPhotosAsync(new[] { jpg });
		ui.Main.Editor.Save();

		ui.Main.Editor.OpenInNewWindowCommand.Execute(null);
		ui.Pump();
		StructureWindow window = Assert.Single(ui.Window.StructureWindows.Windows);
		StructureWindowViewModel vm = Assert.IsType<StructureWindowViewModel>(window.DataContext);

		Assert.Equal(ui.Main.Editor.Title, window.Title);
		Assert.Equal("75.0%", vm.PercentText);
		Assert.True(vm.IsSubstantial);
		Assert.Contains(vm.Elements, e => e.Name == "HVAC");
		PhotoViewModel photo = Assert.Single(vm.Photos);
		await photo.ThumbnailLoaded;
		ui.Pump();
		Assert.True(photo.HasThumbnail);
		ResultHero hero = window.GetVisualDescendants().OfType<ResultHero>().Single(h => h.Name == "StructureHero");
		Assert.Equal("75.0%", hero.PercentText);
		Assert.NotNull(window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "StructurePhotos"));
	}

	[AvaloniaFact]
	public async Task ClosingTheWindow_ReleasesShownAndLateThumbnails()
	{
		using UiSession ui = new UiSession();
		AssessmentFile file = SampleCases.RanchFlood(ui.Store);
		byte[] jpeg = FieldPhotos.Jpeg(SKColors.SteelBlue);
		string path = Path.Combine(ui.Folder, "test.jpg");
		File.WriteAllBytes(path, jpeg);
		file.Attachments.Add(ui.Store.ImportPhoto(file.Assessment.AssessmentID, path, "Front"));
		ui.Store.SaveAssessment(file);
		ui.Main.OpenInNewWindowCommand.Execute(file.Property.PropertyID);
		ui.Pump();
		StructureWindow window = Assert.Single(ui.Window.StructureWindows.Windows);
		StructureWindowViewModel vm = Assert.IsType<StructureWindowViewModel>(window.DataContext);
		PhotoViewModel photo = Assert.Single(vm.Photos);
		await photo.ThumbnailLoaded;
		Bitmap shown = Assert.IsType<Bitmap>(photo.Thumbnail);
		photo.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(PhotoViewModel.Thumbnail))
			{
				Assert.Empty(vm.Photos);
				Assert.Null(photo.Thumbnail);
			}
		};

		TaskCompletionSource<Bitmap> pending = new TaskCompletionSource<Bitmap>();
		Task loaded = photo.SetThumbnailWhenDecodedAsync(pending.Task);
		window.Close();
		Assert.Null(photo.Thumbnail);
		Assert.Throws<ObjectDisposedException>(() => shown.PixelSize);

		using MemoryStream stream = new MemoryStream(jpeg);
		using Bitmap late = new Bitmap(stream);
		pending.SetResult(late);
		await loaded;
		Assert.Empty(vm.Photos);
		Assert.Null(photo.Thumbnail);
		Assert.Throws<ObjectDisposedException>(() => late.PixelSize);
	}

	[AvaloniaFact]
	public void OpeningTheSameStructureAgain_BringsItsWindowForward()
	{
		using UiSession ui = new UiSession();
		(AssessmentFile f, StructureWindow window, _) = OpenRanchWindow(ui);
		ui.Main.OpenInNewWindowCommand.Execute(f.Property.PropertyID);
		ui.Pump();
		Assert.Same(window, Assert.Single(ui.Window.StructureWindows.Windows));

		// Another structure gets a window of its own.
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		Guid other = ui.Store.ListStructures().First(r => r.PropertyID != f.Property.PropertyID && r.AssessmentID != null).PropertyID;
		ui.Main.OpenInNewWindowCommand.Execute(other);
		ui.Pump();
		Assert.Equal(2, ui.Window.StructureWindows.Windows.Count);
	}

	[AvaloniaFact]
	public void SavingInTheMainEditor_UpdatesTheWindow()
	{
		using UiSession ui = new UiSession();
		(AssessmentFile f, _, StructureWindowViewModel vm) = OpenRanchWindow(ui);
		Assert.Equal("75.0%", vm.PercentText);

		ui.Main.OpenAssessment(f.Assessment.AssessmentID);
		ui.Pump();
		AssessmentEditorViewModel e = ui.Main.Editor;
		e.Elements.Single(x => x.Name == "HVAC").UserDamage = 0;
		e.Save();

		Assert.NotEqual("75.0%", vm.PercentText);
		Assert.Equal($"{e.Assessment.PercentDamage:0.0}%", vm.PercentText);
		Assert.DoesNotContain(vm.Elements, x => x.Name == "HVAC");
	}

	[AvaloniaFact]
	public void WhenTheStructureIsDeleted_TheWindowSaysSo()
	{
		using UiSession ui = new UiSession();
		(AssessmentFile f, StructureWindow window, StructureWindowViewModel vm) = OpenRanchWindow(ui);
		Assert.False(vm.IsGone);

		ui.Main.Structures.TrashCommand.Execute(ui.Main.Structures.Rows.Single(r => r.Summary.PropertyID == f.Property.PropertyID));
		ui.Pump();

		Assert.True(vm.IsGone);
		Assert.True(window.GetVisualDescendants().OfType<EmptyState>().Single(s => s.Name == "StructureGone").IsEffectivelyVisible);
	}

	[AvaloniaFact]
	public void ClosingTheMainWindow_ClosesTheExtraWindows_AndAWindowClosedOnItsOwnLeavesTheRest()
	{
		using UiSession ui = new UiSession();
		(AssessmentFile f, StructureWindow first, _) = OpenRanchWindow(ui);
		ScreenTourTests.AddSamples(ui.Store);
		ui.Services.RaiseDataChanged();
		Guid other = ui.Store.ListStructures().First(r => r.PropertyID != f.Property.PropertyID && r.AssessmentID != null).PropertyID;
		ui.Main.OpenInNewWindowCommand.Execute(other);
		ui.Pump();
		StructureWindow second = ui.Window.StructureWindows.Windows.Single(w => w != first);

		first.Close();
		Assert.Same(second, Assert.Single(ui.Window.StructureWindows.Windows));

		ui.Window.Close();
		Assert.Empty(ui.Window.StructureWindows.Windows);
		Assert.False(second.IsVisible);
	}
}
