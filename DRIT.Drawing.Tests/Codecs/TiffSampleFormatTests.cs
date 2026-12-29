using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// Signed, floating-point and 64-bit TIFF samples are shown as 8-bit levels by a fixed rule (offset-binary for signed, 0.0..1.0
/// for floating point, the SMin/SMax range when the page has one). What real files decode to is checked against tifffile in
/// TiffOracleTests and the corpus; these tests pin the rule itself on hand-made values, and the layouts that are refused.
/// </summary>
[TestClass]
public sealed class TiffSampleFormatTests
{
    /// <summary>A little-endian classic TIFF with one grey strip.</summary>
    private static byte[] Build(int width, int bits, int sampleFormat, byte[] samples, int photometric = 1,
        int predictor = 1, int[]? extraFormats = null, int samplesPerPixel = 1)
    {
        var tags = new List<(ushort tag, ushort type, uint count, uint value)>
        {
            (256, 4, 1, (uint)width), (257, 4, 1, 1), (258, 3, 1, (uint)bits), (259, 3, 1, 1), (262, 3, 1, (uint)photometric),
            (273, 4, 1, 0), (277, 3, 1, (uint)samplesPerPixel), (278, 4, 1, 1), (279, 4, 1, (uint)samples.Length),
            (339, 3, 1, (uint)sampleFormat),
        };
        if (predictor != 1)
            tags.Add((317, 3, 1, (uint)predictor));
        tags.Sort((a, b) => a.tag.CompareTo(b.tag));

        int dataOffset = 8 + 2 + 12 * tags.Count + 4;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((byte)'I'); w.Write((byte)'I'); w.Write((ushort)42); w.Write((uint)8);
        w.Write((ushort)tags.Count);
        foreach (var (tag, type, count, value) in tags)
        {
            w.Write(tag); w.Write(type); w.Write(count);
            w.Write(tag == 273 ? (uint)dataOffset : value);
        }
        w.Write((uint)0);
        w.Write(samples);
        return stream.ToArray();
    }

    private static int[] Levels(byte[] file, int width)
    {
        using var bitmap = new Bitmap(new MemoryStream(file));
        var levels = new int[width];
        for (int x = 0; x < width; x++)
        {
            var c = bitmap.GetPixel(x, 0);
            Assert.AreEqual(c.R, c.G);
            Assert.AreEqual(c.R, c.B);
            levels[x] = c.R;
        }
        return levels;
    }

    private static byte[] Floats(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(bytes, i * 4);
        return bytes;
    }

    [TestMethod]
    public void SignedSamples_AreShownOffsetBinary()
    {
        // int8: most negative is black, zero is mid-grey, most positive is white.
        CollectionAssert.AreEqual(new[] { 0, 64, 128, 192, 255 },
            Levels(Build(5, 8, 2, new byte[] { 0x80, 0xC0, 0x00, 0x40, 0x7F }), 5));

        // int16: the sign bit is flipped, then the high byte is shown.
        byte[] int16 = { 0x00, 0x80, 0xFF, 0xFF, 0x00, 0x00, 0xFF, 0x7F };         // -32768, -1, 0, 32767
        CollectionAssert.AreEqual(new[] { 0, 127, 128, 255 }, Levels(Build(4, 16, 2, int16), 4));
    }

    [TestMethod]
    public void FloatSamples_RunFromZeroToOne_Clamped()
    {
        float[] values = { 0f, 0.5f, 1f, 2f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0.001f };
        CollectionAssert.AreEqual(new[] { 0, 128, 255, 255, 0, 0, 255, 0, 0 },
            Levels(Build(values.Length, 32, 3, Floats(values)), values.Length));
    }

    [TestMethod]
    public void HalfFloatSamples_AreDecoded()
    {
        // 1.0, 0.5, +inf, -inf, NaN, smallest subnormal, 0.25 (0x3400)
        ushort[] bits = { 0x3C00, 0x3800, 0x7C00, 0xFC00, 0x7E00, 0x0001, 0x3400 };
        var bytes = new byte[bits.Length * 2];
        for (int i = 0; i < bits.Length; i++)
            BitConverter.GetBytes(bits[i]).CopyTo(bytes, i * 2);
        CollectionAssert.AreEqual(new[] { 255, 128, 255, 0, 0, 0, 64 }, Levels(Build(bits.Length, 16, 3, bytes), bits.Length));
    }

    [TestMethod]
    public void DoubleSamples_AreDecoded()
    {
        double[] values = { 0.0, 0.5, 1.0, 74.0, -3.0, double.NaN };
        var bytes = new byte[values.Length * 8];
        for (int i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(bytes, i * 8);
        CollectionAssert.AreEqual(new[] { 0, 128, 255, 255, 0, 0 }, Levels(Build(values.Length, 64, 3, bytes), values.Length));
    }

    [TestMethod]
    public void UnsignedSixtyFourBitSamples_ShowTheirHighByte()
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(0x8000000000000000UL).CopyTo(bytes, 0);
        BitConverter.GetBytes(0xFFFFFFFFFFFFFFFFUL).CopyTo(bytes, 8);
        CollectionAssert.AreEqual(new[] { 128, 255 }, Levels(Build(2, 64, 1, bytes), 2));
    }

    [TestMethod]
    public void WhiteIsZero_InvertsFloatLevels()
    {
        CollectionAssert.AreEqual(new[] { 255, 127, 0 }, Levels(Build(3, 32, 3, Floats(0f, 0.5f, 1f), photometric: 0), 3));
    }

    [TestMethod]
    public void HorizontalPredictor_AddsWholeThirtyTwoBitWords()
    {
        // int32 differences 0x40000000, +0x40000000, +0x40000000 -> 0x40000000, 0x80000000 (= int.MinValue), 0xC0000000
        var bytes = new byte[12];
        for (int i = 0; i < 3; i++)
            BitConverter.GetBytes(0x40000000u).CopyTo(bytes, i * 4);
        CollectionAssert.AreEqual(new[] { 192, 0, 64 }, Levels(Build(3, 32, 2, bytes, predictor: 2), 3));
    }

    [TestMethod]
    [TestCategory("TiffOracle")]
    public void SampleFormatFixtures_OnlyEverThrowTheDocumentedExceptions()
    {
        TiffFixtures.Require();
        var random = new Random(2024);
        string folder = TiffFixtures.Folder;
        string[] fixtures = Directory.GetFiles(folder, "samples-*.tif");
        Assert.IsTrue(fixtures.Length >= 9, "the sample-format fixtures are missing");
        foreach (string path in fixtures)
        {
            byte[] original = File.ReadAllBytes(path);
            for (int trial = 0; trial < 60; trial++)
            {
                byte[] damaged = (byte[])original.Clone();
                if (trial % 3 == 0)
                    Array.Resize(ref damaged, random.Next(4, damaged.Length));
                else
                    for (int k = 0; k < 1 + random.Next(4); k++)
                        damaged[random.Next(Math.Min(damaged.Length, 400))] = (byte)random.Next(256);
                try
                {
                    using var bitmap = new Bitmap(new MemoryStream(damaged), ImageDecodeLimits.Default);
                }
                catch (InvalidDataException) { }
                catch (NotSupportedException) { }
            }
        }
    }

    // ── Layouts that are refused ─────────────────────────────────────────────

    private static void AssertRefused<T>(byte[] file, string because) where T : Exception
        => Assert.ThrowsException<T>(() => new Bitmap(new MemoryStream(file), ImageDecodeLimits.Default).Dispose(), because);

    [TestMethod]
    public void UnusualDepthsAndFormats_AreNotSupported()
    {
        AssertRefused<NotSupportedException>(Build(1, 24, 2, new byte[3]), "24-bit signed");
        AssertRefused<NotSupportedException>(Build(1, 24, 3, new byte[3]), "24-bit float");
        AssertRefused<NotSupportedException>(Build(1, 8, 3, new byte[1]), "8-bit float");
        AssertRefused<NotSupportedException>(Build(1, 12, 2, new byte[2]), "12-bit signed");
        AssertRefused<NotSupportedException>(Build(1, 8, 4, new byte[1]), "undefined sample format");
        AssertRefused<NotSupportedException>(Build(1, 24, 1, new byte[3], predictor: 2), "horizontal predictor with 24-bit samples");
    }

    [TestMethod]
    public void FloatingPointPredictor_NeedsFloatingPointSamples()
        => AssertRefused<InvalidDataException>(Build(1, 32, 1, new byte[4], predictor: 3), "predictor 3 with unsigned samples");

    [TestMethod]
    public void PaletteWithFloatIndices_IsNotSupported()
        => AssertRefused<NotSupportedException>(Build(1, 32, 3, new byte[4], photometric: 3), "palette with float indices");
}
