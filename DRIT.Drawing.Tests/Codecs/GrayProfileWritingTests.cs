using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Tests.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// A grey JPEG, PNG or TIFF is loaded as a 32-bit bitmap that keeps its grey ICC profile as a property item. Saved again, the picture is written with one
/// channel again, because a grey profile next to RGB pixels would describe them wrongly and used to be left out.
/// </summary>
[TestClass]
public class GrayProfileWritingTests
{
    private static PropertyItem GrayProfile()
    {
        byte[] profile = IccProfileBuilder.Gray22();
        return new PropertyItem { Id = 0x8773, Type = 7, Value = profile, Len = profile.Length };
    }

    private static Bitmap GrayPicture(bool translucent = false)
    {
        var bitmap = new Bitmap(24, 16);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 24; x++)
            {
                int v = (x * 10 + y * 3) % 256;
                bitmap.SetPixel(x, y, Color.FromArgb(translucent && x % 2 == 0 ? 128 : 255, v, v, v));
            }

        bitmap.SetPropertyItem(GrayProfile());
        return bitmap;
    }

    private static byte[] Save(Bitmap bitmap, ImageFormat format)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, format);
        return stream.ToArray();
    }

    private static string ProfileSpace(byte[] file)
    {
        using Bitmap loaded = new Bitmap(new MemoryStream(file));
        PropertyItem? item = loaded.GetPropertyItem(0x8773);
        return item == null ? "none" : System.Text.Encoding.ASCII.GetString(item.Value!, 16, 4);
    }

    [TestMethod]
    public void AGreyPngWithAGreyProfile_IsWrittenAsOneChannelWithTheProfile()
    {
        using Bitmap source = GrayPicture();

        byte[] file = Save(source, ImageFormat.Png);

        Assert.AreEqual(0, file[25], "colour type 0, grey");
        Assert.AreEqual("GRAY", ProfileSpace(file));
    }

    [TestMethod]
    public void AGreyPngWithFewGreysAndTransparency_IsGreyWithAlphaNotAPalette()
    {
        using var source = new Bitmap(8, 8);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                source.SetPixel(x, y, Color.FromArgb(x < 4 ? 255 : 100, 90, 90, 90));
        source.SetPropertyItem(GrayProfile());

        byte[] file = Save(source, ImageFormat.Png);

        Assert.AreEqual(4, file[25], "colour type 4, grey with alpha (a palette is RGB)");
        Assert.AreEqual("GRAY", ProfileSpace(file));
    }

    [TestMethod]
    public void AGreyTiffWithAGreyProfile_KeepsTheProfile_AndTheGreys()
    {
        using Bitmap source = GrayPicture();

        byte[] file = Save(source, ImageFormat.Tiff);

        Assert.AreEqual("GRAY", ProfileSpace(file));
        using var reloaded = new Bitmap(new MemoryStream(file));
        Assert.AreEqual(source.GetPixel(7, 5), reloaded.GetPixel(7, 5));
    }

    [TestMethod]
    public void AGreyJpegWithAGreyProfile_IsWrittenWithOneComponent_AndKeepsTheProfile()
    {
        using Bitmap source = GrayPicture();

        byte[] file = Save(source, ImageFormat.Jpeg);

        int sof = Array.IndexOf(file, (byte)0xC0);
        while (sof > 0 && file[sof - 1] != 0xFF) sof = Array.IndexOf(file, (byte)0xC0, sof + 1);
        Assert.AreEqual(1, file[sof + 8], "one component in the frame header");
        Assert.AreEqual("GRAY", ProfileSpace(file));
        using var reloaded = new Bitmap(new MemoryStream(file));
        Assert.AreEqual(source.GetPixel(12, 8).R, reloaded.GetPixel(12, 8).R, 6);
        Assert.AreEqual(reloaded.GetPixel(12, 8).R, reloaded.GetPixel(12, 8).B);
    }

    [TestMethod]
    public void AGreyProfileNextToColouredPixels_IsStillLeftOut()
    {
        using Bitmap source = GrayPicture();
        source.SetPixel(3, 3, Color.Red);

        foreach (ImageFormat format in new[] { ImageFormat.Png, ImageFormat.Tiff, ImageFormat.Jpeg })
            Assert.AreEqual("none", ProfileSpace(Save(source, format)), format.ToString());
    }

    [TestMethod]
    public void GreyPixelsWithAnRgbProfile_AreWrittenAsRgbPng_SoTheProfileMatchesTheColourType()
    {
        using Bitmap source = GrayPicture();
        source.RemovePropertyItem(0x8773);
        byte[] rgb = IccProfileBuilder.Srgb();
        source.SetPropertyItem(new PropertyItem { Id = 0x8773, Type = 7, Value = rgb, Len = rgb.Length });

        byte[] file = Save(source, ImageFormat.Png);

        Assert.AreNotEqual(0, file[25], "not colour type 0");
        Assert.AreNotEqual(4, file[25], "not colour type 4");
        Assert.AreEqual("RGB ", ProfileSpace(file));
    }

    [TestMethod]
    public void ABitmapOf16BitsPerPixel_CanBeSavedAsJpeg()
    {
        using var source = new Bitmap(16, 8, DRIT.Drawing.Enums.PixelFormat.Format16bppGrayScale);

        byte[] file = Save(source, ImageFormat.Jpeg);

        using var reloaded = new Bitmap(new MemoryStream(file));
        Assert.AreEqual(16, reloaded.Width);
    }

    [TestMethod]
    public void APictureWithoutAProfile_IsWrittenAsBefore()
    {
        using Bitmap source = GrayPicture();
        source.RemovePropertyItem(0x8773);

        byte[] jpeg = Save(source, ImageFormat.Jpeg);

        int sof = Array.IndexOf(jpeg, (byte)0xC0);
        while (sof > 0 && jpeg[sof - 1] != 0xFF) sof = Array.IndexOf(jpeg, (byte)0xC0, sof + 1);
        Assert.AreEqual(3, jpeg[sof + 8]);
    }
}
