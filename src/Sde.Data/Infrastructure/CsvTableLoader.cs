using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Sde.Data.Infrastructure;

/// <summary>
/// Loads mdb-export CSV into a SQLite table with the same name. Only columns the SQLite table has are copied.
/// Conversions: empty unquoted cell → NULL; mdbtools GUID text → lowercase "D" GUID; everything else as text
/// (SQLite's column affinity turns numbers into INTEGER/REAL).
/// </summary>
internal static class CsvTableLoader
{
	private static readonly Regex JetGuid = new(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-?[0-9A-Fa-f]{12}\}$", RegexOptions.Compiled);

	public static void Load(SqliteConnection c, IDbTransaction tx, string table, TextReader csv)
	{
		HashSet<string> tableColumns = c.Query<string>($"SELECT name FROM pragma_table_info(@t)", new { t = table }, tx)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);
		using IEnumerator<List<CsvCell>> rows = CsvReader.Read(csv).GetEnumerator();
		if (!rows.MoveNext())
		{
			return;
		}
		List<string> header = rows.Current.Select(h => h.Text).ToList();
		List<int> keep = Enumerable.Range(0, header.Count).Where(i => tableColumns.Contains(header[i])).ToList();
		string sql = $"INSERT INTO \"{table}\" ({string.Join(", ", keep.Select(i => $"\"{header[i]}\""))}) VALUES ({string.Join(", ", keep.Select(i => "$p" + i))})";
		using SqliteCommand cmd = c.CreateCommand();
		cmd.CommandText = sql;
		cmd.Transaction = (SqliteTransaction)tx;
		SqliteParameter[] parameters = keep.Select(i => cmd.Parameters.Add(new SqliteParameter("$p" + i, DBNull.Value))).ToArray();
		cmd.Prepare();
		while (rows.MoveNext())
		{
			List<CsvCell> row = rows.Current;
			for (int k = 0; k < keep.Count; k++)
			{
				int i = keep[k];
				CsvCell cell = i < row.Count ? row[i] : new CsvCell("", false);
				parameters[k].Value = Convert(cell);
			}
			cmd.ExecuteNonQuery();
		}
	}

	private static object Convert(CsvCell cell)
	{
		if (cell.IsNull)
		{
			return DBNull.Value;
		}
		string text = cell.Text;
		if ((text.Length == 37 || text.Length == 38) && text[0] == '{' && text[^1] == '}' && JetGuid.IsMatch(text))
		{
			return SqliteTypeHandlers.ParseGuid(text).ToString("D");
		}
		return text;
	}
}
