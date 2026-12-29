using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

[TestClass]
public class ImageFramesTests
{
    private static Bitmap Page(int w, int h, Color color)
    {
        var bitmap = new Bitmap(w, h);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(color);
        return bitmap;
    }

    [TestMethod]
    public void SaveFrames_WritesAMultiPageTiff_AndGetFramesReadsItBack()
    {
        using var red = Page(10, 6, Color.Red);
        using var green = Page(8, 8, Color.Lime);
        using var blue = Page(4, 12, Color.Blue);

        using var stream = new MemoryStream();
        Image.SaveFrames(stream, ImageFormat.Tiff, new Image[] { red, green, blue });

        stream.Position = 0;
        using var file = new Bitmap(stream);
        Assert.AreEqual(3, file.GetFrameCount(FrameDimension.Page));
        file.SelectActiveFrame(FrameDimension.Page, 1);

        var frames = file.GetFrames().ToList();
        try
        {
            CollectionAssert.AreEqual(new[] { 10, 8, 4 }, frames.Select(f => f.Width).ToArray());
            CollectionAssert.AreEqual(new[] { Color.Red.ToArgb(), Color.Lime.ToArgb(), Color.Blue.ToArgb() }, frames.Select(f => f.GetPixel(1, 1).ToArgb()).ToArray());
            Assert.IsTrue(frames.All(f => f.GetFrameCount(FrameDimension.Page) == 1), "each frame is a bitmap of its own");
            Assert.AreEqual(8, file.Width, "the page that was active is active again");
        }
        finally
        {
            foreach (var f in frames) f.Dispose();
        }
    }

    [TestMethod]
    public void SaveFrames_AcceptsALazySequence_AndTheSettingsOfTheFrames()
    {
        IEnumerable<Image> Lazy()
        {
            for (int i = 0; i < 4; i++)
            {
                using var page = Page(6, 6, Color.FromArgb(255, i * 60, 0, 0));
                yield return page;
            }
        }

        using var plain = new MemoryStream();
        Image.SaveFrames(plain, ImageFormat.Tiff, Lazy());
        using var packed = new MemoryStream();
        using (var parameters = new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.Compression, (long)EncoderValue.CompressionLZW) } })
            Image.SaveFrames(packed, ImageFormat.Tiff, Lazy(), parameters);

        Assert.IsTrue(packed.Length < plain.Length, "LZW is smaller than uncompressed for flat pages");
        packed.Position = 0;
        using var file = new Bitmap(packed);
        Assert.AreEqual(4, file.GetFrameCount(FrameDimension.Page));
    }

    [TestMethod]
    public void SaveFrames_OneImageInAnyFormat_SeveralOnlyInTiff_NoneIsAnError()
    {
        using var one = Page(5, 5, Color.Red);
        using var two = Page(5, 5, Color.Blue);
        using var png = new MemoryStream();
        Image.SaveFrames(png, ImageFormat.Png, new Image[] { one });
        png.Position = 0;
        using (var read = new Bitmap(png)) Assert.AreEqual(5, read.Width);

        Assert.ThrowsException<NotSupportedException>(() => Image.SaveFrames(new MemoryStream(), ImageFormat.Png, new Image[] { one, two }));
        Assert.ThrowsException<ArgumentException>(() => Image.SaveFrames(new MemoryStream(), ImageFormat.Tiff, new Image[0]));
    }

    [TestMethod]
    public void GetFrames_OfASingleFrameImage_YieldsOneCopy()
    {
        using var one = Page(3, 3, Color.Red);
        var frames = one.GetFrames().ToList();
        Assert.AreEqual(1, frames.Count);
        Assert.AreNotSame(one, frames[0]);
        frames[0].Dispose();
    }

    [TestMethod]
    public void GetFrames_OfAnAnimation_YieldsTheFramesAsTheyAreShown()
    {
        byte[] gif =
        {
            (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 1, 0, 1, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255,
            0x21, 0xF9, 4, 0, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0,
            0x21, 0xF9, 4, 0, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 0x01, 0,
            0x3B,
        };
        using var animation = new Bitmap(new MemoryStream(gif));
        var frames = animation.GetFrames().ToList();
        Assert.AreEqual(2, frames.Count);
        Assert.AreEqual(Color.Red.ToArgb(), frames[0].GetPixel(0, 0).ToArgb());
        Assert.AreEqual(Color.Blue.ToArgb(), frames[1].GetPixel(0, 0).ToArgb());
        foreach (var f in frames) f.Dispose();
    }
}
