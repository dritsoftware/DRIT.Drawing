using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

[TestClass]
public class ColorPaletteTests
{
    // entry count and a hash of "AARRGGBB,AARRGGBB,..." of WPF's BitmapPalettes (.NET Framework 4.8), read once with the probe machinery
    private static readonly Dictionary<string, (int Count, string Hash)> Wpf = new()
    {
        ["BlackAndWhite"] = (2, "84cf058914126a13"),
        ["BlackAndWhiteTransparent"] = (2, "84cf058914126a13"),
        ["Gray16"] = (16, "e3ee33f3f56f1320"),
        ["Gray16Transparent"] = (16, "e3ee33f3f56f1320"),
        ["Gray256"] = (256, "38f4c9d0c61e7477"),
        ["Gray256Transparent"] = (256, "38f4c9d0c61e7477"),
        ["Gray4"] = (4, "cc2c067d6de7c300"),
        ["Gray4Transparent"] = (4, "cc2c067d6de7c300"),
        ["Halftone125"] = (126, "cf46daaa62135027"),
        ["Halftone125Transparent"] = (127, "acab064d8628a19e"),
        ["Halftone216"] = (224, "f62afb774143456e"),
        ["Halftone216Transparent"] = (225, "87447fcda1557c9d"),
        ["Halftone252"] = (252, "5248dc3352269e88"),
        ["Halftone252Transparent"] = (253, "0cd1540c3490900c"),
        ["Halftone256"] = (256, "e13e9751cb4930de"),
        ["Halftone256Transparent"] = (256, "2cad92fe5e9d80ce"),
        ["Halftone27"] = (28, "aff1f4616a3acc42"),
        ["Halftone27Transparent"] = (29, "97b7a3de67c357e9"),
        ["Halftone64"] = (72, "a2cd709fefe5bb9a"),
        ["Halftone64Transparent"] = (73, "e4ba0c38da5f19cb"),
        ["Halftone8"] = (16, "43f4fbd9f5256531"),
        ["Halftone8Transparent"] = (17, "91eb2b903da537cc"),
        ["WebPalette"] = (224, "f62afb774143456e"),
        ["WebPaletteTransparent"] = (225, "87447fcda1557c9d"),
    };

    private static ColorPalette Get(string name)
        => (ColorPalette)typeof(ColorPalette).GetProperty(name)!.GetValue(null)!;

    private static string Hash(ColorPalette palette)
    {
        string text = string.Join(",", palette.Entries.Select(c => c.ToArgb().ToString("X8")));
        using var sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(Encoding.ASCII.GetBytes(text)).Take(8).Select(b => b.ToString("x2")));
    }

    [TestMethod]
    public void EveryPredefinedPalette_HasTheEntriesOfTheWpfPalette()
    {
        foreach (var pair in Wpf)
        {
            ColorPalette palette = Get(pair.Key);
            Assert.AreEqual(pair.Value.Count, palette.Entries.Length, pair.Key);
            Assert.AreEqual(pair.Value.Hash, Hash(palette), pair.Key);
        }
    }

    [TestMethod]
    public void APredefinedPalette_IsANewObjectEachTime_SoChangingItChangesNoOtherUse()
    {
        ColorPalette a = ColorPalette.Gray16;
        a.Entries[0] = Color.Red;
        Assert.AreEqual(Color.Black.ToArgb(), ColorPalette.Gray16.Entries[0].ToArgb());
        Assert.AreEqual(2, (ColorPalette.Gray256.Flags & 2), "flagged as gray");
        Assert.AreEqual(1, (ColorPalette.WebPaletteTransparent.Flags & 1), "flagged as having alpha");
    }

    private static Bitmap Gradient(int w, int h)
    {
        var bitmap = new Bitmap(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                bitmap.SetPixel(x, y, Color.FromArgb(255, x * 255 / Math.Max(1, w - 1), y * 255 / Math.Max(1, h - 1), (x * 7 + y * 3) % 256));
        return bitmap;
    }

    [DataTestMethod]
    [DataRow(1, 1)]
    [DataRow(3, 2)]
    [DataRow(8, 8)]
    [DataRow(13, 9)]
    [DataRow(1, 17)]
    public void APngSavedInterlaced_DecodesToTheSamePixels_AndSaysItIsInterlaced(int w, int h)
    {
        using var source = Gradient(w, h);
        using var plain = new MemoryStream();
        source.Save(plain, ImageFormat.Png);

        using var interlaced = new MemoryStream();
        using (var parameters = new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.ScanMethod, (long)EncoderValue.ScanMethodInterlaced) } })
            source.Save(interlaced, ImageFormat.Png, parameters);

        Assert.AreEqual(0, plain.ToArray()[28], "IHDR interlace byte");
        Assert.AreEqual(1, interlaced.ToArray()[28], "IHDR interlace byte");

        interlaced.Position = 0;
        using var decoded = new Bitmap(interlaced);
        Assert.AreEqual(w, decoded.Width);
        Assert.AreEqual(h, decoded.Height);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Assert.AreEqual(source.GetPixel(x, y).ToArgb(), decoded.GetPixel(x, y).ToArgb(), $"({x},{y})");
    }

    [TestMethod]
    public void AnInterlacedPngWithAlpha_KeepsItsAlpha()
    {
        using var source = new Bitmap(11, 5);
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 11; x++)
                source.SetPixel(x, y, Color.FromArgb(x * 20, 200, y * 40, 10));
        using var stream = new MemoryStream();
        using (var parameters = new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.ScanMethod, (long)EncoderValue.ScanMethodInterlaced) } })
            source.Save(stream, ImageFormat.Png, parameters);
        stream.Position = 0;
        using var decoded = new Bitmap(stream);
        for (int y = 0; y < 5; y++)
            for (int x = 0; x < 11; x++)
                Assert.AreEqual(source.GetPixel(x, y).ToArgb(), decoded.GetPixel(x, y).ToArgb(), $"({x},{y})");
    }
}
