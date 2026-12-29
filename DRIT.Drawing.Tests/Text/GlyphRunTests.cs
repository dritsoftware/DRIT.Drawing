using System;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;
using FontStyle = DRIT.Drawing.Enums.FontStyle;
using TextFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Tests.Text;

[TestClass]
public class GlyphRunTests
{
    private static TextFont Arial() => new TextFont(new FontFamily("Arial"), 12f);

    [TestMethod]
    public void FromText_UsesTheAdvancesOfTheFont_InTheUnitsOfTheEmSize()
    {
        var run = GlyphRun.FromText("AB", Arial(), 20f, new PointF(10, 40));
        Assert.AreEqual(2, run.GlyphIndices.Length);
        Assert.IsTrue(run.GlyphIndices.All(g => g != 0));
        // Arial: "A" is 1366 units and "B" 1366 units of 2048
        Assert.AreEqual(13.34f, run.AdvanceWidths[0], 0.01f);
        Assert.AreEqual(13.34f, run.AdvanceWidths[1], 0.01f);
        Assert.AreEqual(run.AdvanceWidths.Sum(), run.Width, 1e-4f);
        Assert.AreEqual(run.AdvanceWidths[0] * 2, new GlyphRun(Arial(), 40f, run.GlyphIndices, default).AdvanceWidths[0], 0.02f, "double the em size, double the advance");
    }

    [TestMethod]
    public void AnUnknownCharacterIsGlyphZero_AndASurrogatePairIsOneGlyph()
    {
        var unknown = GlyphRun.FromText("\uE000", Arial(), 10f, default);
        Assert.AreEqual(0, unknown.GlyphIndices[0]);
        var pair = GlyphRun.FromText("a\U0001F600b", Arial(), 10f, default);
        Assert.AreEqual(3, pair.GlyphIndices.Length);
    }

    [TestMethod]
    public void AGlyphOffset_MovesTheGlyphRightAndUp()
    {
        var plain = new GlyphRun(Arial(), 20f, new ushort[] { 36 }, new PointF(10, 40));
        var moved = new GlyphRun(Arial(), 20f, new ushort[] { 36 }, new PointF(10, 40), glyphOffsets: new[] { new PointF(3, 5) });
        RectangleF a = plain.ComputeInkBounds(), b = moved.ComputeInkBounds();
        Assert.AreEqual(a.X + 3, b.X, 1e-3f);
        Assert.AreEqual(a.Y - 5, b.Y, 1e-3f, "a positive vertical offset is up, as in WPF");
        Assert.AreEqual(a.Width, b.Width, 1e-3f);
        Assert.IsTrue(a.Y < 0 && a.Bottom <= 0.5f, "the capital A sits on the baseline: " + a);
    }

    [TestMethod]
    public void TheAdvancesAreWhereTheNextGlyphStarts()
    {
        var tight = new GlyphRun(Arial(), 20f, new ushort[] { 36, 36 }, default, new[] { 10f, 10f });
        var wide = new GlyphRun(Arial(), 20f, new ushort[] { 36, 36 }, default, new[] { 30f, 10f });
        Assert.AreEqual(tight.ComputeInkBounds().Width + 20f, wide.ComputeInkBounds().Width, 0.01f);
    }

    [TestMethod]
    public void DrawGlyphs_FillsTheOutlinesOfTheRun()
    {
        var run = GlyphRun.FromText("Hi", Arial(), 24f, new PointF(4, 28));
        using var bitmap = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawGlyphs(DRIT.Drawing.Brushes.Brushes.Black, run);
        }
        using var viaPath = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(viaPath))
        using (var path = run.BuildPath())
        {
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.FillPath(DRIT.Drawing.Brushes.Brushes.Black, path);
        }
        var comparison = DRIT.Drawing.ImageTools.BitmapComparer.Compare(bitmap, viaPath);
        Assert.IsTrue(comparison.IsMatch, comparison.ToString());

        int dark = 0;
        for (int y = 0; y < 40; y++) for (int x = 0; x < 60; x++) if (bitmap.GetPixel(x, y).R < 100) dark++;
        Assert.IsTrue(dark > 80, "ink was drawn: " + dark);
        Assert.IsTrue(bitmap.GetPixel(2, 2).R > 250, "and only there");
    }

    [TestMethod]
    public void ArgumentsAreChecked()
    {
        Assert.ThrowsException<ArgumentException>(() => new GlyphRun(Arial(), 10f, new ushort[0], default));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => new GlyphRun(Arial(), 0f, new ushort[] { 1 }, default));
        Assert.ThrowsException<ArgumentException>(() => new GlyphRun(Arial(), 10f, new ushort[] { 1, 2 }, default, new[] { 1f }));
        Assert.ThrowsException<ArgumentException>(() => new GlyphRun(Arial(), 10f, new ushort[] { 1 }, default, glyphOffsets: new PointF[2]));
        using var bitmap = new Bitmap(4, 4);
        using var g = Graphics.FromImage(bitmap);
        Assert.ThrowsException<ArgumentNullException>(() => g.DrawGlyphs(null!, GlyphRun.FromText("a", Arial(), 5f, default)));
    }
}
