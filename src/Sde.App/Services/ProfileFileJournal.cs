using System.Security.Cryptography;
using System.Text.Json;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// The file moves for one community profile import. The plan is on this Mac before the first move.
/// The database records the plan's ID in the transaction that applies its sections. If SDE quits
/// between those steps, opening the same database can put the original files back.
/// </summary>
internal sealed class ProfileFileJournal(SdeStore store, string tables, string templates)
{
	internal sealed record Replacement(string Extension, string Archive, string[] Originals, Dictionary<string, string> Incoming);

	private sealed record Plan(Guid Id, Guid DatabaseId, string DatabasePath, List<Replacement> Sections);

	private readonly string _path = Path.Combine(Path.GetDirectoryName(tables)!, ".community-profile.pending");

	public bool Pending => File.Exists(_path);

	// These two folders can be shared by different databases and by other copies of SDE.
	public FileStream TakeLock()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		return File.Open(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	public static string StageName(Guid id) => ".profile-import-" + id.ToString("N");

	public static Replacement Describe(string extension, string archive, string[] originals, string staged) =>
		new Replacement(extension, Path.GetFileName(archive), originals.Select(Path.GetFileName).ToArray(),
			Directory.GetFiles(staged).ToDictionary(Path.GetFileName, Digest));

	private static string Digest(string path)
	{
		using FileStream stream = File.OpenRead(path);
		return Convert.ToHexString(SHA256.HashData(stream));
	}

	public void Begin(Guid id, List<Replacement> sections)
	{
		Plan plan = new Plan(id, store.Database.DatabaseId, store.Database.FilePath, sections);
		if (plan.DatabaseId == Guid.Empty)
		{
			throw new CommunityProfileException("SDE couldn't identify the database. Check the database before importing profile files.");
		}
		CheckFolders(plan);
		string temp = _path + "." + id.ToString("N");
		try
		{
			using (FileStream file = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				JsonSerializer.Serialize(file, plan);
				file.Flush(flushToDisk: true);
			}
			File.Move(temp, _path);
		}
		finally
		{
			File.Delete(temp);
		}
	}

	public void Publish(Guid id, List<Replacement> sections)
	{
		foreach (Replacement section in sections)
		{
			string folder = Folder(section);
			foreach (string name in section.Originals)
			{
				File.Move(Path.Combine(folder, name), Path.Combine(folder, section.Archive, name));
			}
			foreach (string name in section.Incoming.Keys)
			{
				File.Move(Path.Combine(folder, StageName(id), name), Path.Combine(folder, name));
			}
		}
	}

	/// <summary>Called under the file lock. A committed import only needs the journal removed.</summary>
	public void Recover()
	{
		if (!Pending)
		{
			return;
		}
		Plan plan = JsonSerializer.Deserialize<Plan>(File.ReadAllBytes(_path));
		if (plan == null || plan.Id == Guid.Empty || plan.Sections == null || plan.DatabaseId == Guid.Empty)
		{
			throw new IOException("The record of an interrupted community profile import is incomplete.");
		}
		if (store.Database.FilePath != plan.DatabasePath || store.Database.DatabaseId != plan.DatabaseId)
		{
			throw new CommunityProfileException($"Open {plan.DatabasePath} to finish recovering an interrupted community profile import.");
		}
		CheckFolders(plan);
		if (store.GetSetting<Guid>(SdeStore.ProfileImportKey) != plan.Id)
		{
			RollBack(plan.Id, plan.Sections);
		}
		File.Delete(_path);
		foreach (Replacement section in plan.Sections)
		{
			string staging = Path.Combine(Folder(section), StageName(plan.Id));
			if (Directory.Exists(staging))
			{
				// Only discard the staged copies we can identify. Leave unrelated files alone.
				foreach ((string name, string hash) in section.Incoming)
				{
					string file = Path.Combine(staging, name);
					if (File.Exists(file) && Digest(file) == hash)
					{
						File.Delete(file);
					}
				}
				if (!Directory.EnumerateFileSystemEntries(staging).Any())
				{
					Directory.Delete(staging);
				}
			}
		}
	}

	private string Folder(Replacement section) => section.Extension == ".json" ? tables : templates;

	// Validate every name before moving anything. A damaged journal or a redirected staging
	// folder must not send recovery outside the two profile folders.
	private void CheckFolders(Plan plan)
	{
		foreach (Replacement section in plan.Sections)
		{
			if (section?.Originals == null || section.Incoming == null || section.Extension is not (".json" or ".docx")
				|| (section.Originals.Length > 0 && section.Archive == null)
				|| (section.Archive != null && (Path.GetFileName(section.Archive) != section.Archive
					|| !section.Archive.StartsWith("Replaced ", StringComparison.Ordinal)
					|| new DirectoryInfo(Path.Combine(Folder(section), section.Archive)).LinkTarget != null))
				|| new DirectoryInfo(Path.Combine(Folder(section), StageName(plan.Id))).LinkTarget != null
				|| section.Originals.Concat(section.Incoming.Keys).Any(n => Path.GetFileName(n) != n
					|| !string.Equals(Path.GetExtension(n), section.Extension, StringComparison.OrdinalIgnoreCase)))
			{
				throw new IOException("The file list for the interrupted profile import is damaged.");
			}
		}
	}

	/// <summary>Moves are their own progress markers, so recovery itself can also be interrupted and repeated.</summary>
	public void RollBack(Guid id, List<Replacement> sections)
	{
		List<Exception> errors = new();
		foreach (Replacement section in Enumerable.Reverse(sections))
		{
			string folder = Folder(section);
			string staged = Path.Combine(folder, StageName(id));
			foreach ((string name, string hash) in section.Incoming)
			{
				string source = Path.Combine(staged, name);
				string live = Path.Combine(folder, name);
				if (!File.Exists(source))
				{
					TryUndo(() =>
					{
						if (Digest(live) != hash)
						{
							throw new IOException($"The file {live} changed after import.");
						}
						File.Move(live, source);
					});
				}
			}
			foreach (string name in section.Originals)
			{
				string archived = Path.Combine(folder, section.Archive, name);
				string live = Path.Combine(folder, name);
				if (File.Exists(archived) || !File.Exists(live))
				{
					TryUndo(() => File.Move(archived, live));
				}
			}
		}
		if (errors.Count > 0)
		{
			throw new IOException("Some profile files couldn't be restored. Check the Replaced folders for the originals.", new AggregateException(errors));
		}

		void TryUndo(Action undo)
		{
			try
			{
				undo();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				errors.Add(ex);
			}
		}
	}

	public void Finish() => File.Delete(_path);
}
