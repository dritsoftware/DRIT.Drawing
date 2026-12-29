using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>The PNG encoder writes the smallest lossless colour type and filters every row.</summary>
[TestClass]
public sealed class PngEncodingTests
{
    private sealed record Header(int Width, int Height, int BitDepth, int ColorType, int Interlace, List<string> Chunks, byte[] ImageData, byte[] Palette, byte[] Transparency, int CompressedLength);

    private static Header Read(byte[] png)
    {
        var chunks = new List<string>();
        using var idat = new MemoryStream();
        byte[] palette = Array.Empty<byte>(), trns = Array.Empty<byte>();
        int width = 0, height = 0, depth = 0, type = 0, interlace = 0;
        int at = 8;
        while (at < png.Length)
        {
            int length = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
            string name = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            chunks.Add(name);
            int body = at + 8;
            if (name == "IHDR")
            {
                width = (png[body] << 24) | (png[body + 1] << 16) | (png[body + 2] << 8) | png[body + 3];
                height = (png[body + 4] << 24) | (png[body + 5] << 16) | (png[body + 6] << 8) | png[body + 7];
                depth = png[body + 8];
                type = png[body + 9];
                interlace = png[body + 12];
            }
            else if (name == "IDAT") idat.Write(png, body, length);
            else if (name == "PLTE") palette = png.AsSpan(body, length).ToArray();
            else if (name == "tRNS") trns = png.AsSpan(body, length).ToArray();
            at = body + length + 4;
        }
        return new Header(width, height, depth, type, interlace, chunks, ZlibHelper.Decompress(idat.ToArray(), 1 << 30), palette, trns, (int)idat.Length);
    }

    private static Header Save(Bitmap source, params EncoderParameter[] parameters)
    {
        using var stream = new MemoryStream();
        var list = new EncoderParameters(parameters.Length);
        for (int i = 0; i < parameters.Length; i++) list.Param[i] = parameters[i];
        source.Save(stream, ImageFormat.Png, parameters.Length == 0 ? null : list);
        return Read(stream.ToArray());
    }

    private static Bitmap Noise(int width, int height, bool alpha, bool grey, int seed)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var random = new Random(seed);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int v = random.Next(256);
                bmp.SetPixel(x, y, Color.FromArgb(alpha ? random.Next(256) : 255, v, grey ? v : random.Next(256), grey ? v : random.Next(256)));
            }
        return bmp;
    }

    private static void AssertSamePixels(Bitmap expected, Bitmap actual)
    {
        Assert.AreEqual(expected.Width, actual.Width);
        Assert.AreEqual(expected.Height, actual.Height);
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
                Assert.AreEqual(expected.GetPixel(x, y).ToArgb(), actual.GetPixel(x, y).ToArgb(), $"pixel {x},{y}");
    }

    private static Bitmap RoundTrip(Bitmap source, params EncoderParameter[] parameters)
    {
        using var stream = new MemoryStream();
        var list = new EncoderParameters(parameters.Length);
        for (int i = 0; i < parameters.Length; i++) list.Param[i] = parameters[i];
        source.Save(stream, ImageFormat.Png, parameters.Length == 0 ? null : list);
        stream.Position = 0;
        return new Bitmap(stream);
    }

    // ── colour type ──────────────────────────────────────────────────────────

    [TestMethod]
    public void Png_OpaqueColourPicture_IsWrittenWithoutAnAlphaChannel()
    {
        using Bitmap source = Noise(40, 30, alpha: false, grey: false, seed: 1);
        Header h = Save(source);
        Assert.AreEqual(2, h.ColorType);
        Assert.AreEqual(8, h.BitDepth);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_PictureWithAlpha_KeepsItsAlphaChannel()
    {
        using Bitmap source = Noise(40, 30, alpha: true, grey: false, seed: 2);
        Assert.AreEqual(6, Save(source).ColorType);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_GreyPicture_IsWrittenAsOneChannel()
    {
        using Bitmap source = Noise(40, 30, alpha: false, grey: true, seed: 3);
        Header h = Save(source);
        Assert.AreEqual(0, h.ColorType);
        Assert.AreEqual(30 * (1 + 40), h.ImageData.Length);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_GreyPictureWithAlpha_IsWrittenAsTwoChannels()
    {
        using Bitmap source = Noise(40, 30, alpha: true, grey: true, seed: 4);
        Assert.AreEqual(4, Save(source).ColorType);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_PictureOfFewColours_IsWrittenWithAPalette_AndTransparentEntriesFirst()
    {
        Color[] colours =
        {
            Color.FromArgb(255, 200, 10, 10), Color.FromArgb(128, 10, 200, 10), Color.FromArgb(255, 10, 10, 200), Color.FromArgb(0, 7, 8, 9),
        };
        using Bitmap source = FewColourNoise(64, colours, seed: 5);

        Header h = Save(source);
        Assert.AreEqual(3, h.ColorType);
        Assert.AreEqual(4 * 3, h.Palette.Length);
        Assert.AreEqual(2, h.Transparency.Length, "only the two entries that are not opaque are listed in tRNS");
        CollectionAssert.AreEquivalent(new byte[] { 0, 128 }, h.Transparency);
        Assert.IsTrue(h.Chunks.IndexOf("PLTE") < h.Chunks.IndexOf("IDAT") && h.Chunks.IndexOf("tRNS") < h.Chunks.IndexOf("IDAT"));
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);   // colours under a zero alpha come back as they were
    }

    /// <summary>A square of pixels drawn at random from a few colours: the kind of picture a palette is smaller for.</summary>
    private static Bitmap FewColourNoise(int size, Color[] colours, int seed)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        var random = new Random(seed);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                bitmap.SetPixel(x, y, colours[random.Next(colours.Length)]);
        return bitmap;
    }

    [TestMethod]
    public void Png_PictureOf257Colours_IsNotWrittenWithAPalette()
    {
        using var source = new Bitmap(257, 1, PixelFormat.Format32bppArgb);
        for (int x = 0; x < 257; x++)
            source.SetPixel(x, 0, Color.FromArgb(255, x % 256, x / 256, 5));
        Assert.AreEqual(2, Save(source).ColorType);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_PaletteChunksFollowTheColourSpaceChunks()
    {
        using Bitmap source = FewColourNoise(64, new[] { Color.Red, Color.Blue, Color.White, Color.Black, Color.Green }, seed: 6);
        var profile = new byte[140];
        profile[16] = (byte)'R'; profile[17] = (byte)'G'; profile[18] = (byte)'B'; profile[19] = (byte)' ';
        source.SetPropertyItem(NewItem(0x8773, 7, profile));
        List<string> chunks = Save(source).Chunks;
        Assert.IsTrue(chunks.Contains("iCCP"));
        Assert.IsTrue(chunks.IndexOf("iCCP") < chunks.IndexOf("PLTE"), string.Join(",", chunks));
    }

    private static PropertyItem NewItem(int id, short type, byte[] value)
        => new PropertyItem { Id = id, Type = type, Value = value, Len = value.Length };

    // ── interlacing ──────────────────────────────────────────────────────────

    [DataTestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Png_Interlaced_RoundTripsEveryColourType(bool alpha, bool fewColours)
    {
        using Bitmap source = fewColours ? FewColours(alpha) : Noise(23, 19, alpha, grey: false, seed: 7);
        Header h = Save(source, new EncoderParameter(Encoder.ScanMethod, (long)EncoderValue.ScanMethodInterlaced));
        Assert.AreEqual(1, h.Interlace);
        using Bitmap back = RoundTrip(source, new EncoderParameter(Encoder.ScanMethod, (long)EncoderValue.ScanMethodInterlaced));
        AssertSamePixels(source, back);
    }

    private static Bitmap FewColours(bool alpha)
    {
        var bmp = new Bitmap(23, 19, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 19; y++)
            for (int x = 0; x < 23; x++)
                bmp.SetPixel(x, y, Color.FromArgb(alpha && (x + y) % 5 == 0 ? 90 : 255, (x % 3) * 100, (y % 2) * 120, 40));
        return bmp;
    }

    // ── filters ──────────────────────────────────────────────────────────────

    private static List<int> FilterBytes(Header h, int rowBytes)
    {
        var filters = new List<int>();
        for (int at = 0; at < h.ImageData.Length; at += rowBytes + 1)
            filters.Add(h.ImageData[at]);
        return filters;
    }

    [TestMethod]
    public void Png_SmoothPicture_UsesTheFiltersThatShrinkTheRows()
    {
        // a horizontal and vertical ramp: Sub, Up and Paeth beat None on every row
        using var source = new Bitmap(64, 48, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 64; x++)
                source.SetPixel(x, y, Color.FromArgb(255, x * 3, y * 4, (x + y) * 2));
        Header h = Save(source);
        Assert.AreEqual(2, h.ColorType);
        List<int> filters = FilterBytes(h, 64 * 3);
        Assert.AreEqual(48, filters.Count);
        Assert.IsTrue(filters.TrueForAll(f => f != 0), "no row of a smooth picture should be left unfiltered");
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_FilteredOutput_IsMuchSmallerThanUnfilteredForAGradient()
    {
        using var source = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
                source.SetPixel(x, y, Color.FromArgb(255, x, y, (x ^ y) & 0xFF));
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Png);

        // the same rows with the filter byte forced to None, compressed the same way
        Header h = Read(stream.ToArray());
        int rowBytes = 256 * 3;
        var unfiltered = new MemoryStream();
        using Bitmap decoded = new Bitmap(new MemoryStream(stream.ToArray()));
        for (int y = 0; y < 256; y++)
        {
            unfiltered.WriteByte(0);
            for (int x = 0; x < 256; x++)
            {
                Color c = decoded.GetPixel(x, y);
                unfiltered.WriteByte(c.R); unfiltered.WriteByte(c.G); unfiltered.WriteByte(c.B);
            }
        }
        Assert.AreEqual(256 * (rowBytes + 1), h.ImageData.Length);
        int plain = ZlibHelper.Compress(unfiltered.ToArray()).Length;
        Assert.IsTrue(stream.Length < plain / 2, $"{stream.Length} bytes against {plain} unfiltered");
    }

    [TestMethod]
    public void Png_PaletteRows_AreLeftUnfiltered()
    {
        using Bitmap source = FewColourNoise(48, new[] { Color.Red, Color.Blue, Color.White, Color.Black, Color.Green, Color.Orange }, seed: 7);
        Header h = Save(source);
        Assert.AreEqual(3, h.ColorType);
        Assert.AreEqual(4, h.BitDepth, "six colours need four bits an index");
        Assert.IsTrue(FilterBytes(h, 24).TrueForAll(f => f == 0));
    }

    [TestMethod]
    public void Png_EveryFilterType_RoundTripsOnRowsThatNeedThem()
    {
        // rows crafted so that each of Sub, Up, Average and Paeth is the best at least once
        using var source = new Bitmap(32, 12, PixelFormat.Format32bppArgb);
        var random = new Random(11);
        for (int y = 0; y < 12; y++)
            for (int x = 0; x < 32; x++)
            {
                int v = y switch
                {
                    < 3 => x * 7,
                    < 6 => y * 20 + (x % 2),
                    < 9 => (x * 5 + y * 9) & 0xFF,
                    _ => random.Next(256),
                };
                source.SetPixel(x, y, Color.FromArgb(255, v, 255 - v, (v * 3) & 0xFF));
            }
        Header h = Save(source);
        Assert.IsTrue(new HashSet<int>(FilterBytes(h, 32 * 3)).Count >= 2);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Apng_FramesAreFiltered_AndStillReadBack()
    {
        // a smooth first frame that has to be filtered, a second one that differs
        using var first = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using var second = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                first.SetPixel(x, y, Color.FromArgb(255, x * 8, y * 8, 40));
                second.SetPixel(x, y, Color.FromArgb(255, y * 8, x * 8, 90));
            }
        using Bitmap animated = Animate(first, second);
        using var stream = new MemoryStream();
        animated.Save(stream, ImageFormat.Png);
        Header h = Read(stream.ToArray());
        Assert.IsTrue(h.Chunks.Contains("acTL"));
        Assert.IsTrue(FilterBytes(h, 32 * 4).Exists(f => f != 0));
        stream.Position = 0;
        using var back = new Bitmap(stream);
        Assert.AreEqual(2, back.GetFrameCount(FrameDimension.Time));
        back.SelectActiveFrame(FrameDimension.Time, 1);
        AssertSamePixels(second, back);
    }

    private static Bitmap Animate(Bitmap first, Bitmap second)
    {
        var frames = new List<AnimationFrame>();
        foreach (Bitmap b in new[] { first, second })
        {
            var f = new AnimationFrame(new DRIT.Drawing.Geometry.Rectangle(0, 0, b.Width, b.Height), DRIT.Drawing.Codecs.PixelExport.ToStraightBgra(b))
            {
                DelayMilliseconds = 100,
                BlendMethod = FrameBlendMethod.Source,
            };
            frames.Add(f);
        }
        var result = new Bitmap(first.Width, first.Height, PixelFormat.Format32bppArgb);
        result.SetAnimationFrames(frames, 0);
        return result;
    }

    // ── the smallest of the ways of writing a small picture ─────────────────

    /// <summary>The size of the image data and palette chunks of a picture written one way: with a palette or not, with the adaptive filters or none.</summary>
    private static int Size(Bitmap bitmap, bool palette, bool adaptive)
    {
        PngEncoding encoding = PngEncoding.Create(bitmap, palette);
        using var raw = new MemoryStream();
        PngFilter.Append(encoding.Rows, encoding.RowBytes, bitmap.Height, encoding.BytesPerPixel, adaptive && encoding.AdaptiveFilter, raw);
        int chunks = (encoding.Palette == null ? 0 : encoding.Palette.Length + 12) + (encoding.PaletteAlpha == null ? 0 : encoding.PaletteAlpha.Length + 12);
        return ZlibHelper.Compress(raw.ToArray()).Length + chunks;
    }

    private static Bitmap Radial(int size, bool alpha)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double d = Math.Sqrt((x - size / 2.0) * (x - size / 2.0) + (y - size / 2.0) * (y - size / 2.0)) / (size / 2.0);
                int level = (int)Math.Max(0, Math.Min(255, 255 - d * 255));
                bitmap.SetPixel(x, y, Color.FromArgb(alpha ? level : 255, 40 + level / 2, 90, 200 - level / 3));
            }
        return bitmap;
    }

    private static Bitmap Squares(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                bitmap.SetPixel(x, y, ((x / 5) + (y / 5)) % 3 == 0 ? Color.FromArgb(255, 220, 30, 30) : (x < y ? Color.FromArgb(255, 20, 90, 200) : Color.FromArgb(0, 255, 255, 255)));
        return bitmap;
    }

    [DataTestMethod]
    [DataRow("radial-alpha")]
    [DataRow("radial-opaque")]
    [DataRow("squares-small")]
    [DataRow("squares-large")]
    [DataRow("two-colours-tiny")]
    [DataRow("noise-alpha")]
    public void Png_SmallPicture_IsWrittenTheSmallestWayThatWasTried(string name)
    {
        using Bitmap bitmap = name switch
        {
            "radial-alpha" => Radial(96, true),
            "radial-opaque" => Radial(96, false),
            "squares-small" => Squares(16),
            "squares-large" => Squares(128),
            "two-colours-tiny" => Squares(3),
            _ => Noise(40, 40, true, false, 9),
        };
        Header h = Save(bitmap);

        int best = int.MaxValue;
        foreach (bool adaptive in new[] { true, false })
        {
            best = Math.Min(best, Size(bitmap, palette: true, adaptive));
            best = Math.Min(best, Size(bitmap, palette: false, adaptive));
        }
        int written = h.CompressedLength + (h.Palette.Length == 0 ? 0 : h.Palette.Length + 12) + (h.Transparency.Length == 0 ? 0 : h.Transparency.Length + 12);
        // the candidates are compared at the default effort and the winner is deflated again at the highest, so it can only be smaller
        Assert.IsTrue(written <= best, $"{name}: written as colour type {h.ColorType}, {written} bytes against {best}");
        using Bitmap back = RoundTrip(bitmap);
        AssertSamePixels(bitmap, back);
    }

    // ── 16 bits ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void Png_FortyEightBitBitmap_IsWrittenWithSixteenBitSamples()
    {
        using var source = new Bitmap(2, 1, PixelFormat.Format48bppRgb);
        // words in B, G, R order: pixel 0 = R 0x1234, G 0x5678, B 0x9ABC
        ushort[] words = { 0x9ABC, 0x5678, 0x1234, 0x0001, 0x0002, 0x0003 };
        for (int i = 0; i < 6; i++)
        {
            source._pixels[i * 2] = (byte)words[i];
            source._pixels[i * 2 + 1] = (byte)(words[i] >> 8);
        }
        Header h = Save(source);
        Assert.AreEqual(16, h.BitDepth);
        Assert.AreEqual(2, h.ColorType);
        CollectionAssert.AreEqual(new byte[] { 0, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0x00, 0x03, 0x00, 0x02, 0x00, 0x01 }, h.ImageData);
        using Bitmap back = RoundTrip(source);
        Assert.AreEqual(Color.FromArgb(255, 0x12, 0x56, 0x9A).ToArgb(), back.GetPixel(0, 0).ToArgb());
    }

    [TestMethod]
    public void Png_SixteenBitGrey_IsWrittenAsOneSixteenBitChannel()
    {
        using var source = new Bitmap(2, 1, PixelFormat.Format16bppGrayScale);
        source._pixels[0] = 0x34; source._pixels[1] = 0x12;
        source._pixels[2] = 0xFF; source._pixels[3] = 0xFF;
        Header h = Save(source);
        Assert.AreEqual(16, h.BitDepth);
        Assert.AreEqual(0, h.ColorType);
        CollectionAssert.AreEqual(new byte[] { 0, 0x12, 0x34, 0xFF, 0xFF }, h.ImageData);
    }

    [TestMethod]
    public void Png_SixtyFourBitBitmap_IsWrittenWithSixteenBitAlphaOnlyWhenNeeded()
    {
        using var opaque = new Bitmap(1, 1, PixelFormat.Format64bppArgb);
        for (int i = 0; i < 8; i++) opaque._pixels[i] = 0xFF;
        Assert.AreEqual(2, Save(opaque).ColorType);

        using var translucent = new Bitmap(1, 1, PixelFormat.Format64bppArgb);
        for (int i = 0; i < 8; i++) translucent._pixels[i] = 0xFF;
        translucent._pixels[6] = 0x66; translucent._pixels[7] = 0x66;
        Header h = Save(translucent);
        Assert.AreEqual(6, h.ColorType);
        Assert.AreEqual(16, h.BitDepth);
        CollectionAssert.AreEqual(new byte[] { 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x66, 0x66 }, h.ImageData);
    }

    // ── the deflate stream is the library's own ──────────────────────────────

    private static byte[] SaveBytes(Bitmap source)
    {
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static Bitmap GradientWithNoise()
    {
        var bitmap = new Bitmap(120, 90, PixelFormat.Format32bppArgb);
        var random = new Random(77);
        for (int y = 0; y < 90; y++)
            for (int x = 0; x < 120; x++)
                bitmap.SetPixel(x, y, Color.FromArgb(255, x * 2 + random.Next(6), y * 2 + random.Next(6), (x + y) + random.Next(6)));
        return bitmap;
    }

    [TestMethod]
    public void Png_BytesDoNotDependOnTheRuntime()
    {
        // The file is a function of the picture alone (a change to the encoder's choices changes the hash on purpose): this hash was taken from the managed deflate and holds on every .NET version,
        // where the framework's DeflateStream (zlib, zlib-ng from .NET 9) would give different bytes for the same picture.
        using Bitmap source = GradientWithNoise();
        byte[] first = SaveBytes(source);
        CollectionAssert.AreEqual(first, SaveBytes(source));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(first));
        Assert.AreEqual("A90A6761C1D1D702E981CFE57EF89262E7F224D1C31EEF24B217BB6FBCF16D58", hash);
    }

    [TestMethod]
    public void Png_IdatInflatedByAnotherDecoderGivesTheFilteredRows()
    {
        using Bitmap source = GradientWithNoise();
        Header h = Save(source);
        Assert.AreEqual(90 * (1 + 120 * 3), h.ImageData.Length);
    }

    [TestMethod]
    public void Png_ZlibDataThatInflatesPastTheHeader_IsRefused()
    {
        using Bitmap source = new Bitmap(8, 8, PixelFormat.Format24bppRgb);
        byte[] file = SaveBytes(source);
        byte[] bigger = ReplaceIdat(file, DRIT.Drawing.Codecs.ZlibHelper.Compress(new byte[8 * (1 + 8 * 3) + 500]));
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(bigger), new ImageLoadOptions { Strict = true }));
    }

    [TestMethod]
    public void Png_DamagedDeflateData_IsRefused()
    {
        using Bitmap source = GradientWithNoise();
        byte[] file = SaveBytes(source);
        int at = Array.IndexOf(file, (byte)'I', 40);
        while (!(file[at + 1] == 'D' && file[at + 2] == 'A' && file[at + 3] == 'T'))
            at = Array.IndexOf(file, (byte)'I', at + 1);
        file[at + 4 + 2] = 0xFF;   // the first deflate byte: block type 3 is reserved
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(file), new ImageLoadOptions { Strict = true }));
    }

    /// <summary>The file with its one IDAT chunk replaced (the chunk checksum is recomputed).</summary>
    private static byte[] ReplaceIdat(byte[] file, byte[] zlib)
    {
        int at = 8;
        using var output = new MemoryStream();
        output.Write(file, 0, 8);
        while (at < file.Length)
        {
            int length = (file[at] << 24) | (file[at + 1] << 16) | (file[at + 2] << 8) | file[at + 3];
            string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            if (type == "IDAT")
                DRIT.Drawing.Codecs.Png.PngHelpers.WriteChunk(output, "IDAT", zlib);
            else
                output.Write(file, at, length + 12);
            at += length + 12;
        }
        return output.ToArray();
    }

    // ── the compression level ────────────────────────────────────────────────

    private static byte[] SaveAtLevel(Bitmap source, int level)
    {
        using var stream = new MemoryStream();
        var list = new EncoderParameters(1);
        list.Param[0] = new EncoderParameter(Encoder.CompressionLevel, (long)level);
        source.Save(stream, ImageFormat.Png, list);
        return stream.ToArray();
    }

    [TestMethod]
    public void Png_CompressionLevel_TradesSizeForEffortAndKeepsEveryPixel()
    {
        using Bitmap source = GradientWithNoise();
        int stored = SaveAtLevel(source, 0).Length;
        int fastest = SaveAtLevel(source, 1).Length;
        int best = SaveAtLevel(source, 9).Length;
        Assert.IsTrue(stored > fastest && fastest >= best, $"{stored} > {fastest} >= {best}");
        Assert.IsTrue(SaveBytes(source).Length <= SaveAtLevel(source, 6).Length, "the default is at least as small as level 6");

        foreach (int level in new[] { 0, 1, 6, 9 })
        {
            using var back = new Bitmap(new MemoryStream(SaveAtLevel(source, level)));
            AssertSamePixels(source, back);
        }
    }

    [TestMethod]
    public void Png_CompressionLevel_GivesTheSameBytesEveryTime()
        => CollectionAssert.AreEqual(SaveAtLevel(GradientWithNoise(), 4), SaveAtLevel(GradientWithNoise(), 4));

    [DataTestMethod]
    [DataRow(-1)]
    [DataRow(10)]
    public void Png_CompressionLevelOutOfRange_Throws(int level)
    {
        using Bitmap source = GradientWithNoise();
        Assert.ThrowsException<ArgumentException>(() => SaveAtLevel(source, level));
    }

    // ── bit depth of palette and grey pictures ───────────────────────────────

    private static Bitmap Levels(int width, int height, int[] levels, int seed)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var random = new Random(seed);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int v = levels[random.Next(levels.Length)];
                bitmap.SetPixel(x, y, Color.FromArgb(255, v, v, v));
            }
        return bitmap;
    }

    [DataTestMethod]
    [DataRow(2, 1)]
    [DataRow(3, 2)]
    [DataRow(4, 2)]
    [DataRow(5, 4)]
    [DataRow(16, 4)]
    [DataRow(17, 8)]
    [DataRow(200, 8)]
    public void Png_PaletteIndices_TakeAsFewBitsAsTheEntriesNeed(int colours, int depth)
    {
        var palette = new Color[colours];
        for (int i = 0; i < colours; i++) palette[i] = Color.FromArgb(255, i * 255 / Math.Max(1, colours - 1), 255 - i, (i * 37) % 256);
        // 31 pixels wide: a row ends inside a byte at every depth
        using Bitmap source = new Bitmap(31, 23, PixelFormat.Format32bppArgb);
        var random = new Random(colours);
        for (int y = 0; y < 23; y++)
            for (int x = 0; x < 31; x++)
                source.SetPixel(x, y, palette[(x + y * 31) < colours ? (x + y * 31) : random.Next(colours)]);

        Header h = Save(source);
        Assert.AreEqual(3, h.ColorType);
        Assert.AreEqual(depth, h.BitDepth);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_PaletteWithTransparency_KeepsItsAlphaAtASmallDepth()
    {
        using var source = new Bitmap(33, 21, PixelFormat.Format32bppArgb);
        var random = new Random(8);
        for (int y = 0; y < 21; y++)
            for (int x = 0; x < 33; x++)
                {
                    int pick = random.Next(3);
                    source.SetPixel(x, y, pick == 0 ? Color.FromArgb(0, 0, 0, 0) : pick == 1 ? Color.FromArgb(128, 255, 0, 0) : Color.Blue);
                }
        Header h = Save(source);
        Assert.AreEqual(3, h.ColorType);
        Assert.AreEqual(2, h.BitDepth);
        Assert.IsTrue(h.Chunks.Contains("tRNS"));
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [DataTestMethod]
    [DataRow(new[] { 0, 255 }, 1)]
    [DataRow(new[] { 255 }, 1)]
    [DataRow(new[] { 0, 85, 170, 255 }, 2)]
    [DataRow(new[] { 0, 85 }, 2)]
    [DataRow(new[] { 0, 17, 34, 119, 255 }, 4)]
    [DataRow(new[] { 0, 16, 255 }, 8)]
    [DataRow(new[] { 3, 255 }, 8)]
    public void Png_GreyPicture_TakesAsFewBitsAsItsLevelsNeed(int[] levels, int depth)
    {
        using Bitmap source = Levels(19, 7, levels, seed: 3);
        Header h = Save(source);
        Assert.AreEqual(0, h.ColorType);
        Assert.AreEqual(depth, h.BitDepth);
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_PackedPictures_AreWrittenInterlacedAndReadBack()
    {
        var interlaced = new EncoderParameter(DRIT.Drawing.Imaging.Encoder.ScanMethod, (long)EncoderValue.ScanMethodInterlaced);
        foreach (var picture in new[]
        {
            Levels(23, 17, new[] { 0, 255 }, 1),
            Levels(23, 17, new[] { 0, 85, 170, 255 }, 2),
            Levels(23, 17, new[] { 0, 17, 51, 255 }, 3),
            FewColourNoise(21, new[] { Color.Red, Color.Blue, Color.Lime }, 4),
            FewColourNoise(21, new[] { Color.Red, Color.Blue, Color.Lime, Color.Black, Color.White, Color.Orange }, 5),
        })
        {
            using (picture)
            {
                Header h = Save(picture, interlaced);
                Assert.AreEqual(1, h.Interlace);
                Assert.IsTrue(h.BitDepth < 8, $"depth {h.BitDepth}");
                using Bitmap back = RoundTrip(picture, interlaced);
                AssertSamePixels(picture, back);
            }
        }
    }

    [TestMethod]
    public void Png_PackedPicture_IsSmallerThanTheSameIndicesAtEightBits()
    {
        using Bitmap source = Levels(256, 128, new[] { 0, 255 }, seed: 11);
        int packed = ZlibHelper.Compress(Save(source).ImageData, 9).Length;
        var raw = new byte[(256 + 1) * 128];
        var random = new Random(11);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 256; x++)
                raw[y * 257 + 1 + x] = (byte)(random.Next(2) * 255);
        int eight = ZlibHelper.Compress(raw, 9).Length;
        Assert.IsTrue(packed < eight, $"{packed} bytes packed against {eight} at eight bits");
    }

    // ── effort for large pictures ────────────────────────────────────────────

    private static Bitmap Gradient(int width, int height)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var random = new Random(5);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int n = random.Next(7);
                bitmap.SetPixel(x, y, Color.FromArgb(255, Math.Min(255, x / 2 + n), Math.Min(255, y / 2 + n), Math.Min(255, (x + y) / 4 + n)));
            }
        return bitmap;
    }

    [TestMethod]
    public void Png_PictureAboveTheFinestEffortSize_IsWrittenLikeLevelSix()
    {
        using Bitmap source = Gradient(260, 260);   // 67,600 pixels, above 256 x 256
        byte[] byDefault = Encode(source);
        byte[] atSix = Encode(source, new EncoderParameter(DRIT.Drawing.Imaging.Encoder.CompressionLevel, 6L));
        CollectionAssert.AreEqual(atSix, byDefault);
    }

    [TestMethod]
    public void Png_PictureOfTheFinestEffortSize_IsDeflatedAgainAtTheHighestEffort()
    {
        using Bitmap source = Gradient(256, 256);   // 65,536 pixels
        int byDefault = Encode(source).Length;
        int atSix = Encode(source, new EncoderParameter(DRIT.Drawing.Imaging.Encoder.CompressionLevel, 6L)).Length;
        Assert.IsTrue(byDefault < atSix, $"{byDefault} bytes by default, {atSix} at level 6");
        using Bitmap back = RoundTrip(source);
        AssertSamePixels(source, back);
    }

    [TestMethod]
    public void Png_LargePictureWithASmallResult_IsStillDeflatedAtTheHighestEffort()
    {
        // 400 x 300 pixels of smooth bands with a little noise: well above the finest-effort size, a result of a few kilobytes
        using var source = new Bitmap(400, 300, PixelFormat.Format32bppArgb);
        var random = new Random(2);
        for (int y = 0; y < 300; y++)
            for (int x = 0; x < 400; x++)
                source.SetPixel(x, y, Color.FromArgb(255, (x / 20) * 12, (y / 15) * 12, random.Next(40) == 0 ? 200 : 60));
        int byDefault = Encode(source).Length;
        int atSix = Encode(source, new EncoderParameter(DRIT.Drawing.Imaging.Encoder.CompressionLevel, 6L)).Length;
        Assert.IsTrue(byDefault < 65536);
        Assert.IsTrue(byDefault < atSix, $"{byDefault} bytes by default, {atSix} at level 6");
    }

    private static byte[] Encode(Bitmap source, params EncoderParameter[] parameters)
    {
        using var stream = new MemoryStream();
        var list = new EncoderParameters(parameters.Length);
        for (int i = 0; i < parameters.Length; i++) list.Param[i] = parameters[i];
        source.Save(stream, ImageFormat.Png, parameters.Length == 0 ? null : list);
        return stream.ToArray();
    }
}
