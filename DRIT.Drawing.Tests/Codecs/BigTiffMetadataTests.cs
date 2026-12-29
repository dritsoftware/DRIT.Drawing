using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// The descriptive tags, the Exif and GPS directories of a BigTIFF page are read as those of a classic TIFF are. Both files are built
/// here from the same entries (a classic one with 12-byte entries and 4-byte offsets, a BigTIFF with 20-byte entries and 8-byte
/// offsets), in either byte order, so a difference between the two layouts shows.
/// </summary>
[TestClass]
public sealed class BigTiffMetadataTests
{
    private sealed class Entry
    {
        public ushort Tag, Type;
        public ulong Count;
        public byte[] Data = Array.Empty<byte>();
        public int PointsTo = -1; // index of the directory this entry points to (the entry's value is its offset)
    }

    private static Entry Ascii(ushort tag, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text + "\0");
        return new Entry { Tag = tag, Type = 2, Count = (ulong)bytes.Length, Data = bytes };
    }

    private static Entry Short(ushort tag, ushort value, bool little)
        => new Entry { Tag = tag, Type = 3, Count = 1, Data = Ordered(value, 2, little) };

    private static Entry Long(ushort tag, uint value, bool little)
        => new Entry { Tag = tag, Type = 4, Count = 1, Data = Ordered(value, 4, little) };

    private static Entry Rational(ushort tag, uint numerator, uint denominator, bool little)
    {
        var data = new byte[8];
        Ordered(numerator, 4, little).CopyTo(data, 0);
        Ordered(denominator, 4, little).CopyTo(data, 4);
        return new Entry { Tag = tag, Type = 5, Count = 1, Data = data };
    }

    private static Entry Pointer(ushort tag, int directory) => new Entry { Tag = tag, Type = 4, Count = 1, PointsTo = directory };

    private static byte[] Ordered(ulong value, int size, bool little)
    {
        var bytes = new byte[size];
        for (int i = 0; i < size; i++)
            bytes[i] = (byte)(value >> (8 * (little ? i : size - 1 - i)));
        return bytes;
    }

    /// <summary>A 2×2 grey page (one strip, right after the header) whose first directory is directories[0].</summary>
    private static byte[] Build(bool big, bool little, List<Entry>[] directories)
    {
        int offsetSize = big ? 8 : 4, entrySize = big ? 20 : 12, head = big ? 8 : 2, header = big ? 16 : 8;
        byte[] pixels = { 10, 20, 30, 40 };

        // the page's own entries go first in directory 0
        var all = new List<Entry>[directories.Length];
        for (int i = 0; i < all.Length; i++)
            all[i] = new List<Entry>(directories[i]);
        all[0].AddRange(new[]
        {
            Long(256, 2, little), Long(257, 2, little), Short(258, 8, little), Short(259, 1, little), Short(262, 1, little),
            Long(273, (uint)header, little), Short(277, 1, little), Long(278, 2, little), Long(279, (uint)pixels.Length, little),
        });
        foreach (List<Entry> list in all)
            list.Sort((a, b) => a.Tag.CompareTo(b.Tag));

        // layout: header, pixels, then each directory with its out-of-line values
        var starts = new long[all.Length];
        long at = header + pixels.Length;
        for (int i = 0; i < all.Length; i++)
        {
            starts[i] = at;
            at += head + (long)entrySize * all[i].Count + offsetSize;
            foreach (Entry e in all[i])
                if (e.PointsTo < 0 && e.Data.Length > offsetSize)
                    at += e.Data.Length;
        }

        var file = new MemoryStream();
        file.WriteByte(little ? (byte)'I' : (byte)'M'); file.WriteByte(little ? (byte)'I' : (byte)'M');
        file.Write(Ordered(big ? 43UL : 42UL, 2, little), 0, 2);
        if (big)
        {
            file.Write(Ordered(8, 2, little), 0, 2);
            file.Write(Ordered(0, 2, little), 0, 2);
            file.Write(Ordered((ulong)starts[0], 8, little), 0, 8);
        }
        else
        {
            file.Write(Ordered((ulong)starts[0], 4, little), 0, 4);
        }

        file.Write(pixels, 0, pixels.Length);
        for (int i = 0; i < all.Length; i++)
        {
            file.Write(Ordered((ulong)all[i].Count, head, little), 0, head);
            long data = starts[i] + head + (long)entrySize * all[i].Count + offsetSize;
            var outOfLine = new MemoryStream();
            foreach (Entry e in all[i])
            {
                file.Write(Ordered(e.Tag, 2, little), 0, 2);
                file.Write(Ordered(e.Type, 2, little), 0, 2);
                file.Write(Ordered(e.Count, offsetSize, little), 0, offsetSize);
                var field = new byte[offsetSize];
                if (e.PointsTo >= 0)
                {
                    field = Ordered((ulong)starts[e.PointsTo], offsetSize, little);
                }
                else if (e.Data.Length <= offsetSize)
                {
                    // an inline value sits at the start of the field, in the file's byte order
                    Array.Copy(e.Data, field, e.Data.Length);
                }
                else
                {
                    field = Ordered((ulong)(data + outOfLine.Length), offsetSize, little);
                    outOfLine.Write(e.Data, 0, e.Data.Length);
                }

                file.Write(field, 0, offsetSize);
            }

            file.Write(new byte[offsetSize], 0, offsetSize);
            outOfLine.WriteTo(file);
        }

        return file.ToArray();
    }

    private static byte[] Described(bool big, bool little) => Build(big, little, new[]
    {
        new List<Entry> { Ascii(270, "A long description"), Ascii(315, "Ada"), Pointer(34665, 1), Pointer(34853, 2) },
        new List<Entry> { Ascii(36867, "2020:05:17 08:30:00"), Short(34855, 800, little: little), Rational(33434, 1, 250, little) },
        new List<Entry> { Ascii(1, "N"), Rational(2, 47, 1, little) },
    });

    private static Bitmap Decode(byte[] file) => new Bitmap(new MemoryStream(file), ImageDecodeLimits.Default);

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public void Tiff_ExifAndGpsDirectories_AreReadFromClassicAndBigTiff(bool big, bool little)
    {
        using Bitmap bitmap = Decode(Described(big, little));
        string layout = (big ? "BigTIFF" : "classic") + (little ? " little-endian" : " big-endian");

        Assert.AreEqual("A long description", Encoding.ASCII.GetString(bitmap.GetPropertyItem(270).Value).TrimEnd('\0'), layout);
        Assert.AreEqual("Ada", Encoding.ASCII.GetString(bitmap.GetPropertyItem(315).Value).TrimEnd('\0'), layout);
        Assert.AreEqual("2020:05:17 08:30:00", Encoding.ASCII.GetString(bitmap.GetPropertyItem(36867).Value).TrimEnd('\0'), layout);
        Assert.AreEqual((ushort)800, BitConverter.ToUInt16(bitmap.GetPropertyItem(34855).Value, 0), layout);

        BitmapMetadata metadata = bitmap.Metadata!;
        Assert.IsNotNull(metadata, layout);
        Assert.AreEqual("Ada", metadata.GetQuery("/ifd/{ushort=315}"), layout);
        Assert.AreEqual("2020:05:17 08:30:00", metadata.GetQuery("/ifd/exif/{ushort=36867}"), layout);
        Assert.AreEqual(0.004, (double)metadata.GetQuery("/ifd/exif/{ushort=33434}")!, 1e-9, layout);
        Assert.AreEqual(47.0, (double)metadata.GetQuery("/ifd/gps/{ushort=2}")!, 1e-9, layout);
    }

    [TestMethod]
    public void BigTiff_DirectoryPointerBeyondTheFile_IsIgnoredAndThePictureStillLoads()
    {
        byte[] file = Described(big: true, little: true);
        // the Exif pointer is the first 8-byte value after tag 34665: point it far outside the file
        for (int i = 16; i + 20 < file.Length; i++)
        {
            if (file[i] == 0x69 && file[i + 1] == 0x87 && file[i + 2] == 4 && file[i + 3] == 0)
            {
                for (int k = 0; k < 8; k++)
                    file[i + 12 + k] = 0xFF;
                break;
            }
        }

        using Bitmap bitmap = Decode(file);
        Assert.AreEqual(2, bitmap.Width);
        Assert.AreEqual("Ada", Encoding.ASCII.GetString(bitmap.GetPropertyItem(315).Value).TrimEnd('\0'));
        Assert.IsFalse(Array.Exists(bitmap.PropertyIdList, id => id == 36867));
    }
}
