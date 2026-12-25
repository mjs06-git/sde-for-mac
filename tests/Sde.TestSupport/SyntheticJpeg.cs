using System.Text;

namespace Sde.TestSupport;

/// <summary>Builds tiny synthetic JPEG files whose only content is an EXIF block with a date and GPS position.</summary>
public static class SyntheticJpeg
{
	/// <summary>A JPEG with no picture in it.</summary>
	public static byte[] Build(DateTime? takenOn, double? latitude, double? longitude) =>
		new byte[] { 0xFF, 0xD8 }.Concat(ExifSegment(takenOn, latitude, longitude)).Concat(new byte[] { 0xFF, 0xD9 }).ToArray();

	/// <summary>An APP1 segment (marker, length, "Exif\0\0", little-endian TIFF) with the date and GPS position.</summary>
	public static byte[] ExifSegment(DateTime? takenOn, double? latitude, double? longitude)
	{
		MemoryStream tiff = new MemoryStream();
		BinaryWriter w = new BinaryWriter(tiff);
		bool hasGps = latitude != null && longitude != null;

		// Layout (little endian): header 8 bytes, IFD0 at 8, Exif IFD, date text, GPS IFD, GPS rationals.
		int ifd0Entries = (takenOn != null ? 1 : 0) + (hasGps ? 1 : 0);
		int ifd0Size = 2 + ifd0Entries * 12 + 4;
		int exifOffset = 8 + ifd0Size;
		int exifSize = takenOn != null ? 2 + 12 + 4 : 0;
		int dateOffset = exifOffset + exifSize;
		int dateSize = takenOn != null ? 20 : 0;
		int gpsOffset = dateOffset + dateSize;
		int gpsSize = hasGps ? 2 + 4 * 12 + 4 : 0;
		int latOffset = gpsOffset + gpsSize;
		int lonOffset = latOffset + 24;

		w.Write(new byte[] { (byte)'I', (byte)'I', 0x2A, 0x00 });
		w.Write(8);
		w.Write((short)ifd0Entries);
		if (takenOn != null)
		{
			Entry(w, 0x8769, 4, 1, exifOffset);
		}
		if (hasGps)
		{
			Entry(w, 0x8825, 4, 1, gpsOffset);
		}
		w.Write(0);
		if (takenOn != null)
		{
			w.Write((short)1);
			Entry(w, 0x9003, 2, 20, dateOffset);
			w.Write(0);
			w.Write(Encoding.ASCII.GetBytes(takenOn.Value.ToString("yyyy:MM:dd HH:mm:ss")));
			w.Write((byte)0);
		}
		if (hasGps)
		{
			w.Write((short)4);
			InlineAscii(w, 0x0001, latitude.Value >= 0 ? 'N' : 'S');
			Entry(w, 0x0002, 5, 3, latOffset);
			InlineAscii(w, 0x0003, longitude.Value >= 0 ? 'E' : 'W');
			Entry(w, 0x0004, 5, 3, lonOffset);
			w.Write(0);
			DegreesMinutesSeconds(w, Math.Abs(latitude.Value));
			DegreesMinutesSeconds(w, Math.Abs(longitude.Value));
		}

		byte[] tiffBytes = tiff.ToArray();
		MemoryStream segment = new MemoryStream();
		segment.Write(new byte[] { 0xFF, 0xE1 });
		int length = 2 + 6 + tiffBytes.Length;
		segment.WriteByte((byte)(length >> 8));
		segment.WriteByte((byte)(length & 0xFF));
		segment.Write(Encoding.ASCII.GetBytes("Exif\0\0"));
		segment.Write(tiffBytes);
		return segment.ToArray();
	}

	private static void Entry(BinaryWriter w, int tag, int type, int count, int value)
	{
		w.Write((short)tag);
		w.Write((short)type);
		w.Write(count);
		w.Write(value);
	}

	private static void InlineAscii(BinaryWriter w, int tag, char value)
	{
		w.Write((short)tag);
		w.Write((short)2);
		w.Write(2);
		w.Write(new byte[] { (byte)value, 0, 0, 0 });
	}

	private static void DegreesMinutesSeconds(BinaryWriter w, double degrees)
	{
		int d = (int)degrees;
		double minutesFull = (degrees - d) * 60;
		int m = (int)minutesFull;
		double seconds = (minutesFull - m) * 60;
		w.Write(d);
		w.Write(1);
		w.Write(m);
		w.Write(1);
		w.Write((int)Math.Round(seconds * 10000));
		w.Write(10000);
	}
}
