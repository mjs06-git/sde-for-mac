using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Sde.App.ViewModels.Editor;
using Sde.App.ViewModels.Sheets;
using Sde.App.Views;
using Sde.Core.Assessments;
using Sde.Data;
using SkiaSharp;

namespace Sde.App.Tests;

public sealed class FileDragOutTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "sde-dragout-" + Guid.NewGuid().ToString("N"));
	private readonly string _saved = FileDragOut.CopiesFolder;

	public FileDragOutTests()
	{
		Directory.CreateDirectory(_folder);
		FileDragOut.CopiesFolder = Path.Combine(_folder, "copies");
	}

	public void Dispose()
	{
		FileDragOut.CopiesFolder = _saved;
		Directory.Delete(_folder, recursive: true);
	}

	private string Stored(string name = "f2ff55d8-ff8d-4631-8473-8dc1286ef2b9.jpg")
	{
		string path = Path.Combine(_folder, name);
		File.WriteAllText(path, "photo");
		return path;
	}

	[Theory]
	[InlineData("test-photo", "test-photo.jpg")]
	[InlineData("Front porch.jpg", "Front porch.jpg")]
	[InlineData("Front porch.JPG", "Front porch.jpg")]
	[InlineData("Water line: 3/4 ft", "Water line- 3-4 ft.jpg")]
	[InlineData("report.v2", "report.v2.jpg")]
	public void Named_CopiesTheFileUnderTheNameThePersonKnows(string name, string expected)
	{
		string stored = Stored();
		string copy = FileDragOut.Named(stored, name);
		Assert.Equal(expected, Path.GetFileName(copy));
		Assert.StartsWith(FileDragOut.CopiesFolder, copy);
		Assert.Equal("photo", File.ReadAllText(copy));
		Assert.True(File.Exists(stored));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("  ")]
	[InlineData("...")]
	[InlineData("plan.jpg")]
	public void Named_KeepsTheStoredFile_WhenThereIsNoOtherName(string name)
	{
		string stored = Stored("plan.jpg");
		Assert.Equal(stored, FileDragOut.Named(stored, name));
	}

	[Theory]
	[InlineData(null, "plan.jpg")]
	[InlineData("  ", "plan.jpg")]
	[InlineData("plan.jpg", "plan.jpg")]
	[InlineData("Front porch", "Front porch.jpg")]
	public void Named_WithAlwaysCopy_NeverHandsOutTheStoredFile(string name, string expected)
	{
		string stored = Stored("plan.jpg");
		string copy = FileDragOut.Named(stored, name, alwaysCopy: true);
		Assert.NotEqual(stored, copy);
		Assert.StartsWith(FileDragOut.CopiesFolder, copy);
		Assert.Equal(expected, Path.GetFileName(copy));
		File.Delete(copy);   // what a drop that moves the file does
		Assert.True(File.Exists(stored));
	}

	[Fact]
	public void Named_WithAlwaysCopy_GivesNoFile_WhenTheCopyFails()
	{
		string stored = Stored();
		File.WriteAllText(FileDragOut.CopiesFolder, "in the way");   // a file where the copies folder goes
		Assert.Null(FileDragOut.Named(stored, "Front porch", alwaysCopy: true));
		Assert.Equal(stored, FileDragOut.Named(stored, "Front porch"));   // a copy-only drag still falls back to the stored file
	}

	[AvaloniaFact]
	public async Task StartingADrag_ReplacesThePreviousCopies_AndKeepsEveryFileInThisDrag()
	{
		string first = Stored("one.jpg");
		string second = Stored("two.jpg");
		File.WriteAllText(second, "second photo");
		string stale = FileDragOut.Named(first, "previous drag");
		Window window = new Window { Content = new Border { Background = Brushes.Transparent } };
		using Pointer pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
		string[] offered = null;
		DragDrop.SetAllowDrop(window, true);
		window.AddHandler(DragDrop.DragOverEvent, (_, e) =>
			offered = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).ToArray());
		try
		{
			window.Show();
			Task drag = FileDragOut.StartAsync(window, Press(window, pointer), new[] { first, second }, "Same name");
			try
			{
				window.MouseMove(new Point(20, 20), RawInputModifiers.LeftMouseButton);
				window.MouseMove(new Point(40, 40), RawInputModifiers.LeftMouseButton);
			}
			finally
			{
				window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
				await drag.WaitAsync(TimeSpan.FromSeconds(5));
			}
			Assert.False(FileDragOut.InProgress);
			Assert.False(File.Exists(stale));
			Assert.NotNull(offered);
			Assert.Equal(2, offered.Length);
			Assert.All(offered, path => Assert.Equal("Same name.jpg", Path.GetFileName(path)));
			Assert.Equal(new[] { "photo", "second photo" }, offered.Select(File.ReadAllText).Order());
			Assert.True(File.Exists(first));
			Assert.True(File.Exists(second));
		}
		finally
		{
			window.Close();
		}
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void APressCanceledByCaptureLossOrButtonUp_CannotStartADrag(bool loseCapture)
	{
		string path = Stored();
		Border row = new Border();
		Border host = new Border { Child = row };
		Window window = new Window { Content = host };
		try
		{
			FileDragOut.Attach(host, _ => new[] { path }, _ => "Drag");
			window.Show();
			using Pointer pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
			row.RaiseEvent(Press(row, pointer));
			pointer.Capture(row);
			if (loseCapture)
			{
				pointer.Capture(null);
			}
			else
			{
				row.RaiseEvent(Move(row, pointer, 4, RawInputModifiers.None));
			}
			row.RaiseEvent(Move(row, pointer, 20, RawInputModifiers.LeftMouseButton));
			Assert.False(Directory.Exists(FileDragOut.CopiesFolder));

			row.RaiseEvent(Press(row, pointer));
			row.RaiseEvent(Move(row, pointer, 4, RawInputModifiers.LeftMouseButton));
			Assert.False(Directory.Exists(FileDragOut.CopiesFolder));
			row.RaiseEvent(Move(row, pointer, 20, RawInputModifiers.LeftMouseButton));
			Assert.Single(Directory.GetFiles(FileDragOut.CopiesFolder, "Drag.jpg", SearchOption.AllDirectories));
		}
		finally
		{
			if (FileDragOut.InProgress)
			{
				window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
			}
			window.Close();
		}
	}

	[AvaloniaTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void CaptureTransferredToASibling_CancelsTheOriginalItem(bool captureOnParent)
	{
		Border source = new Border();
		Border first = new Border { Child = source };
		Border second = new Border();
		StackPanel host = new StackPanel { Children = { first, second } };
		Window window = new Window { Content = host };
		List<Control> dragged = new List<Control>();
		FileDragOut.AttachDragHandler(host, c => c, (item, _) =>
		{
			dragged.Add(item);
			return Task.CompletedTask;
		});
		try
		{
			window.Show();
			using Pointer pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
			if (captureOnParent)
			{
				first.PointerPressed += (_, e) => e.Pointer.Capture(first);
			}
			source.RaiseEvent(Press(source, pointer));
			if (!captureOnParent)
			{
				pointer.Capture(source);
			}
			pointer.Capture(second);
			second.RaiseEvent(Move(second, pointer, 20, RawInputModifiers.LeftMouseButton));
			Assert.Empty(dragged);

			second.RaiseEvent(Press(second, pointer));
			second.RaiseEvent(Move(second, pointer, 20, RawInputModifiers.LeftMouseButton));
			Assert.Same(second, Assert.Single(dragged));
		}
		finally
		{
			window.Close();
		}
	}

	private static PointerPressedEventArgs Press(Control target, Pointer pointer) =>
		new PointerPressedEventArgs(target, pointer, target, new Point(), 0,
			new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None);

	private static PointerEventArgs Move(Control target, Pointer pointer, double x, RawInputModifiers modifiers) =>
		new PointerEventArgs(InputElement.PointerMovedEvent, target, pointer, target, new Point(x, 0), 1,
			new PointerPointProperties(modifiers, PointerUpdateKind.Other), KeyModifiers.None);

	// A photo's handle drags the photo within the window and its file out of it. macOS needs one pasteboard item per
	// drag item, so the in-window data has to ride on the file's item: two items stopped the app at the start of the drag.
	[AvaloniaFact]
	public void Transfer_PutsTheInWindowDataOnTheFilesItem()
	{
		DataFormat<string> inWindow = DataFormat.CreateInProcessFormat<string>("sde-test-photo");
		Window window = new Window();
		IStorageItem first = window.StorageProvider.TryGetFileFromPathAsync(Stored("one.jpg")).GetAwaiter().GetResult();
		IStorageItem second = window.StorageProvider.TryGetFileFromPathAsync(Stored("two.jpg")).GetAwaiter().GetResult();

		DataTransfer one = FileDragOut.Transfer(new[] { first }, DataTransferItem.Create(inWindow, "photo 2"));
		DataTransferItem item = Assert.Single(one.Items);
		Assert.Equal("photo 2", item.TryGetValue(inWindow));
		Assert.Equal("one.jpg", item.TryGetFile()?.Name);

		DataTransfer two = FileDragOut.Transfer(new[] { first, second }, DataTransferItem.Create(inWindow, "photo 2"));
		Assert.Equal(2, two.Items.Count);
		Assert.Equal(new[] { "one.jpg", "two.jpg" }, two.Items.Select(i => i.TryGetFile()?.Name));
		Assert.Equal("photo 2", two.TryGetValue(inWindow));

		Assert.Single(FileDragOut.Transfer(Array.Empty<IStorageItem>(), DataTransferItem.Create(inWindow, "photo 2")).Items);
		window.Close();
	}

	[AvaloniaFact]
	public async Task EditorRejectsItsOwnThumbnailDrag()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel editor = OpenEditor(ui);
		await AddPhotos(ui, editor, "front.jpg");
		PhotoViewModel photo = Assert.Single(editor.Photos);
		Image image = PhotoCard(ui, photo).GetVisualDescendants().OfType<Image>().Single();
		DataTransfer data = FileDragOut.Transfer(new[] { await ui.Window.StorageProvider.TryGetFileFromPathAsync(photo.Path) }, null);

		FileDragOut.InProgress = true;
		try
		{
			DragDropEffects over = RouteDrag(image, DragDrop.DragOverEvent, data);
			DragDropEffects drop = RouteDrag(image, DragDrop.DropEvent, data);
			Assert.Equal(DragDropEffects.None, over);
			Assert.Equal(DragDropEffects.None, drop);
			Assert.Same(photo, Assert.Single(editor.Photos));
		}
		finally
		{
			FileDragOut.InProgress = false;
			// Let an import finish before the database closes if this test detects a regression.
			for (int i = 0; i < 100 && editor.IsAddingPhotos; i++)
			{
				await Task.Delay(10);
			}
		}
	}

	[AvaloniaFact]
	public async Task DocumentsRejectTheirOwnRowDrag_AndStillOfferExternalFiles()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel editor = OpenEditor(ui);
		string original = Stored("Permit.pdf");
		ui.Store.AddDocument(editor.Property.PropertyID, original, DocumentKinds.Permit, "Permit");
		Task show = editor.ShowDocumentsCommand.ExecuteAsync(null);
		ui.Pump();
		DocumentsSheetViewModel sheet = Assert.IsType<DocumentsSheetViewModel>(ui.Main.Sheets.Current);
		DocumentsSheetView view = ui.Window.GetVisualDescendants().OfType<DocumentsSheetView>().Single();
		Border row = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("documentRow"));
		string path = sheet.FilePath(Assert.Single(sheet.Rows));
		DataTransfer data = FileDragOut.Transfer(new[] { await ui.Window.StorageProvider.TryGetFileFromPathAsync(path) }, null);
		try
		{
			FileDragOut.InProgress = true;
			DragDropEffects over = RouteDrag(row, DragDrop.DragOverEvent, data);
			DragDropEffects drop = RouteDrag(row, DragDrop.DropEvent, data);
			Assert.False(sheet.IsAdding);
			Assert.Equal(DragDropEffects.None, over);
			Assert.Equal(DragDropEffects.None, drop);
			FileDragOut.InProgress = false;

			DataTransfer external = FileDragOut.Transfer(new[] { await ui.Window.StorageProvider.TryGetFileFromPathAsync(original) }, null);
			Assert.Equal(DragDropEffects.Copy, RouteDrag(row, DragDrop.DragOverEvent, external));
			RouteDrag(row, DragDrop.DropEvent, external);
			Assert.Equal("Permit.pdf", sheet.PendingName);
		}
		finally
		{
			FileDragOut.InProgress = false;
			sheet.DoneCommand.Execute(null);
			await show;
		}
	}

	[AvaloniaFact]
	public async Task PhotoHandleRejectsASelfDrop_AndMovesToADifferentCard()
	{
		using UiSession ui = new UiSession();
		AssessmentEditorViewModel editor = OpenEditor(ui);
		await AddPhotos(ui, editor, "front.jpg", "side.jpg", "back.jpg");
		PhotoViewModel[] photos = editor.Photos.ToArray();
		Border self = PhotoCard(ui, photos[1]);
		Border target = PhotoCard(ui, photos[2]);
		DataFormat<PhotoViewModel> photoFormat = DataFormat.CreateInProcessFormat<PhotoViewModel>("sde-photo");
		DataTransfer data = FileDragOut.Transfer(new[] { await ui.Window.StorageProvider.TryGetFileFromPathAsync(photos[1].Path) },
			DataTransferItem.Create(photoFormat, photos[1]));

		FileDragOut.InProgress = true;
		try
		{
			Assert.Equal(DragDropEffects.None, RouteDrag(self, DragDrop.DragOverEvent, data));
			Assert.Equal(DragDropEffects.Move, RouteDrag(target, DragDrop.DragOverEvent, data));
			RouteDrag(self, DragDrop.DropEvent, data);
			Assert.Equal(photos, editor.Photos);
			Assert.Equal(DragDropEffects.Move, RouteDrag(target, DragDrop.DropEvent, data));
			Assert.Equal(new[] { photos[0], photos[2], photos[1] }, editor.Photos);
			Assert.False(ui.Window.DropOverlayView.IsVisible);
		}
		finally
		{
			FileDragOut.InProgress = false;
		}
	}

	private static AssessmentEditorViewModel OpenEditor(UiSession ui)
	{
		AssessmentFile file = SampleCases.RanchFlood(ui.Store);
		ui.Main.OpenAssessment(file.Assessment.AssessmentID);
		ui.Pump();
		return ui.Main.Editor;
	}

	private static async Task AddPhotos(UiSession ui, AssessmentEditorViewModel editor, params string[] names)
	{
		string[] paths = names.Select(name => Path.Combine(ui.Folder, name)).ToArray();
		foreach (string path in paths)
		{
			File.WriteAllBytes(path, FieldPhotos.Jpeg(SKColors.SteelBlue));
		}
		await editor.AddPhotosAsync(paths);
		await Task.WhenAll(editor.Photos.Select(p => p.ThumbnailLoaded));
		editor.SelectedSection = editor.Sections.OfType<PhotosSectionViewModel>().Single();
		ui.Pump();
	}

	private static Border PhotoCard(UiSession ui, PhotoViewModel photo) =>
		ui.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("photoCard") && b.DataContext == photo);

	private static DragDropEffects RouteDrag(Control target, RoutedEvent<DragEventArgs> routedEvent, DataTransfer data)
	{
		DragEventArgs e = new DragEventArgs(routedEvent, data, target, new Point(), KeyModifiers.None)
		{
			DragEffects = DragDropEffects.Copy | DragDropEffects.Move,
		};
		target.RaiseEvent(e);
		return e.DragEffects;
	}
}
