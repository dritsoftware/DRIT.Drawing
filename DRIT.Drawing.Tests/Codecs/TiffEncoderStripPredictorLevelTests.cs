using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>The TIFF encoder parameters for the rows in a strip, the horizontal predictor and the deflate level.</summary>
[TestClass]
public class TiffEncoderStripPredictorLevelTests
{
    private static EncoderParameters Parameters(EncoderValue? compression = null, int? colorDepth = null, int? rowsPerStrip = null,
        int? predictor = null, int? level = null, int? tile = null)
    {
        var list = new List<EncoderParameter>();
        if (compression != null) list.Add(new EncoderParameter(Encoder.Compression, (long)compression.Value));
        if (colorDepth != null) list.Add(new EncoderParameter(Encoder.ColorDepth, colorDepth.Value));
        if (rowsPerStrip != null) list.Add(new EncoderParameter(Encoder.RowsPerStrip, rowsPerStrip.Value));
        if (predictor != null) list.Add(new EncoderParameter(Encoder.Predictor, predictor.Value));
        if (level != null) list.Add(new EncoderParameter(Encoder.CompressionLevel, level.Value));
        if (tile != null) list.Add(new EncoderParameter(Encoder.TileSize, tile.Value));
        return new EncoderParameters { Param = list.ToArray() };
    }

    private static byte[] Save(Bitmap bitmap, EncoderParameters parameters)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Tiff, parameters);
        return stream.ToArray();
    }

    private static Bitmap Decode(byte[] bytes) => new Bitmap(new MemoryStream(bytes), ImageDecodeLimits.Default);

    /// <summary>The first value of a tag of the first directory, and how many values it has (-1 when the tag is absent).</summary>
    private static (long Value, long Count) Tag(byte[] file, int tag)
    {
        int ifd = BitConverter.ToInt32(file, 4), entries = BitConverter.ToUInt16(file, ifd);
        for (int i = 0; i < entries; i++)
        {
            int e = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(file, e) != tag) continue;
            int type = BitConverter.ToUInt16(file, e + 2);
            long count = BitConverter.ToUInt32(file, e + 4);
            long value = type == 3 && count == 1 ? BitConverter.ToUInt16(file, e + 8) : BitConverter.ToUInt32(file, e + 8);
            return (value, count);
        }

        return (-1, -1);
    }

    private static Bitmap Gradient(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            bitmap.SetPixel(x, y, Color.FromArgb(255, (x * 3 + y) & 255, (x + y * 2) & 255, (x * 2 + y * 3) & 255));
        return bitmap;
    }

    private static Bitmap Noise(int width, int height)
    {
        var random = new Random(4);
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int v = (x * 3 + y) & 255;
            bitmap.SetPixel(x, y, Color.FromArgb(255, (v + random.Next(24)) & 255, (v + random.Next(24)) & 255, (v + random.Next(24)) & 255));
        }

        return bitmap;
    }

    private static void AssertSame(Bitmap expected, Bitmap actual, string context)
        => CodecTestBuilders.AssertSamePixels(expected, actual, context);

    // ── Rows per strip ───────────────────────────────────────────────────────

    [TestMethod]
    [DataRow(null, 7, 5)]                                                   // uncompressed: the rows asked for
    [DataRow(EncoderValue.CompressionNone, 1, 30)]
    [DataRow(EncoderValue.CompressionLZW, 7, 5)]
    [DataRow(EncoderValue.CompressionDeflate, 1000, 1)]                     // more rows than the page has: one strip
    [DataRow(EncoderValue.CompressionPackBits, 30, 1)]
    public void RowsPerStrip_SetsTheStripsOfThePage(EncoderValue? compression, int rows, int strips)
    {
        using Bitmap source = Gradient(40, 30);
        byte[] file = Save(source, Parameters(compression, rowsPerStrip: rows));
        Assert.AreEqual(Math.Min(rows, 30), Tag(file, 278).Value, "RowsPerStrip tag");
        Assert.AreEqual(strips, (int)Tag(file, 273).Count, "strips");
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, $"{compression} {rows} rows");
    }

    [TestMethod]
    public void RowsPerStrip_TallerStripsMakeAFlatPageSmaller()
    {
        using Bitmap source = Gradient(300, 200);
        int small = Save(source, Parameters(EncoderValue.CompressionDeflate)).Length;
        int tall = Save(source, Parameters(EncoderValue.CompressionDeflate, rowsPerStrip: 200)).Length;
        Assert.IsTrue(tall < small, $"one strip {tall} bytes, default strips {small} bytes");
    }

    [TestMethod]
    public void RowsPerStrip_WorksForCcittAndJpegToo()
    {
        using Bitmap page = Gradient(64, 40);
        byte[] g4 = Save(page, Parameters(EncoderValue.CompressionCCITT4, 1, rowsPerStrip: 16));
        Assert.AreEqual(16, Tag(g4, 278).Value);
        Assert.AreEqual(3, (int)Tag(g4, 273).Count);
        using (Bitmap decoded = Decode(g4)) Assert.AreEqual(40, decoded.Height);

        byte[] jpeg = Save(page, Parameters(EncoderValue.CompressionJpeg, rowsPerStrip: 16));
        Assert.AreEqual(16, Tag(jpeg, 278).Value);
        Assert.AreEqual(3, (int)Tag(jpeg, 273).Count);
        using (Bitmap decoded = Decode(jpeg)) Assert.AreEqual(64, decoded.Width);
    }

    [TestMethod]
    public void RowsPerStrip_BadValuesAreRefused()
    {
        using Bitmap source = Gradient(64, 30);
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(rowsPerStrip: 0)));
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(rowsPerStrip: -3)));
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(rowsPerStrip: 8, tile: 16)), "strips and tiles");
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(EncoderValue.CompressionJpeg, rowsPerStrip: 10)), "JPEG needs a multiple of 8");
        Save(source, Parameters(EncoderValue.CompressionJpeg, rowsPerStrip: 100)); // as tall as the page or more: fine
    }

    // ── Predictor ────────────────────────────────────────────────────────────

    [TestMethod]
    public void Predictor_DefaultIsOnForLzwAndDeflateAndCanBeSwitchedOff()
    {
        using Bitmap source = Gradient(80, 40);
        foreach (EncoderValue compression in new[] { EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate })
        {
            byte[] automatic = Save(source, Parameters(compression));
            byte[] off = Save(source, Parameters(compression, predictor: 1));
            byte[] on = Save(source, Parameters(compression, predictor: 2));
            Assert.AreEqual(2, Tag(automatic, 317).Value, compression + " default");
            Assert.AreEqual(-1, Tag(off, 317).Value, compression + " off writes no tag");
            Assert.AreEqual(2, Tag(on, 317).Value, compression + " on");
            CollectionAssert.AreEqual(automatic, on, compression + ": asking for the default gives the default bytes");
            Assert.IsTrue(on.Length < off.Length, $"{compression}: a gradient is smaller with the predictor ({on.Length} against {off.Length})");
            using Bitmap decoded = Decode(off);
            AssertSame(source, decoded, compression + " without the predictor");
        }
    }

    [TestMethod]
    public void Predictor_CanBeAskedForOnAPalettePage()
    {
        var bitmap = new Bitmap(60, 20, PixelFormat.Format24bppRgb);
        for (int y = 0; y < 20; y++)
        for (int x = 0; x < 60; x++)
            bitmap.SetPixel(x, y, Color.FromArgb(255, (x / 5 + y) % 7 * 30, (x / 5) % 3 * 90, 40));
        using (bitmap)
        {
            byte[] automatic = Save(bitmap, Parameters(EncoderValue.CompressionLZW, 8));
            byte[] on = Save(bitmap, Parameters(EncoderValue.CompressionLZW, 8, predictor: 2));
            Assert.AreEqual(-1, Tag(automatic, 317).Value, "a palette page has no predictor by default");
            Assert.AreEqual(2, Tag(on, 317).Value);
            using Bitmap decoded = Decode(on);
            AssertSame(bitmap, decoded, "palette with predictor");
        }
    }

    [TestMethod]
    public void Predictor_NeedsLzwOrDeflateAndASuitablePage()
    {
        using Bitmap source = Gradient(32, 16);
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.CompressionPackBits, predictor: 2)));
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(predictor: 2)), "uncompressed");
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.CompressionLZW, 1, predictor: 2)), "bilevel");
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.CompressionLZW, predictor: 3)), "floating-point predictor");
        Save(source, Parameters(EncoderValue.CompressionPackBits, predictor: 1)); // "no predictor" is always fine
    }

    // ── Deflate level ────────────────────────────────────────────────────────

    [TestMethod]
    public void CompressionLevel_ChangesTheDeflateDataOfATiff()
    {
        using Bitmap source = Noise(200, 120);
        byte[] stored = Save(source, Parameters(EncoderValue.CompressionDeflate, level: 0, rowsPerStrip: 120));
        byte[] fast = Save(source, Parameters(EncoderValue.CompressionDeflate, level: 1, rowsPerStrip: 120));
        byte[] best = Save(source, Parameters(EncoderValue.CompressionDeflate, level: 9, rowsPerStrip: 120));
        byte[] normal = Save(source, Parameters(EncoderValue.CompressionDeflate, rowsPerStrip: 120));
        CollectionAssert.AreEqual(Save(source, Parameters(EncoderValue.CompressionDeflate, level: 6, rowsPerStrip: 120)), normal, "6 is the default");
        Assert.IsTrue(stored.Length > fast.Length && fast.Length >= best.Length, $"stored {stored.Length}, 1: {fast.Length}, 9: {best.Length}");
        Assert.IsTrue(best.Length <= normal.Length);
        foreach (byte[] file in new[] { stored, fast, best })
        {
            using Bitmap decoded = Decode(file);
            AssertSame(source, decoded, "level");
        }
    }

    [TestMethod]
    public void CompressionLevel_OutsideZeroToNineIsRefusedAndOtherCompressionsIgnoreIt()
    {
        using Bitmap source = Gradient(32, 16);
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(EncoderValue.CompressionDeflate, level: 10)));
        Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(EncoderValue.CompressionDeflate, level: -1)));
        CollectionAssert.AreEqual(Save(source, Parameters(EncoderValue.CompressionLZW)), Save(source, Parameters(EncoderValue.CompressionLZW, level: 9)));
    }
}
