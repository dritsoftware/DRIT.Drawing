using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs.Tiff;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

[TestClass]
public class TiffEncoderTests
{
    // ── Builders ─────────────────────────────────────────────────────────────

    private static EncoderParameters Parameters(EncoderValue? compression = null, int? colorDepth = null, EncoderValue? flag = null)
    {
        var list = new List<EncoderParameter>();
        if (compression != null) list.Add(new EncoderParameter(Encoder.Compression, (long)compression.Value));
        if (colorDepth != null) list.Add(new EncoderParameter(Encoder.ColorDepth, colorDepth.Value));
        if (flag != null) list.Add(new EncoderParameter(Encoder.SaveFlag, (long)flag.Value));
        return new EncoderParameters { Param = list.ToArray() };
    }

    private static byte[] Save(Bitmap bitmap, EncoderParameters? parameters)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Tiff, parameters);
        return stream.ToArray();
    }

    /// <summary>Smooth colours with a few flat areas, so every compression has something to find.</summary>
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

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    private static uint ReadTag(byte[] file, int tag, int directory = 0)
    {
        int ifd = BitConverter.ToInt32(file, 4);
        for (int d = 0; d < directory; d++)
        {
            int n = BitConverter.ToUInt16(file, ifd);
            ifd = BitConverter.ToInt32(file, ifd + 2 + 12 * n);
        }

        int count = BitConverter.ToUInt16(file, ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(file, entry) == tag)
            {
                ushort type = BitConverter.ToUInt16(file, entry + 2);
                return type == 3 ? BitConverter.ToUInt16(file, entry + 8) : BitConverter.ToUInt32(file, entry + 8);
            }
        }

        return uint.MaxValue; // not present
    }

    private static void AssertSame(Bitmap expected, Bitmap actual, string context)
        => CodecTestBuilders.AssertSamePixels(expected, actual, context);

    // ── Compressions ─────────────────────────────────────────────────────────

    public static IEnumerable<object[]> Compressions()
    {
        yield return new object[] { EncoderValue.CompressionNone, 1u };
        yield return new object[] { EncoderValue.CompressionLZW, 5u };
        yield return new object[] { EncoderValue.CompressionDeflate, 8u };
        yield return new object[] { EncoderValue.CompressionPackBits, 32773u };
        yield return new object[] { EncoderValue.CompressionRle, 32773u };
    }

    [TestMethod]
    [DynamicData(nameof(Compressions), DynamicDataSourceType.Method)]
    public void RgbRoundTripsLosslesslyWithEveryCompression(EncoderValue compression, uint tag)
    {
        using Bitmap source = Colourful(61, 47);
        byte[] file = Save(source, Parameters(compression));
        Assert.AreEqual(tag, ReadTag(file, 259));
        Assert.AreEqual(2u, ReadTag(file, 262));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, compression.ToString());
    }

    [TestMethod]
    [DynamicData(nameof(Compressions), DynamicDataSourceType.Method)]
    public void RgbaRoundTripsLosslesslyWithEveryCompression(EncoderValue compression, uint tag)
    {
        using Bitmap source = Colourful(33, 29, alpha: true);
        byte[] file = Save(source, Parameters(compression));
        Assert.AreEqual(tag, ReadTag(file, 259));
        Assert.AreEqual(2u, ReadTag(file, 338));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, compression.ToString());
    }

    [TestMethod]
    public void CompressionActuallyShrinksCompressibleImages()
    {
        using Bitmap source = Colourful(128, 96);
        int none = Save(source, Parameters(EncoderValue.CompressionNone)).Length;
        foreach (EncoderValue compression in new[] { EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate })
        {
            int size = Save(source, Parameters(compression)).Length;
            Assert.IsTrue(size < none * 0.8, $"{compression}: {size} bytes against {none} uncompressed");
        }

        // PackBits only finds runs of one byte value, so it needs an image with them.
        using Bitmap grey = Greys(128, 96);
        int greyNone = Save(grey, Parameters(EncoderValue.CompressionNone, 8)).Length;
        int greyPacked = Save(grey, Parameters(EncoderValue.CompressionPackBits, 8)).Length;
        Assert.IsTrue(greyPacked < greyNone * 0.8, $"PackBits: {greyPacked} bytes against {greyNone} uncompressed");
    }

    [TestMethod]
    public void CompressedPagesAreWrittenInStripsAndUncompressedOnesAsOne()
    {
        using Bitmap source = Colourful(200, 100);
        Assert.AreEqual(100u, ReadTag(Save(source, null), 278));
        byte[] lzw = Save(source, Parameters(EncoderValue.CompressionLZW));
        uint rows = ReadTag(lzw, 278);
        Assert.IsTrue(rows >= 1 && rows < 100, "rows per strip " + rows);
        // StripOffsets and StripByteCounts are arrays once there is more than one strip.
        int strips = (int)((100 + rows - 1) / rows);
        Assert.IsTrue(strips > 1);
        int ifd = BitConverter.ToInt32(lzw, 4), n = BitConverter.ToUInt16(lzw, ifd);
        for (int i = 0; i < n; i++)
        {
            int entry = ifd + 2 + 12 * i;
            if (BitConverter.ToUInt16(lzw, entry) is 273 or 279)
                Assert.AreEqual((uint)strips, BitConverter.ToUInt32(lzw, entry + 4));
        }
    }

    [TestMethod]
    public void PredictorIsWrittenOnlyWhereItIsApplied()
    {
        using Bitmap source = Colourful(40, 30);
        Assert.AreEqual(2u, ReadTag(Save(source, Parameters(EncoderValue.CompressionLZW)), 317));
        Assert.AreEqual(2u, ReadTag(Save(source, Parameters(EncoderValue.CompressionDeflate)), 317));
        Assert.AreEqual(uint.MaxValue, ReadTag(Save(source, Parameters(EncoderValue.CompressionPackBits)), 317));
        Assert.AreEqual(uint.MaxValue, ReadTag(Save(source, null), 317));
        Assert.AreEqual(uint.MaxValue, ReadTag(Save(source, Parameters(EncoderValue.CompressionLZW, 1)), 317));
    }

    // ── Colour depths ────────────────────────────────────────────────────────

    [TestMethod]
    [DynamicData(nameof(Compressions), DynamicDataSourceType.Method)]
    public void GreyImagesAreWrittenAsOneEightBitSample(EncoderValue compression, uint tag)
    {
        using Bitmap source = Greys(50, 21);
        byte[] file = Save(source, Parameters(compression, 8));
        Assert.AreEqual(1u, ReadTag(file, 262)); // BlackIsZero
        Assert.AreEqual(1u, ReadTag(file, 277));
        Assert.AreEqual(8u, ReadTag(file, 258));
        Assert.AreEqual(tag, ReadTag(file, 259));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, "grey " + compression);
        if (compression == EncoderValue.CompressionNone)
            Assert.IsTrue(file.Length < 50 * 21 * 3 / 2, "grey data is a third of RGB");
    }

    [TestMethod]
    [DynamicData(nameof(Compressions), DynamicDataSourceType.Method)]
    public void ImagesWithFewColoursAreWrittenAsPaletteImages(EncoderValue compression, uint tag)
    {
        using Bitmap source = FewColours(45, 19, 37);
        byte[] file = Save(source, Parameters(compression, 8));
        Assert.AreEqual(3u, ReadTag(file, 262)); // palette
        Assert.AreEqual(1u, ReadTag(file, 277));
        Assert.AreEqual(tag, ReadTag(file, 259));
        Assert.AreNotEqual(uint.MaxValue, ReadTag(file, 320));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, "palette " + compression);
    }

    [TestMethod]
    public void ExactlyTwoHundredFiftySixColoursFitAPalette()
    {
        using Bitmap source = FewColours(64, 16, 256);
        using Bitmap decoded = Decode(Save(source, Parameters(EncoderValue.CompressionLZW, 8)));
        AssertSame(source, decoded, "256 colours");
    }

    [TestMethod]
    public void MoreThanTwoHundredFiftySixColoursAreRefusedForDepth8()
    {
        using Bitmap source = Colourful(40, 40);
        var exception = Assert.ThrowsException<ArgumentException>(() => Save(source, Parameters(colorDepth: 8)));
        StringAssert.Contains(exception.Message, "256");
    }

    [TestMethod]
    [DynamicData(nameof(Compressions), DynamicDataSourceType.Method)]
    public void BilevelImagesPackEightPixelsToAByte(EncoderValue compression, uint tag)
    {
        // 13 pixels wide: the row padding is exercised.
        using var source = new Bitmap(13, 9, PixelFormat.Format24bppRgb);
        for (int y = 0; y < 9; y++)
        for (int x = 0; x < 13; x++)
        {
            Color c = ((x * 3 + y * 5) % 7) < 3 ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
            source.SetPixel(x, y, c);
        }

        byte[] file = Save(source, Parameters(compression, 1));
        Assert.AreEqual(1u, ReadTag(file, 258));
        Assert.AreEqual(1u, ReadTag(file, 262));
        Assert.AreEqual(tag, ReadTag(file, 259));
        using Bitmap decoded = Decode(file);
        AssertSame(source, decoded, "bilevel " + compression);
        if (compression == EncoderValue.CompressionNone)
            Assert.AreEqual(2u * 9, ReadTag(file, 279));
    }

    [TestMethod]
    public void BilevelThresholdsTheLuminance()
    {
        using var source = new Bitmap(4, 1, PixelFormat.Format24bppRgb);
        source.SetPixel(0, 0, Color.FromArgb(255, 127, 127, 127));
        source.SetPixel(1, 0, Color.FromArgb(255, 128, 128, 128));
        source.SetPixel(2, 0, Color.FromArgb(255, 255, 0, 0));   // luma 77: black
        source.SetPixel(3, 0, Color.FromArgb(255, 0, 255, 0));   // luma 150: white
        using Bitmap decoded = Decode(Save(source, Parameters(colorDepth: 1)));
        int[] expected = { 0, 255, 0, 255 };
        for (int x = 0; x < 4; x++)
        {
            Color c = decoded.GetPixel(x, 0);
            Assert.AreEqual(expected[x], c.R, "pixel " + x);
        }
    }

    [TestMethod]
    public void ColorDepth24And32SelectTheChannels()
    {
        using Bitmap rgba = Colourful(20, 10, alpha: true);
        byte[] opaque = Save(rgba, Parameters(colorDepth: 24));
        Assert.AreEqual(3u, ReadTag(opaque, 277));
        Assert.AreEqual(uint.MaxValue, ReadTag(opaque, 338));

        using Bitmap rgb = Colourful(20, 10);
        byte[] withAlpha = Save(rgb, Parameters(colorDepth: 32));
        Assert.AreEqual(4u, ReadTag(withAlpha, 277));
        using Bitmap decoded = Decode(withAlpha);
        AssertSame(rgb, decoded, "alpha added");
    }

    [TestMethod]
    public void ColorDepth8DiscardsAlpha()
    {
        using var source = new Bitmap(2, 1, PixelFormat.Format32bppArgb);
        source.SetPixel(0, 0, Color.FromArgb(10, 100, 100, 100));
        source.SetPixel(1, 0, Color.FromArgb(200, 30, 30, 30));
        using Bitmap decoded = Decode(Save(source, Parameters(colorDepth: 8)));
        Assert.AreEqual(Color.FromArgb(255, 100, 100, 100).ToArgb(), decoded.GetPixel(0, 0).ToArgb());
        Assert.AreEqual(Color.FromArgb(255, 30, 30, 30).ToArgb(), decoded.GetPixel(1, 0).ToArgb());
    }

    // ── Parameter errors ─────────────────────────────────────────────────────

    [TestMethod]
    public void UnsupportedParameterValuesAreReportedNotIgnored()
    {
        using Bitmap source = Colourful(8, 8);
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(EncoderValue.ScanMethodInterlaced)));
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(colorDepth: 16)));
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(colorDepth: 48)));
        Assert.ThrowsException<NotSupportedException>(() => Save(source, Parameters(colorDepth: 4)));
    }

    // ── LZW, PackBits and Deflate on their own ───────────────────────────────

    private static byte[] Noise(int length, int seed, int alphabet = 256)
    {
        var random = new Random(seed);
        var data = new byte[length];
        for (int i = 0; i < length; i++) data[i] = (byte)random.Next(alphabet);
        return data;
    }

    [TestMethod]
    public void LzwRoundTripsDataThatFillsAndResetsTheCodeTable()
    {
        var cases = new List<byte[]>
        {
            Array.Empty<byte>(),
            new byte[] { 7 },
            new byte[] { 1, 2 },
            new byte[5000],                       // one long run
            Noise(100, 1),
            Noise(70000, 2),                      // incompressible: table fills every ~3800 codes
            Noise(70000, 3, alphabet: 3),         // very compressible: code lengths grow slowly
            Noise(200000, 4, alphabet: 20),
        };
        for (int length = 250; length < 270; length++)
            cases.Add(Noise(length, length));     // around the first code length change (code 510)
        for (int length = 3700; length < 3900; length += 7)
            cases.Add(Noise(length, length));     // around the first table reset

        foreach (byte[] data in cases)
        {
            byte[] packed = TiffCompression.Lzw(data, 0, data.Length);
            byte[] unpacked = TiffDecompression.Lzw(packed, data.Length, out int produced);
            Assert.AreEqual(data.Length, produced, "length " + data.Length);
            CollectionAssert.AreEqual(data, unpacked, "length " + data.Length);
        }
    }

    [TestMethod]
    public void LzwWritesAClearCodeFirstAndEndOfInformationLast()
    {
        byte[] packed = TiffCompression.Lzw(new byte[] { 0x41 }, 0, 1);
        // 256 (clear), 65, 257 (EOI), each in 9 bits, most significant bit first.
        CollectionAssert.AreEqual(new byte[] { 0x80, 0x10, 0x60, 0x20 }, packed);
    }

    [TestMethod]
    public void PackBitsRoundTripsAndNeverCrossesARow()
    {
        foreach (int rowBytes in new[] { 1, 5, 130, 300 })
        {
            var data = new List<byte>();
            var random = new Random(rowBytes);
            for (int row = 0; row < 9; row++)
            {
                int x = 0;
                while (x < rowBytes)
                {
                    int run = Math.Min(rowBytes - x, random.Next(1, 200));
                    byte value = (byte)random.Next(4);
                    bool noise = random.Next(2) == 0;
                    for (int i = 0; i < run; i++) data.Add(noise ? (byte)random.Next(256) : value);
                    x += run;
                }
            }

            byte[] source = data.ToArray();
            byte[] packed = TiffCompression.PackBits(source, 0, source.Length, rowBytes);
            byte[] unpacked = TiffDecompression.PackBits(packed, source.Length, out int produced);
            Assert.AreEqual(source.Length, produced);
            CollectionAssert.AreEqual(source, unpacked, "row " + rowBytes);

            // Row by row, each row's packed bytes decode to exactly that row.
            for (int row = 0; row < 9; row++)
            {
                byte[] one = TiffCompression.PackBits(source, row * rowBytes, rowBytes, rowBytes);
                byte[] back = TiffDecompression.PackBits(one, rowBytes, out int n);
                Assert.AreEqual(rowBytes, n);
                for (int i = 0; i < rowBytes; i++) Assert.AreEqual(source[row * rowBytes + i], back[i]);
            }
        }
    }

    [TestMethod]
    public void DeflateWritesAValidZlibStream()
    {
        byte[] data = Noise(30000, 9, alphabet: 6);
        byte[] packed = TiffCompression.Deflate(data, 0, data.Length);
        Assert.AreEqual(0x78, packed[0]);
        Assert.AreEqual(0, ((packed[0] << 8) | packed[1]) % 31);
        byte[] unpacked = TiffDecompression.Deflate(packed, data.Length, out int produced);
        Assert.AreEqual(data.Length, produced);
        CollectionAssert.AreEqual(data, unpacked);
    }

    // ── Multi-page ───────────────────────────────────────────────────────────

    private sealed class NonSeekableStream : MemoryStream
    {
        public override bool CanSeek => false;
    }

    private static List<Bitmap> Pages() => new()
    {
        Colourful(31, 17),
        Colourful(12, 25, alpha: true),
        Greys(9, 9),
        FewColours(20, 11, 12),
    };

    [TestMethod]
    public void MultiFramePagesAreWrittenAndReadBackInOrder()
    {
        List<Bitmap> pages = Pages();
        var depths = new int?[] { null, null, 8, 8 };
        var compressions = new[] { EncoderValue.CompressionNone, EncoderValue.CompressionLZW, EncoderValue.CompressionPackBits, EncoderValue.CompressionDeflate };

        using var stream = new MemoryStream();
        pages[0].Save(stream, ImageFormat.Tiff, Parameters(compressions[0], depths[0], EncoderValue.MultiFrame));
        for (int i = 1; i < pages.Count; i++)
        {
            pages[0].SaveAdd(pages[i], Parameters(compressions[i], depths[i], i == pages.Count - 1 ? EncoderValue.LastFrame : EncoderValue.FrameDimensionPage));

            // The stream is a valid file after every call.
            using Bitmap so = Decode(stream.ToArray());
            Assert.AreEqual(i + (i == pages.Count - 1 ? 1 : 1), so.GetFrameCount(FrameDimension.Page));
        }

        using Bitmap file = Decode(stream.ToArray());
        Assert.AreEqual(4, file.GetFrameCount(FrameDimension.Page));
        for (int i = 0; i < pages.Count; i++)
        {
            file.SelectActiveFrame(FrameDimension.Page, i);
            AssertSame(pages[i], file, "page " + i);
            Assert.AreEqual((uint)compressions[i] switch { 6 => 1u, 2 => 5u, 101 => 32773u, _ => 8u }, ReadTag(stream.ToArray(), 259, i));
        }
    }

    [TestMethod]
    public void MultiFrameSaveToAPath_StaysOpenForSaveAddAndIsClosedByTheLastFrame()
    {
        string path = Path.Combine(Path.GetTempPath(), "multiframe-" + Guid.NewGuid().ToString("N") + ".tif");
        List<Bitmap> pages = Pages();
        try
        {
            ImageCodecInfo codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Tiff.Guid);
            pages[0].Save(path, codec, Parameters(flag: EncoderValue.MultiFrame));
            for (int i = 1; i < pages.Count; i++)
                pages[0].SaveAdd(pages[i], Parameters(flag: i == pages.Count - 1 ? EncoderValue.LastFrame : EncoderValue.FrameDimensionPage));

            // the last frame closed the file: it can be rewritten (deleted) at once, and it holds every page
            using (Bitmap file = new Bitmap(path))
            {
                Assert.AreEqual(pages.Count, file.GetFrameCount(FrameDimension.Page));
                file.SelectActiveFrame(FrameDimension.Page, pages.Count - 1);
                AssertSame(pages[pages.Count - 1], file, "last page");
            }

            File.Delete(path);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void MultiFrameSaveToAPath_DisposingTheBitmapReleasesTheFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "multiframe-" + Guid.NewGuid().ToString("N") + ".tif");
        try
        {
            ImageCodecInfo codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Tiff.Guid);
            using (Bitmap first = Greys(8, 8))
                first.Save(path, codec, Parameters(flag: EncoderValue.MultiFrame));

            File.Delete(path);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void MultiFrameDirectoriesAreChainedOnWordBoundaries()
    {
        // Odd-sized pixel data (3 x 3 x 3 = 27 bytes) makes the second directory need a padding byte.
        using Bitmap first = Colourful(3, 3), second = Colourful(5, 5);
        using var stream = new MemoryStream();
        first.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        first.SaveAdd(second, Parameters(flag: EncoderValue.LastFrame));
        byte[] file = stream.ToArray();
        int ifd1 = BitConverter.ToInt32(file, 4);
        int n1 = BitConverter.ToUInt16(file, ifd1);
        int ifd2 = BitConverter.ToInt32(file, ifd1 + 2 + 12 * n1);
        Assert.IsTrue(ifd2 > ifd1 && ifd2 % 2 == 0, "second directory at " + ifd2);
        int n2 = BitConverter.ToUInt16(file, ifd2);
        Assert.AreEqual(0, BitConverter.ToInt32(file, ifd2 + 2 + 12 * n2), "chain ends");
        Assert.AreEqual(2, Decode(file).GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void SaveAddWithoutParametersImageAddsTheSameImageAgain()
    {
        using Bitmap page = Colourful(10, 10);
        using var stream = new MemoryStream();
        page.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        page.SaveAdd(Parameters(flag: EncoderValue.FrameDimensionPage));
        page.SaveAdd(Parameters(flag: EncoderValue.Flush));
        using Bitmap file = Decode(stream.ToArray());
        Assert.AreEqual(2, file.GetFrameCount(FrameDimension.Page));
        file.SelectActiveFrame(FrameDimension.Page, 1);
        AssertSame(page, file, "second page");
    }

    [TestMethod]
    public void AClosedOrNeverStartedMultiFrameSaveRefusesMorePages()
    {
        using Bitmap page = Colourful(6, 6), other = Colourful(6, 6);
        Assert.ThrowsException<InvalidOperationException>(() => page.SaveAdd(other, Parameters(flag: EncoderValue.FrameDimensionPage)));

        using var stream = new MemoryStream();
        page.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        Assert.ThrowsException<ArgumentException>(() => page.SaveAdd(other, Parameters(flag: EncoderValue.MultiFrame)));
        Assert.ThrowsException<ArgumentException>(() => page.SaveAdd(other, Parameters()));
        page.SaveAdd(Parameters(flag: EncoderValue.LastFrame));
        Assert.ThrowsException<InvalidOperationException>(() => page.SaveAdd(other, Parameters(flag: EncoderValue.FrameDimensionPage)));
        Assert.AreEqual(1, Decode(stream.ToArray()).GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void AnOrdinarySaveAfterAMultiFrameSaveEndsTheSession()
    {
        using Bitmap page = Colourful(6, 6);
        using var multi = new MemoryStream();
        page.Save(multi, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        using var plain = new MemoryStream();
        page.Save(plain, ImageFormat.Tiff);
        Assert.ThrowsException<InvalidOperationException>(() => page.SaveAdd(page, Parameters(flag: EncoderValue.FrameDimensionPage)));
    }

    [TestMethod]
    public void MultiFrameNeedsASeekableStream()
    {
        using Bitmap page = Colourful(6, 6);
        using var stream = new NonSeekableStream();
        Assert.ThrowsException<NotSupportedException>(() => page.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame)));
        Assert.AreEqual(0, stream.Length, "nothing was written");

        // A single page still goes to a stream that cannot seek.
        page.Save(stream, ImageFormat.Tiff);
        Assert.IsTrue(stream.Length > 8);
    }

    [TestMethod]
    public void APageThatCannotBeWrittenLeavesTheStreamUntouched()
    {
        using Bitmap many = Colourful(40, 40);
        using var stream = new MemoryStream();
        Assert.ThrowsException<ArgumentException>(() => many.Save(stream, ImageFormat.Tiff, Parameters(colorDepth: 8, flag: EncoderValue.MultiFrame)));
        Assert.AreEqual(0, stream.Length);

        // The same for a later page: the file written so far stays a valid file.
        using Bitmap first = Colourful(8, 8);
        first.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        long length = stream.Length;
        Assert.ThrowsException<ArgumentException>(() => first.SaveAdd(many, Parameters(colorDepth: 8, flag: EncoderValue.FrameDimensionPage)));
        Assert.AreEqual(length, stream.Length);
        first.SaveAdd(Colourful(5, 5), Parameters(flag: EncoderValue.LastFrame));
        Assert.AreEqual(2, Decode(stream.ToArray()).GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void SavingInAnotherFormatEndsAMultiFrameSave()
    {
        using Bitmap page = Colourful(6, 6);
        using var multi = new MemoryStream();
        page.Save(multi, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        using var png = new MemoryStream();
        page.Save(png, ImageFormat.Png);
        Assert.ThrowsException<InvalidOperationException>(() => page.SaveAdd(page, Parameters(flag: EncoderValue.FrameDimensionPage)));
        Assert.ThrowsException<InvalidOperationException>(() => page.SaveAdd(Parameters(flag: EncoderValue.LastFrame)));
    }

    [TestMethod]
    public void SaveAddNeedsParameters()
    {
        using Bitmap page = Colourful(6, 6);
        using var stream = new MemoryStream();
        page.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        Assert.ThrowsException<ArgumentNullException>(() => page.SaveAdd(null!));
        Assert.ThrowsException<ArgumentNullException>(() => page.SaveAdd(page, null!));
    }

    [TestMethod]
    public void OnlyBitmapsCanBeAddedAsFrames()
    {
        using Bitmap page = Colourful(6, 6);
        using var stream = new MemoryStream();
        page.Save(stream, ImageFormat.Tiff, Parameters(flag: EncoderValue.MultiFrame));
        Assert.ThrowsException<ArgumentNullException>(() => page.SaveAdd(null!, Parameters(flag: EncoderValue.FrameDimensionPage)));
    }

    [TestMethod]
    public void AFileCanStartAnywhereInAStream()
    {
        // Offsets are relative to where the file begins.
        using Bitmap first = Colourful(7, 5), second = Colourful(4, 9);
        using var stream = new MemoryStream();
        stream.Write(new byte[] { 1, 2, 3, 4, 5 }, 0, 5);
        first.Save(stream, ImageFormat.Tiff, Parameters(EncoderValue.CompressionLZW, flag: EncoderValue.MultiFrame));
        first.SaveAdd(second, Parameters(EncoderValue.CompressionLZW, flag: EncoderValue.LastFrame));
        byte[] all = stream.ToArray();
        byte[] file = new byte[all.Length - 5];
        Array.Copy(all, 5, file, 0, file.Length);
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(2, decoded.GetFrameCount(FrameDimension.Page));
        decoded.SelectActiveFrame(FrameDimension.Page, 1);
        AssertSame(second, decoded, "second page");
    }

    // ── External oracle ──────────────────────────────────────────────────────

    /// <summary>
    /// Writes the encoder's output for a range of settings, with the pixels DRIT.Drawing reads back from each file, to the
    /// directory in DRIT_TIFF_ENCODER_EXPORT; internal/Tests/VerifyTiffEncoderOutput.py then checks that Pillow (libtiff)
    /// and tifffile read the same pixels. Does nothing when the variable is not set.
    /// </summary>
    [TestMethod]
    [TestCategory("TiffOracle")]
    public void ExportEncoderOutputForTheExternalOracle()
    {
        string? directory = Environment.GetEnvironmentVariable("DRIT_TIFF_ENCODER_EXPORT");
        if (string.IsNullOrEmpty(directory))
            return;
        Directory.CreateDirectory(directory);

        var noise = new Bitmap(97, 83, PixelFormat.Format24bppRgb);
        var random = new Random(11);
        for (int y = 0; y < 83; y++)
        for (int x = 0; x < 97; x++)
            noise.SetPixel(x, y, Color.FromArgb(255, random.Next(256), random.Next(256), random.Next(256)));

        var samples = new List<(string Name, Bitmap[] Pages, EncoderParameters[] Parameters)>();
        var compressions = new[] { EncoderValue.CompressionNone, EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate, EncoderValue.CompressionPackBits };
        foreach (EncoderValue compression in compressions)
        {
            string tag = compression.ToString().Replace("Compression", "").ToLowerInvariant();
            samples.Add(("rgb-" + tag, new[] { Colourful(61, 47) }, new[] { Parameters(compression) }));
            samples.Add(("rgba-" + tag, new[] { Colourful(33, 29, alpha: true) }, new[] { Parameters(compression) }));
            samples.Add(("grey-" + tag, new[] { Greys(50, 21) }, new[] { Parameters(compression, 8) }));
            samples.Add(("palette-" + tag, new[] { FewColours(45, 19, 37) }, new[] { Parameters(compression, 8) }));
            samples.Add(("bilevel-" + tag, new[] { FewColours(45, 19, 2) }, new[] { Parameters(compression, 1) }));
            samples.Add(("noise-" + tag, new[] { noise }, new[] { Parameters(compression) }));
        }

        samples.Add(("pages", Pages().ToArray(), new[]
        {
            Parameters(EncoderValue.CompressionNone), Parameters(EncoderValue.CompressionLZW),
            Parameters(EncoderValue.CompressionPackBits, 8), Parameters(EncoderValue.CompressionDeflate, 8),
        }));

        foreach (var (name, pages, parameters) in samples)
        {
            using var stream = new MemoryStream();
            if (pages.Length == 1)
            {
                pages[0].Save(stream, ImageFormat.Tiff, parameters[0]);
            }
            else
            {
                pages[0].Save(stream, ImageFormat.Tiff, WithFlag(parameters[0], EncoderValue.MultiFrame));
                for (int i = 1; i < pages.Length; i++)
                    pages[0].SaveAdd(pages[i], WithFlag(parameters[i], i == pages.Length - 1 ? EncoderValue.LastFrame : EncoderValue.FrameDimensionPage));
            }

            byte[] file = stream.ToArray();
            File.WriteAllBytes(Path.Combine(directory, name + ".tif"), file);
            using Bitmap decoded = Decode(file);
            int count = decoded.GetFrameCount(FrameDimension.Page);
            Assert.AreEqual(pages.Length, count, name);
            for (int page = 0; page < count; page++)
            {
                decoded.SelectActiveFrame(FrameDimension.Page, page);
                var rgba = new byte[decoded.Width * decoded.Height * 4];
                for (int y = 0; y < decoded.Height; y++)
                for (int x = 0; x < decoded.Width; x++)
                {
                    Color c = decoded.GetPixel(x, y);
                    int at = (y * decoded.Width + x) * 4;
                    rgba[at] = c.R; rgba[at + 1] = c.G; rgba[at + 2] = c.B; rgba[at + 3] = c.A;
                }

                File.WriteAllBytes(Path.Combine(directory, $"{name}.p{page}.{decoded.Width}x{decoded.Height}.rgba"), rgba);
            }
        }
    }

    private static EncoderParameters WithFlag(EncoderParameters parameters, EncoderValue flag)
    {
        var list = new List<EncoderParameter>(parameters.Param) { new EncoderParameter(Encoder.SaveFlag, (long)flag) };
        return new EncoderParameters { Param = list.ToArray() };
    }

    // ── Robustness ───────────────────────────────────────────────────────────

    [TestMethod]
    public void DamagedEncoderOutputNeverHangsOrCrashesTheDecoder()
    {
        using Bitmap source = Colourful(40, 30);
        var random = new Random(5);
        foreach (EncoderValue compression in new[] { EncoderValue.CompressionLZW, EncoderValue.CompressionDeflate, EncoderValue.CompressionPackBits })
        {
            byte[] file = Save(source, Parameters(compression));
            for (int round = 0; round < 60; round++)
            {
                byte[] damaged = (byte[])file.Clone();
                for (int k = 0; k < 4; k++) damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
                try { using Bitmap _ = Decode(damaged); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
            }
        }
    }
}
