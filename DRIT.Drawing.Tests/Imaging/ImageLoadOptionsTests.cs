using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

[TestClass]
public class ImageLoadOptionsTests
{
    private static byte[] TwoPageTiff(int w0, int h0, int w1, int h1)
    {
        using var first = new Bitmap(w0, h0);
        using var second = new Bitmap(w1, h1);
        using (var g = Graphics.FromImage(first)) g.Clear(Color.Red);
        using (var g = Graphics.FromImage(second)) g.Clear(Color.Blue);
        using var stream = new MemoryStream();
        first.Save(stream, ImageFormat.Tiff, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.MultiFrame) } });
        first.SaveAdd(second, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.LastFrame) } });
        return stream.ToArray();
    }

    private static byte[] Png(int w, int h)
    {
        using var bitmap = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.Lime);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    [TestMethod]
    public void OnLoad_ReadsEverythingAtOnce_SoTheStreamMayBeClosedAtOnce()
    {
        var stream = new MemoryStream(TwoPageTiff(10, 6, 8, 4));
        using var bitmap = new Bitmap(stream, new ImageLoadOptions());
        stream.Dispose();

        bitmap.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.AreEqual(8, bitmap.Width);
        Assert.AreEqual(Color.Blue.ToArgb(), bitmap.GetPixel(2, 2).ToArgb());
    }

    [TestMethod]
    public void OnDemand_ReadsALaterPageFromTheStream_AndFailsOnceTheStreamIsClosed()
    {
        var stream = new MemoryStream(TwoPageTiff(10, 6, 8, 4));
        using var bitmap = new Bitmap(stream, new ImageLoadOptions { CacheOption = ImageCacheOption.OnDemand });
        Assert.AreEqual(2, bitmap.GetFrameCount(FrameDimension.Page));
        Assert.AreEqual(10, bitmap.Width);

        bitmap.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.AreEqual(8, bitmap.Width);
        Assert.AreEqual(Color.Blue.ToArgb(), bitmap.GetPixel(2, 2).ToArgb());

        stream.Dispose();
        Assert.ThrowsException<ObjectDisposedException>(() => bitmap.SelectActiveFrame(FrameDimension.Page, 0));
        Assert.AreEqual(8, bitmap.Width, "the page that was selected stays");
    }

    [TestMethod]
    public void OnDemand_NeedsASeekableStream_AndLeavesASingleFrameImageAlone()
    {
        using var pipe = new NonSeekable(Png(5, 5));
        Assert.ThrowsException<ArgumentException>(() => new Bitmap(pipe, new ImageLoadOptions { CacheOption = ImageCacheOption.OnDemand }));

        var stream = new MemoryStream(Png(5, 5));
        using var bitmap = new Bitmap(stream, new ImageLoadOptions { CacheOption = ImageCacheOption.OnDemand });
        stream.Dispose();
        Assert.AreEqual(5, bitmap.Width);
    }

    [TestMethod]
    public void TheLimitsOfTheOptionsApply_AndBadDataKeepsTheCodecException()
    {
        var tight = new ImageLoadOptions { Limits = new ImageDecodeLimits(maxPixels: 10) };
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(Png(20, 20)), tight));
        Assert.ThrowsException<ArgumentNullException>(() => new Bitmap(new MemoryStream(Png(2, 2)), (ImageLoadOptions)null!));
    }

    [TestMethod]
    public void DecodeWidth_KeepsTheAspect_DecodeBoth_StretchesExactly()
    {
        using var byWidth = (Bitmap)Image.FromStream(new MemoryStream(Png(40, 20)), new ImageLoadOptions { DecodePixelWidth = 10 });
        Assert.AreEqual(10, byWidth.Width);
        Assert.AreEqual(5, byWidth.Height);

        using var byHeight = new Bitmap(new MemoryStream(Png(40, 20)), new ImageLoadOptions { DecodePixelHeight = 4 });
        Assert.AreEqual(8, byHeight.Width);

        using var both = new Bitmap(new MemoryStream(Png(40, 20)), new ImageLoadOptions { DecodePixelWidth = 7, DecodePixelHeight = 9 });
        Assert.AreEqual(7, both.Width);
        Assert.AreEqual(9, both.Height);
        Assert.AreEqual(Color.Lime.ToArgb(), both.GetPixel(3, 4).ToArgb());

        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new ImageLoadOptions { DecodePixelWidth = -1 });
    }

    [TestMethod]
    public void DecodeSize_AppliesToEveryPageOfAMultiPageFile()
    {
        var options = new ImageLoadOptions { DecodePixelWidth = 5 };
        using var bitmap = new Bitmap(new MemoryStream(TwoPageTiff(10, 6, 20, 8)), options);
        Assert.AreEqual(5, bitmap.Width);
        Assert.AreEqual(3, bitmap.Height);
        bitmap.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.AreEqual(5, bitmap.Width);
        Assert.AreEqual(2, bitmap.Height);
        Assert.AreEqual(Color.Blue.ToArgb(), bitmap.GetPixel(2, 1).ToArgb());
        bitmap.SelectActiveFrame(FrameDimension.Page, 0);
        Assert.AreEqual(3, bitmap.Height);
    }

    [TestMethod]
    public void DecodeSize_RefusesAnAnimation()
    {
        byte[] gif =
        {
            (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 1, 0, 1, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255,
            0x21, 0xF9, 4, 0, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0,
            0x21, 0xF9, 4, 0, 2, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 0x01, 0,
            0x3B,
        };
        using (var probe = new Bitmap(new MemoryStream(gif)))
            Assert.AreEqual(2, probe.GetFrameCount(FrameDimension.Time));
        Assert.ThrowsException<NotSupportedException>(() => new Bitmap(new MemoryStream(gif), new ImageLoadOptions { DecodePixelWidth = 2 }));
    }

    private static byte[] Jpeg(int w, int h, bool gray = false)
    {
        using var bitmap = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bitmap))
        {
            using var brush = new DRIT.Drawing.Drawing2D.LinearGradientBrush(new PointF(0, 0), new PointF(w, h), Color.Red, Color.Blue);
            g.FillRectangle(brush, 0, 0, w, h);
            using var white = new DRIT.Drawing.Brushes.SolidBrush(Color.White);
            g.FillRectangle(white, w / 4, h / 4, w / 2, h / 2);
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Jpeg);
        return stream.ToArray();
    }

    private static double MeanDifference(Bitmap a, Bitmap b)
    {
        Assert.AreEqual(a.Width, b.Width);
        Assert.AreEqual(a.Height, b.Height);
        double sum = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
            {
                Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                sum += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
            }
        return sum / (a.Width * a.Height * 3.0);
    }

    /// <summary>The picture at 1/factor, each pixel the mean of a factor x factor square: what the reduced transform computes.</summary>
    private static Bitmap BoxReduced(Bitmap full, int factor)
    {
        int w = (full.Width + factor - 1) / factor, h = (full.Height + factor - 1) / factor;
        var result = new Bitmap(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double r = 0, g = 0, b = 0; int n = 0;
                for (int yy = y * factor; yy < Math.Min(full.Height, (y + 1) * factor); yy++)
                    for (int xx = x * factor; xx < Math.Min(full.Width, (x + 1) * factor); xx++)
                    {
                        Color p = full.GetPixel(xx, yy);
                        r += p.R; g += p.G; b += p.B; n++;
                    }
                result.SetPixel(x, y, Color.FromArgb(255, (int)Math.Round(r / n), (int)Math.Round(g / n), (int)Math.Round(b / n)));
            }
        return result;
    }

    [DataTestMethod]
    [DataRow(8, 2)]    // an eighth in the transform
    [DataRow(16, 2)]   // a quarter
    [DataRow(32, 2)]   // a half
    public void AReducedJpegDecode_IsTheMeanOfTheBlocks(int width, int tolerance)
    {
        byte[] file = Jpeg(64, 48);
        using var full = new Bitmap(new MemoryStream(file));
        using var reference = BoxReduced(full, 64 / width);
        using var reduced = new Bitmap(new MemoryStream(file), new ImageLoadOptions { DecodePixelWidth = width });
        Assert.AreEqual(width, reduced.Width);
        Assert.AreEqual(48 * width / 64, reduced.Height);
        Assert.AreEqual(ImageFormat.Jpeg, reduced.RawFormat);
        double mean = MeanDifference(reference, reduced);
        Assert.IsTrue(mean <= tolerance, "mean difference " + mean);
    }

    [DataTestMethod]
    [DataRow(16)] // a quarter
    [DataRow(32)] // a half
    public void AReducedJpegDecode_OfASteepRamp_HasNoZigzag(int width)
    {
        // a ramp of 4 levels per pixel puts energy in every horizontal frequency of the block: using only the lowest coefficients gave steps of 5 and 15 in turn
        byte[] file;
        using (var ramp = new Bitmap(64, 16))
        {
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 64; x++)
                    ramp.SetPixel(x, y, Color.FromArgb(255, x * 4, 128, 255 - x * 4));
            using var stream = new MemoryStream();
            using (var parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(Encoder.Quality, 100L);
                ramp.Save(stream, ImageFormat.Jpeg, parameters);
            }
            file = stream.ToArray();
        }
        using var full = new Bitmap(new MemoryStream(file));
        using var reference = BoxReduced(full, 64 / width);
        using var reduced = new Bitmap(new MemoryStream(file), new ImageLoadOptions { DecodePixelWidth = width });
        for (int x = 0; x < width; x++)
            Assert.IsTrue(Math.Abs(reference.GetPixel(x, 3).R - reduced.GetPixel(x, 3).R) <= 2, "column " + x + ": " + reference.GetPixel(x, 3).R + " against " + reduced.GetPixel(x, 3).R);
    }

    [DataTestMethod]
    [DataRow(20, 15)]  // a quarter, then resized
    [DataRow(64, 48)]  // the size of the file
    [DataRow(100, 75)] // larger than the file: decoded in full and enlarged
    public void AJpegDecodedToAnyOtherSize_LooksLikeTheFullDecodeResized(int width, int height)
    {
        byte[] file = Jpeg(64, 48);
        using var full = new Bitmap(new MemoryStream(file));
        using var reference = DRIT.Drawing.ImageTools.ImageOps.Resize(full, width, height);
        using var reduced = new Bitmap(new MemoryStream(file), new ImageLoadOptions { DecodePixelWidth = width });
        Assert.AreEqual(width, reduced.Width);
        Assert.AreEqual(height, reduced.Height);
        double mean = MeanDifference(reference, reduced);
        Assert.IsTrue(mean < 8, "mean difference " + mean);
    }

    [TestMethod]
    public void AReducedJpegDecode_NeverBuildsTheFullPlanes()
    {
        // a component plane of the full decode is 3 MB: over this limit; the planes of an eighth are 47 KB
        byte[] file = Jpeg(2000, 1500);
        var limits = new ImageDecodeLimits(maxDecodedBytes: 2L * 1024 * 1024);
        using var thumbnail = new Bitmap(new MemoryStream(file), new ImageLoadOptions { DecodePixelWidth = 250, Limits = limits });
        Assert.AreEqual(250, thumbnail.Width);
        Assert.AreEqual(188, thumbnail.Height);
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(file), new ImageLoadOptions { Limits = limits }));
    }

    private sealed class NonSeekable : MemoryStream
    {
        public NonSeekable(byte[] data) : base(data) { }
        public override bool CanSeek => false;
    }
}
