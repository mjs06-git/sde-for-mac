using System.IO.Compression;
using Sde.Gis.Features;

namespace Sde.Gis.Formats;

/// <summary>Opens any layer file SDE reads, by its extension: .shp (or a .zip holding one), .geojson or .json, .gpkg, .csv or .txt.</summary>
public static class GisFile
{
	/// <summary>The extensions <see cref="Read"/> accepts, for an Open dialog.</summary>
	public static IReadOnlyList<string> Extensions { get; } = new[] { ".shp", ".zip", ".geojson", ".json", ".gpkg", ".csv", ".txt" };

	/// <summary>The most a zipped Shapefile may unpack to, so a hostile zip can't fill the disk.</summary>
	public const long MaxUnzippedBytes = 2L * 1024 * 1024 * 1024;

	private static readonly string[] ShapefileParts = { ".shp", ".shx", ".dbf", ".prj", ".cpg" };

	/// <summary>
	/// Reads a layer file in WGS 84. <paramref name="table"/> picks a GeoPackage table (the first when null);
	/// <paramref name="csv"/> says which CSV columns hold the location (found by name when null).
	/// </summary>
	public static FeatureLayer Read(string path, string table = null, CsvOptions csv = null)
	{
		string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
		return ext switch
		{
			".shp" => ShapefileFormat.Read(path),
			".zip" => ReadZippedShapefile(path),
			".geojson" or ".json" => GeoJsonFormat.Read(path),
			".gpkg" => GeoPackageFormat.Read(path, table),
			".csv" or ".txt" => CsvFormat.Read(path, csv),
			".dbf" or ".shx" or ".prj" or ".cpg" => ShapefileFormat.Read(Path.ChangeExtension(path, ".shp")),
			_ => throw new GisException("SDE can open Shapefiles, GeoJSON, GeoPackages and CSV files. Save this file as one of those in QGIS first.", path),
		};
	}

	/// <summary>
	/// A Shapefile sent as a .zip, the way counties usually share them: its parts are unpacked into a new temporary
	/// folder (by file name only, so no entry can write outside it), read, and the folder removed.
	/// </summary>
	internal static FeatureLayer ReadZippedShapefile(string path, long maxUnzippedBytes = MaxUnzippedBytes)
	{
		string folder = Path.Combine(Path.GetTempPath(), "sde-zip-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			using ZipArchive zip = ZipFile.OpenRead(path);
			List<ZipArchiveEntry> parts = zip.Entries.Where(e => ShapefileParts.Contains(Path.GetExtension(e.Name).ToLowerInvariant())
				&& !e.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal) && !e.Name.StartsWith("._", StringComparison.Ordinal)).ToList();
			// Keyed by the entry's full path, so parcels.shp in two folders counts as two Shapefiles.
			List<string> shapefiles = parts.Where(e => e.Name.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)).Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			if (shapefiles.Count == 0)
			{
				throw new GisException("This zip has no Shapefile (.shp) in it.", path);
			}
			if (shapefiles.Count > 1)
			{
				throw new GisException($"This zip has {shapefiles.Count} Shapefiles in it ({string.Join(", ", shapefiles)}). Unzip it and add the one you want.", path);
			}
			// Only the parts beside the chosen .shp: same folder and same name.
			string stem = shapefiles[0][..^4];
			parts = parts.Where(e => string.Equals(e.FullName[..^Path.GetExtension(e.Name).Length], stem, StringComparison.OrdinalIgnoreCase)).ToList();
			GisException tooBig = new GisException("This zip unpacks to more than 2 GB, which is more than a map layer should be.", path);
			if (parts.Sum(e => e.Length) > maxUnzippedBytes)
			{
				throw tooBig;
			}
			// Counted as written too: some .NET runtimes (10.0.13) write a stored entry in full whatever size the zip declares.
			long written = 0;
			byte[] buffer = new byte[81920];
			foreach (ZipArchiveEntry part in parts)
			{
				using Stream from = part.Open();
				using FileStream to = new FileStream(Path.Combine(folder, part.Name), FileMode.Create);
				for (int n; (n = from.Read(buffer)) > 0;)
				{
					written += n;
					if (written > maxUnzippedBytes)
					{
						throw tooBig;
					}
					to.Write(buffer, 0, n);
				}
			}
			return ShapefileFormat.Read(Path.Combine(folder, parts.First(e => e.FullName.Equals(shapefiles[0], StringComparison.OrdinalIgnoreCase)).Name));
		}
		catch (InvalidDataException ex)
		{
			throw new GisException("This zip can't be opened: " + ex.Message, path);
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
