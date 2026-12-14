using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Sde.App.Views;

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

	[Fact]
	public void Named_RemovesTheLastDragsCopy()
	{
		string first = FileDragOut.Named(Stored(), "one");
		string second = FileDragOut.Named(Stored(), "two");
		Assert.False(File.Exists(first));
		Assert.True(File.Exists(second));
	}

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
}
