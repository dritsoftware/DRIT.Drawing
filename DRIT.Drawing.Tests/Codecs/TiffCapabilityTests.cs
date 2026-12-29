using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// The TIFF decoder refuses what it cannot interpret with a precise exception instead of decoding garbage, and malformed
/// offsets never index out of range. (What it decodes is checked against libtiff and tifffile in TiffOracleTests.)
/// </summary>
[TestClass]
public sealed class TiffCapabilityTests
{
    // ── A little-endian TIFF with a known layout, patched per test ───────────

    private static byte[] BuildTiff(int width, int height, int spp, byte[] pixels, int strips = 1, ushort extraSamples = 2)
    {
        var tags = new List<(ushort tag, ushort type, uint count, uint value)>();
        int n = spp == 4 ? 15 : 14;
        int ifdSize = 2 + 12 * n + 4;
        int bpsOff = 8 + ifdSize;
        int next = bpsOff + spp * 2;
        int stripOffsetsOff = 0, stripCountsOff = 0;
        if (strips > 1)
        {
            stripOffsetsOff = next; next += strips * 4;
            stripCountsOff = next; next += strips * 4;
        }
        int xResOff = next; next += 8;
        int yResOff = next; next += 8;
        int pixelOff = next;

        int rowsPerStrip = (height + strips - 1) / strips;
        tags.Add((256, 4, 1, (uint)width));
        tags.Add((257, 4, 1, (uint)height));
        tags.Add((258, 3, (uint)spp, (uint)bpsOff));
        tags.Add((259, 3, 1, 1));
        tags.Add((262, 3, 1, 2));
        tags.Add((273, 4, (uint)strips, strips > 1 ? (uint)stripOffsetsOff : (uint)pixelOff));
        tags.Add((277, 3, 1, (uint)spp));
        tags.Add((278, 4, 1, (uint)rowsPerStrip));
        tags.Add((279, 4, (uint)strips, strips > 1 ? (uint)stripCountsOff : (uint)pixels.Length));
        tags.Add((282, 5, 1, (uint)xResOff));
        tags.Add((283, 5, 1, (uint)yResOff));
        tags.Add((284, 3, 1, 1));
        tags.Add((296, 3, 1, 2));
        if (spp == 4) tags.Add((338, 3, 1, extraSamples));
        tags.Add((339, 3, 1, 1));

        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((byte)'I'); w.Write((byte)'I'); w.Write((ushort)42); w.Write((uint)8);
        w.Write((ushort)tags.Count);
        foreach (var (tag, type, count, value) in tags)
        {
            w.Write(tag); w.Write(type); w.Write(count); w.Write(value);
        }
        w.Write((uint)0);
        for (int i = 0; i < spp; i++) w.Write((ushort)8);
        if (strips > 1)
        {
            int bytesPerRow = width * spp;
            for (int s = 0; s < strips; s++) w.Write((uint)(pixelOff + s * rowsPerStrip * bytesPerRow));
            for (int s = 0; s < strips; s++)
            {
                int rows = Math.Min(rowsPerStrip, height - s * rowsPerStrip);
                w.Write((uint)(rows * bytesPerRow));
            }
        }
        w.Write((uint)72); w.Write((uint)1);
        w.Write((uint)72); w.Write((uint)1);
        w.Write(pixels);
        return stream.ToArray();
    }

    private static byte[] Gradient(int width, int height, int spp)
    {
        var pixels = new byte[width * height * spp];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 7 + 3);
        return pixels;
    }

    /// <summary>Rewrites an existing IFD entry in place.</summary>
    private static void SetEntry(byte[] tiff, ushort tag, ushort type, uint count, uint value)
    {
        int entries = tiff[8] | (tiff[9] << 8);
        for (int i = 0; i < entries; i++)
        {
            int e = 10 + i * 12;
            if ((ushort)(tiff[e] | (tiff[e + 1] << 8)) != tag)
                continue;
            BitConverter.GetBytes(type).CopyTo(tiff, e + 2);
            BitConverter.GetBytes(count).CopyTo(tiff, e + 4);
            BitConverter.GetBytes(value).CopyTo(tiff, e + 8);
            return;
        }
        throw new AssertFailedException($"Tag {tag} not found.");
    }

    private static void RenameEntry(byte[] tiff, ushort tag, ushort newTag)
    {
        int entries = tiff[8] | (tiff[9] << 8);
        for (int i = 0; i < entries; i++)
        {
            int e = 10 + i * 12;
            if ((ushort)(tiff[e] | (tiff[e + 1] << 8)) != tag)
                continue;
            BitConverter.GetBytes(newTag).CopyTo(tiff, e);
            return;
        }
        throw new AssertFailedException($"Tag {tag} not found.");
    }

    private static void AssertThrows<TException>(byte[] tiff, string context) where TException : Exception
    {
        Exception? failure = null;
        try { using Bitmap _ = Decode(tiff); }
        catch (Exception ex) { failure = ex; }
        Assert.IsNotNull(failure, context + ": expected an exception");
        Assert.IsInstanceOfType(failure, typeof(TException), $"{context}: {failure}");
    }

    // ── Baseline ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void Tiff_UncompressedRgb_Decodes()
    {
        byte[] pixels = Gradient(5, 4, 3);
        using Bitmap decoded = Decode(BuildTiff(5, 4, 3, pixels));
        Assert.AreEqual(5, decoded.Width);
        Color c = decoded.GetPixel(2, 1);
        int o = (1 * 5 + 2) * 3;
        Assert.AreEqual(pixels[o], c.R);
        Assert.AreEqual(pixels[o + 1], c.G);
        Assert.AreEqual(pixels[o + 2], c.B);
        Assert.AreEqual(255, c.A);
    }

    [TestMethod]
    public void Tiff_MultipleStrips_DecodeLikeASingleStrip()
    {
        byte[] pixels = Gradient(6, 9, 3);
        using Bitmap single = Decode(BuildTiff(6, 9, 3, pixels, strips: 1));
        using Bitmap multi = Decode(BuildTiff(6, 9, 3, pixels, strips: 4));
        AssertSamePixels(single, multi);
    }

    [TestMethod]
    public void Tiff_EncoderOutput_RoundTripsAndKeepsResolution()
    {
        using Bitmap source = Pattern(7, 5);
        source._dpiX = 300;
        source._dpiY = 200;
        using Bitmap decoded = Decode(Encode(source, ImageFormat.Tiff));
        AssertSamePixels(source, decoded);
        Assert.AreEqual(300f, decoded.HorizontalResolution);
        Assert.AreEqual(200f, decoded.VerticalResolution);
    }

    // ── Layouts the decoder cannot interpret are refused ─────────────────────

    [TestMethod]
    public void Tiff_UnsupportedLayouts_ThrowNotSupported()
    {
        byte[] pixels = Gradient(4, 4, 3);
        byte[] baseline = BuildTiff(4, 4, 3, pixels);

        byte[] unknownCompression = (byte[])baseline.Clone(); SetEntry(unknownCompression, 259, 3, 1, 99);
        AssertThrows<NotSupportedException>(unknownCompression, "compression 99");

        // Old-style JPEG is read (see TiffYCbCrTests) when the table tags are there; without them it is refused.
        byte[] oldJpeg = (byte[])baseline.Clone(); SetEntry(oldJpeg, 259, 3, 1, 6);
        AssertThrows<NotSupportedException>(oldJpeg, "old-style JPEG without table tags");

        byte[] floats = (byte[])baseline.Clone(); SetEntry(floats, 339, 3, 1, 3);
        AssertThrows<NotSupportedException>(floats, "floating-point samples");

        byte[] lab = (byte[])baseline.Clone(); SetEntry(lab, 262, 3, 1, 8);
        AssertThrows<NotSupportedException>(lab, "CIE L*a*b* photometric");

        // YCbCr in the byte compressions is read (see TiffYCbCrTests); with a predictor it is refused.
        byte[] ycbcr = (byte[])baseline.Clone(); SetEntry(ycbcr, 262, 3, 1, 6); RenameEntry(ycbcr, 296, 317); SetEntry(ycbcr, 317, 3, 1, 2);
        AssertThrows<NotSupportedException>(ycbcr, "YCbCr with a predictor");

        byte[] floatPredictor = (byte[])baseline.Clone(); RenameEntry(floatPredictor, 296, 317); SetEntry(floatPredictor, 317, 3, 1, 3);
        AssertThrows<InvalidDataException>(floatPredictor, "floating-point predictor on unsigned samples");

        // 20-bit samples: BitsPerSample = {20,20,20} (the array lives right after the IFD). 1-16, 24, 32 and 64 bits decode.
        byte[] deep = (byte[])baseline.Clone();
        int bpsOff = 8 + 2 + 12 * 14 + 4;
        for (int i = 0; i < 3; i++) BitConverter.GetBytes((ushort)20).CopyTo(deep, bpsOff + i * 2);
        AssertThrows<NotSupportedException>(deep, "20-bit samples");

        byte[] mixed = (byte[])baseline.Clone();
        BitConverter.GetBytes((ushort)16).CopyTo(mixed, bpsOff + 2);
        AssertThrows<NotSupportedException>(mixed, "samples of different sizes");
    }

    [TestMethod]
    public void Tiff_LayoutsThatContradictTheData_ThrowInvalidData()
    {
        byte[] pixels = Gradient(4, 4, 3);
        byte[] baseline = BuildTiff(4, 4, 3, pixels);

        byte[] notLzw = (byte[])baseline.Clone(); SetEntry(notLzw, 259, 3, 1, 5);
        AssertThrows<InvalidDataException>(notLzw, "raw pixels declared as LZW");

        byte[] cmyk = (byte[])baseline.Clone(); SetEntry(cmyk, 262, 3, 1, 5);
        AssertThrows<InvalidDataException>(cmyk, "CMYK with three samples");

        byte[] oneSample = (byte[])baseline.Clone(); SetEntry(oneSample, 277, 3, 1, 1);
        AssertThrows<InvalidDataException>(oneSample, "RGB with one sample per pixel");

        byte[] tiled = (byte[])baseline.Clone(); RenameEntry(tiled, 278, 324);
        AssertThrows<InvalidDataException>(tiled, "tile offsets without a tile size");

        byte[] palette = (byte[])baseline.Clone(); SetEntry(palette, 262, 3, 1, 3);
        AssertThrows<InvalidDataException>(palette, "palette without a ColorMap");

        byte[] ccitt = (byte[])baseline.Clone(); SetEntry(ccitt, 259, 3, 1, 4);
        AssertThrows<InvalidDataException>(ccitt, "Group 4 on 8-bit RGB");
    }

    [TestMethod]
    public void Tiff_GreyWithExtraSamples_ReadsTheFirstSample()
    {
        // BlackIsZero with three samples per pixel: one grey sample and two extra samples that are not alpha.
        byte[] pixels = Gradient(4, 4, 3);
        byte[] grey = BuildTiff(4, 4, 3, pixels);
        SetEntry(grey, 262, 3, 1, 1);
        using Bitmap decoded = Decode(grey);
        Color c = decoded.GetPixel(1, 2);
        int o = (2 * 4 + 1) * 3;
        Assert.AreEqual(pixels[o], c.R);
        Assert.AreEqual(pixels[o], c.G);
        Assert.AreEqual(255, c.A);
    }

    // ── Malformed files fail as InvalidDataException ─────────────────────────

    [TestMethod]
    public void Tiff_MalformedFiles_ThrowInvalidData()
    {
        byte[] pixels = Gradient(4, 4, 3);
        byte[] baseline = BuildTiff(4, 4, 3, pixels);

        byte[] noOffsets = (byte[])baseline.Clone(); RenameEntry(noOffsets, 273, 60000);
        AssertThrows<InvalidDataException>(noOffsets, "StripOffsets missing");

        byte[] noWidth = (byte[])baseline.Clone(); RenameEntry(noWidth, 256, 60000);
        AssertThrows<InvalidDataException>(noWidth, "ImageWidth missing");

        byte[] noPhotometric = (byte[])baseline.Clone(); RenameEntry(noPhotometric, 262, 60000);
        AssertThrows<InvalidDataException>(noPhotometric, "Photometric missing");

        byte[] outsideStrip = (byte[])baseline.Clone(); SetEntry(outsideStrip, 273, 4, 1, 1_000_000);
        AssertThrows<InvalidDataException>(outsideStrip, "strip beyond the file");

        // a strip that holds less than the image needs: the rows that are there are read and the rest is black, with a warning
        byte[] shortStrip = (byte[])baseline.Clone(); SetEntry(shortStrip, 279, 4, 1, 10);
        using (Bitmap partial = Decode(shortStrip))
            Assert.IsTrue(partial.DecodeWarnings.Count > 0, "strip shorter than the image");

        byte[] hugeStripCount = (byte[])baseline.Clone(); SetEntry(hugeStripCount, 273, 4, 0x7FFFFFFF, 100);
        AssertThrows<InvalidDataException>(hugeStripCount, "billions of strips");

        byte[] bpsOutside = (byte[])baseline.Clone(); SetEntry(bpsOutside, 258, 3, 3, 0xFFFFFFF0);
        AssertThrows<InvalidDataException>(bpsOutside, "BitsPerSample offset beyond the file");

        byte[] hugeDimensions = (byte[])baseline.Clone(); SetEntry(hugeDimensions, 256, 4, 1, 0x7FFFFFFF);
        AssertThrows<InvalidDataException>(hugeDimensions, "enormous width");

        byte[] ifdOutside = (byte[])baseline.Clone(); BitConverter.GetBytes(0xFFFFFF00u).CopyTo(ifdOutside, 4);
        AssertThrows<InvalidDataException>(ifdOutside, "IFD offset beyond the file");

        for (int length = 8; length < baseline.Length; length += 9)
        {
            byte[] truncated = new byte[length];
            Buffer.BlockCopy(baseline, 0, truncated, 0, length);
            // a strict load refuses every cut
            Exception? failure = null;
            try { using Bitmap _ = Decode(truncated, strict: true); }
            catch (Exception ex) { failure = ex; }
            Assert.IsNotNull(failure, $"truncated to {length}");
            Assert.IsInstanceOfType(failure, typeof(InvalidDataException), $"truncated to {length}: {failure}");

            // by default a cut that leaves the directory and some of the pixels gives a picture that says it is incomplete
            try
            {
                using Bitmap partial = Decode(truncated);
                Assert.IsTrue(partial.DecodeWarnings.Count > 0, $"truncated to {length}");
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    // ── Alpha semantics ──────────────────────────────────────────────────────

    [TestMethod]
    public void Tiff_ExtraSamples_SelectsHowTheFourthChannelIsRead()
    {
        byte[] pixels = { 100, 50, 25, 128 };

        using (Bitmap straight = Decode(BuildTiff(1, 1, 4, pixels, extraSamples: 2)))
        {
            Color c = straight.GetPixel(0, 0);
            Assert.AreEqual(128, c.A);
            Assert.AreEqual(100, c.R);
            Assert.AreEqual(50, c.G);
            Assert.AreEqual(25, c.B);
        }

        using (Bitmap premultiplied = Decode(BuildTiff(1, 1, 4, pixels, extraSamples: 1)))
        {
            Color c = premultiplied.GetPixel(0, 0);
            Assert.AreEqual(128, c.A);
            Assert.IsTrue(Math.Abs(c.R - 199) <= 1 && Math.Abs(c.G - 100) <= 1 && Math.Abs(c.B - 50) <= 1,
                $"associated alpha is divided out: {c.R},{c.G},{c.B}");
        }

        using (Bitmap unspecified = Decode(BuildTiff(1, 1, 4, pixels, extraSamples: 0)))
        {
            Assert.AreEqual(255, unspecified.GetPixel(0, 0).A, "an unspecified extra sample is not alpha");
        }
    }

    [TestMethod]
    public void Tiff_EncoderDeclaresUnassociatedAlpha()
    {
        using var source = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        source.SetPixel(0, 0, Color.FromArgb(128, 255, 0, 0));
        byte[] tiff = Encode(source, ImageFormat.Tiff);

        int entries = tiff[8] | (tiff[9] << 8);
        int extraSamples = -1;
        for (int i = 0; i < entries; i++)
        {
            int e = 10 + i * 12;
            if ((tiff[e] | (tiff[e + 1] << 8)) == 338)
                extraSamples = tiff[e + 8] | (tiff[e + 9] << 8);
        }
        Assert.AreEqual(2, extraSamples, "straight alpha must be declared as ExtraSamples = 2");

        using Bitmap decoded = Decode(tiff);
        Assert.AreEqual(Color.FromArgb(128, 255, 0, 0).ToArgb(), decoded.GetPixel(0, 0).ToArgb());
    }
}
