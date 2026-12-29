using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>SGI LogL / LogLuv (compressions 34676, 34677) and ThunderScan (32809) pages, built here.</summary>
[TestClass]
public class TiffLogLuvThunderScanTests
{
    // ── Vectors ──────────────────────────────────────────────────────────────

    // libtiff (imagecodecs) read of the file below, shown as its RGBA interface shows it (see GenerateCorpusReferenceManifest.py).
    private const string luv32File = "SUkqAAgAAAAKAAABBAABAAAABQAAAAEBBAABAAAAAwAAAAIBAwADAAAAhgAAAAMBAwABAAAAdIcAAAYBAwABAAAATYAAABEBBAABAAAAkgAAABUBAwABAAAAAwAAABYBBAABAAAAAwAAABcBBAABAAAARAAAAFMBAwADAAAAjAAAAAAAAAAQABAAEAADAAMAAwADADA6gDyDAANgXUeAZAPCubyAZAU8P0AAMAIAgIEABWRTXUpSBWTLvMa6BTo8vD4/AgBVgAABgAVQSV1bTAXItMm9ug==";
    private static readonly byte[] luv32Rgb = { 0, 0, 0, 1, 0, 1, 22, 34, 36, 92, 0, 174, 92, 0, 174, 92, 0, 174, 204, 222, 178, 255, 241, 255, 0, 0, 0, 0, 1, 1, 28, 33, 28, 53, 75, 90, 0, 0, 0, 139, 122, 137, 176, 225, 248 };

    // libtiff (imagecodecs) read of the file below, shown as its RGBA interface shows it (see GenerateCorpusReferenceManifest.py).
    private const string luv24File = "SUkqAAgAAAAKAAABBAABAAAABAAAAAEBBAABAAAAAwAAAAIBAwADAAAAhgAAAAMBAwABAAAAdYcAAAYBAwABAAAATYAAABEBBAABAAAAkgAAABUBAwABAAAAAwAAABYBBAABAAAAAwAAABcBBAABAAAAJAAAAFMBAwADAAAAjAAAAAAAAAAQABAAEAADAAMAAwAAAAAAU4iAP6D//6GvP//AAAG5H0CgLuCWASxLIyjFvoBwgAI=";
    private static readonly byte[] luv24Rgb = { 0, 0, 0, 6, 0, 9, 0, 81, 0, 255, 255, 255, 177, 177, 177, 255, 0, 255, 255, 0, 255, 255, 0, 108, 189, 0, 255, 45, 0, 27, 76, 255, 0, 213, 0, 255 };

    // libtiff (imagecodecs) read of the file below, shown as its RGBA interface shows it (see GenerateCorpusReferenceManifest.py).
    private const string l16File = "SUkqAAgAAAAKAAABBAABAAAABQAAAAEBBAABAAAAAgAAAAIBAwABAAAAEAAAAAMBAwABAAAAdIcAAAYBAwABAAAATIAAABEBBAABAAAAhgAAABUBAwABAAAAAQAAABYBBAABAAAAAgAAABcBBAABAAAAGAAAAFMBAwABAAAAAgAAAAAAAACAAANAPH8CAAGAAAH/A7yAOoA+AgABgQA=";
    private static readonly byte[] l16Rgb = { 0, 0, 0, 0, 0, 0, 255, 255, 255, 64, 64, 64, 255, 255, 255, 0, 0, 0, 0, 0, 0, 32, 32, 32, 128, 128, 128, 128, 128, 128 };

    // ── Builders ─────────────────────────────────────────────────────────────

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    private static byte[] Rgb(Bitmap bitmap)
    {
        var rgb = new byte[bitmap.Width * bitmap.Height * 3];
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            Color c = bitmap.GetPixel(x, y);
            int at = (y * bitmap.Width + x) * 3;
            rgb[at] = c.R; rgb[at + 1] = c.G; rgb[at + 2] = c.B;
        }

        return rgb;
    }

    /// <summary>A little-endian TIFF of one page whose data is given as strips (or tiles) and tags the caller chooses.</summary>
    private static byte[] BuildFile(int width, int height, int photometric, int compression, int samples, int bits, int sampleFormat,
        byte[][] segments, int rowsPerStrip = 0, int tile = 0, int planar = 1)
    {
        var tags = new SortedDictionary<int, (int Type, int Count, byte[] Value)>
        {
            [256] = (4, 1, BitConverter.GetBytes(width)),
            [257] = (4, 1, BitConverter.GetBytes(height)),
            [258] = (3, samples, Shorts(samples, bits)),
            [259] = (3, 1, Shorts(1, compression)),
            [262] = (3, 1, Shorts(1, photometric)),
            [277] = (3, 1, Shorts(1, samples)),
            [284] = (3, 1, Shorts(1, planar)),
            [339] = (3, samples, Shorts(samples, sampleFormat)),
        };
        if (tile > 0)
        {
            tags[322] = (4, 1, BitConverter.GetBytes(tile));
            tags[323] = (4, 1, BitConverter.GetBytes(tile));
        }
        else
        {
            tags[278] = (4, 1, BitConverter.GetBytes(rowsPerStrip > 0 ? rowsPerStrip : height));
        }

        int offsetsTag = tile > 0 ? 324 : 273, countsTag = tile > 0 ? 325 : 279;
        tags[offsetsTag] = (4, segments.Length, new byte[4 * segments.Length]);
        tags[countsTag] = (4, segments.Length, new byte[4 * segments.Length]);

        int directory = 8, size = 2 + 12 * tags.Count + 4;
        int cursor = directory + size;
        var external = new MemoryStream();
        var entries = new MemoryStream();
        var offsetPlace = -1;
        foreach (var (tag, (type, count, value)) in tags)
        {
            entries.Write(BitConverter.GetBytes((ushort)tag)); entries.Write(BitConverter.GetBytes((ushort)type)); entries.Write(BitConverter.GetBytes(count));
            if (value.Length <= 4)
            {
                var inline = new byte[4];
                Array.Copy(value, inline, value.Length);
                entries.Write(inline);
            }
            else
            {
                if (tag == offsetsTag) offsetPlace = (int)external.Length;
                entries.Write(BitConverter.GetBytes(cursor + (int)external.Length));
                external.Write(value);
            }
        }

        byte[] ext = external.ToArray();
        int dataStart = cursor + ext.Length;
        // With one segment the offset and count are inline: patch them into the entries.
        byte[] entryBytes = entries.ToArray();
        int position = dataStart;
        var offsets = new List<int>();
        var counts = new List<int>();
        foreach (byte[] s in segments) { offsets.Add(position); counts.Add(s.Length); position += s.Length; }
        int index = 0;
        foreach (int tag in tags.Keys)
        {
            if (tag == offsetsTag || tag == countsTag)
            {
                var list = tag == offsetsTag ? offsets : counts;
                if (segments.Length == 1)
                {
                    Array.Copy(BitConverter.GetBytes(list[0]), 0, entryBytes, index * 12 + 8, 4);
                }
                else
                {
                    int at = tag == offsetsTag ? offsetPlace : offsetPlace + 4 * segments.Length;
                    for (int i = 0; i < list.Count; i++) Array.Copy(BitConverter.GetBytes(list[i]), 0, ext, at + 4 * i, 4);
                }
            }

            index++;
        }

        var file = new MemoryStream();
        file.Write(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 });
        file.Write(BitConverter.GetBytes((ushort)tags.Count));
        file.Write(entryBytes);
        file.Write(new byte[4]);
        file.Write(ext);
        foreach (byte[] s in segments) file.Write(s);
        return file.ToArray();
    }

    private static byte[] Shorts(int count, int value)
    {
        var bytes = new byte[count * 2];
        for (int i = 0; i < count; i++) { bytes[2 * i] = (byte)value; bytes[2 * i + 1] = (byte)(value >> 8); }
        return bytes;
    }

    /// <summary>The planes of one row as run-length strings; <paramref name="runs"/> chooses runs where bytes repeat, else only literals.</summary>
    private static byte[] RunLengthRow(uint[] row, int bytesPerPixel, bool runs)
    {
        var output = new List<byte>();
        for (int plane = bytesPerPixel - 1; plane >= 0; plane--)
        {
            var values = new byte[row.Length];
            for (int i = 0; i < row.Length; i++) values[i] = (byte)(row[i] >> (8 * plane));
            int at = 0;
            while (at < values.Length)
            {
                int run = 1;
                while (runs && at + run < values.Length && values[at + run] == values[at] && run < 129) run++;
                if (run >= 2)
                {
                    output.Add((byte)(run + 126));
                    output.Add(values[at]);
                    at += run;
                }
                else
                {
                    // literals up to 127, and with runs enabled only until the next repeated byte starts a run
                    int count = 1;
                    while (at + count < values.Length && count < 127
                           && !(runs && at + count + 1 < values.Length && values[at + count] == values[at + count + 1]))
                        count++;

                    output.Add((byte)count);
                    for (int k = 0; k < count; k++) output.Add(values[at + k]);
                    at += count;
                }
            }
        }

        return output.ToArray();
    }

    private static uint[] RandomLuv32(int count, int seed)
    {
        var random = new Random(seed);
        var pixels = new uint[count];
        for (int i = 0; i < count; i++)
        {
            // flat stretches make runs, in-gamut chromaticities make colours that are not clipped
            if (i > 0 && random.Next(3) == 0) { pixels[i] = pixels[i - 1]; continue; }
            uint l = (uint)(0x3A00 + random.Next(0x600));
            pixels[i] = (l << 16) | (uint)((70 + random.Next(30)) << 8) | (uint)(180 + random.Next(25));
        }

        return pixels;
    }

    // ── LogLuv ───────────────────────────────────────────────────────────────

    [TestMethod]
    public void LogLuvAndLogLPagesMatchWhatLibtiffShows()
    {
        foreach (var (name, file, expected) in new[]
                 {
                     ("32-bit", luv32File, luv32Rgb), ("24-bit", luv24File, luv24Rgb), ("LogL", l16File, l16Rgb),
                 })
        {
            using Bitmap decoded = Decode(Convert.FromBase64String(file));
            CollectionAssert.AreEqual(expected, Rgb(decoded), name);
        }
    }

    [TestMethod]
    public void RunLengthStringsDecodeTheSameWhateverTheirLayout()
    {
        foreach (int width in new[] { 1, 2, 7, 130, 300 })
        {
            const int height = 3;
            uint[] pixels = RandomLuv32(width * height, width);
            Bitmap? first = null;
            foreach (bool runs in new[] { false, true })
            {
                var data = new List<byte>();
                for (int r = 0; r < height; r++)
                {
                    var row = new uint[width];
                    Array.Copy(pixels, r * width, row, 0, width);
                    data.AddRange(RunLengthRow(row, 4, runs));
                }

                byte[] file = BuildFile(width, height, 32845, 34676, 3, 16, 3, new[] { data.ToArray() });
                Bitmap decoded = Decode(file);
                if (first == null) { first = decoded; continue; }
                CollectionAssert.AreEqual(Rgb(first), Rgb(decoded), $"width {width}");
                first.Dispose();
                decoded.Dispose();
            }
        }
    }

    [TestMethod]
    public void LogLuvInStripsAndTilesMatchesOneStrip()
    {
        const int width = 37, height = 21;
        uint[] pixels = RandomLuv32(width * height, 5);
        var rows = new List<byte[]>();
        for (int r = 0; r < height; r++)
        {
            var row = new uint[width];
            Array.Copy(pixels, r * width, row, 0, width);
            rows.Add(RunLengthRow(row, 4, true));
        }

        byte[] whole = BuildFile(width, height, 32845, 34676, 3, 16, 3, new[] { Join(rows, 0, height) });
        using Bitmap one = Decode(whole);

        // strips of 8 rows
        var strips = new[] { Join(rows, 0, 8), Join(rows, 8, 8), Join(rows, 16, 5) };
        using Bitmap stripped = Decode(BuildFile(width, height, 32845, 34676, 3, 16, 3, strips, rowsPerStrip: 8));
        CollectionAssert.AreEqual(Rgb(one), Rgb(stripped), "strips");

        // tiles of 16: the same pixels, cut into tile rows (the part of a tile past the page repeats the edge)
        var tiles = new List<byte[]>();
        for (int ty = 0; ty < 2; ty++)
        for (int tx = 0; tx < 3; tx++)
        {
            var data = new List<byte>();
            for (int r = 0; r < 16; r++)
            {
                var row = new uint[16];
                for (int x = 0; x < 16; x++)
                    row[x] = pixels[Math.Min(height - 1, ty * 16 + r) * width + Math.Min(width - 1, tx * 16 + x)];
                data.AddRange(RunLengthRow(row, 4, true));
            }

            tiles.Add(data.ToArray());
        }

        using Bitmap tiled = Decode(BuildFile(width, height, 32845, 34676, 3, 16, 3, tiles.ToArray(), tile: 16));
        CollectionAssert.AreEqual(Rgb(one), Rgb(tiled), "tiles");
    }

    private static byte[] Join(List<byte[]> rows, int start, int count)
    {
        var all = new List<byte>();
        for (int i = start; i < start + count; i++) all.AddRange(rows[i]);
        return all.ToArray();
    }

    [TestMethod]
    public void LogLuvPagesAreAlwaysOpaque()
    {
        using Bitmap decoded = Decode(Convert.FromBase64String(luv24File));
        for (int y = 0; y < decoded.Height; y++)
        for (int x = 0; x < decoded.Width; x++)
            Assert.AreEqual(255, decoded.GetPixel(x, y).A);
    }

    [TestMethod]
    public void DamagedLogLuvDataIsRejected()
    {
        byte[] good = Convert.FromBase64String(luv32File);
        // cut the strip short: the last row cannot be completed
        byte[] cut = new byte[good.Length - 6];
        Array.Copy(good, cut, cut.Length);
        // the strip byte count still claims the full strip, so the file is simply shorter than its tags say
        Assert.ThrowsException<InvalidDataException>(() => Decode(cut));

        // a strip that declares fewer bytes than the rows need
        var data = new List<byte>();
        uint[] row = RandomLuv32(8, 2);
        data.AddRange(RunLengthRow(row, 4, true));
        Assert.ThrowsException<InvalidDataException>(() => Decode(BuildFile(8, 2, 32845, 34676, 3, 16, 3, new[] { data.ToArray() })));

        // 24-bit data needs three bytes per pixel
        Assert.ThrowsException<InvalidDataException>(() => Decode(BuildFile(4, 2, 32845, 34677, 3, 16, 3, new[] { new byte[20] })));

        // a run that asks for a byte that is not there
        Assert.ThrowsException<InvalidDataException>(() => Decode(BuildFile(4, 1, 32844, 34676, 1, 16, 2, new[] { new byte[] { 130 } })));
    }

    [TestMethod]
    public void LogLuvLayoutsLibtiffRefusesAreRefused()
    {
        byte[] data = new byte[64];
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 32845, 34676, 3, 8, 3, new[] { data })), "8-bit");
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 32845, 34676, 4, 16, 3, new[] { data })), "four samples");
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 32844, 34676, 3, 16, 2, new[] { data })), "LogL with three samples");
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 32845, 34676, 3, 16, 3, new[] { data, data, data }, planar: 2)), "planar");
        Assert.ThrowsException<InvalidDataException>(() => Decode(BuildFile(2, 2, 32844, 34677, 1, 16, 2, new[] { data })), "LogL with SGILog24");
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 2, 34676, 3, 16, 3, new[] { data })), "SGILog with RGB");
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 2, 32845, 1, 3, 16, 3, new[] { data })), "LogLuv without SGILog");
    }

    [TestMethod]
    public void DamagedLogLuvDataNeverHangsOrCrashesTheDecoder()
    {
        var random = new Random(8);
        foreach (string file in new[] { luv32File, luv24File, l16File })
        {
            byte[] good = Convert.FromBase64String(file);
            for (int round = 0; round < 200; round++)
            {
                byte[] damaged = (byte[])good.Clone();
                for (int k = 0; k < 4; k++) damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
                try { using Bitmap _ = Decode(damaged); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
            }
        }
    }

    // ── ThunderScan ──────────────────────────────────────────────────────────

    private static byte[] ThunderFile(int width, int height, byte[] data, int bits = 4)
        => BuildFile(width, height, 1, 32809, 1, bits, 1, new[] { data });

    private static int[] Levels(Bitmap bitmap)
    {
        var levels = new int[bitmap.Width * bitmap.Height];
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
            levels[y * bitmap.Width + x] = bitmap.GetPixel(x, y).R / 17;
        return levels;
    }

    [TestMethod]
    public void ThunderScanCodesGiveTheirPixels()
    {
        // row 1 (7 pixels): raw 5; run of 3 (the last pixel again); 2-bit deltas +1, skip, -1; raw 15
        // row 2 (7 pixels): 3-bit deltas +3 and -3 from 0; 3-bit skip and +2; a run of 6 that is clipped at the end of the row
        byte[] data =
        {
            0xC0 | 5, 0x00 | 3, 0x40 | (1 << 4) | (2 << 2) | 3, 0xC0 | 15,
            0x80 | (3 << 3) | 5, 0x80 | (4 << 3) | 2, 0x00 | 6, 0xC0 | 9,
        };
        // the raw 9 at the end belongs to no row and is never read
        using Bitmap decoded = Decode(ThunderFile(7, 2, data));
        CollectionAssert.AreEqual(new[] { 5, 5, 5, 5, 6, 5, 15, 3, 0, 2, 2, 2, 2, 2 }, Levels(decoded));
    }

    [TestMethod]
    public void EveryThunderScanRowStartsFromBlack()
    {
        // The run of 4 at the start of each row repeats the last pixel, which is 0 at the start of a row.
        byte[] data = { 0xC0 | 7, 0x00 | 3, 0x00 | 4 };
        using Bitmap decoded = Decode(ThunderFile(4, 2, data));
        CollectionAssert.AreEqual(new[] { 7, 7, 7, 7, 0, 0, 0, 0 }, Levels(decoded));
    }

    [TestMethod]
    public void ThunderScanDeltasWrapAroundSixteenLevels()
    {
        // 15 then +1 -> 0 (2-bit delta 1 means +1); 0 then -1 -> 15
        byte[] data = { 0xC0 | 15, 0x40 | (1 << 4) | (2 << 2) | 2, 0x40 | (3 << 4) | (2 << 2) | 2 };
        using Bitmap decoded = Decode(ThunderFile(3, 1, data));
        CollectionAssert.AreEqual(new[] { 15, 0, 15 }, Levels(decoded));
    }

    [TestMethod]
    public void ThunderScanOddWidthsAndPackedRows()
    {
        // odd widths pad the row to a whole byte, so row 2 does not start in the middle of one
        byte[] data = { 0xC0 | 1, 0x00 | 2, 0xC0 | 9, 0x00 | 2 };
        using Bitmap decoded = Decode(ThunderFile(3, 2, data));
        CollectionAssert.AreEqual(new[] { 1, 1, 1, 9, 9, 9 }, Levels(decoded));
    }

    [TestMethod]
    public void ThunderScanThatEndsEarlyKeepsTheRowsItHolds_AndOneWithNoDataIsRejected()
    {
        using Bitmap partial = Decode(ThunderFile(4, 2, new byte[] { 0xC0 | 7, 0x00 | 3 }));
        Assert.IsTrue(partial.DecodeWarnings.Count > 0);
        Assert.ThrowsException<InvalidDataException>(() => Decode(ThunderFile(4, 1, new byte[0])));
    }

    [TestMethod]
    public void ThunderScanOtherThanFourBitGreyIsRefused()
    {
        Assert.ThrowsException<NotSupportedException>(() => Decode(ThunderFile(4, 1, new byte[8], bits: 8)));
        Assert.ThrowsException<NotSupportedException>(() => Decode(BuildFile(2, 1, 2, 32809, 3, 4, 1, new[] { new byte[8] })));
    }

    [TestMethod]
    public void DamagedThunderScanNeverHangsOrCrashesTheDecoder()
    {
        var random = new Random(2);
        byte[] data = new byte[200];
        random.NextBytes(data);
        byte[] good = ThunderFile(40, 12, data);
        for (int round = 0; round < 300; round++)
        {
            byte[] damaged = (byte[])good.Clone();
            for (int k = 0; k < 4; k++) damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
            try { using Bitmap _ = Decode(damaged); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
        }
    }
}
