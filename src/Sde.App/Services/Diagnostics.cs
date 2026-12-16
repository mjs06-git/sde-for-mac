using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sde.Data;

namespace Sde.App.Services;

/// <summary>
/// Help, then Export Diagnostics: one zip to attach when reporting a problem. It holds the logs, the app's settings
/// without the name written in edit history, and a short "about" file (versions, schema, database size). File paths in
/// the logs and settings name the home folder as "~". No assessment data and no database.
/// </summary>
public static class Diagnostics
{
	/// <summary>Writes the zip to <paramref name="zipPath"/>, replacing any file there only once the zip is complete.</summary>
	public static void Write(string zipPath, AppSettings settings, SdeStore store)
	{
		Write(zipPath, Snapshot(settings), store);
	}

	/// <summary>Captures settings on their owning thread before background work begins.</summary>
	public static JsonNode Snapshot(AppSettings settings) => JsonSerializer.SerializeToNode(settings);

	/// <summary>Writes diagnostics from a previously captured settings snapshot.</summary>
	public static void Write(string zipPath, JsonNode settings, SdeStore store)
	{
		string partial = zipPath + ".partial";
		using (FileStream fs = new FileStream(partial, FileMode.Create, FileAccess.Write))
		using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
		{
			AddText(zip, "about.txt", About(store));
			JsonNode json = settings.DeepClone();
			json!.AsObject().Remove(nameof(AppSettings.YourName));
			// Relaxed escaping keeps a non-ASCII home folder as written, so it is found and replaced.
			AddText(zip, "app-settings.json", HomeAsTilde(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
			if (Directory.Exists(AppLog.Folder))
			{
				foreach (string log in Directory.GetFiles(AppLog.Folder, "sde-*.log").Order())
				{
					// The log may be written to while it is copied.
					using FileStream source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
					using StreamReader reader = new StreamReader(source);
					AddText(zip, "Logs/" + Path.GetFileName(log), HomeAsTilde(reader.ReadToEnd()));
				}
			}
		}
		File.Move(partial, zipPath, overwrite: true);
	}

	/// <summary>The home folder (which carries the Mac account's name) written as "~", but not inside a longer name such as /Users/patricia.</summary>
	private static string HomeAsTilde(string text)
	{
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('/');
		return home.Length == 0 ? text : Regex.Replace(text, Regex.Escape(home) + @"(?![\w-])", "~");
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
