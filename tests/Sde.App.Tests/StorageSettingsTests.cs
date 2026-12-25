using Avalonia.Headless.XUnit;
using SkiaSharp;
using Sde.App.Services;
using Sde.App.ViewModels;
using Sde.Core.Assessments;
using Sde.Core.Records;
using Sde.Interop.Photos;
using Sde.TestSupport;

namespace Sde.App.Tests;

/// <summary>Settings, Backups, Storage: sizes, unused files, and shrinking stored photos.</summary>
public class StorageSettingsTests
{
	private static readonly DateTime Taken = new DateTime(2026, 3, 14, 10, 30, 0);

	private static string AddPhoto(UiSession ui, AssessmentFile f, string name, int width)
	{
		string source = Path.Combine(ui.Folder, name);
		File.WriteAllBytes(source, FieldPhotos.Jpeg(new SKColor(90, 120, 150), Taken, 39.75, -84.19, width));
		AttachmentRecord a = ui.Store.ImportPhoto(f.Assessment.AssessmentID, source, name);
		f.Attachments.Add(a);
		ui.Store.SaveAssessment(f);
		return ui.Store.PhotoPath(a);
	}

	private static int LongEdge(string path)
	{
		using SKBitmap bitmap = SKBitmap.Decode(path);
		return Math.Max(bitmap.Width, bitmap.Height);
	}

	[AvaloniaFact]
	public async Task TheStorageSection_ShowsSizes_AndFindUnusedFilesListsBeforeAnythingMoves()
	{
		using UiSession ui = new UiSession();
		BindingErrors.Instance.Messages.Clear();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		string photo = AddPhoto(ui, f, "a.jpg", 480);
		string orphan = Path.Combine(ui.Store.AttachmentsFolder, "stray.jpg");
		File.WriteAllBytes(orphan, new byte[64]);
		ui.Main.ShowCommand.Execute(Page.Settings);
		ui.Main.Settings.Show(SettingsCategory.Backups);
		SettingsViewModel vm = ui.Main.Settings;
		await vm.RefreshStorageAsync();
		ui.Pump();

		Assert.Equal(new[] { "Database", "Photos", "Documents", "Map layers", "Backups" }, vm.StorageLines.Select(l => l.Name).ToArray());
		Assert.StartsWith("2 files", vm.StorageLines.Single(l => l.Name == "Photos").Detail);
		Assert.Empty(AccessibilityTests.Unnamed(ui.Window));

		List<string> trashed = new List<string>();
		vm.MoveToTrash = trashed.Add;
		ui.Dialogs.Answers.Enqueue(false);
		await vm.FindUnusedFilesCommand.ExecuteAsync(null);
		Assert.Contains("stray.jpg", ui.Dialogs.Confirmations.Single());
		Assert.DoesNotContain("a.jpg", ui.Dialogs.Confirmations.Single());
		Assert.Empty(trashed);

		await vm.FindUnusedFilesCommand.ExecuteAsync(null);
		Assert.Equal(new[] { orphan }, trashed.ToArray());
		Assert.True(File.Exists(photo));
		Assert.True(BindingErrors.Instance.Messages.IsEmpty, string.Join("\n", BindingErrors.Instance.Messages.Distinct().Take(20)));
	}

	[AvaloniaFact]
	public void Shrinking_KeepsDateAndPosition_AndTheMarkupFractionsStillFit_AndASmallPhotoIsLeftAlone()
	{
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "sips is a macOS tool.");
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		string big = AddPhoto(ui, f, "big.jpg", 1600);
		string small = AddPhoto(ui, f, "small.jpg", 480);
		string markup = "{\"Version\":1,\"Shapes\":[{\"Kind\":\"Box\",\"X1\":0.1,\"Y1\":0.2,\"X2\":0.6,\"Y2\":0.7}]}";
		ui.Store.SavePhotoMarkup(Path.GetFileName(big), markup);
		long before = new FileInfo(big).Length;
		byte[] smallBytes = File.ReadAllBytes(small);

		List<DownsizeCandidate> found = PhotoDownsizer.Find(Directory.GetFiles(ui.Store.AttachmentsFolder), 1000);
		Assert.Equal(big, Assert.Single(found).Path);
		long saved = PhotoDownsizer.ShrinkAll(found, 1000, (_, _) => { }, CancellationToken.None);

		Assert.True(saved > 0 && new FileInfo(big).Length == before - saved);
		Assert.Equal(1000, LongEdge(big));
		PhotoInfo info = PhotoMetadata.Read(big);
		Assert.Equal(Taken, info.TakenOn);
		Assert.Equal(39.75, info.Latitude.Value, 3);
		Assert.Equal(-84.19, info.Longitude.Value, 3);
		Assert.Equal(markup, ui.Store.GetPhotoMarkup(Path.GetFileName(big)));
		Assert.Equal(smallBytes, File.ReadAllBytes(small));
		Assert.Empty(Directory.GetFiles(ui.Store.AttachmentsFolder, "*.tmp"));
	}

	[AvaloniaFact]
	public void Stopping_LeavesEveryPhotoUntouchedOrFullyReplaced_AndNoTemporaryFile()
	{
		Assert.SkipUnless(OperatingSystem.IsMacOS(), "sips is a macOS tool.");
		using UiSession ui = new UiSession();
		AssessmentFile f = SampleCases.RanchFlood(ui.Store);
		string[] paths = { AddPhoto(ui, f, "one.jpg", 1600), AddPhoto(ui, f, "two.jpg", 1600), AddPhoto(ui, f, "three.jpg", 1600) };
		byte[][] originals = paths.Select(File.ReadAllBytes).ToArray();
		List<DownsizeCandidate> found = PhotoDownsizer.Find(paths, 1000);
		using CancellationTokenSource stop = new CancellationTokenSource();

		Assert.Throws<OperationCanceledException>(() => PhotoDownsizer.ShrinkAll(found, 1000, (done, _) => stop.Cancel(), stop.Token));

		Assert.Equal(1000, LongEdge(paths.Single(p => LongEdge(p) != 1600)));
		Assert.Equal(2, paths.Count(p => File.ReadAllBytes(p).SequenceEqual(originals[Array.IndexOf(paths, p)])));
		Assert.Empty(Directory.GetFiles(ui.Store.AttachmentsFolder, "*.tmp"));
	}
}
