using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>The encoder's CCITT, tiled, JPEG and 16-bit output, read back by this library's own decoder.</summary>
[TestClass]
public class TiffEncoderCcittTileJpegTests
{
    // ── Builders ─────────────────────────────────────────────────────────────

    private static EncoderParameters Parameters(EncoderValue? compression = null, int? colorDepth = null, int? tile = null, int? quality = null)
    {
        var list = new List<EncoderParameter>();
        if (compression != null) list.Add(new EncoderParameter(Encoder.Compression, (long)compression.Value));
        if (colorDepth != null) list.Add(new EncoderParameter(Encoder.ColorDepth, colorDepth.Value));
        if (tile != null) list.Add(new EncoderParameter(Encoder.TileSize, tile.Value));
        if (quality != null) list.Add(new EncoderParameter(Encoder.Quality, quality.Value));
        return new EncoderParameters { Param = list.ToArray() };
    }

    private static byte[] Save(Bitmap bitmap, EncoderParameters? parameters)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Tiff, parameters);
        return stream.ToArray();
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    private static uint ReadTag(byte[] file, int tag)
    {
        int ifd = BitConverter.ToInt32(file, 4);
        int count = BitConverter.ToUInt16(file, ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(file, entry) == tag)
                return BitConverter.ToUInt16(file, entry + 2) == 3 ? BitConverter.ToUInt16(file, entry + 8) : BitConverter.ToUInt32(file, entry + 8);
        }

        return uint.MaxValue;
    }

    private static Bitmap BlackAndWhite(int width, int height, Func<int, int, bool> black)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            bitmap.SetPixel(x, y, black(x, y) ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255));
        return bitmap;
    }

    private static Bitmap Colourful(int width, int height, bool alpha = false)
    {
        var bitmap = new Bitmap(width, height, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            bool flat = (x / 8 + y / 8) % 3 == 0;
            int r = flat ? 200 : (x * 3) & 255, g = flat ? 40 : (y * 5) & 255, b = flat ? 90 : (x + y) & 255;
            bitmap.SetPixel(x, y, Color.FromArgb(alpha ? (x * 7 + y) & 255 : 255, r, g, b));
        }

        return bitmap;
    }

    private static Bitmap Greys(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int v = ((x / 4) * 16 + y * 2) & 255;
            bitmap.SetPixel(x, y, Color.FromArgb(255, v, v, v));
        }

        return bitmap;
    }

    private static Bitmap FewColours(int width, int height, int colours)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (x / 3 + y) % colours;
            bitmap.SetPixel(x, y, Color.FromArgb(255, i * 5 % 256, 255 - i, i * 11 % 256));
        }

        return bitmap;
    }

    private static void AssertSame(Bitmap expected, Bitmap actual, string context)
        => CodecTestBuilders.AssertSamePixels(expected, actual, context);

    private static Func<int, int, bool> Patterns(int kind, int seed) => kind switch
    {
        0 => (x, y) => false,
        1 => (x, y) => true,
        2 => (x, y) => (x / 3 + y / 2) % 2 == 0,
        3 => (x, y) => x % 2 == 0,                                        // worst case for runs
        4 => (x, y) => (x * 7 + y * 13) % 97 < 9,                         // sparse, drifting from row to row
        5 => (x, y) => ((x * 2654435761u + y * 40503u + (uint)seed) >> 7) % 5 == 0, // noise
        _ => (x, y) => x > 20 && x < 60 + y % 5 && y % 11 != 0,           // long runs that cross the makeup codes
    };

    // ── CCITT ────────────────────────────────────────────────────────────────

    public static IEnumerable<object[]> CcittCases()
    {
        foreach (EncoderValue compression in new[]
                 {
                     EncoderValue.CompressionCCITT4, EncoderValue.CompressionCCITT3,
                     EncoderValue.CompressionCCITT3TwoDimensional, EncoderValue.CompressionModifiedHuffman,
                 })
        foreach (int kind in new[] { 0, 1, 2, 3, 4, 5, 6 })
        foreach (var size in new[] { (1, 1), (7, 5), (8, 9), (9, 3), (65, 17), (200, 40), (2100, 9) })
            yield return new object[] { compression, kind, size.Item1, size.Item2 };
    }

    [TestMethod]
    [DynamicData(nameof(CcittCases), DynamicDataSourceType.Method)]
    public void CcittOutputReadsBackExactly(EncoderValue compression, int kind, int width, int height)
    {
        using Bitmap source = BlackAndWhite(width, height, Patterns(kind, 3));
        byte[] file = Save(source, Parameters(compression, 1));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, $"{compression} pattern {kind} {width}x{height}");
    }

    [TestMethod]
    public void CcittTagsDescribeTheData()
    {
        using Bitmap source = BlackAndWhite(40, 30, Patterns(2, 0));
        var expected = new (EncoderValue Compression, uint Tag, uint T4)[]
        {
            (EncoderValue.CompressionCCITT4, 4, uint.MaxValue),
            (EncoderValue.CompressionCCITT3, 3, 0),
            (EncoderValue.CompressionCCITT3TwoDimensional, 3, 1),
            (EncoderValue.CompressionModifiedHuffman, 2, uint.MaxValue),
        };

        foreach (var (compression, tag, t4) in expected)
        {
            byte[] file = Save(source, Parameters(compression, 1));
            Assert.AreEqual(tag, ReadTag(file, 259), compression.ToString());
            Assert.AreEqual(0u, ReadTag(file, 262), "WhiteIsZero"); // CCITT white runs are 0 bits
            Assert.AreEqual(1u, ReadTag(file, 258));
            Assert.AreEqual(t4, ReadTag(file, 292), compression.ToString());
        }
    }

    [TestMethod]
    public void CcittWithoutAColourDepthWritesBilevel()
    {
        using Bitmap colourful = Colourful(50, 30);
        byte[] file = Save(colourful, Parameters(EncoderValue.CompressionCCITT4));
        Assert.AreEqual(1u, ReadTag(file, 258));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(50, decoded.Width);
    }

    [TestMethod]
    public void CcittOnAnythingButBilevelIsRefused()
    {
        using Bitmap source = Colourful(16, 16);
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.CompressionCCITT4, 8)));
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.CompressionCCITT3, 24)));
    }

    [TestMethod]
    public void CcittMakesAMostlyWhitePageTiny()
    {
        using Bitmap source = BlackAndWhite(1700, 2200, (x, y) => y > 300 && y < 310 && x > 200 && x < 1500);
        byte[] g4 = Save(source, Parameters(EncoderValue.CompressionCCITT4, 1));
        byte[] g3 = Save(source, Parameters(EncoderValue.CompressionCCITT3, 1));
        byte[] packed = Save(source, Parameters(EncoderValue.CompressionNone, 1));
        Assert.IsTrue(g4.Length < 1500, "Group 4 " + g4.Length);
        Assert.IsTrue(g4.Length < g3.Length && g3.Length < packed.Length / 3, $"G4 {g4.Length}, G3 {g3.Length}, raw {packed.Length}");
    }

    [TestMethod]
    public void Group3StripsEndWithTheLastRow_WithoutAReturnToControl()
    {
        // 8 white pixels in one row: an end-of-line (12 bits) and the white run of 8 (10011): 17 bits, 3 bytes. A return to control
        // (six more end-of-lines) would add 9.
        using Bitmap source = BlackAndWhite(8, 1, (x, y) => false);
        foreach (EncoderValue compression in new[] { EncoderValue.CompressionCCITT3, EncoderValue.CompressionCCITT3TwoDimensional })
        {
            byte[] file = Save(source, Parameters(compression, 1));
            Assert.IsTrue(ReadTag(file, 279) <= 4, compression + " strip of " + ReadTag(file, 279) + " bytes");
            using Bitmap decoded = Decode(file);
            AssertSame(source, decoded, compression.ToString());
        }
    }

    [TestMethod]
    [DataRow(EncoderValue.CompressionCCITT3, 8.0, 0.85)]
    [DataRow(EncoderValue.CompressionCCITT3TwoDimensional, 12.0, 0.75)]
    public void Group3DamageStaysNearTheBadBit(EncoderValue compression, double meanWrongRowsLimit, double within10Rows)
    {
        // One flipped bit may cost the row it is in, and in two-dimensional data a few rows that use it as their reference, but a
        // reader that starts again at the next end-of-line (as libtiff does) does not lose the rest of the strip.
        using Bitmap source = BlackAndWhite(600, 100, (x, y) => (x * 7 + y * 13) % 97 < 9 || (x / 40 + y / 6) % 7 == 0);
        byte[] file = Save(source, Parameters(compression, 1));
        int start = (int)ReadTag(file, 273), length = (int)ReadTag(file, 279);
        var random = new Random(11);
        int total = 0, close = 0, flips = 60;
        for (int i = 0; i < flips; i++)
        {
            byte[] damaged = (byte[])file.Clone();
            damaged[start + random.Next(length)] ^= (byte)(1 << random.Next(8));
            int wrong = 0;
            try
            {
                using Bitmap decoded = Decode(damaged);
                for (int y = 0; y < 100; y++)
                    for (int x = 0; x < 600; x++)
                        if (decoded.GetPixel(x, y).R != source.GetPixel(x, y).R) { wrong++; break; }
            }
            catch (ArgumentException)
            {
                wrong = 100;
            }

            total += wrong;
            if (wrong <= 10) close++;
        }

        Console.WriteLine($"{compression}: {total / (double)flips:F2} wrong rows per flipped bit, {close} of {flips} within 10 rows");
        Assert.IsTrue(total / (double)flips <= meanWrongRowsLimit, $"{compression}: {total / (double)flips:F1} wrong rows per flipped bit");
        Assert.IsTrue(close >= within10Rows * flips, $"{compression}: {close} of {flips} flips cost at most 10 rows");
    }

    [TestMethod]
    public void CcittStripsRestartTheReferenceRow()
    {
        // A tall page is cut into several strips; every strip must decode on its own.
        using Bitmap source = BlackAndWhite(900, 700, Patterns(4, 0));
        byte[] file = Save(source, Parameters(EncoderValue.CompressionCCITT4, 1));
        Assert.IsTrue(ReadTag(file, 278) < 700, "more than one strip");
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, "multi-strip G4");
    }

    // ── Tiles ────────────────────────────────────────────────────────────────

    public static IEnumerable<object[]> TileCases()
    {
        foreach (EncoderValue? compression in new EncoderValue?[]
                 {
                     null, EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate, EncoderValue.CompressionPackBits,
                 })
        foreach (var size in new[] { (16, 16), (50, 37), (64, 48), (17, 90) })
            yield return new object[] { compression ?? EncoderValue.CompressionNone, size.Item1, size.Item2 };
    }

    [TestMethod]
    [DynamicData(nameof(TileCases), DynamicDataSourceType.Method)]
    public void TiledOutputReadsBackExactly(EncoderValue compression, int width, int height)
    {
        var sources = new List<(string Name, Bitmap Bitmap, int? Depth)>
        {
            ("rgb", Colourful(width, height), null),
            ("rgba", Colourful(width, height, alpha: true), null),
            ("grey", Greys(width, height), 8),
            ("palette", FewColours(width, height, 37), 8),
            ("bilevel", BlackAndWhite(width, height, Patterns(2, 0)), 1),
        };

        foreach (var (name, source, depth) in sources)
        {
            foreach (int tile in new[] { 16, 32 })
            {
                byte[] file = Save(source, Parameters(compression, depth, tile));
                Assert.AreEqual((uint)tile, ReadTag(file, 322), name);
                Assert.AreEqual((uint)tile, ReadTag(file, 323), name);
                Assert.AreNotEqual(uint.MaxValue, ReadTag(file, 324), name);
                Assert.AreNotEqual(uint.MaxValue, ReadTag(file, 325), name);
                Assert.AreEqual(uint.MaxValue, ReadTag(file, 273), name + " has no strips");
                using Bitmap decoded = Decode(file);
                AssertSame(source, decoded, $"{name} {compression} tile {tile} {width}x{height}");
            }

            source.Dispose();
        }
    }

    [TestMethod]
    public void TiledCcittReadsBackExactly()
    {
        foreach (EncoderValue compression in new[] { EncoderValue.CompressionCCITT4, EncoderValue.CompressionCCITT3, EncoderValue.CompressionCCITT3TwoDimensional, EncoderValue.CompressionModifiedHuffman })
        {
            using Bitmap source = BlackAndWhite(75, 70, Patterns(6, 0));
            byte[] file = Save(source, Parameters(compression, 1, 32));
            using Bitmap decoded = Decode(file);
            AssertSame(source, decoded, compression + " tiled");
        }
    }

    [TestMethod]
    public void OneTileCoversASmallPage()
    {
        using Bitmap source = Colourful(20, 10);
        byte[] file = Save(source, Parameters(tile: 64));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, "one tile");
    }

    [TestMethod]
    public void BadTileSizesAreRefused()
    {
        using Bitmap source = Colourful(20, 10);
        foreach (int tile in new[] { 0, 8, 17, 100, 16 * 2049, -16 })
            Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(tile: tile)), "tile " + tile);
    }

    // ── JPEG ─────────────────────────────────────────────────────────────────

    private static double MeanError(Bitmap a, Bitmap b)
    {
        double sum = 0;
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
        {
            Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
            sum += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
        }

        return sum / (a.Width * a.Height * 3.0);
    }

    private static Bitmap Smooth(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            bitmap.SetPixel(x, y, Color.FromArgb(255, (x * 255 / Math.Max(1, width - 1)), (y * 255 / Math.Max(1, height - 1)), ((x + y) * 3) & 255 / 4 * 3));
        return bitmap;
    }

    [TestMethod]
    public void JpegOutputIsCloseToTheSource()
    {
        foreach (var size in new[] { (8, 8), (50, 37), (200, 150), (321, 17) })
        {
            using Bitmap source = Smooth(size.Item1, size.Item2);
            byte[] file = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, quality: 95));
            Assert.AreEqual(7u, ReadTag(file, 259));
            Assert.AreEqual(6u, ReadTag(file, 262));
            using Bitmap decoded = Decode(file);
            Assert.AreEqual(size.Item1, decoded.Width);
            Assert.AreEqual(size.Item2, decoded.Height);
            Assert.IsTrue(MeanError(source, decoded) < 4, $"{size} error {MeanError(source, decoded)}");
        }
    }

    [TestMethod]
    public void JpegTilesThatReachPastThePageRepeatTheEdge()
    {
        // 66 pixels wide in tiles of 64: the right tile is 2 pixels of picture and 62 of padding. Padding that wraps round to
        // the left edge would put a hard jump next to the picture and smear it. The right tile is flat grey, so replicated padding reproduces it exactly.
        using Bitmap source = BlackAndWhite(66, 40, (x, y) => x < 64);
        for (int y = 0; y < 40; y++)
        for (int x = 64; x < 66; x++)
            source.SetPixel(x, y, Color.FromArgb(255, 128, 128, 128)); // mid grey: white would clip and hide ringing
        byte[] file = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, tile: 64, quality: 90));
        using Bitmap decoded = Decode(file);
        double sum = 0;
        for (int y = 0; y < 40; y++)
        for (int x = 64; x < 66; x++)
            sum += Math.Abs(source.GetPixel(x, y).R - decoded.GetPixel(x, y).R);
        Assert.IsTrue(sum / (40 * 2) < 0.25, "edge error " + sum / (40 * 2));
    }

    [TestMethod]
    public void JpegWithoutAColourDepthWritesRgb()
    {
        using Bitmap source = Smooth(40, 40);
        byte[] file = Save(source, Parameters(EncoderValue.CompressionJpeg));
        Assert.AreEqual(7u, ReadTag(file, 259));
    }

    [TestMethod]
    public void JpegQualityChangesTheSize()
    {
        using Bitmap source = Colourful(120, 90);
        int low = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, quality: 20)).Length;
        int high = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, quality: 95)).Length;
        Assert.IsTrue(low < high, $"{low} vs {high}");
    }

    [TestMethod]
    public void JpegInStripsAndTilesReadsBack()
    {
        using Bitmap source = Smooth(300, 200);
        byte[] strips = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, quality: 95));
        Assert.IsTrue(ReadTag(strips, 278) < 200, "several strips");
        using (Bitmap decoded = Decode(strips))
            Assert.IsTrue(MeanError(source, decoded) < 4);

        byte[] tiles = Save(source, Parameters(EncoderValue.CompressionJpeg, 24, tile: 64, quality: 95));
        Assert.AreEqual(64u, ReadTag(tiles, 322));
        using (Bitmap decoded = Decode(tiles))
        {
            Assert.AreEqual(300, decoded.Width);
            Assert.IsTrue(MeanError(source, decoded) < 4, "tiles " + MeanError(source, decoded));
        }
    }

    [TestMethod]
    public void JpegOnAnythingButEightBitRgbIsRefused()
    {
        using Bitmap rgba = Colourful(16, 16, alpha: true);
        using Bitmap rgb = Colourful(16, 16);
        Assert.ThrowsException<NotSupportedException>(() => Save(rgba, Parameters(EncoderValue.CompressionJpeg)));
        Assert.ThrowsException<NotSupportedException>(() => Save(rgb, Parameters(EncoderValue.CompressionJpeg, 8)));
        Assert.ThrowsException<NotSupportedException>(() => Save(rgb, Parameters(EncoderValue.CompressionJpeg, 1)));
        Assert.ThrowsException<NotSupportedException>(() => Save(rgb, Parameters(EncoderValue.CompressionJpeg, 32)));
    }

    // ── 16 bits per sample ───────────────────────────────────────────────────

    private static Bitmap Deep(PixelFormat format, int width, int height, int seed)
    {
        var bitmap = new Bitmap(width, height, format);
        var random = new Random(seed);
        random.NextBytes(bitmap._pixels);
        if (format == PixelFormat.Format64bppPArgb)
        {
            // Premultiplied: colour words must not exceed alpha.
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = y * bitmap._stride + x * 8;
                int alpha = bitmap._pixels[at + 6] | (bitmap._pixels[at + 7] << 8);
                for (int c = 0; c < 3; c++)
                {
                    int value = (bitmap._pixels[at + 2 * c] | (bitmap._pixels[at + 2 * c + 1] << 8)) * alpha / 65535;
                    bitmap._pixels[at + 2 * c] = (byte)value;
                    bitmap._pixels[at + 2 * c + 1] = (byte)(value >> 8);
                }
            }
        }

        return bitmap;
    }

    private static int Sample(byte[] file, int[] offsets, int index, int sampleIndex)
    {
        // little-endian word at a strip position, for the uncompressed tests
        return BitConverter.ToUInt16(file, offsets[0] + (index * offsets[1] + sampleIndex) * 2);
    }

    [TestMethod]
    public void SixteenBitSourcesAreWrittenAtSixteenBitsPerSample()
    {
        foreach (var (format, samples, photometric) in new[]
                 {
                     (PixelFormat.Format16bppGrayScale, 1, 1u), (PixelFormat.Format48bppRgb, 3, 2u),
                     (PixelFormat.Format64bppArgb, 4, 2u), (PixelFormat.Format64bppPArgb, 4, 2u),
                 })
        {
            using Bitmap source = Deep(format, 13, 9, 4);
            foreach (EncoderValue compression in new[] { EncoderValue.CompressionNone, EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate, EncoderValue.CompressionPackBits })
            {
                byte[] file = Save(source, Parameters(compression));
                Assert.AreEqual(photometric, ReadTag(file, 262), format.ToString());
                Assert.AreEqual((uint)samples, ReadTag(file, 277), format.ToString());
                using Bitmap decoded = Decode(file);
                Assert.AreEqual(13, decoded.Width);
                Assert.AreEqual(9, decoded.Height);
                // The decoder shows deep samples as their high byte.
                for (int y = 0; y < 9; y++)
                for (int x = 0; x < 13; x++)
                {
                    Color c = decoded.GetPixel(x, y);
                    byte[] p = source._pixels;
                    if (format == PixelFormat.Format16bppGrayScale)
                    {
                        Assert.AreEqual(p[y * source._stride + x * 2 + 1], c.R, $"{format} {compression} ({x},{y})");
                    }
                    else if (format == PixelFormat.Format48bppRgb)
                    {
                        int at = y * source._stride + x * 6;
                        Assert.AreEqual(p[at + 5], c.R, $"{format} {compression} R ({x},{y})");
                        Assert.AreEqual(p[at + 3], c.G, $"{format} {compression} G ({x},{y})");
                        Assert.AreEqual(p[at + 1], c.B, $"{format} {compression} B ({x},{y})");
                    }
                    else if (format == PixelFormat.Format64bppPArgb)
                    {
                        // Straight alpha is stored, so every colour word is divided by its alpha.
                        int at = y * source._stride + x * 8;
                        int alpha = p[at + 6] | (p[at + 7] << 8);
                        for (int channel = 0; channel < 3; channel++)
                        {
                            int word = p[at + 2 * (2 - channel)] | (p[at + 2 * (2 - channel) + 1] << 8);
                            int straight = alpha == 0 ? 0 : Math.Min(65535, (int)(((long)word * 65535 + alpha / 2) / alpha));
                            Color pixel = decoded.GetPixel(x, y);
                            Assert.AreEqual(straight >> 8, channel == 0 ? pixel.R : channel == 1 ? pixel.G : pixel.B, $"{compression} channel {channel} ({x},{y})");
                        }
                    }
                    else if (format == PixelFormat.Format64bppArgb)
                    {
                        int at = y * source._stride + x * 8;
                        Assert.AreEqual(p[at + 5], c.R, $"{format} {compression} R ({x},{y})");
                        Assert.AreEqual(p[at + 3], c.G, $"{format} {compression} G ({x},{y})");
                        Assert.AreEqual(p[at + 1], c.B, $"{format} {compression} B ({x},{y})");
                        Assert.AreEqual(p[at + 7], c.A, $"{format} {compression} A ({x},{y})");
                    }
                }
            }
        }
    }

    [TestMethod]
    public void UncompressedSixteenBitDataIsExact()
    {
        using Bitmap source = Deep(PixelFormat.Format48bppRgb, 5, 4, 8);
        byte[] file = Save(source, Parameters(EncoderValue.CompressionNone));
        int offset = (int)ReadTag(file, 273);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 5; x++)
        {
            int at = y * source._stride + x * 6;
            // file order R, G, B; memory order B, G, R
            for (int c = 0; c < 3; c++)
            {
                int expected = source._pixels[at + 2 * (2 - c)] | (source._pixels[at + 2 * (2 - c) + 1] << 8);
                Assert.AreEqual(expected, BitConverter.ToUInt16(file, offset + (y * 5 + x) * 6 + c * 2));
            }
        }
    }

    [TestMethod]
    public void SixteenBitInTilesReadsBack()
    {
        using Bitmap source = Deep(PixelFormat.Format64bppArgb, 40, 33, 2);
        byte[] file = Save(source, Parameters(EncoderValue.CompressionLZW, tile: 16));
        using Bitmap decoded = Decode(file);
        for (int y = 0; y < 33; y++)
        for (int x = 0; x < 40; x++)
            Assert.AreEqual(source._pixels[y * source._stride + x * 8 + 5], decoded.GetPixel(x, y).R, $"({x},{y})");
    }

    [TestMethod]
    public void SixteenBitDepthNeedsASixteenBitBitmap()
    {
        using Bitmap rgb = Colourful(8, 8);
        using Bitmap deep = Deep(PixelFormat.Format48bppRgb, 8, 8, 1);
        Assert.ThrowsException<NotSupportedException>(() => Save(rgb, Parameters(colorDepth: 48)));
        Assert.ThrowsException<NotSupportedException>(() => Save(deep, Parameters(colorDepth: 64)));
        Assert.ThrowsException<NotSupportedException>(() => Save(deep, Parameters(EncoderValue.CompressionJpeg)));
        // CCITT reduces a deep bitmap to bilevel, as ColorDepth 1 does for any other.
        using Bitmap bilevel = Decode(Save(deep, Parameters(EncoderValue.CompressionCCITT4, 1)));
        Assert.AreEqual(8, bilevel.Width);
    }

    [TestMethod]
    public void ASixteenBitBitmapCanStillBeReducedToEightBits()
    {
        using Bitmap deep = Deep(PixelFormat.Format48bppRgb, 8, 8, 1);
        byte[] file = Save(deep, Parameters(colorDepth: 24));
        Assert.AreEqual(3u, ReadTag(file, 277));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(8, decoded.Width);
    }

    [TestMethod]
    public void DamagedCcittTiledAndJpegOutputNeverHangsOrCrashesTheDecoder()
    {
        using Bitmap fax = BlackAndWhite(70, 50, Patterns(5, 2));
        using Bitmap smooth = Smooth(70, 50);
        var files = new List<byte[]>
        {
            Save(fax, Parameters(EncoderValue.CompressionCCITT4, 1)),
            Save(fax, Parameters(EncoderValue.CompressionCCITT3TwoDimensional, 1, tile: 32)),
            Save(smooth, Parameters(EncoderValue.CompressionJpeg, 24, tile: 32)),
            Save(smooth, Parameters(EncoderValue.CompressionLZW, tile: 16)),
            Save(Deep(PixelFormat.Format48bppRgb, 20, 20, 1), Parameters(EncoderValue.CompressionDeflate)),
        };

        var random = new Random(9);
        foreach (byte[] file in files)
        for (int round = 0; round < 80; round++)
        {
            byte[] damaged = (byte[])file.Clone();
            for (int k = 0; k < 4; k++) damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
            try { using Bitmap _ = Decode(damaged); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
        }
    }

    // ── The external oracle ──────────────────────────────────────────────────

    /// <summary>
    /// Writes CCITT, tiled, JPEG and 16-bit files for <c>internal/Tests/VerifyTiffEncoderOutput.py</c>, with the pixels this
    /// library reads from them (<c>.rgba</c>) and, for 16-bit pages, the exact samples (<c>.u16</c>: R, G, B, A or grey).
    /// Does nothing unless DRIT_TIFF_ENCODER_EXPORT names a folder.
    /// </summary>
    [TestMethod]
    [TestCategory("TiffOracle")]
    public void ExportCcittTiledJpegAndSixteenBitOutputForTheExternalOracle()
    {
        string? directory = Environment.GetEnvironmentVariable("DRIT_TIFF_ENCODER_EXPORT");
        if (string.IsNullOrEmpty(directory))
            return;
        Directory.CreateDirectory(directory);

        var files = new List<(string Name, Bitmap Source, EncoderParameters Parameters)>();
        using Bitmap fax = BlackAndWhite(131, 77, Patterns(2, 0));
        using Bitmap faxNoise = BlackAndWhite(131, 77, Patterns(5, 1));
        using Bitmap faxRuns = BlackAndWhite(2100, 33, Patterns(6, 0));
        foreach (var (tag, compression) in new[]
                 {
                     ("g4", EncoderValue.CompressionCCITT4), ("g3", EncoderValue.CompressionCCITT3),
                     ("g32d", EncoderValue.CompressionCCITT3TwoDimensional), ("mh", EncoderValue.CompressionModifiedHuffman),
                 })
        {
            files.Add(("ccitt-" + tag + "-blocks", fax, Parameters(compression, 1)));
            files.Add(("ccitt-" + tag + "-noise", faxNoise, Parameters(compression, 1)));
            files.Add(("ccitt-" + tag + "-runs", faxRuns, Parameters(compression, 1)));
        }

        files.Add(("ccitt-g4-tiled", fax, Parameters(EncoderValue.CompressionCCITT4, 1, tile: 32)));
        files.Add(("ccitt-g3-tiled", faxNoise, Parameters(EncoderValue.CompressionCCITT3TwoDimensional, 1, tile: 48)));

        using Bitmap rgb = Colourful(97, 83);
        using Bitmap rgba = Colourful(70, 45, alpha: true);
        using Bitmap grey = Greys(81, 50);
        using Bitmap palette = FewColours(45, 39, 37);
        foreach (var (tag, compression) in new[]
                 {
                     ("none", EncoderValue.CompressionNone), ("lzw", EncoderValue.CompressionLZW),
                     ("deflate", EncoderValue.CompressionDeflate), ("packbits", EncoderValue.CompressionPackBits),
                 })
        {
            files.Add(("tiled-rgb-" + tag, rgb, Parameters(compression, tile: 32)));
            files.Add(("tiled-rgba-" + tag, rgba, Parameters(compression, tile: 16)));
            files.Add(("tiled-grey-" + tag, grey, Parameters(compression, 8, 32)));
            files.Add(("tiled-palette-" + tag, palette, Parameters(compression, 8, 16)));
            files.Add(("tiled-bilevel-" + tag, fax, Parameters(compression, 1, 64)));
        }

        using Bitmap smooth = Smooth(213, 150);
        files.Add(("jpeg-strips", smooth, Parameters(EncoderValue.CompressionJpeg, 24, quality: 90)));
        files.Add(("jpeg-tiles", smooth, Parameters(EncoderValue.CompressionJpeg, 24, tile: 64, quality: 90)));
        files.Add(("jpeg-small", Smooth(13, 9), Parameters(EncoderValue.CompressionJpeg)));

        var deep = new List<(string Name, Bitmap Source, EncoderParameters Parameters)>();
        foreach (var (tag, format) in new[]
                 {
                     ("grey16", PixelFormat.Format16bppGrayScale), ("rgb16", PixelFormat.Format48bppRgb),
                     ("rgba16", PixelFormat.Format64bppArgb), ("prgba16", PixelFormat.Format64bppPArgb),
                 })
        foreach (var (ctag, compression) in new[]
                 {
                     ("none", EncoderValue.CompressionNone), ("lzw", EncoderValue.CompressionLZW), ("deflate", EncoderValue.CompressionDeflate),
                 })
        {
            deep.Add((tag + "-" + ctag, Deep(format, 37, 29, tag.Length * 7 + ctag.Length), Parameters(compression)));
            deep.Add((tag + "-" + ctag + "-tiled", Deep(format, 37, 29, 5), Parameters(compression, tile: 16)));
        }

        foreach (var (name, source, parameters) in files)
        {
            byte[] file = Save(source, parameters);
            File.WriteAllBytes(Path.Combine(directory, name + ".tif"), file);
            ExportDecoded(directory, name, file);
        }

        foreach (var (name, source, parameters) in deep)
        {
            byte[] file = Save(source, parameters);
            File.WriteAllBytes(Path.Combine(directory, name + ".tif"), file);
            ExportDecoded(directory, name, file);

            int samples = source._format == PixelFormat.Format16bppGrayScale ? 1 : source._format == PixelFormat.Format48bppRgb ? 3 : 4;
            var expected = new byte[source._width * source._height * samples * 2];
            for (int y = 0; y < source._height; y++)
            for (int x = 0; x < source._width; x++)
            {
                int to = (y * source._width + x) * samples * 2;
                if (samples == 1)
                {
                    expected[to] = source._pixels[y * source._stride + x * 2];
                    expected[to + 1] = source._pixels[y * source._stride + x * 2 + 1];
                    continue;
                }

                int at = y * source._stride + x * samples * 2;
                int alpha = samples == 4 ? source._pixels[at + 6] | (source._pixels[at + 7] << 8) : 65535;
                for (int c = 0; c < 3; c++)
                {
                    int word = source._pixels[at + 2 * (2 - c)] | (source._pixels[at + 2 * (2 - c) + 1] << 8);
                    if (source._format == PixelFormat.Format64bppPArgb)
                        word = alpha == 0 ? 0 : Math.Min(65535, (int)(((long)word * 65535 + alpha / 2) / alpha));
                    expected[to + 2 * c] = (byte)word;
                    expected[to + 2 * c + 1] = (byte)(word >> 8);
                }

                if (samples == 4)
                {
                    expected[to + 6] = (byte)alpha;
                    expected[to + 7] = (byte)(alpha >> 8);
                }
            }

            File.WriteAllBytes(Path.Combine(directory, $"{name}.p0.{source._width}x{source._height}x{samples}.u16"), expected);
            source.Dispose();
        }
    }

    private static void ExportDecoded(string directory, string name, byte[] file)
    {
        using Bitmap decoded = Decode(file);
        var rgba = new byte[decoded.Width * decoded.Height * 4];
        for (int y = 0; y < decoded.Height; y++)
        for (int x = 0; x < decoded.Width; x++)
        {
            Color c = decoded.GetPixel(x, y);
            int at = (y * decoded.Width + x) * 4;
            rgba[at] = c.R; rgba[at + 1] = c.G; rgba[at + 2] = c.B; rgba[at + 3] = c.A;
        }

        File.WriteAllBytes(Path.Combine(directory, $"{name}.p0.{decoded.Width}x{decoded.Height}.rgba"), rgba);
    }
}
