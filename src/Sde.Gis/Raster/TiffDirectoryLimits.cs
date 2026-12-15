using System.Buffers.Binary;
using BitMiracle.LibTiff.Classic;

namespace Sde.Gis.Raster;

/// <summary>
/// LibTiff allocates arrays for the first image while opening it, both from tag counts and from the
/// number of blocks implied by its dimensions. Check both before handing the same stream to LibTiff.
/// </summary>
internal static class TiffDirectoryLimits
{
	internal const int MaxBlocks = 1_048_576;
	private const int MaxTags = 4096;
	private const int MaxMetadataBytes = 16 * 1024 * 1024;

	internal static void Check(Stream input, string path, int maxBlocks = MaxBlocks)
	{
		GisException Invalid() => new GisException("This GeoTIFF has a damaged or oversized directory. Save it as a tiled grid in QGIS first.", path);
		Span<byte> entry = stackalloc byte[20];
		if (input.Length < 8)
		{
			throw Invalid();
		}
		input.ReadExactly(entry[..8]);
		bool little = entry[0] == 'I';
		if ((!little && entry[0] != 'M') || entry[1] != entry[0])
		{
			throw Invalid();
		}
		ulong Number(ReadOnlySpan<byte> bytes) => bytes.Length switch
		{
			2 => little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes),
			4 => little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes),
			8 => little ? BinaryPrimitives.ReadUInt64LittleEndian(bytes) : BinaryPrimitives.ReadUInt64BigEndian(bytes),
			_ => throw Invalid(),
		};

		ulong version = Number(entry[2..4]);
		bool big = version == 43;
		if (big)
		{
			if (input.Length < 16 || Number(entry[4..6]) != 8 || Number(entry[6..8]) != 0)
			{
				throw Invalid();
			}
			input.ReadExactly(entry[4..12]);
		}
		else if (version != 42)
		{
			throw Invalid();
		}
		int word = big ? 8 : 4;
		int countSize = big ? 8 : 2;
		int entrySize = 4 + 2 * word;
		ulong offset = Number(entry.Slice(4, word));
		if (offset > (ulong)(input.Length - countSize))
		{
			throw Invalid();
		}
		input.Position = (long)offset;
		input.ReadExactly(entry[..countSize]);
		ulong tags = Number(entry[..countSize]);
		if (tags > MaxTags || (long)tags * entrySize > input.Length - input.Position)
		{
			throw Invalid();
		}

		Dictionary<TiffTag, uint> values = new Dictionary<TiffTag, uint>();
		ulong remaining = MaxMetadataBytes;
		for (int i = 0; i < (int)tags; i++)
		{
			input.ReadExactly(entry[..entrySize]);
			TiffTag tag = (TiffTag)Number(entry[..2]);
			ulong type = Number(entry[2..4]);
			ulong count = Number(entry.Slice(4, word));
			ulong bytes = type switch
			{
				1 or 2 or 6 or 7 => 1,
				3 or 8 => 2,
				4 or 9 or 11 or 13 => 4,
				_ => 8,
			};
			if (count > remaining / bytes)
			{
				throw Invalid();
			}
			remaining -= count * bytes;
			if (tag is TiffTag.STRIPOFFSETS or TiffTag.STRIPBYTECOUNTS or TiffTag.TILEOFFSETS or TiffTag.TILEBYTECOUNTS)
			{
				if (count > (ulong)maxBlocks || type is not (3 or 4 or 16))
				{
					throw Invalid();
				}
			}
			if (tag is TiffTag.IMAGEWIDTH or TiffTag.IMAGELENGTH or TiffTag.ROWSPERSTRIP or TiffTag.TILEWIDTH
				or TiffTag.TILELENGTH or TiffTag.IMAGEDEPTH or TiffTag.TILEDEPTH or TiffTag.SAMPLESPERPIXEL)
			{
				if (count != 1 || type is not (3 or 4 or 16) || bytes > (ulong)word)
				{
					throw Invalid();
				}
				ulong value = Number(entry.Slice(4 + word, (int)bytes));
				if (value == 0 || (value > int.MaxValue && !(tag == TiffTag.ROWSPERSTRIP && value == uint.MaxValue))
					|| !values.TryAdd(tag, (uint)value))
				{
					throw Invalid();
				}
			}
		}
		uint samples = values.GetValueOrDefault(TiffTag.SAMPLESPERPIXEL, 1u);
		if (samples != 1)
		{
			throw new GisException($"This GeoTIFF has {samples} bands. SDE reads single-band grids, such as depth or elevation grids.", path);
		}
		if (!values.TryGetValue(TiffTag.IMAGEWIDTH, out uint width) || !values.TryGetValue(TiffTag.IMAGELENGTH, out uint height)
			|| values.GetValueOrDefault(TiffTag.IMAGEDEPTH, 1u) != 1 || values.GetValueOrDefault(TiffTag.TILEDEPTH, 1u) != 1)
		{
			throw Invalid();
		}
		bool tiled = values.TryGetValue(TiffTag.TILEWIDTH, out uint tileWidth);
		if (tiled != values.TryGetValue(TiffTag.TILELENGTH, out uint tileHeight))
		{
			throw Invalid();
		}
		uint across = tiled ? 1 + (width - 1) / tileWidth : 1;
		uint rows = tiled ? tileHeight : values.GetValueOrDefault(TiffTag.ROWSPERSTRIP, height);
		if ((long)across * (1 + (height - 1) / rows) > maxBlocks)
		{
			throw Invalid();
		}
		input.Position = 0;
	}
}
