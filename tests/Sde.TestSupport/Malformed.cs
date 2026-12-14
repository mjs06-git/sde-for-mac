using System.Text;
using Xunit;

namespace Sde.TestSupport;

/// <summary>
/// Damaged copies of a real file (cut short, bytes flipped) for the readers that take a file from the user.
/// A reader passes when each copy either reads or fails the way its callers already handle, and finishes in time.
/// </summary>
public static class Malformed
{
	/// <summary>The longest one read may take before the test calls it a hang.</summary>
	public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	/// <summary>Cut at 0 bytes, 1 byte, half and the last byte removed; then bytes flipped at fixed random positions (6 in the first 64 bytes, 10 anywhere).</summary>
	public static IEnumerable<(string Name, byte[] Bytes)> Variants(byte[] original, int seed = 96)
	{
		foreach (int cut in new[] { 0, 1, original.Length / 2, original.Length - 1 }.Distinct().Where(c => c >= 0 && c < original.Length))
		{
			yield return ($"cut at {cut} of {original.Length}", original[..cut]);
		}
		Random random = new Random(seed);
		for (int i = 0; i < 16 && original.Length > 0; i++)
		{
			int at = random.Next(i < 6 ? Math.Min(64, original.Length) : original.Length);
			byte[] copy = (byte[])original.Clone();
			copy[at] ^= (byte)random.Next(1, 256);
			yield return ($"byte {at} flipped", copy);
		}
	}

	/// <summary>
	/// Runs <paramref name="read"/> on each damaged copy of the file at <paramref name="path"/>. The copy sits in a temp folder with
	/// the file's name and any sibling files with the same name stem (a shapefile's .shx, .dbf and .prj), so the reader finds them.
	/// <paramref name="isClean"/> says which exceptions callers already handle; any other exception, or a read that outlasts <see cref="Timeout"/>, fails the test.
	/// </summary>
	public static void CheckFile(string path, Action<string> read, Func<Exception, bool> isClean) =>
		CheckBytes(File.ReadAllBytes(path), Path.GetFileName(path), read, isClean, siblingsOf: path);

	public static void CheckBytes(byte[] original, string fileName, Action<string> read, Func<Exception, bool> isClean, string siblingsOf = null)
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-malformed-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			if (siblingsOf != null)
			{
				foreach (string other in Directory.GetFiles(Path.GetDirectoryName(siblingsOf)!, Path.GetFileNameWithoutExtension(siblingsOf) + ".*"))
				{
					File.Copy(other, Path.Combine(folder, Path.GetFileName(other)));
				}
			}
			string target = Path.Combine(folder, fileName);
			StringBuilder failures = new StringBuilder();
			foreach ((string name, byte[] bytes) in Variants(original))
			{
				File.WriteAllBytes(target, bytes);
				Exception thrown = null;
				Task task = Task.Run(() =>
				{
					try
					{
						read(target);
					}
					catch (Exception ex)
					{
						thrown = ex;
					}
				});
				if (!task.Wait(Timeout))
				{
					failures.AppendLine($"{name}: still running after {Timeout.TotalSeconds:0} s");
					break; // The stuck thread still holds the file; later copies would only pile up.
				}
				if (thrown != null && !isClean(thrown))
				{
					failures.AppendLine($"{name}: {thrown.GetType().Name}: {thrown.Message} at {thrown.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
				}
			}
			Assert.True(failures.Length == 0, $"{fileName} did not fail cleanly:{Environment.NewLine}{failures}");
		}
		finally
		{
			try
			{
				Directory.Delete(folder, recursive: true);
			}
			catch (IOException)
			{
			}
		}
	}
}
