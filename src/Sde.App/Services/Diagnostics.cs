using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// Help, then Export Diagnostics: one zip to attach when reporting a problem. It holds the logs, the app's settings
/// without the name written in edit history, and a short "about" file (versions, schema, database size). No assessment
/// data and no database.
/// </summary>
public static class Diagnostics
{
	/// <summary>Writes the zip to <paramref name="zipPath"/>, replacing any file there only once the zip is complete.</summary>
	public static void Write(string zipPath, AppSettings settings, SdeStore store)
	{
		string partial = zipPath + ".partial";
		using (FileStream fs = new FileStream(partial, FileMode.Create, FileAccess.Write))
		using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
		{
			AddText(zip, "about.txt", About(store));
			JsonNode json = JsonSerializer.SerializeToNode(settings);
			json!.AsObject().Remove(nameof(AppSettings.YourName));
			AddText(zip, "app-settings.json", json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
			if (Directory.Exists(AppLog.Folder))
			{
				foreach (string log in Directory.GetFiles(AppLog.Folder, "sde-*.log").Order())
				{
					// The log may be written to while it is copied.
					using FileStream source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
					using Stream entry = zip.CreateEntry("Logs/" + Path.GetFileName(log)).Open();
					source.CopyTo(entry);
				}
			}
		}
		File.Move(partial, zipPath, overwrite: true);
	}

	private static string About(SdeStore store)
	{
		StringBuilder s = new StringBuilder();
		s.AppendLine("SDE for Mac " + AppVersion.Running);
		s.AppendLine("Written " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
		s.AppendLine("System: " + RuntimeInformation.OSDescription + " (" + RuntimeInformation.OSArchitecture + ")");
		s.AppendLine(".NET: " + RuntimeInformation.FrameworkDescription);
		s.AppendLine("Schema version this app writes: " + SdeDatabase.MacSchemaVersion);
		string db = store?.Database.FilePath;
		if (db != null && File.Exists(db))
		{
			s.AppendLine("Database size: " + new FileInfo(db).Length.ToString("N0") + " bytes");
		}
		s.AppendLine("Density: " + (Appearance.IsCompact ? "Compact" : "Comfortable"));
		return s.ToString();
	}

	private static void AddText(ZipArchive zip, string name, string text)
	{
		using StreamWriter w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
		w.Write(text);
	}
}
