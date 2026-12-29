using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DRIT.Drawing.Codecs.Tiff;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// YCbCr in the byte compressions (units of h x v luma samples plus one Cb and one Cr) and old-style JPEG (compression 6),
/// on files built here with a known layout. The files libtiff and Pillow agree on (the corpus's zackthecat, smallliz,
/// chewey, dscf0013 and ycbcr-cat) are the oracle for the real-world variants; these tests pin the layout rules, the
/// colour arithmetic and the refusals.
/// </summary>
[TestClass]
public sealed class TiffYCbCrTests
{
    // ── A little-endian classic TIFF: blob right after the header, directory after the blob ──

    private readonly record struct Entry(ushort Tag, ushort Type, uint Count, byte[] Data);

    private static Entry S(ushort tag, params int[] values)
        => new(tag, 3, (uint)values.Length, values.SelectMany(v => BitConverter.GetBytes((ushort)v)).ToArray());

    private static Entry L(ushort tag, params long[] values)
        => new(tag, 4, (uint)values.Length, values.SelectMany(v => BitConverter.GetBytes((uint)v)).ToArray());

    private static Entry R(ushort tag, params uint[] numeratorDenominatorPairs)
        => new(tag, 5, (uint)numeratorDenominatorPairs.Length / 2, numeratorDenominatorPairs.SelectMany(BitConverter.GetBytes).ToArray());

    private static byte[] Tiff(byte[] blob, IEnumerable<Entry> entries)
    {
        Entry[] sorted = entries.OrderBy(e => e.Tag).ToArray();
        int ifd = 8 + blob.Length + (blob.Length & 1);
        int extra = ifd + 2 + 12 * sorted.Length + 4;
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((byte)'I'); w.Write((byte)'I'); w.Write((ushort)42); w.Write((uint)ifd);
        w.Write(blob);
        if ((blob.Length & 1) != 0) w.Write((byte)0);
        w.Write((ushort)sorted.Length);
        var external = new MemoryStream();
        foreach (Entry e in sorted)
        {
            w.Write(e.Tag); w.Write(e.Type); w.Write(e.Count);
            if (e.Data.Length <= 4)
            {
                w.Write(e.Data);
                w.Write(new byte[4 - e.Data.Length]);
            }
            else
            {
                w.Write((uint)(extra + external.Length));
                external.Write(e.Data, 0, e.Data.Length);
                if ((external.Length & 1) != 0) external.WriteByte(0);
            }
        }

        w.Write(0u);
        w.Write(external.ToArray());
        return ms.ToArray();
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    // ── Raw YCbCr ────────────────────────────────────────────────────────────

    private delegate (byte Y, byte Cb, byte Cr) Samples(int x, int y);

    /// <summary>A YCbCr page: every h x v unit shares the Cb and Cr that <paramref name="sample"/> gives for its first pixel.</summary>
    private static byte[] YCbCrFile(int width, int height, int h, int v, int rowsPerStrip, int compression, Samples sample,
        IEnumerable<Entry>? extra = null, int bits = 8, int spp = 3)
    {
        var blob = new MemoryStream();
        var offsets = new List<long>();
        var counts = new List<long>();
        for (int y0 = 0; y0 < height; y0 += rowsPerStrip)
        {
            int rows = Math.Min(rowsPerStrip, height - y0);
            var strip = new List<byte>();
            for (int uy = 0; uy < (rows + v - 1) / v; uy++)
            for (int ux = 0; ux < (width + h - 1) / h; ux++)
            {
                for (int j = 0; j < v; j++)
                for (int i = 0; i < h; i++)
                {
                    int x = ux * h + i, y = y0 + uy * v + j;
                    strip.Add(x < width && y < height ? sample(x, y).Y : (byte)77); // padding is ignored
                }

                var first = sample(ux * h, y0 + uy * v);
                strip.Add(first.Cb);
                strip.Add(first.Cr);
            }

            byte[] raw = strip.ToArray();
            byte[] stored = compression switch
            {
                5 => TiffCompression.Lzw(raw, 0, raw.Length),
                8 => TiffCompression.Deflate(raw, 0, raw.Length),
                32773 => TiffCompression.PackBits(raw, 0, raw.Length, raw.Length),
                _ => raw,
            };
            offsets.Add(8 + blob.Length);
            counts.Add(stored.Length);
            blob.Write(stored, 0, stored.Length);
        }

        var entries = new List<Entry>
        {
            L(256, width), L(257, height), S(258, Enumerable.Repeat(bits, spp).ToArray()), S(259, compression), S(262, 6),
            L(273, offsets.ToArray()), S(277, spp), L(278, rowsPerStrip), L(279, counts.ToArray()), S(284, 1), S(530, h, v),
        };
        if (extra != null) entries.AddRange(extra);
        return Tiff(blob.ToArray(), entries);
    }

    /// <summary>The conversion of TIFF 6.0 section 21 in floating point, with ReferenceBlackWhite and the luma weights.</summary>
    private static (int R, int G, int B) Expected(int y, int cb, int cr, double[]? rbw = null, double lr = 0.299, double lg = 0.587, double lb = 0.114)
    {
        rbw ??= new double[] { 0, 255, 128, 255, 128, 255 };
        double yy = (y - rbw[0]) * 255 / (rbw[1] - rbw[0]);
        double cbb = (cb - 128) * 127 / (rbw[3] - rbw[2]);
        double crr = (cr - 128) * 127 / (rbw[5] - rbw[4]);
        double r = yy + 2 * (1 - lr) * crr;
        double b = yy + 2 * (1 - lb) * cbb;
        double g = yy - 2 * lb * (1 - lb) / lg * cbb - 2 * lr * (1 - lr) / lg * crr;
        static int C(double v) => (int)Math.Max(0, Math.Min(255, Math.Round(v)));
        return (C(r), C(g), C(b));
    }

    private static void AssertPixels(Bitmap bitmap, int width, int height, Samples sample, double[]? rbw = null, double lr = 0.299, double lg = 0.587, double lb = 0.114, string context = "")
    {
        Assert.AreEqual(width, bitmap.Width);
        Assert.AreEqual(height, bitmap.Height);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var s = sample(x, y);
            var (r, g, b) = Expected(s.Y, s.Cb, s.Cr, rbw, lr, lg, lb);
            Color c = bitmap.GetPixel(x, y);
            Assert.IsTrue(Math.Abs(c.R - r) <= 1 && Math.Abs(c.G - g) <= 1 && Math.Abs(c.B - b) <= 1,
                $"{context} pixel ({x},{y}): got {c.R},{c.G},{c.B}, expected {r},{g},{b}");
            Assert.AreEqual(255, c.A);
        }
    }

    /// <summary>Luma varies per pixel; chroma is constant over every unit of 4 x 4 (so it is the same for any subsampling up to 4).</summary>
    private static (byte, byte, byte) Smooth(int x, int y)
    {
        int unit = (x / 4) + 3 * (y / 4);
        return ((byte)(20 + (x * 9 + y * 17) % 200), (byte)(60 + unit * 23 % 140), (byte)(190 - unit * 31 % 150));
    }

    public static IEnumerable<object[]> Layouts()
    {
        foreach (int compression in new[] { 1, 5, 8, 32773 })
        {
            yield return new object[] { 8, 8, 2, 2, 8, compression };      // whole units
            yield return new object[] { 9, 7, 2, 1, 2, compression };      // odd size: units are padded; several strips
            yield return new object[] { 13, 11, 4, 4, 4, compression };    // 4 x 4 units, the last strip has one row... of units
            yield return new object[] { 6, 5, 1, 1, 3, compression };      // no subsampling: Y Cb Cr per pixel
            yield return new object[] { 7, 8, 1, 2, 4, compression };      // vertical subsampling only
            yield return new object[] { 10, 6, 4, 2, 6, compression };
        }
    }

    [TestMethod]
    [DynamicData(nameof(Layouts), DynamicDataSourceType.Method)]
    public void RawYCbCr_IsExpandedAndConvertedPerTheSpecification(int width, int height, int h, int v, int rowsPerStrip, int compression)
    {
        // Chroma is only meaningful per unit, so the expected pixel takes the unit's first Cb/Cr: Smooth is constant over 4 x 4.
        byte[] file = YCbCrFile(width, height, h, v, rowsPerStrip, compression, Smooth);
        using Bitmap bitmap = Decode(file);
        AssertPixels(bitmap, width, height, Smooth, context: $"{width}x{height} {h}:{v} compression {compression}");
    }

    [TestMethod]
    public void RawYCbCr_ChromaOfAUnitIsSharedByItsPixels()
    {
        // 2 x 2 units whose Y differ and whose chroma is distinct per unit.
        Samples sample = (x, y) => ((byte)(40 + x * 30 + y * 7), (byte)(100 + (x / 2) * 40 + (y / 2) * 10), (byte)(200 - (x / 2) * 50 - (y / 2) * 20));
        using Bitmap bitmap = Decode(YCbCrFile(4, 4, 2, 2, 4, 1, sample));
        AssertPixels(bitmap, 4, 4, sample);
        // Pixels 0,0 and 1,1 differ only by luma.
        Assert.AreNotEqual(bitmap.GetPixel(0, 0).ToArgb(), bitmap.GetPixel(1, 1).ToArgb());
    }

    [TestMethod]
    public void RawYCbCr_ReferenceBlackWhiteScalesTheCodes()
    {
        var rbw = new double[] { 16, 235, 128, 240, 128, 240 };
        byte[] file = YCbCrFile(8, 4, 2, 2, 4, 1, Smooth, new[] { R(532, 16, 1, 235, 1, 128, 1, 240, 1, 128, 1, 240, 1) });
        using Bitmap bitmap = Decode(file);
        AssertPixels(bitmap, 8, 4, Smooth, rbw, context: "studio range");
        // And it does differ from the full-range reading.
        var (fullR, _, _) = Expected(Smooth(1, 1).Item1, Smooth(1, 1).Item2, Smooth(1, 1).Item3);
        Assert.AreNotEqual(fullR, bitmap.GetPixel(1, 1).R);
    }

    [TestMethod]
    public void RawYCbCr_CoefficientsChangeTheConversion()
    {
        byte[] file = YCbCrFile(8, 4, 2, 2, 4, 1, Smooth, new[] { R(529, 2126, 10000, 7152, 10000, 722, 10000) });
        using Bitmap bitmap = Decode(file);
        AssertPixels(bitmap, 8, 4, Smooth, null, 0.2126, 0.7152, 0.0722, "BT.709");
    }

    [TestMethod]
    public void RawYCbCr_DefaultsApplyWhenTheTagsAreMalformed()
    {
        // Wrong counts, a zero green weight and a zero range fall back to the defaults instead of dividing by zero.
        byte[] file = YCbCrFile(8, 4, 2, 2, 4, 1, Smooth, new[] { R(529, 1, 1, 0, 1, 1, 1), R(532, 5, 1, 5, 1, 9, 1, 9, 1, 9, 1, 9, 1) });
        using Bitmap bitmap = Decode(file);
        Assert.AreEqual(8, bitmap.Width);
    }

    [TestMethod]
    public void RawYCbCr_RefusesWhatItCannotRead()
    {
        Assert.ThrowsException<NotSupportedException>(() => Decode(YCbCrFile(8, 4, 2, 2, 4, 1, Smooth, bits: 16)));
        Assert.ThrowsException<InvalidDataException>(() => Decode(YCbCrFile(8, 4, 3, 1, 4, 1, Smooth)));
        Assert.ThrowsException<InvalidDataException>(() => Decode(YCbCrFile(8, 4, 2, 8, 4, 1, Smooth)));
        Assert.ThrowsException<NotSupportedException>(() => Decode(YCbCrFile(8, 4, 2, 2, 4, 1, Smooth, new[] { S(317, 2) })));
        Assert.ThrowsException<NotSupportedException>(() => Decode(WithReplaced(YCbCrFile(8, 4, 2, 2, 4, 1, Smooth), 284, 2)));
    }

    /// <summary>Changes the value of a SHORT tag that is stored inline.</summary>
    private static byte[] WithReplaced(byte[] file, ushort tag, int value)
    {
        byte[] copy = (byte[])file.Clone();
        int ifd = BitConverter.ToInt32(copy, 4), n = BitConverter.ToUInt16(copy, ifd);
        for (int i = 0; i < n; i++)
        {
            int entry = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(copy, entry) == tag)
            {
                BitConverter.GetBytes((ushort)value).CopyTo(copy, entry + 8);
                return copy;
            }
        }

        throw new InvalidOperationException("tag " + tag + " is not in the file");
    }

    [TestMethod]
    public void RawYCbCr_ShortOrDamagedDataIsInvalidNeverGarbage()
    {
        byte[] file = YCbCrFile(8, 8, 2, 2, 8, 1, Smooth);
        // Cut the strip short: make the byte count claim fewer bytes than a unit grid needs.
        int ifd = BitConverter.ToInt32(file, 4), n = BitConverter.ToUInt16(file, ifd);
        for (int i = 0; i < n; i++)
        {
            int entry = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(file, entry) == 279)
                BitConverter.GetBytes(10u).CopyTo(file, entry + 8);
        }

        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
    }

    [TestMethod]
    public void RawYCbCr_DamageFuzzOnlyThrowsTheDocumentedExceptions()
    {
        var random = new Random(31);
        foreach (int compression in new[] { 1, 5, 8, 32773 })
        {
            byte[] original = YCbCrFile(13, 11, 2, 2, 4, compression, Smooth);
            for (int round = 0; round < 80; round++)
            {
                byte[] damaged = (byte[])original.Clone();
                if (round % 4 == 0)
                    Array.Resize(ref damaged, random.Next(8, damaged.Length));
                else
                    for (int k = 0; k < 1 + random.Next(4); k++)
                        damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
                try { using Bitmap _ = Decode(damaged); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { }
            }
        }
    }

    // ── Old-style JPEG ───────────────────────────────────────────────────────

    private sealed class JpegParts
    {
        public byte[] Bytes = Array.Empty<byte>();
        public readonly int[] Q = { -1, -1, -1, -1 }, Dc = { -1, -1, -1, -1 }, Ac = { -1, -1, -1, -1 };
        public int SosStart, SosEnd, DataEnd, Width, Height;
        public byte[] Data => Bytes.Skip(SosEnd).Take(DataEnd - SosEnd).ToArray();
    }

    private static JpegParts Parse(byte[] jpeg)
    {
        var parts = new JpegParts { Bytes = jpeg, DataEnd = jpeg.Length - 2 };
        int pos = 2;
        while (pos + 4 <= jpeg.Length)
        {
            int marker = jpeg[pos + 1], length = (jpeg[pos + 2] << 8) | jpeg[pos + 3];
            int body = pos + 4;
            switch (marker)
            {
                case 0xDB:
                    for (int at = body; at < pos + 2 + length; at += 65)
                        parts.Q[jpeg[at] & 15] = at + 1;
                    break;
                case 0xC4:
                    for (int at = body; at < pos + 2 + length;)
                    {
                        int symbols = 0;
                        for (int k = 0; k < 16; k++) symbols += jpeg[at + 1 + k];
                        (jpeg[at] >> 4 == 0 ? parts.Dc : parts.Ac)[jpeg[at] & 15] = at + 1;
                        at += 17 + symbols;
                    }
                    break;
                case 0xC0:
                    parts.Height = (jpeg[body + 1] << 8) | jpeg[body + 2];
                    parts.Width = (jpeg[body + 3] << 8) | jpeg[body + 4];
                    Assert.AreEqual(0x11, jpeg[body + 7], "the encoder writes 4:4:4");
                    break;
                case 0xDA:
                    parts.SosStart = pos;
                    parts.SosEnd = pos + 2 + length;
                    return parts;
            }

            pos += 2 + length;
        }

        throw new InvalidOperationException("no scan");
    }

    private static byte[] EncodeJpeg(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Jpeg, new EncoderParameters(1) { Param = { [0] = new EncoderParameter(Encoder.Quality, 90) } });
        return stream.ToArray();
    }

    private static List<Entry> OldJpegEntries(JpegParts tables, int width, int height, int rowsPerStrip, long[] offsets, long[] counts, int photometric = 6)
    {
        long B = 8; // the JPEG that carries the tables sits at the start of the blob
        return new List<Entry>
        {
            L(256, width), L(257, height), S(258, 8, 8, 8), S(259, 6), S(262, photometric), L(273, offsets), S(277, 3),
            L(278, rowsPerStrip), L(279, counts), S(284, 1), S(512, 1),
            L(519, B + tables.Q[0], B + tables.Q[1], B + tables.Q[1]),
            L(520, B + tables.Dc[0], B + tables.Dc[1], B + tables.Dc[1]),
            L(521, B + tables.Ac[0], B + tables.Ac[1], B + tables.Ac[1]),
            S(530, 1, 1),
        };
    }

    private static Bitmap Gradient(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            bitmap.SetPixel(x, y, Color.FromArgb(255, (x * 10) % 256, (y * 14) % 256, (x * 5 + y * 9) % 256));
        return bitmap;
    }

    private static void AssertClose(Bitmap expected, Bitmap actual, int tolerance, string context, int yOffset = 0)
    {
        for (int y = 0; y < actual.Height; y++)
        for (int x = 0; x < actual.Width; x++)
        {
            Color e = expected.GetPixel(x, y + yOffset), a = actual.GetPixel(x, y + yOffset);
            Assert.IsTrue(Math.Abs(e.R - a.R) <= tolerance && Math.Abs(e.G - a.G) <= tolerance && Math.Abs(e.B - a.B) <= tolerance,
                $"{context} pixel ({x},{y + yOffset}): {a.R},{a.G},{a.B} against {e.R},{e.G},{e.B}");
        }
    }

    [TestMethod]
    public void OldJpeg_StripHoldsOnlyEntropyData()
    {
        using Bitmap source = Gradient(24, 16);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        byte[] data = parts.Data;
        byte[] blob = jpeg.Concat(data).ToArray();
        byte[] file = Tiff(blob, OldJpegEntries(parts, 24, 16, 16, new long[] { 8 + jpeg.Length }, new long[] { data.Length }));

        using Bitmap expected = Decode(jpeg);
        using Bitmap decoded = Decode(file);
        AssertClose(expected, decoded, 2, "entropy data only");
    }

    [TestMethod]
    public void OldJpeg_SubsampledChromaIsRepeatedAsLibtiffDoes()
    {
        // Two 16 x 16 units side by side (4:2:0), flat grey luma, Cb 138 in the left unit and 118 in the right. Repeating the chroma
        // samples gives two flat halves with a hard edge; libjpeg's smoothing (which a JPEG file or compression 7 gets) would blend
        // the columns beside the edge. libtiff reads the raw samples of compression 6 and repeats them.
        const int Width = 32, Height = 16;
        var blob = new List<byte>();
        int quantAt = blob.Count; blob.AddRange(Enumerable.Repeat((byte)1, 64));
        int dcAt = blob.Count; blob.AddRange(new byte[] { 0, 0, 0, 12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }); blob.AddRange(Enumerable.Range(0, 12).Select(i => (byte)i)); // twelve 4-bit codes
        int acAt = blob.Count; blob.AddRange(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });                                  // end-of-block only
        int dataAt = blob.Count;

        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        void Dc(int diff)
        {
            int magnitude = Math.Abs(diff), category = 0;
            while (magnitude >> category != 0) category++;
            Put(category, 4);
            if (category > 0) Put(diff >= 0 ? diff : diff + (1 << category) - 1, category);
            Put(0, 1); // end of block
        }

        // the unit's DC values are eight times the sample's distance from 128 (quantization table of ones)
        int cb = 0;
        foreach (int unitCb in new[] { 80, -80 })
        {
            for (int block = 0; block < 4; block++) Dc(0);
            Dc(unitCb - cb); cb = unitCb;
            Dc(0);
        }

        while (bits.Count % 8 != 0) bits.Add(true);
        for (int i = 0; i < bits.Count; i += 8)
        {
            int value = 0;
            for (int k = 0; k < 8; k++) value = (value << 1) | (bits[i + k] ? 1 : 0);
            blob.Add((byte)value);
            if (value == 0xFF) blob.Add(0);
        }

        var entries = new List<Entry>
        {
            L(256, Width), L(257, Height), S(258, 8, 8, 8), S(259, 6), S(262, 6), L(273, 8 + dataAt), S(277, 3), L(278, Height),
            L(279, blob.Count - dataAt), S(284, 1), S(512, 1),
            L(519, 8 + quantAt, 8 + quantAt, 8 + quantAt), L(520, 8 + dcAt, 8 + dcAt, 8 + dcAt), L(521, 8 + acAt, 8 + acAt, 8 + acAt),
            S(530, 2, 2),
        };
        using Bitmap decoded = Decode(Tiff(blob.ToArray(), entries));

        for (int y = 0; y < Height; y++)
        {
            for (int x = 1; x < 16; x++)
                Assert.AreEqual(decoded.GetPixel(0, y), decoded.GetPixel(x, y), $"left half ({x},{y})");
            for (int x = 17; x < Width; x++)
                Assert.AreEqual(decoded.GetPixel(16, y), decoded.GetPixel(x, y), $"right half ({x},{y})");
        }

        Assert.AreNotEqual(decoded.GetPixel(15, 0), decoded.GetPixel(16, 0));
        Assert.IsTrue(decoded.GetPixel(0, 0).B > decoded.GetPixel(16, 0).B + 20, "Cb 138 against 118 shows in blue");
    }

    [TestMethod]
    public void OldJpeg_StripMayStartWithItsOwnScanHeader()
    {
        using Bitmap source = Gradient(24, 16);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        byte[] file = Tiff(jpeg, OldJpegEntries(parts, 24, 16, 16, new long[] { 8 + parts.SosStart }, new long[] { jpeg.Length - parts.SosStart }));

        using Bitmap expected = Decode(jpeg);
        using Bitmap decoded = Decode(file);
        AssertClose(expected, decoded, 2, "scan header in the strip");
    }

    [TestMethod]
    public void OldJpeg_StripOffsetInsideTheInterchangeScanHeaderAndAShortByteCount()
    {
        // The quirk of the corpus's smallliz.tif: the strip starts three bytes before the end of the scan header of the
        // JPEGInterchangeFormat stream and claims fewer bytes than the stream holds after it.
        using Bitmap source = Gradient(24, 16);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        long start = 8 + parts.SosEnd - 3;
        long count = jpeg.Length - parts.SosEnd - 40;
        List<Entry> entries = OldJpegEntries(parts, 24, 16, 16, new[] { start }, new[] { count });
        entries.Add(L(513, 8));
        entries.Add(L(514, jpeg.Length));
        byte[] file = Tiff(jpeg, entries);

        using Bitmap expected = Decode(jpeg);
        using Bitmap decoded = Decode(file);
        AssertClose(expected, decoded, 2, "interchange stream");
    }

    [TestMethod]
    public void OldJpeg_EveryStripIsItsOwnScanWithItsOwnDcPrediction()
    {
        using Bitmap source = Gradient(24, 16);
        using Bitmap top = new Bitmap(24, 8, PixelFormat.Format24bppRgb);
        using Bitmap bottom = new Bitmap(24, 8, PixelFormat.Format24bppRgb);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 24; x++)
        {
            top.SetPixel(x, y, source.GetPixel(x, y));
            bottom.SetPixel(x, y, source.GetPixel(x, y + 8));
        }

        byte[] jpegTop = EncodeJpeg(top), jpegBottom = EncodeJpeg(bottom);
        JpegParts partsTop = Parse(jpegTop), partsBottom = Parse(jpegBottom);
        byte[] dataTop = partsTop.Data, dataBottom = partsBottom.Data;
        byte[] blob = jpegTop.Concat(dataTop).Concat(dataBottom).ToArray();
        byte[] file = Tiff(blob, OldJpegEntries(partsTop, 24, 16, 8,
            new long[] { 8 + jpegTop.Length, 8 + jpegTop.Length + dataTop.Length }, new long[] { dataTop.Length, dataBottom.Length }));

        using Bitmap expectedTop = Decode(jpegTop), expectedBottom = Decode(jpegBottom);
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(16, decoded.Height);
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 24; x++)
        {
            Color a = decoded.GetPixel(x, y), e = expectedTop.GetPixel(x, y);
            Assert.IsTrue(Math.Abs(a.R - e.R) <= 2 && Math.Abs(a.G - e.G) <= 2 && Math.Abs(a.B - e.B) <= 2, $"top ({x},{y})");
            a = decoded.GetPixel(x, y + 8); e = expectedBottom.GetPixel(x, y);
            Assert.IsTrue(Math.Abs(a.R - e.R) <= 2 && Math.Abs(a.G - e.G) <= 2 && Math.Abs(a.B - e.B) <= 2, $"bottom ({x},{y})");
        }
    }

    [TestMethod]
    public void OldJpeg_RgbPhotometricMeansNoColourTransform()
    {
        // The same data read as YCbCr and as RGB: in the RGB reading the output is the raw Y, Cb and Cr samples.
        using Bitmap source = Gradient(16, 8);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        byte[] data = parts.Data;
        byte[] blob = jpeg.Concat(data).ToArray();
        long[] offsets = { 8 + jpeg.Length }, counts = { data.Length };
        using Bitmap ycc = Decode(Tiff(blob, OldJpegEntries(parts, 16, 8, 8, offsets, counts, photometric: 6)));
        using Bitmap raw = Decode(Tiff(blob, OldJpegEntries(parts, 16, 8, 8, offsets, counts, photometric: 2)));

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 16; x++)
        {
            Color r = raw.GetPixel(x, y), c = ycc.GetPixel(x, y);
            var (er, eg, eb) = Expected(r.R, r.G, r.B);
            Assert.IsTrue(Math.Abs(c.R - er) <= 1 && Math.Abs(c.G - eg) <= 1 && Math.Abs(c.B - eb) <= 1, $"({x},{y})");
        }
    }

    [TestMethod]
    public void OldJpeg_RefusesAndRejectsWhatItShould()
    {
        using Bitmap source = Gradient(24, 16);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        byte[] data = parts.Data;
        byte[] blob = jpeg.Concat(data).ToArray();
        long[] offsets = { 8 + jpeg.Length }, counts = { data.Length };
        List<Entry> Good() => OldJpegEntries(parts, 24, 16, 16, offsets, counts);

        // not baseline (JPEGProc 14: lossless)
        var lossless = Good(); lossless.RemoveAll(e => e.Tag == 512); lossless.Add(S(512, 14));
        Assert.ThrowsException<NotSupportedException>(() => Decode(Tiff(blob, lossless)));
        // no table tags
        var noTables = Good(); noTables.RemoveAll(e => e.Tag == 519);
        Assert.ThrowsException<NotSupportedException>(() => Decode(Tiff(blob, noTables)));
        // planar
        var planar = Good(); planar.RemoveAll(e => e.Tag == 284); planar.Add(S(284, 2));
        Assert.ThrowsException<NotSupportedException>(() => Decode(Tiff(blob, planar)));
        // a WhiteIsZero reading is not applied to JPEG data, so it is refused rather than shown wrongly
        var palette = Good(); palette.RemoveAll(e => e.Tag == 262); palette.Add(S(262, 0));
        Assert.ThrowsException<NotSupportedException>(() => Decode(Tiff(blob, palette)));
        // 16-bit samples
        var deep = Good(); deep.RemoveAll(e => e.Tag == 258); deep.Add(S(258, 16, 16, 16));
        Assert.ThrowsException<NotSupportedException>(() => Decode(Tiff(blob, deep)));
        // a quantization table that starts past the end of the file
        var outside = Good(); outside.RemoveAll(e => e.Tag == 519); outside.Add(L(519, 1_000_000, 1_000_000, 1_000_000));
        Assert.ThrowsException<InvalidDataException>(() => Decode(Tiff(blob, outside)));
        // a Huffman table that claims more than 256 symbols: 16 counts of 255
        byte[] fat = (byte[])blob.Clone();
        for (int i = 0; i < 16; i++) fat[parts.Dc[0] + i] = 255;
        Assert.ThrowsException<InvalidDataException>(() => Decode(Tiff(fat, Good())));
    }

    [TestMethod]
    public void OldJpeg_DamageFuzzOnlyThrowsTheDocumentedExceptions()
    {
        using Bitmap source = Gradient(24, 16);
        byte[] jpeg = EncodeJpeg(source);
        JpegParts parts = Parse(jpeg);
        byte[] data = parts.Data;
        byte[] original = Tiff(jpeg.Concat(data).ToArray(), OldJpegEntries(parts, 24, 16, 16, new long[] { 8 + jpeg.Length }, new long[] { data.Length }));
        var random = new Random(77);
        for (int round = 0; round < 300; round++)
        {
            byte[] damaged = (byte[])original.Clone();
            if (round % 5 == 0)
                Array.Resize(ref damaged, random.Next(8, damaged.Length));
            else
                for (int k = 0; k < 1 + random.Next(5); k++)
                    damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            try { using Bitmap _ = Decode(damaged); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException) { }
        }
    }
}
