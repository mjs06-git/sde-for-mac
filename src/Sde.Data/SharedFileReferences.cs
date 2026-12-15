using Dapper;
using Microsoft.Data.Sqlite;

namespace Sde.Data;

/// <summary>References to files in the attachments and documents folders shared by co-located databases.</summary>
internal static class SharedFileReferences
{
	// On macOS, directory listings and stored paths can spell the same name with different Unicode
	// compositions. Compare both sides in NFC, retaining the actual path for file operations.
	private sealed class FileNameComparer : IEqualityComparer<string>
	{
		public bool Equals(string x, string y) => StringComparer.OrdinalIgnoreCase.Equals(x?.Normalize(), y?.Normalize());

		public int GetHashCode(string name) => StringComparer.OrdinalIgnoreCase.GetHashCode(name.Normalize());
	}

	internal static IEnumerable<string> DatabasePaths(string folder) => Directory.EnumerateFiles(folder)
		.Where(path => string.Equals(Path.GetExtension(path), ".sqlite", StringComparison.OrdinalIgnoreCase));

	/// <summary>Returns null if any database or the database folder could not be read safely.</summary>
	internal static HashSet<string> Read(SdeDatabase database, bool includeCurrent = true, bool includeCurrentPhotoDetails = false)
	{
		HashSet<string> names = new HashSet<string>(new FileNameComparer());
		try
		{
			if (includeCurrent)
			{
				AddNames(database.FilePath, includeCurrentPhotoDetails);
			}
			foreach (string path in DatabasePaths(Path.GetDirectoryName(database.FilePath)!).Where(p => p != database.FilePath))
			{
				AddNames(path, includePhotoDetails: true);
			}
			return names;
		}
		catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
		{
			return null;
		}

		void AddNames(string path, bool includePhotoDetails)
		{
			using SqliteConnection c = new SqliteConnection(new SqliteConnectionStringBuilder
			{
				DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
			}.ToString());
			c.Open();
			using SqliteTransaction tx = c.BeginTransaction(deferred: true);
			HashSet<string> tables = c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'", transaction: tx)
				.ToHashSet(StringComparer.OrdinalIgnoreCase);
			// Attachment is part of the original schema. The Mac-only tables may be absent in an older database.
			Add("Attachment");
			string[] optional = includePhotoDetails ? ["DeletedItem", "Document", "LetterLog", "PhotoInfo", "PhotoMarkup"]
				: ["DeletedItem", "Document", "LetterLog"];
			foreach (string table in optional.Where(tables.Contains))
			{
				Add(table);
			}

			void Add(string table) => names.UnionWith(c.Query<string>($"SELECT DISTINCT FileName FROM {table} WHERE FileName IS NOT NULL AND FileName <> ''",
				transaction: tx).Select(Path.GetFileName));
		}
	}
}
