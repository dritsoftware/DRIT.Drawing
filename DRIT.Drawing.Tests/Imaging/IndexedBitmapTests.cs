using System;
using System.IO;
using System.Runtime.InteropServices;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>A bitmap of an indexed pixel format reads its pixels through its palette, and every encoder can save it.</summary>
[TestClass]
public class IndexedBitmapTests
{
    private static Bitmap Indexed(int width, int height, PixelFormat format, byte[] pixels, params Color[] palette)
    {
        var bitmap = new Bitmap(width, height, format);
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, format);
        try
        {
            for (int y = 0; y < height; y++)
                Marshal.Copy(pixels, y * data.Stride, data.Scan0 + y * data.Stride, data.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        var colors = new ColorPalette(bitmap.Palette.Flags, bitmap.Palette.Entries);
        for (int i = 0; i < palette.Length; i++)
            colors.Entries[i] = palette[i];
        bitmap.Palette = colors;
        return bitmap;
    }

    [TestMethod]
    public void GetPixel_OneBitPixels_ReadThePaletteLeftmostPixelFirst()
    {
        // 10 pixels wide: the row is two bytes of the four a stride holds; 1010 0000 11......
        using Bitmap bitmap = Indexed(10, 1, PixelFormat.Format1bppIndexed, new byte[] { 0xA0, 0xC0, 0, 0 }, Color.Navy, Color.Gold);
        int[] expected = { 1, 0, 1, 0, 0, 0, 0, 0, 1, 1 };
        for (int x = 0; x < 10; x++)
            Assert.AreEqual((expected[x] == 1 ? Color.Gold : Color.Navy).ToArgb(), bitmap.GetPixel(x, 0).ToArgb(), "x = " + x);
    }

    [TestMethod]
    public void GetPixel_FourBitPixels_ReadThePaletteHighNibbleFirst()
    {
        Color[] palette = new Color[16];
        for (int i = 0; i < 16; i++) palette[i] = Color.FromArgb(255, i * 16, 255 - i * 16, i);
        using Bitmap bitmap = Indexed(3, 1, PixelFormat.Format4bppIndexed, new byte[] { 0x1F, 0x70, 0, 0 }, palette);
        Assert.AreEqual(palette[1].ToArgb(), bitmap.GetPixel(0, 0).ToArgb());
        Assert.AreEqual(palette[15].ToArgb(), bitmap.GetPixel(1, 0).ToArgb());
        Assert.AreEqual(palette[7].ToArgb(), bitmap.GetPixel(2, 0).ToArgb());
    }

    [TestMethod]
    public void GetPixel_EightBitPixels_ReadThePaletteAndAnIndexPastItIsBlack()
    {
        using Bitmap bitmap = Indexed(3, 1, PixelFormat.Format8bppIndexed, new byte[] { 0, 2, 255, 0 }, Color.Red, Color.Green, Color.Blue);
        Assert.AreEqual(Color.Red.ToArgb(), bitmap.GetPixel(0, 0).ToArgb());
        Assert.AreEqual(Color.Blue.ToArgb(), bitmap.GetPixel(1, 0).ToArgb());
        Assert.AreEqual(bitmap.Palette.Entries[255].ToArgb(), bitmap.GetPixel(2, 0).ToArgb());
    }

    [TestMethod]
    public void Clone_OfAnIndexedBitmap_ToDirectColour_HasThePaletteColours()
    {
        using Bitmap indexed = Indexed(2, 2, PixelFormat.Format8bppIndexed, new byte[] { 0, 1, 0, 0, 1, 0, 0, 0 }, Color.Red, Color.Lime);
        using Bitmap copy = new Bitmap(indexed);
        Assert.AreEqual(Color.Red.ToArgb(), copy.GetPixel(0, 0).ToArgb());
        Assert.AreEqual(Color.Lime.ToArgb(), copy.GetPixel(1, 0).ToArgb());
        Assert.AreEqual(Color.Lime.ToArgb(), copy.GetPixel(0, 1).ToArgb());
    }

    [TestMethod]
    [DataRow("png")]
    [DataRow("bmp")]
    [DataRow("gif")]
    [DataRow("tiff")]
    [DataRow("jpeg")]
    public void Save_OneBitIndexedBitmap_WritesItsColours(string name)
    {
        ImageFormat format = name == "png" ? ImageFormat.Png : name == "bmp" ? ImageFormat.Bmp : name == "gif" ? ImageFormat.Gif
            : name == "tiff" ? ImageFormat.Tiff : ImageFormat.Jpeg;
        using Bitmap source = Indexed(8, 2, PixelFormat.Format1bppIndexed, new byte[] { 0xAA, 0, 0, 0, 0x55, 0, 0, 0 }, Color.Black, Color.White);
        using var stream = new MemoryStream();
        source.Save(stream, format);

        stream.Position = 0;
        using Bitmap loaded = new Bitmap(stream);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 8; x++)
        {
            int expected = source.GetPixel(x, y).R;
            Assert.AreEqual(expected, loaded.GetPixel(x, y).R, name == "jpeg" ? 40 : 0, $"{name} ({x},{y})");
        }
    }

    [TestMethod]
    public void Save_OneBitIndexedBitmapAsTiff_WritesABilevelPage()
    {
        using Bitmap source = Indexed(16, 4, PixelFormat.Format1bppIndexed, new byte[] { 0xAA, 0x55, 0, 0, 0x55, 0xAA, 0, 0, 0xFF, 0, 0, 0, 0, 0xFF, 0, 0 }, Color.Black, Color.White);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Tiff);
        byte[] file = stream.ToArray();

        // BitsPerSample (tag 258) of the first directory is 1
        int ifd = BitConverter.ToInt32(file, 4), count = BitConverter.ToUInt16(file, ifd);
        int bits = -1;
        for (int i = 0; i < count; i++)
            if (BitConverter.ToUInt16(file, ifd + 2 + 12 * i) == 258)
                bits = BitConverter.ToUInt16(file, ifd + 2 + 12 * i + 8);
        Assert.AreEqual(1, bits);
        Assert.IsTrue(file.Length < 400, "a 16 x 4 bilevel page is a few hundred bytes, not an RGBA picture: " + file.Length);
    }

    [TestMethod]
    public void Save_OneBitIndexedBitmapAsGroup4_RoundTrips()
    {
        using Bitmap source = Indexed(16, 4, PixelFormat.Format1bppIndexed, new byte[] { 0xAA, 0x55, 0, 0, 0x55, 0xAA, 0, 0, 0xFF, 0, 0, 0, 0, 0xFF, 0, 0 }, Color.Black, Color.White);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Tiff, new EncoderParameters(1) { Param = { [0] = new EncoderParameter(Encoder.Compression, (long)EncoderValue.CompressionCCITT4) } });

        stream.Position = 0;
        using Bitmap loaded = new Bitmap(stream);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 16; x++)
            Assert.AreEqual(source.GetPixel(x, y).R, loaded.GetPixel(x, y).R, $"({x},{y})");
    }

    [TestMethod]
    public void Save_EightBitIndexedBitmapAsTiff_RoundTripsItsColours()
    {
        using Bitmap source = Indexed(4, 2, PixelFormat.Format8bppIndexed, new byte[] { 0, 1, 2, 0, 2, 1, 0, 1 }, Color.Red, Color.Lime, Color.Blue);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Tiff);

        stream.Position = 0;
        using Bitmap loaded = new Bitmap(stream);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++)
            Assert.AreEqual(source.GetPixel(x, y).ToArgb(), loaded.GetPixel(x, y).ToArgb(), $"({x},{y})");
    }
    [TestMethod]
    public void NewBitmapFromImage_OfADeepBitmap_NamesTheOperation()
    {
        using var deep = new Bitmap(2, 2, PixelFormat.Format48bppRgb);
        var error = Assert.ThrowsException<NotSupportedException>(() => new Bitmap(deep));
        StringAssert.Contains(error.Message, "new Bitmap(Image)");
        StringAssert.Contains(error.Message, "Format48bppRgb");

        error = Assert.ThrowsException<NotSupportedException>(() => deep.Clone(new Rectangle(0, 0, 2, 2), PixelFormat.Format32bppArgb));
        StringAssert.Contains(error.Message, "Clone(Rectangle, PixelFormat)");

        using var direct = new Bitmap(2, 2);
        error = Assert.ThrowsException<NotSupportedException>(() => direct.Clone(new Rectangle(0, 0, 2, 2), PixelFormat.Format48bppRgb));
        StringAssert.Contains(error.Message, "Clone(Rectangle, PixelFormat) to Format48bppRgb");

        using Bitmap same = (Bitmap)deep.Clone();
        Assert.AreEqual(PixelFormat.Format48bppRgb, same.PixelFormat);
    }
}
