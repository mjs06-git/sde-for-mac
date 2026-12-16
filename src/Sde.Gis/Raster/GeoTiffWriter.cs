using BitMiracle.LibTiff.Classic;
using Sde.Gis.Analysis;

namespace Sde.Gis.Raster;

/// <summary>Writes a <see cref="WaterSurfaceGrid"/> as a single-band float32 GeoTIFF in WGS 84 (EPSG:4326), with NaN as no-data.</summary>
public static class GeoTiffWriter
{
	// GeoKeyDirectory: version 1.1.0, 3 keys: GTModelType = geographic (2), GTRasterType = PixelIsArea (1), GeographicType = EPSG:4326.
	private static readonly short[] GeoKeys = { 1, 1, 0, 3, 1024, 0, 1, 2, 1025, 0, 1, 1, 2048, 0, 1, 4326 };

	public static void Write(string path, WaterSurfaceGrid grid)
		=> Write(path, grid, t => t.WriteDirectory());

	internal static void Write(string path, WaterSurfaceGrid grid, Func<Tiff, bool> writeDirectory)
	{
		ArgumentNullException.ThrowIfNull(grid);
		string destination = Path.GetFullPath(path);
		string temp = Path.Combine(Path.GetDirectoryName(destination), ".sde-grid-" + Guid.NewGuid().ToString("N") + ".tmp");
		try
		{
			WriteFile(temp, grid, writeDirectory);
			File.Move(temp, destination, overwrite: true);
		}
		finally
		{
			try
			{
				File.Delete(temp);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}

	private static void WriteFile(string path, WaterSurfaceGrid grid, Func<Tiff, bool> writeDirectory)
	{
		GeoTiffTags.EnsureRegistered();
		GeoTiffTags.ClearErrors();
		using Tiff t = Tiff.Open(path, "w") ?? throw new GisException("Couldn't write the GeoTIFF.", $"{path}: {string.Join("; ", GeoTiffTags.TakeErrors())}");
		t.SetField(TiffTag.IMAGEWIDTH, grid.Width);
		t.SetField(TiffTag.IMAGELENGTH, grid.Height);
		t.SetField(TiffTag.BITSPERSAMPLE, 32);
		t.SetField(TiffTag.SAMPLESPERPIXEL, 1);
		t.SetField(TiffTag.SAMPLEFORMAT, SampleFormat.IEEEFP);
		t.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISBLACK);
		t.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
		t.SetField(TiffTag.COMPRESSION, Compression.ADOBE_DEFLATE);
		t.SetField(TiffTag.ROWSPERSTRIP, Math.Max(1, Math.Min(grid.Height, 65536 / (grid.Width * 4))));
		t.SetField(TiffTag.IMAGEDESCRIPTION, $"Water surface elevation in feet ({(string.IsNullOrWhiteSpace(grid.DatumName) ? "datum not given" : grid.DatumName.Trim())}), not a depth");
		t.SetField(GeoTiffTags.ModelPixelScale, 3, new[] { (grid.East - grid.West) / grid.Width, (grid.North - grid.South) / grid.Height, 0.0 });
		t.SetField(GeoTiffTags.ModelTiepoint, 6, new[] { 0.0, 0.0, 0.0, grid.West, grid.North, 0.0 });
		t.SetField(GeoTiffTags.GeoKeyDirectory, GeoKeys.Length, GeoKeys);
		t.SetField(GeoTiffTags.GdalNoData, "nan");
		byte[] row = new byte[grid.Width * 4];
		for (int r = 0; r < grid.Height; r++)
		{
			Buffer.BlockCopy(grid.ElevationFt, r * row.Length, row, 0, row.Length);
			if (!t.WriteScanline(row, r))
			{
				throw new GisException("Couldn't write the GeoTIFF.", $"{path}: row {r}: {string.Join("; ", GeoTiffTags.TakeErrors())}");
			}
		}
		if (!writeDirectory(t))
		{
			throw new GisException("Couldn't write the GeoTIFF.", $"{path}: {string.Join("; ", GeoTiffTags.TakeErrors())}");
		}
	}
}
