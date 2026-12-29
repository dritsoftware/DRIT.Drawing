using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// A multi-page TIFF exposes its pages through <see cref="FrameDimension.Page"/>, decodes each one when it is selected,
/// and survives directory chains that loop, end badly or hold more pages than allowed.
/// </summary>
[TestClass]
public sealed class TiffPageTests
{
    /// <summary>One uncompressed 8-bit grey page (BlackIsZero) whose every pixel is <c>Level</c>.</summary>
    private sealed record PageSpec(int Width, int Height, byte Level, ushort Compression = 1);

    /// <summary>
    /// A little-endian TIFF with the pages chained in order. <paramref name="lastNext"/> replaces the last page's next-IFD
    /// offset (0 ends the chain).
    /// </summary>
    private static byte[] BuildPages(IReadOnlyList<PageSpec> pages, uint lastNext = 0)
    {
        const int tags = 8;
        int ifdSize = 2 + 12 * tags + 4;
        var ifdOffsets = new int[pages.Count];
        var pixelOffsets = new int[pages.Count];
        int at = 8;
        for (int i = 0; i < pages.Count; i++)
        {
            ifdOffsets[i] = at;
            at += ifdSize;
            pixelOffsets[i] = at;
            at += pages[i].Width * pages[i].Height;
            at += at & 1;
        }

        var file = new byte[at];
        void U16(int o, int v) { file[o] = (byte)v; file[o + 1] = (byte)(v >> 8); }
        void U32(int o, uint v) { file[o] = (byte)v; file[o + 1] = (byte)(v >> 8); file[o + 2] = (byte)(v >> 16); file[o + 3] = (byte)(v >> 24); }

        file[0] = file[1] = (byte)'I';
        U16(2, 42);
        U32(4, (uint)ifdOffsets[0]);
        for (int i = 0; i < pages.Count; i++)
        {
            PageSpec p = pages[i];
            int o = ifdOffsets[i];
            U16(o, tags);
            var entries = new (ushort tag, ushort type, uint value)[]
            {
                (256, 4, (uint)p.Width), (257, 4, (uint)p.Height), (258, 3, 8), (259, 3, p.Compression),
                (262, 3, 1), (273, 4, (uint)pixelOffsets[i]), (277, 3, 1), (279, 4, (uint)(p.Width * p.Height)),
            };
            for (int e = 0; e < entries.Length; e++)
            {
                int eo = o + 2 + 12 * e;
                U16(eo, entries[e].tag);
                U16(eo + 2, entries[e].type);
                U32(eo + 4, 1);
                if (entries[e].type == 3) U16(eo + 8, (int)entries[e].value); else U32(eo + 8, entries[e].value);
            }
            uint next = i + 1 < pages.Count ? (uint)ifdOffsets[i + 1] : lastNext;
            U32(o + 2 + 12 * tags, next);
            for (int k = 0; k < p.Width * p.Height; k++) file[pixelOffsets[i] + k] = p.Level;
        }
        return file;
    }

    private static Bitmap Load(byte[] tiff, ImageDecodeLimits? limits = null)
        => limits == null ? new Bitmap(new MemoryStream(tiff)) : new Bitmap(new MemoryStream(tiff), limits);

    private static readonly PageSpec[] ThreePages =
    {
        new PageSpec(5, 4, 10), new PageSpec(7, 3, 120), new PageSpec(2, 9, 250),
    };

    [TestMethod]
    public void SelectActiveFrame_Page_ChangesSizeAndPixels()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages));
        Assert.AreEqual(3, bitmap.GetFrameCount(FrameDimension.Page));
        Assert.AreEqual(1, bitmap.GetFrameCount(FrameDimension.Time), "pages are not animation frames");

        for (int i = 0; i < ThreePages.Length; i++)
        {
            bitmap.SelectActiveFrame(FrameDimension.Page, i);
            Assert.AreEqual(ThreePages[i].Width, bitmap.Width, $"page {i} width");
            Assert.AreEqual(ThreePages[i].Height, bitmap.Height, $"page {i} height");
            Assert.AreEqual(ThreePages[i].Level, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1).R, $"page {i} pixel");
        }

        bitmap.SelectActiveFrame(FrameDimension.Page, 0);
        Assert.AreEqual(5, bitmap.Width, "back to the first page");
        Assert.AreEqual(10, bitmap.GetPixel(0, 0).R);
    }

    [TestMethod]
    public void SinglePageTiff_HasOnePage()
    {
        using Bitmap bitmap = Load(BuildPages(new[] { new PageSpec(3, 3, 1) }));
        Assert.AreEqual(1, bitmap.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void SelectActiveFrame_PageOutOfRange_Throws()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 3));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, -1));
    }

    [TestMethod]
    public void SelectActiveFrame_SinglePageFile_OnlyFrameZeroExists()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages.Take(1).ToArray()));
        Assert.AreEqual(0, bitmap.SelectActiveFrame(FrameDimension.Page, 0));
        Assert.AreEqual(0, bitmap.SelectActiveFrame(FrameDimension.Time, 0), "a single frame is frame 0 in every dimension");
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, -1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Time, 1));
    }

    [TestMethod]
    public void SelectActiveFrame_ADimensionTheFileDoesNotHave_Throws()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages));
        Assert.ThrowsException<ArgumentException>(() => bitmap.SelectActiveFrame(FrameDimension.Time, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SelectActiveFrame(FrameDimension.Time, 1));
        Assert.ThrowsException<ArgumentNullException>(() => bitmap.SelectActiveFrame(null!, 0));
    }

    [TestMethod]
    public void Clone_KeepsThePagesAndTheSelectedPage()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages));
        bitmap.SelectActiveFrame(FrameDimension.Page, 1);
        using var copy = (Bitmap)bitmap.Clone();
        Assert.AreEqual(7, copy.Width);
        Assert.AreEqual(3, copy.GetFrameCount(FrameDimension.Page));
        copy.SelectActiveFrame(FrameDimension.Page, 2);
        Assert.AreEqual(2, copy.Width);
        Assert.AreEqual(7, bitmap.Width, "selecting a page of the copy leaves the original alone");
    }

    [TestMethod]
    public void SelectActiveFrame_WhileLocked_Throws()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages));
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            Assert.ThrowsException<InvalidOperationException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 1));
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    [TestMethod]
    public void PageThatCannotBeDecoded_ThrowsAndKeepsTheCurrentPage()
    {
        var pages = new[] { new PageSpec(5, 4, 10), new PageSpec(7, 3, 120, Compression: 99) };
        using Bitmap bitmap = Load(BuildPages(pages));
        Assert.AreEqual(2, bitmap.GetFrameCount(FrameDimension.Page));
        Assert.ThrowsException<NotSupportedException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 1));
        Assert.AreEqual(5, bitmap.Width);
        Assert.AreEqual(10, bitmap.GetPixel(4, 3).R);
    }

    [TestMethod]
    public void DirectoryChainThatLoops_EndsAtTheRepeat()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages, lastNext: 8));
        Assert.AreEqual(3, bitmap.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void NextDirectoryOutsideTheFile_EndsTheChain()
    {
        using Bitmap bitmap = Load(BuildPages(ThreePages, lastNext: 0x7FFFFFF0));
        Assert.AreEqual(3, bitmap.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void NextDirectoryThatIsGarbage_EndsTheChain()
    {
        byte[] tiff = BuildPages(ThreePages);
        // Point the second page's next offset at the first page's pixels: an entry count of 0x7878 runs past the file.
        int secondIfd = 8 + (2 + 12 * 8 + 4) + 20;
        byte[] withJunk = (byte[])tiff.Clone();
        int pixelsOfFirst = 8 + 2 + 12 * 8 + 4;
        for (int k = 0; k < 20; k++) withJunk[pixelsOfFirst + k] = 0x78;
        BitConverter.GetBytes((uint)pixelsOfFirst).CopyTo(withJunk, secondIfd + 2 + 12 * 8);
        using Bitmap bitmap = Load(withJunk);
        Assert.AreEqual(2, bitmap.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void MorePagesThanTheFrameLimit_ThrowsInvalidData()
    {
        var limits = new ImageDecodeLimits(maxFrameCount: 2);
        Assert.ThrowsException<InvalidDataException>(() => Load(BuildPages(ThreePages), limits));
    }

    [TestMethod]
    public void LaterPages_AreDecodedUnderTheLimitsTheFileWasOpenedWith()
    {
        // The first page (20 pixels) fits the limit; the third (100 pixels) does not. The limit still applies when the
        // third page is selected long after the constructor returned.
        var pages = new[] { new PageSpec(5, 4, 10), new PageSpec(4, 4, 20), new PageSpec(10, 10, 30) };
        using Bitmap bitmap = Load(BuildPages(pages), new ImageDecodeLimits(maxPixels: 50));
        bitmap.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.ThrowsException<InvalidDataException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 2));
    }

    /// <summary>
    /// Every fixture, with bytes changed at random and cut short: each page either decodes or fails with
    /// InvalidDataException or NotSupportedException, never with another exception.
    /// </summary>
    [TestMethod]
    [TestCategory("TiffOracle")]
    public void DamagedFiles_FailOnlyWithInvalidDataOrNotSupported()
    {
        TiffFixtures.Require();
        string folder = TiffFixtures.Folder;
        var random = new Random(20261205);
        int decoded = 0, refused = 0;
        foreach (string path in Directory.GetFiles(folder, "*.tif"))
        {
            byte[] original = File.ReadAllBytes(path);
            for (int trial = 0; trial < 120; trial++)
            {
                byte[] damaged;
                if (trial % 10 == 9)
                {
                    damaged = new byte[random.Next(8, original.Length)];
                    Buffer.BlockCopy(original, 0, damaged, 0, damaged.Length);
                }
                else
                {
                    damaged = (byte[])original.Clone();
                    for (int k = 0, n = random.Next(1, 6); k < n; k++)
                        damaged[random.Next(8, damaged.Length)] = (byte)random.Next(256);
                }

                try
                {
                    using Bitmap bitmap = Load(damaged, new ImageDecodeLimits(maxPixels: 4_000_000, maxDecodedBytes: 64L << 20));
                    for (int page = 1; page < bitmap.GetFrameCount(FrameDimension.Page); page++)
                    {
                        try { bitmap.SelectActiveFrame(FrameDimension.Page, page); }
                        catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException) { refused++; }
                    }
                    decoded++;
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException)
                {
                    refused++;
                }
                catch (Exception ex)
                {
                    Assert.Fail($"{Path.GetFileName(path)}, trial {trial}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                }
            }
        }
        Assert.IsTrue(decoded > 0 && refused > 0, $"decoded {decoded}, refused {refused}");
    }
}
