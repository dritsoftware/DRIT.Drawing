using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

[TestClass]
public sealed class EncoderFidelityTests
{
    // ── Any pixel format reaches the encoders as straight colour ─────────────

    [DataTestMethod]
    [DataRow("Png")]
    [DataRow("Bmp")]
    [DataRow("Tiff")]
    public void Encoders_PremultipliedBitmaps_AreWrittenAsStraightAlpha(string formatName)
    {
        ImageFormat format = formatName == "Png" ? ImageFormat.Png : formatName == "Bmp" ? ImageFormat.Bmp : ImageFormat.Tiff;
        using var source = new Bitmap(2, 1, PixelFormat.Format32bppPArgb);
        source.SetPixel(0, 0, Color.FromArgb(128, 255, 0, 0));
        source.SetPixel(1, 0, Color.FromArgb(255, 10, 20, 30));

        using Bitmap decoded = Decode(Encode(source, format));
        Color c = decoded.GetPixel(0, 0);
        Assert.AreEqual(128, c.A);
        Assert.IsTrue(c.R >= 254, $"red was darkened to {c.R}");
        Assert.AreEqual(Color.FromArgb(255, 10, 20, 30).ToArgb(), decoded.GetPixel(1, 0).ToArgb());
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Png_SixtyFourBitBitmaps_KeepTheirAlpha(bool premultiplied)
    {
        // One pixel of 40% alpha (0x6666 of 0xFFFF) and one opaque pixel; words are little endian in B, G, R, A order.
        using var source = new Bitmap(2, 1, premultiplied ? PixelFormat.Format64bppPArgb : PixelFormat.Format64bppArgb);
        const int alpha = 0x6666;
        // Straight colour (R, G, B) = (0xFF00, 0x8000, 0x4000); a premultiplied bitmap stores each word times alpha.
        int[] straight = { 0x4000, 0x8000, 0xFF00 }; // B, G, R
        for (int c = 0; c < 3; c++)
        {
            int word = premultiplied ? (int)((long)straight[c] * alpha / 0xFFFF) : straight[c];
            source._pixels[2 * c] = (byte)word;
            source._pixels[2 * c + 1] = (byte)(word >> 8);
        }
        source._pixels[6] = alpha & 0xFF; source._pixels[7] = alpha >> 8;
        for (int b = 8; b < 16; b++) source._pixels[b] = 0xFF;

        using Bitmap decoded = Decode(Encode(source, ImageFormat.Png));
        Color translucent = decoded.GetPixel(0, 0);
        Assert.AreEqual(0x66, translucent.A, "the alpha of a 64-bit bitmap was dropped");
        Assert.IsTrue(Math.Abs(translucent.R - 0xFF) <= 2, $"R {translucent.R}");
        Assert.IsTrue(Math.Abs(translucent.G - 0x80) <= 2, $"G {translucent.G}");
        Assert.IsTrue(Math.Abs(translucent.B - 0x40) <= 2, $"B {translucent.B}");
        Assert.AreEqual(255, decoded.GetPixel(1, 0).A);
    }

    [TestMethod]
    public void Jpeg_WithoutAQuality_IsWrittenAtQuality75()
    {
        // the documented default (Images.md): the same bytes as an explicit 75, and not as 74 or 76
        using var source = new Bitmap(48, 48, PixelFormat.Format24bppRgb);
        var random = new Random(3);
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
                source.SetPixel(x, y, Color.FromArgb(255, (x * 5 + random.Next(30)) & 0xFF, (y * 5 + random.Next(30)) & 0xFF, random.Next(256)));

        byte[] Save(long? quality)
        {
            using var stream = new MemoryStream();
            EncoderParameters? parameters = null;
            if (quality.HasValue)
            {
                parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality.Value);
            }
            source.Save(stream, ImageFormat.Jpeg, parameters);
            return stream.ToArray();
        }

        byte[] unspecified = Save(null);
        CollectionAssert.AreEqual(Save(75), unspecified);
        CollectionAssert.AreNotEqual(Save(74), unspecified);
        CollectionAssert.AreNotEqual(Save(76), unspecified);
    }

    [TestMethod]
    public void Encoders_SixteenBitRgb565Bitmaps_KeepTheirColours()
    {
        using var source = new Bitmap(2, 1, PixelFormat.Format16bppRgb565);
        // 0xF800 = pure red, 0x07E0 = pure green (little-endian pixel words).
        source._pixels[0] = 0x00; source._pixels[1] = 0xF8;
        source._pixels[2] = 0xE0; source._pixels[3] = 0x07;

        foreach (ImageFormat format in new[] { ImageFormat.Png, ImageFormat.Bmp, ImageFormat.Tiff })
        {
            using Bitmap decoded = Decode(Encode(source, format));
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0).ToArgb(), decoded.GetPixel(0, 0).ToArgb(), format.Name);
            Assert.AreEqual(Color.FromArgb(255, 0, 255, 0).ToArgb(), decoded.GetPixel(1, 0).ToArgb(), format.Name);
        }
    }

    [TestMethod]
    public void Bmp_ThirtyTwoBitRgbBitmapWithEmptyFourthByte_IsWrittenOpaque()
    {
        using var source = new Bitmap(1, 1, PixelFormat.Format32bppRgb);
        source._pixels[0] = 30; source._pixels[1] = 20; source._pixels[2] = 10; source._pixels[3] = 0;
        using Bitmap decoded = Decode(Encode(source, ImageFormat.Bmp));
        Assert.AreEqual(Color.FromArgb(255, 10, 20, 30).ToArgb(), decoded.GetPixel(0, 0).ToArgb());
    }

    // ── GIF colour reduction ─────────────────────────────────────────────────

    [TestMethod]
    public void Gif_ImagesWithMoreThan256Colours_AreQuantizedNotCorrupted()
    {
        // 64 x 64 smooth gradient with ~4000 distinct colours. Truncating the palette to the first 256 colours
        // turned every other pixel black (index 0); a proper reduction stays close to the original everywhere.
        using var source = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            source.SetPixel(x, y, Color.FromArgb(255, x * 4, y * 4, (x + y) * 2));

        using Bitmap decoded = Decode(Encode(source, ImageFormat.Gif));
        long sum = 0;
        int worst = 0;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            Color a = source.GetPixel(x, y), b = decoded.GetPixel(x, y);
            int error = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
            sum += error;
            worst = Math.Max(worst, error);
            Assert.AreEqual(255, b.A);
        }

        Assert.IsTrue(sum / (64.0 * 64 * 3) < 6.0, $"mean error {sum / (64.0 * 64 * 3):F2}");
        Assert.IsTrue(worst < 60, $"worst pixel error {worst}");
    }

    [TestMethod]
    public void Gif_Quantization_KeepsTransparencyAndSmallPalettesExact()
    {
        using var source = new Bitmap(40, 40, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
            source.SetPixel(x, y, (x + y) % 5 == 0 ? Color.FromArgb(0, 0, 0, 0) : Color.FromArgb(255, x * 6, y * 6, 100));

        using Bitmap decoded = Decode(Encode(source, ImageFormat.Gif));
        int transparent = 0;
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
        {
            if ((x + y) % 5 == 0)
            {
                Assert.AreEqual(0, decoded.GetPixel(x, y).A, $"({x},{y}) must stay transparent");
                transparent++;
            }
            else
            {
                Assert.AreEqual(255, decoded.GetPixel(x, y).A);
            }
        }
        Assert.IsTrue(transparent > 100);
    }

    [TestMethod]
    public void Gif_ImagesLargerThan65535Pixels_AreRejected()
    {
        using var wide = new Bitmap(65536, 1, PixelFormat.Format32bppArgb);
        Assert.ThrowsException<ArgumentException>(() => Encode(wide, ImageFormat.Gif));
    }

    // ── Animation survives a save ────────────────────────────────────────────

    private static Bitmap AnimatedBitmap(int loops, params int[] delays)
    {
        var frames = new List<AnimationFrame>();
        for (int i = 0; i < delays.Length; i++)
        {
            byte shade = (byte)(60 * (i + 1));
            var pixels = new byte[3 * 3 * 4];
            for (int p = 0; p < 9; p++)
            {
                pixels[p * 4] = shade; pixels[p * 4 + 1] = (byte)(255 - shade); pixels[p * 4 + 2] = 40; pixels[p * 4 + 3] = 255;
            }
            frames.Add(new AnimationFrame(new Rectangle(0, 0, 3, 3), pixels)
            {
                DelayMilliseconds = delays[i],
                BlendMethod = FrameBlendMethod.Source,
                DisposeMethod = FrameDisposeMethod.None,
            });
        }

        var bitmap = new Bitmap(3, 3, PixelFormat.Format32bppArgb);
        bitmap.SetAnimationFrames(frames, loops);
        return bitmap;
    }

    /// <summary>A 4 x 1 animation whose frames are one opaque pixel each on a transparent canvas, replacing the canvas.</summary>
    private static Bitmap SpriteAnimation(params int[] opaqueX)
    {
        var frames = new List<AnimationFrame>();
        foreach (int x in opaqueX)
        {
            var pixels = new byte[4 * 4];
            pixels[x * 4] = 200; pixels[x * 4 + 1] = 30; pixels[x * 4 + 2] = 20; pixels[x * 4 + 3] = 255;
            frames.Add(new AnimationFrame(new Rectangle(0, 0, 4, 1), pixels)
            {
                DelayMilliseconds = 100,
                BlendMethod = FrameBlendMethod.Source,
                DisposeMethod = FrameDisposeMethod.None,
            });
        }

        var bitmap = new Bitmap(4, 1, PixelFormat.Format32bppArgb);
        bitmap.SetAnimationFrames(frames, 0);
        return bitmap;
    }

    [TestMethod]
    public void Gif_AnimationWithTransparentFrames_LeavesNoTrailAfterSave()
    {
        // Every frame is written as the whole canvas, so a frame that is left in place would show through the
        // transparent pixels of the next one: the sprite would paint a growing trail.
        using Bitmap source = SpriteAnimation(0, 1, 2, 3);
        using Bitmap decoded = Decode(Encode(source, ImageFormat.Gif));

        Assert.AreEqual(4, decoded.GetFrameCount(FrameDimension.Time));
        for (int frame = 0; frame < 4; frame++)
        {
            decoded.SelectActiveFrame(FrameDimension.Time, frame);
            for (int x = 0; x < 4; x++)
                Assert.AreEqual(x == frame ? 255 : 0, decoded.GetPixel(x, 0).A, $"frame {frame}, pixel {x}");
        }
    }

    [TestMethod]
    public void Gif_AnimationDisposal_ClearsOnlyBeforeTransparentFrames()
    {
        // Transparent frames need the previous frame cleared (2); opaque ones cover the canvas and keep the plain 1
        // that opaque animations were always written with. The last frame has no successor.
        using Bitmap sprite = SpriteAnimation(0, 1, 2);
        List<AnimationFrame> spriteFrames = Decode(Encode(sprite, ImageFormat.Gif)).GetAnimationFrames()!;
        CollectionAssert.AreEqual(
            new[] { FrameDisposeMethod.Background, FrameDisposeMethod.Background, FrameDisposeMethod.None },
            spriteFrames.ConvertAll(f => f.DisposeMethod));

        using Bitmap opaque = AnimatedBitmap(0, 100, 100, 100);
        List<AnimationFrame> opaqueFrames = Decode(Encode(opaque, ImageFormat.Gif)).GetAnimationFrames()!;
        Assert.IsTrue(opaqueFrames.TrueForAll(f => f.DisposeMethod == FrameDisposeMethod.None));
    }

    private static bool HasLoopExtension(byte[] gif) => System.Text.Encoding.ASCII.GetString(gif).Contains("NETSCAPE2.0");

    [TestMethod]
    public void Gif_AnimationThatPlaysOnce_HasNoLoopExtensionAndIsReadBackAsOnePlay()
    {
        // A GIF plays once unless a NETSCAPE2.0 extension says otherwise; a count of 1 there is read differently by different viewers.
        using Bitmap source = AnimatedBitmap(1, 100, 100);
        byte[] bytes = Encode(source, ImageFormat.Gif);
        Assert.IsFalse(HasLoopExtension(bytes));

        using Bitmap decoded = Decode(bytes);
        Assert.AreEqual(1, decoded.GetAnimationLoopCount(), "a GIF without the extension plays once");
        Assert.IsFalse(HasLoopExtension(Encode(decoded, ImageFormat.Gif)), "a play-once GIF became an endless one when it was saved again");
    }

    [TestMethod]
    public void Gif_AnimationThatLoopsForever_KeepsItsLoopExtension()
    {
        using Bitmap source = AnimatedBitmap(0, 100, 100);
        byte[] bytes = Encode(source, ImageFormat.Gif);
        Assert.IsTrue(HasLoopExtension(bytes));

        using Bitmap decoded = Decode(bytes);
        Assert.AreEqual(0, decoded.GetAnimationLoopCount());
        Assert.AreEqual(0, Decode(Encode(decoded, ImageFormat.Gif)).GetAnimationLoopCount());
    }

    [DataTestMethod]
    [DataRow("Gif")]
    [DataRow("Png")]
    public void Animations_KeepFramesDelaysAndLoopCountThroughSave(string formatName)
    {
        ImageFormat format = formatName == "Gif" ? ImageFormat.Gif : ImageFormat.Png;
        using Bitmap source = AnimatedBitmap(3, 100, 250, 40);

        // Saving must not move the source's active frame.
        source.SelectActiveFrame(FrameDimension.Time, 1);
        Color before = source.GetPixel(1, 1);

        using Bitmap decoded = Decode(Encode(source, format));

        Assert.AreEqual(before.ToArgb(), source.GetPixel(1, 1).ToArgb(), "the source's active frame changed");
        Assert.AreEqual(3, decoded.GetFrameCount(FrameDimension.Time));
        Assert.AreEqual(3, decoded.GetAnimationLoopCount());
        List<AnimationFrame> frames = decoded.GetAnimationFrames()!;
        Assert.AreEqual(100, frames[0].DelayMilliseconds);
        Assert.AreEqual(250, frames[1].DelayMilliseconds);
        Assert.AreEqual(40, frames[2].DelayMilliseconds);

        for (int i = 0; i < 3; i++)
        {
            source.SelectActiveFrame(FrameDimension.Time, i);
            decoded.SelectActiveFrame(FrameDimension.Time, i);
            AssertSamePixels(source, decoded, $"{formatName} frame {i}");
        }
    }
}
