using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Rendering;

/// <summary>
/// The compositing quality chooses how translucent colours are mixed: <c>HighQuality</c> and <c>GammaCorrected</c> mix them as linear light (50 % black over white
/// is 187), the other values on the sRGB numbers (127). The expected numbers are what GDI+ produces.
/// </summary>
[TestClass]
public class CompositingQualityTests
{
    private static Color Fill(CompositingQuality quality, Color background, Color paint)
    {
        using var bitmap = new Bitmap(4, 4);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(background);
            g.CompositingQuality = quality;
            using var brush = new SolidBrush(paint);
            g.FillRectangle(brush, 0, 0, 4, 4);
        }

        return bitmap.GetPixel(1, 1);
    }

    [DataTestMethod]
    [DataRow(CompositingQuality.Default, 127)]
    [DataRow(CompositingQuality.HighSpeed, 127)]
    [DataRow(CompositingQuality.AssumeLinear, 127)]
    [DataRow(CompositingQuality.HighQuality, 187)]
    [DataRow(CompositingQuality.GammaCorrected, 187)]
    public void HalfBlackOverWhite_IsMixedAsTheQualityDemands(CompositingQuality quality, int expected)
    {
        Color result = Fill(quality, Color.White, Color.FromArgb(128, 0, 0, 0));

        Assert.AreEqual(expected, result.R, 1);
        Assert.AreEqual(result.R, result.G);
        Assert.AreEqual(result.R, result.B);
    }

    [TestMethod]
    public void LinearLightMixing_AgreesWithGdiPlusOnColours()
    {
        // from System.Drawing.Common 8: red 50 % over blue is (188,0,187), (250,20,60) at 25 % over (100,150,200) is (157,132,178)
        Color a = Fill(CompositingQuality.HighQuality, Color.Blue, Color.FromArgb(128, 255, 0, 0));
        Color b = Fill(CompositingQuality.GammaCorrected, Color.FromArgb(255, 100, 150, 200), Color.FromArgb(64, 250, 20, 60));

        Assert.AreEqual(188, a.R, 1); Assert.AreEqual(0, a.G, 1); Assert.AreEqual(187, a.B, 1);
        Assert.AreEqual(157, b.R, 1); Assert.AreEqual(132, b.G, 1); Assert.AreEqual(178, b.B, 1);
    }

    [TestMethod]
    public void AnOpaqueColour_IsTheSameInEveryQuality()
    {
        foreach (CompositingQuality quality in Enum.GetValues(typeof(CompositingQuality)))
            Assert.AreEqual(Color.FromArgb(255, 30, 120, 220).ToArgb(), Fill(quality, Color.White, Color.FromArgb(255, 30, 120, 220)).ToArgb(), quality.ToString());
    }

    [TestMethod]
    public void TheQualityOfOneGraphics_DoesNotLeakToTheNextOneOnTheSameBitmap()
    {
        using var bitmap = new Bitmap(4, 4);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.White);
        }

        using (var g = Graphics.FromImage(bitmap))
        using (var brush = new SolidBrush(Color.FromArgb(128, 0, 0, 0)))
            g.FillRectangle(brush, 0, 0, 4, 4);

        Assert.AreEqual(127, bitmap.GetPixel(1, 1).R, 1);
    }

    [TestMethod]
    public void ATranslucentImageDrawnAtHighQuality_IsMixedAsLight()
    {
        using var overlay = new Bitmap(4, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                overlay.SetPixel(x, y, Color.FromArgb(128, 0, 0, 0));
        using var target = new Bitmap(4, 4);
        using (var g = Graphics.FromImage(target))
        {
            g.Clear(Color.White);
            g.CompositingQuality = CompositingQuality.GammaCorrected;
            g.DrawImage(overlay, new Rectangle(0, 0, 4, 4));
        }

        Assert.AreEqual(187, target.GetPixel(1, 1).R, 1);
    }
}
