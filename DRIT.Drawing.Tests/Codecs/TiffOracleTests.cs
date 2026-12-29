using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// TIFF files written by libtiff and tifffile (TestAssets/Tiff, made by make_tiff_fixtures.py) decode to the pixels an
/// independent decoder reads from them, page by page: every compression, colour model and layout the decoder supports.
/// </summary>
[TestClass]
[TestCategory("TiffOracle")]
public sealed class TiffOracleTests
{
    private static string Folder => TiffFixtures.Folder;

    private sealed class PageEntry
    {
        public int width { get; set; }
        public int height { get; set; }
        public string expected { get; set; } = "";
    }

    private sealed class FileEntry
    {
        public string file { get; set; } = "";
        public string note { get; set; } = "";
        public int tolerance { get; set; }
        public List<PageEntry> pages { get; set; } = new();
    }

    private static List<FileEntry> Manifest()
        => !TiffFixtures.Exist ? new List<FileEntry>() : JsonSerializer.Deserialize<List<FileEntry>>(File.ReadAllText(Path.Combine(Folder, "manifest.json")))!;

    public static IEnumerable<object[]> Files()
    {
        foreach (FileEntry entry in Manifest())
            yield return new object[] { entry.file };
        if (!TiffFixtures.Exist)
            yield return new object[] { "" }; // reported as inconclusive by the test
    }

    private static byte[] ExpectedRgba(string name)
    {
        using var gz = new GZipStream(File.OpenRead(Path.Combine(Folder, name)), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return ms.ToArray();
    }

    [TestMethod]
    [DynamicData(nameof(Files), DynamicDataSourceType.Method)]
    public void Tiff_DecodesEveryPageAsAnIndependentDecoderDoes(string file)
    {
        TiffFixtures.Require();
        FileEntry entry = Manifest().Find(e => e.file == file)!;
        using var bitmap = new Bitmap(Path.Combine(Folder, file));
        Assert.AreEqual(entry.pages.Count, bitmap.GetFrameCount(FrameDimension.Page), $"{file}: pages");

        for (int page = 0; page < entry.pages.Count; page++)
        {
            bitmap.SelectActiveFrame(FrameDimension.Page, page);
            PageEntry expected = entry.pages[page];
            string context = $"{file} ({entry.note}), page {page}";
            Assert.AreEqual(expected.width, bitmap.Width, context + ": width");
            Assert.AreEqual(expected.height, bitmap.Height, context + ": height");

            byte[] rgba = ExpectedRgba(expected.expected);
            int worst = 0, wrong = 0;
            string first = "";
            for (int y = 0; y < expected.height; y++)
            {
                for (int x = 0; x < expected.width; x++)
                {
                    var c = bitmap.GetPixel(x, y);
                    int o = (y * expected.width + x) * 4;
                    int diff = Math.Max(Math.Max(Math.Abs(c.R - rgba[o]), Math.Abs(c.G - rgba[o + 1])),
                                        Math.Max(Math.Abs(c.B - rgba[o + 2]), Math.Abs(c.A - rgba[o + 3])));
                    worst = Math.Max(worst, diff);
                    if (diff > entry.tolerance)
                    {
                        if (wrong++ == 0)
                            first = $"({x},{y}) is {c.R},{c.G},{c.B},{c.A}, expected {rgba[o]},{rgba[o + 1]},{rgba[o + 2]},{rgba[o + 3]}";
                    }
                }
            }
            Assert.AreEqual(0, wrong, $"{context}: {wrong} pixels differ by more than {entry.tolerance} (worst {worst}); first {first}");
        }
    }
}
