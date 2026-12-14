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

	[Fact]
	public void Named_RemovesTheLastDragsCopy()
	{
		string first = FileDragOut.Named(Stored(), "one");
		string second = FileDragOut.Named(Stored(), "two");
		Assert.False(File.Exists(first));
		Assert.True(File.Exists(second));
	}
}
