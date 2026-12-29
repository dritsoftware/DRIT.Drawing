using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

[TestClass]
public sealed class AnimationBuilderTests
{
    /// <summary>A 3x3 red square that moves one step to the right on a transparent canvas.</summary>
    private static Bitmap Sprite(int step)
    {
        var bmp = new Bitmap(16, 8, PixelFormat.Format32bppArgb);
        for (int y = 2; y < 5; y++)
            for (int x = 1 + step * 3; x < 4 + step * 3; x++)
                bmp.SetPixel(x, y, Color.FromArgb(255, 200, 30, 30));
        return bmp;
    }

    private static AnimationBuilder SpriteAnimation(int frames = 4, int delay = 100)
    {
        var builder = new AnimationBuilder(16, 8);
        for (int i = 0; i < frames; i++)
        {
            using Bitmap frame = Sprite(i);
            builder.AddFrame(frame, delay);
        }
        return builder;
    }

    private static byte[] Save(AnimationBuilder builder, ImageFormat format)
    {
        using var stream = new MemoryStream();
        builder.Save(stream, format);
        return stream.ToArray();
    }

    private static Bitmap Load(byte[] bytes) => new Bitmap(new MemoryStream(bytes));

    private static void AssertFrameLooksLike(Bitmap animated, int index, Bitmap expected)
    {
        animated.SelectActiveFrame(FrameDimension.Time, index);
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
                Assert.AreEqual(expected.GetPixel(x, y).ToArgb(), animated.GetPixel(x, y).ToArgb(), $"frame {index} pixel {x},{y}");
    }

    [TestMethod]
    public void ToBitmap_HasOneFramePerAddedBitmap_WithItsDelayAndLoopCount()
    {
        AnimationBuilder builder = SpriteAnimation(frames: 3, delay: 80);
        builder.LoopCount = 5;
        using Bitmap animated = builder.ToBitmap();
        Assert.AreEqual(3, animated.GetFrameCount(FrameDimension.Time));
        Assert.AreEqual(5, animated.GetAnimationLoopCount());
        Assert.AreEqual(80, animated.GetAnimationFrameDelay(2));
        Assert.AreEqual(16, animated.Width);
        using Bitmap second = Sprite(1);
        AssertFrameLooksLike(animated, 1, second);
    }

    [TestMethod]
    public void Gif_OfSeparateBitmaps_ShowsEveryFrameExactlyAsAdded_WithoutTrails()
    {
        byte[] gif = Save(SpriteAnimation(), ImageFormat.Gif);
        using Bitmap loaded = Load(gif);
        Assert.AreEqual(4, loaded.GetFrameCount(FrameDimension.Time));
        for (int i = 0; i < 4; i++)
        {
            using Bitmap expected = Sprite(i);
            AssertFrameLooksLike(loaded, i, expected);
        }
    }

    [TestMethod]
    public void Apng_OfSeparateBitmaps_ShowsEveryFrameExactlyAsAdded()
    {
        byte[] png = Save(SpriteAnimation(frames: 3, delay: 120), ImageFormat.Png);
        using Bitmap loaded = Load(png);
        Assert.AreEqual(3, loaded.GetFrameCount(FrameDimension.Time));
        for (int i = 0; i < 3; i++)
        {
            using Bitmap expected = Sprite(i);
            AssertFrameLooksLike(loaded, i, expected);
        }
        Assert.AreEqual(120, loaded.GetAnimationFrameDelay(1));
    }

    [TestMethod]
    public void Gif_Delays_AreKeptInHundredthsOfASecond()
    {
        var builder = new AnimationBuilder(16, 8);
        using Bitmap frame = Sprite(0);
        builder.AddFrame(frame, 85).AddFrame(frame, TimeSpan.FromMilliseconds(40));
        using Bitmap loaded = Load(Save(builder, ImageFormat.Gif));
        Assert.AreEqual(90, loaded.GetAnimationFrameDelay(0));
        Assert.AreEqual(40, loaded.GetAnimationFrameDelay(1));
    }

    [DataTestMethod]
    [DataRow(0, true)]
    [DataRow(1, false)]
    [DataRow(3, true)]
    public void Gif_LoopCount_IsWrittenAndReadBack(int loops, bool hasLoopExtension)
    {
        AnimationBuilder builder = SpriteAnimation(frames: 2);
        builder.LoopCount = loops;
        byte[] gif = Save(builder, ImageFormat.Gif);
        Assert.AreEqual(hasLoopExtension, Encoding.ASCII.GetString(gif).Contains("NETSCAPE2.0"));
        using Bitmap loaded = Load(gif);
        Assert.AreEqual(loops, loaded.GetAnimationLoopCount());
    }

    [TestMethod]
    public void Apng_LoopCount_IsWrittenAndReadBack()
    {
        AnimationBuilder builder = SpriteAnimation(frames: 2);
        builder.LoopCount = 4;
        using Bitmap loaded = Load(Save(builder, ImageFormat.Png));
        Assert.AreEqual(4, loaded.GetAnimationLoopCount());
    }

    [TestMethod]
    public void AddFrame_CopiesThePixels_SoTheBitmapCanChangeOrBeDisposed()
    {
        var builder = new AnimationBuilder(16, 8);
        using (Bitmap frame = Sprite(0))
        {
            builder.AddFrame(frame, 100);
            frame.SetPixel(0, 0, Color.Blue);
        }
        using Bitmap animated = builder.ToBitmap();
        using Bitmap expected = Sprite(0);
        AssertFrameLooksLike(animated, 0, expected);
    }

    [TestMethod]
    public void AddFrame_AcceptsAnyPixelFormat()
    {
        var builder = new AnimationBuilder(2, 1);
        using var premultiplied = new Bitmap(2, 1, PixelFormat.Format32bppPArgb);
        premultiplied.SetPixel(0, 0, Color.FromArgb(255, 1, 2, 3));
        using var opaque = new Bitmap(2, 1, PixelFormat.Format24bppRgb);
        opaque.SetPixel(1, 0, Color.FromArgb(255, 9, 8, 7));
        builder.AddFrame(premultiplied, 50).AddFrame(opaque, 50);
        using Bitmap loaded = Load(Save(builder, ImageFormat.Png));
        loaded.SelectActiveFrame(FrameDimension.Time, 1);
        Assert.AreEqual(Color.FromArgb(255, 9, 8, 7).ToArgb(), loaded.GetPixel(1, 0).ToArgb());
    }

    [TestMethod]
    public void Builder_RejectsWhatItCannotUse()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new AnimationBuilder(0, 5));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new AnimationBuilder(5, 70000));

        var builder = new AnimationBuilder(16, 8);
        Assert.ThrowsException<ArgumentNullException>(() => builder.AddFrame(null!, 10));
        using var wrong = new Bitmap(4, 4);
        Assert.ThrowsException<ArgumentException>(() => builder.AddFrame(wrong, 10));
        using Bitmap right = Sprite(0);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => builder.AddFrame(right, -1));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => builder.LoopCount = -1);
        Assert.ThrowsException<InvalidOperationException>(() => builder.ToBitmap());
        Assert.ThrowsException<NotSupportedException>(() => SpriteAnimation().Save(new MemoryStream(), ImageFormat.Jpeg));
    }

    [TestMethod]
    public void Save_ByPath_ChoosesTheFormatFromTheExtension()
    {
        string folder = Path.Combine(Path.GetTempPath(), "drit-anim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            AnimationBuilder builder = SpriteAnimation(frames: 2);
            builder.Save(Path.Combine(folder, "a.gif"));
            builder.Save(Path.Combine(folder, "a.png"));
            Assert.AreEqual("GIF8", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(folder, "a.gif")), 0, 4));
            Assert.AreEqual((byte)0x89, File.ReadAllBytes(Path.Combine(folder, "a.png"))[0]);
            Assert.ThrowsException<NotSupportedException>(() => builder.Save(Path.Combine(folder, "a.bmp")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
