using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// BigTIFF (header version 43: 8-byte offsets, counts and entries of 20 bytes). What the decoder reads from files written by
/// tifffile is checked against independent decoders in TiffOracleTests; these tests cover the layout details the oracle files
/// do not reach (inline 8-byte values, the LONG8 type, both byte orders) and malformed headers and directories.
/// </summary>
[TestClass]
public sealed class BigTiffTests
{
    private static string Fixture(string name)
    {
        TiffFixtures.Require();
        return TiffFixtures.File_(name);
    }

    // ── A hand-built BigTIFF ─────────────────────────────────────────────────

    private const ushort Short = 3, Long = 4, Long8 = 16;

    /// <summary>The 8-byte value field of an entry: the value left-justified in the file's byte order.</summary>
    private static byte[] Field(bool little, ushort type, ulong value)
    {
        int size = type == 3 ? 2 : type == 4 ? 4 : 8;
        var field = new byte[8];
        for (int i = 0; i < size; i++)
            field[i] = (byte)(value >> (8 * (little ? i : size - 1 - i)));
        return field;
    }

    private static void Put(MemoryStream s, bool little, ulong value, int size)
    {
        for (int i = 0; i < size; i++)
            s.WriteByte((byte)(value >> (8 * (little ? i : size - 1 - i))));
    }

    /// <summary>A 3×2 uncompressed 8-bit grey BigTIFF; strip offset, byte count and rows per strip are LONG8 (inline).</summary>
    private static byte[] BuildGrey(bool little, byte[] pixels, ushort stripType = Long8, ulong nextDirectory = 0)
    {
        var entries = new List<(ushort tag, ushort type, ulong count, ulong value)>
        {
            (256, Long, 1, 3), (257, Long, 1, 2), (258, Short, 1, 8), (259, Short, 1, 1), (262, Short, 1, 1),
            (273, stripType, 1, 0 /* patched below */), (277, Short, 1, 1), (278, stripType, 1, 2),
            (279, stripType, 1, (ulong)pixels.Length),
        };
        ulong pixelOffset = 16 + 8 + 20UL * (ulong)entries.Count + 8;
        entries[5] = (273, stripType, 1, pixelOffset);

        var s = new MemoryStream();
        s.WriteByte(little ? (byte)'I' : (byte)'M'); s.WriteByte(little ? (byte)'I' : (byte)'M');
        Put(s, little, 43, 2); Put(s, little, 8, 2); Put(s, little, 0, 2); Put(s, little, 16, 8);
        Put(s, little, (ulong)entries.Count, 8);
        foreach (var (tag, type, count, value) in entries)
        {
            Put(s, little, tag, 2); Put(s, little, type, 2); Put(s, little, count, 8);
            s.Write(Field(little, type, value), 0, 8);
        }
        Put(s, little, nextDirectory, 8);
        s.Write(pixels, 0, pixels.Length);
        return s.ToArray();
    }

    private static readonly byte[] GreyPixels = { 0, 64, 128, 192, 224, 255 };

    private static Bitmap Decode(byte[] file) => new Bitmap(new MemoryStream(file), ImageDecodeLimits.Default);

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BigTiff_Long8StripTags_AreReadInBothByteOrders(bool little)
    {
        using Bitmap bitmap = Decode(BuildGrey(little, GreyPixels));
        Assert.AreEqual(3, bitmap.Width);
        Assert.AreEqual(2, bitmap.Height);
        for (int i = 0; i < GreyPixels.Length; i++)
        {
            var c = bitmap.GetPixel(i % 3, i / 3);
            Assert.AreEqual(GreyPixels[i], c.R, $"pixel {i}");
            Assert.AreEqual(GreyPixels[i], c.B, $"pixel {i}");
            Assert.AreEqual(255, c.A);
        }
    }

    [TestMethod]
    public void BigTiff_LongTypedStripTags_AreReadToo()
    {
        // BigTIFF files written by some tools use LONG, not LONG8, for offsets (the corpus has such a file).
        using Bitmap bitmap = Decode(BuildGrey(true, GreyPixels, stripType: Long));
        Assert.AreEqual(GreyPixels[5], bitmap.GetPixel(2, 1).R);
    }

    [TestMethod]
    [TestCategory("TiffOracle")]
    public void BigTiff_InlineRational_GivesTheResolution()
    {
        using var bitmap = new Bitmap(Fixture("bigtiff-rgb-lzw.tif"));
        Assert.AreEqual(300f, bitmap.HorizontalResolution);
        Assert.AreEqual(200f, bitmap.VerticalResolution);
        Assert.AreEqual(ImageFormat.Tiff, bitmap.RawFormat);
    }

    [TestMethod]
    public void BigTiff_ReadAsAClassicTiff_IsRejectedCleanly()
    {
        // The same bytes with the classic version number: the 16-byte header and 20-byte entries make no sense as a classic file.
        byte[] file = BuildGrey(true, GreyPixels);
        file[2] = 42;
        AssertRejected(file, "a BigTIFF layout under a classic version number");
    }

    // ── Malformed BigTIFF ────────────────────────────────────────────────────

    private static void AssertRejected(byte[] file, string because)
    {
        try
        {
            using Bitmap _ = Decode(file);
        }
        catch (InvalidDataException)
        {
            return;
        }
        catch (NotSupportedException)
        {
            return;
        }
        Assert.Fail("Decoded: " + because);
    }

    [TestMethod]
    public void BigTiff_OffsetSizeOtherThanEight_IsRejected()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        file[4] = 4;
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
    }

    [TestMethod]
    public void BigTiff_NonZeroConstant_IsRejected()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        file[6] = 1;
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
    }

    [TestMethod]
    public void BigTiff_TruncatedHeader_IsRejected()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        for (int length = 0; length < 16; length++)
        {
            byte[] cut = new byte[length];
            Array.Copy(file, cut, length);
            if (length >= 4)
                AssertRejected(cut, $"header cut to {length} bytes");
        }
    }

    [TestMethod]
    public void BigTiff_FirstDirectoryOffsetBeyondTheFile_IsRejected()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        for (int i = 8; i < 16; i++) file[i] = 0xFF;                   // offset 2^64 - 1
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
        for (int i = 8; i < 16; i++) file[i] = 0;
        file[15] = 0x7F;                                                // 2^63 - 2^56, far outside the file
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
    }

    [TestMethod]
    public void BigTiff_HugeEntryCount_IsRejectedWithoutAllocating()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        for (int i = 0; i < 8; i++) file[16 + i] = 0xFF;
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
        for (int i = 0; i < 8; i++) file[16 + i] = 0;
        file[19] = 0x40;                                                // 2^30 entries
        Assert.ThrowsException<InvalidDataException>(() => Decode(file));
    }

    [TestMethod]
    public void BigTiff_StripOffsetPastTheFile_IsRejected()
    {
        byte[] file = BuildGrey(true, GreyPixels);
        // StripOffsets is the sixth entry: its value field starts at 24 + 5*20 + 12.
        int field = 24 + 5 * 20 + 12;
        for (int i = 0; i < 8; i++) file[field + i] = 0xFF;
        AssertRejected(file, "a strip offset of 2^64-1");
        for (int i = 0; i < 8; i++) file[field + i] = 0;
        file[field + 4] = 1;                                            // 2^32
        AssertRejected(file, "a strip offset of 2^32");
    }

    [TestMethod]
    public void BigTiff_NextDirectoryLoop_EndsTheChain()
    {
        // The only directory points at itself (offset 16): one page, no endless loop.
        using Bitmap bitmap = Decode(BuildGrey(true, GreyPixels, nextDirectory: 16));
        Assert.AreEqual(1, bitmap.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    [TestCategory("TiffOracle")]
    public void BigTiff_Fixtures_OnlyEverThrowTheDocumentedExceptions()
    {
        var random = new Random(4711);
        foreach (string name in new[] { "bigtiff-rgb-lzw.tif", "bigtiff-multipage.tif", "bigtiff-rgb-tiled-planar.tif", "bigtiff-palette.tif" })
        {
            byte[] original = File.ReadAllBytes(Fixture(name));
            for (int trial = 0; trial < 150; trial++)
            {
                byte[] damaged = (byte[])original.Clone();
                if (trial % 3 == 0)
                {
                    Array.Resize(ref damaged, random.Next(4, damaged.Length));
                }
                else
                {
                    // damage the header and directory area, where the offsets and counts are
                    int limit = Math.Min(damaged.Length, 200);
                    for (int k = 0; k < 1 + random.Next(4); k++)
                        damaged[random.Next(limit)] = (byte)random.Next(256);
                }

                try
                {
                    using Bitmap bitmap = Decode(damaged);
                    int pages = bitmap.GetFrameCount(FrameDimension.Page);
                    for (int page = 0; page < pages; page++)
                        bitmap.SelectActiveFrame(FrameDimension.Page, page);
                }
                catch (InvalidDataException) { }
                catch (NotSupportedException) { }
            }
        }
    }
}
