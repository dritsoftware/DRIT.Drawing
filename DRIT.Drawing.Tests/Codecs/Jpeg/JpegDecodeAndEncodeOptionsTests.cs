using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs.Jpeg;

[TestClass]
public sealed class JpegDecodeAndEncodeOptionsTests
{
    private static byte[] ProgressiveFile() => new ProgressiveJpegBuilder(120, 90, 3, true, 41).Build();

    private static byte[] Cut(byte[] file, int length) => file.AsSpan(0, length).ToArray();

    private static Bitmap Load(byte[] bytes, ImageLoadOptions? options = null)
        => options == null ? new Bitmap(new MemoryStream(bytes)) : new Bitmap(new MemoryStream(bytes), options);

    // ── truncated progressive files ──────────────────────────────────────────

    [TestMethod]
    public void ProgressiveJpeg_ThatIsComplete_HasNoWarnings()
    {
        using Bitmap bitmap = Load(ProgressiveFile());
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
    }

    [TestMethod]
    public void ProgressiveJpeg_CutShort_StillLoads_AndSaysSo()
    {
        byte[] file = ProgressiveFile();
        using Bitmap bitmap = Load(Cut(file, file.Length * 6 / 10));
        Assert.AreEqual(120, bitmap.Width);
        Assert.IsTrue(bitmap.DecodeWarnings.Count > 0, "a truncated progressive JPEG decoded without a word");
        StringAssert.Contains(string.Join(" ", bitmap.DecodeWarnings), "JPEG");
    }

    [TestMethod]
    public void ProgressiveJpeg_WithoutItsEndMarker_LoadsWithAWarning()
    {
        byte[] file = ProgressiveFile();
        Assert.AreEqual(0xFF, file[file.Length - 2]);
        Assert.AreEqual(0xD9, file[file.Length - 1]);
        using Bitmap bitmap = Load(Cut(file, file.Length - 2));
        Assert.IsTrue(bitmap.DecodeWarnings.Count > 0);
    }

    [TestMethod]
    public void StrictLoad_RefusesAProgressiveJpegThatIsCutShort()
    {
        byte[] file = ProgressiveFile();
        byte[] cut = Cut(file, file.Length * 6 / 10);
        Assert.ThrowsException<InvalidDataException>(() => Load(cut, new ImageLoadOptions { Strict = true }));
        Assert.ThrowsException<InvalidDataException>(() => Load(Cut(file, file.Length - 2), new ImageLoadOptions { Strict = true }));
    }

    [TestMethod]
    public void StrictLoad_AcceptsAFileThatIsComplete()
    {
        using Bitmap bitmap = Load(ProgressiveFile(), new ImageLoadOptions { Strict = true });
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
    }

    [TestMethod]
    public void StrictLoad_DoesNotLeakIntoTheNextLoadOnTheSameThread()
    {
        byte[] file = ProgressiveFile();
        byte[] cut = Cut(file, file.Length * 6 / 10);
        Assert.ThrowsException<InvalidDataException>(() => Load(cut, new ImageLoadOptions { Strict = true }));
        using Bitmap lenient = Load(cut);
        Assert.IsTrue(lenient.DecodeWarnings.Count > 0);
        using Bitmap explicitlyLenient = Load(cut, new ImageLoadOptions { Strict = false });
        Assert.AreEqual(120, explicitlyLenient.Width);
    }

    [TestMethod]
    public void Warnings_SurviveAReducedSizeDecodeAndAClone()
    {
        byte[] file = ProgressiveFile();
        using Bitmap small = Load(Cut(file, file.Length * 6 / 10), new ImageLoadOptions { DecodePixelWidth = 30 });
        Assert.AreEqual(30, small.Width);
        Assert.IsTrue(small.DecodeWarnings.Count > 0);
        using Bitmap clone = (Bitmap)small.Clone();
        Assert.AreEqual(small.DecodeWarnings.Count, clone.DecodeWarnings.Count);
    }

    [TestMethod]
    public void BitmapsThatWereNotLoaded_HaveNoWarnings()
    {
        using var bitmap = new Bitmap(4, 4);
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
    }

    // ── alpha on the way to a JPEG ───────────────────────────────────────────

    private static Bitmap Sheet(int alpha, Color colour)
    {
        var bitmap = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                bitmap.SetPixel(x, y, Color.FromArgb(alpha, colour.R, colour.G, colour.B));
        return bitmap;
    }

    private static Color Jpeg(Bitmap source, Color? background)
    {
        using var stream = new MemoryStream();
        var parameters = new EncoderParameters(background.HasValue ? 2 : 1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 100L);
        if (background.HasValue)
            parameters.Param[1] = new EncoderParameter(Encoder.Background, (long)background.Value.ToArgb());
        source.Save(stream, ImageFormat.Jpeg, parameters);
        stream.Position = 0;
        using var decoded = new Bitmap(stream);
        return decoded.GetPixel(8, 8);
    }

    private static void AssertNear(Color expected, Color actual, int tolerance = 3)
    {
        Assert.IsTrue(Math.Abs(expected.R - actual.R) <= tolerance && Math.Abs(expected.G - actual.G) <= tolerance
                      && Math.Abs(expected.B - actual.B) <= tolerance, $"expected {expected} but found {actual}");
    }

    [TestMethod]
    public void Jpeg_TransparentPicture_IsCompositedOntoTheBackground()
    {
        using Bitmap transparent = Sheet(0, Color.FromArgb(255, 0, 0, 0));
        AssertNear(Color.FromArgb(255, 255, 255, 255), Jpeg(transparent, Color.White));
        AssertNear(Color.FromArgb(255, 10, 120, 200), Jpeg(transparent, Color.FromArgb(255, 10, 120, 200)));
    }

    [TestMethod]
    public void Jpeg_TranslucentPicture_IsBlendedWithTheBackground()
    {
        using Bitmap half = Sheet(128, Color.FromArgb(255, 255, 0, 0));
        // 128/255 red over white: (255, 127, 127)
        AssertNear(Color.FromArgb(255, 255, 127, 127), Jpeg(half, Color.White));
        // over black: (128, 0, 0)
        AssertNear(Color.FromArgb(255, 128, 0, 0), Jpeg(half, Color.Black));
    }

    [TestMethod]
    public void Jpeg_OpaquePicture_IsNotChangedByTheBackground()
    {
        using Bitmap opaque = Sheet(255, Color.FromArgb(255, 30, 160, 90));
        AssertNear(Color.FromArgb(255, 30, 160, 90), Jpeg(opaque, Color.White));
    }

    [TestMethod]
    public void Jpeg_WithoutABackground_DropsTheAlphaAsBefore()
    {
        using Bitmap transparent = Sheet(0, Color.FromArgb(255, 40, 80, 120));
        AssertNear(Color.FromArgb(255, 40, 80, 120), Jpeg(transparent, null));
    }

    [TestMethod]
    public void Jpeg_BackgroundOnAPictureWithoutAlpha_ChangesNothing()
    {
        using var bitmap = new Bitmap(16, 16, PixelFormat.Format24bppRgb);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                bitmap.SetPixel(x, y, Color.FromArgb(255, x * 10, y * 10, 77));
        byte[] Save(bool withBackground)
        {
            using var stream = new MemoryStream();
            var parameters = new EncoderParameters(withBackground ? 2 : 1);
            parameters.Param[0] = new EncoderParameter(Encoder.Quality, 90L);
            if (withBackground) parameters.Param[1] = new EncoderParameter(Encoder.Background, (long)Color.Red.ToArgb());
            bitmap.Save(stream, ImageFormat.Jpeg, parameters);
            return stream.ToArray();
        }
        CollectionAssert.AreEqual(Save(false), Save(true));
    }

    [TestMethod]
    public void Jpeg_SixtyFourBitPictureWithAlpha_IsComposited()
    {
        using var bitmap = new Bitmap(16, 16, PixelFormat.Format64bppArgb);
        // transparent black: every word 0 except nothing
        Color pixel = Jpeg(bitmap, Color.White);
        AssertNear(Color.FromArgb(255, 255, 255, 255), pixel);
    }
}
