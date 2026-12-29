using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>Text on whole pixels is blended from the cached coverage of each glyph: the pixels are those of filling the outlines.</summary>
    [TestClass]
    public class GlyphMaskTests
    {
        private const string Sample = "The quick brown fox jumps over the lazy dog 0123456789 fi AV \u00C9\u00F1";

        private static Bitmap Draw(bool masks, TextRenderingHint hint, SmoothingMode smoothing, string family, float em, FontStyle style, Color color, float x, Action<Graphics>? setup = null)
        {
            var bitmap = new Bitmap(520, 70);
            using var g = Graphics.FromImage(bitmap);
            g.GlyphMasksDisabled = !masks;
            g.TextRenderingHint = hint;
            g.SmoothingMode = smoothing;
            setup?.Invoke(g);
            using var font = new Drawing.Text.Font(family, em, style, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            g.DrawString(Sample, font, brush, x, 5.4f);
            return bitmap;
        }

        private static void AssertSamePixels(Bitmap expected, Bitmap actual)
        {
            int inked = 0, different = 0, worst = 0;
            for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++)
                {
                    Color a = expected.GetPixel(x, y), b = actual.GetPixel(x, y);
                    if (a.A != 0) inked++;
                    int d = Math.Max(Math.Max(Math.Abs(a.A - b.A), Math.Abs(a.R - b.R)), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                    if (d != 0) { different++; worst = Math.Max(worst, d); }
                }
            Assert.IsTrue(inked > 100, "nothing was drawn");
            // a glyph is rasterized at the origin and shifted, so a sample on the edge of a shape can fall on the other side by the rounding of a float
            Assert.IsTrue(different <= inked / 500, $"{different} of {inked} pixels differ, by up to {worst}");
            Assert.IsTrue(worst <= 40, $"a pixel differs by {worst}");
        }

        [TestMethod]
        [DataRow(TextRenderingHint.SystemDefault, SmoothingMode.None, "Arial", 14f, FontStyle.Regular)]
        [DataRow(TextRenderingHint.SystemDefault, SmoothingMode.AntiAlias, "Arial", 14f, FontStyle.Regular)]
        [DataRow(TextRenderingHint.AntiAliasGridFit, SmoothingMode.None, "Times New Roman", 11.5f, FontStyle.Italic)]
        [DataRow(TextRenderingHint.ClearTypeGridFit, SmoothingMode.None, "Segoe UI", 9f, FontStyle.Bold)]
        [DataRow(TextRenderingHint.SingleBitPerPixelGridFit, SmoothingMode.AntiAlias, "Arial", 20f, FontStyle.Regular)]
        [DataRow(TextRenderingHint.SingleBitPerPixel, SmoothingMode.None, "Arial", 33f, FontStyle.Regular)]
        public void CachedCoverage_GivesTheSamePixelsAsFillingTheOutlines(TextRenderingHint hint, SmoothingMode smoothing, string family, float em, FontStyle style)
        {
            var color = Color.FromArgb(200, 20, 40, 160);
            using var filled = Draw(false, hint, smoothing, family, em, style, color, 3.37f);
            using var cached = Draw(true, hint, smoothing, family, em, style, color, 3.37f);
            AssertSamePixels(filled, cached);
        }

        [TestMethod]
        public void CachedCoverage_FollowsTheClipAndATranslation()
        {
            Action<Graphics> setup = g =>
            {
                g.SetClip(new Rectangle(40, 10, 150, 40));
                g.TranslateTransform(0.4f, 0.7f);
            };
            using var filled = Draw(false, TextRenderingHint.SystemDefault, SmoothingMode.None, "Arial", 16f, FontStyle.Regular, Color.Black, 5f, setup);
            using var cached = Draw(true, TextRenderingHint.SystemDefault, SmoothingMode.None, "Arial", 16f, FontStyle.Regular, Color.Black, 5f, setup);
            AssertSamePixels(filled, cached);
            Assert.AreEqual(0, cached.GetPixel(30, 20).A);   // left of the clip
        }

        [TestMethod]
        public void CachedCoverage_IsNotUsedWhenTheTextIsScaled()
        {
            // a scale makes the text no longer sit on whole pixels of the same shape: both ways go through the outline
            Action<Graphics> setup = g => g.ScaleTransform(1.5f, 1.5f);
            using var filled = Draw(false, TextRenderingHint.SystemDefault, SmoothingMode.None, "Arial", 12f, FontStyle.Regular, Color.Black, 3f, setup);
            using var cached = Draw(true, TextRenderingHint.SystemDefault, SmoothingMode.None, "Arial", 12f, FontStyle.Regular, Color.Black, 3f, setup);
            AssertSamePixels(filled, cached);
        }

        // ── The AntiAlias hint: exact positions, kept at the sample positions inside a pixel ──

        private static Bitmap DrawGlyph(bool masks, float x, float y)
        {
            var bitmap = new Bitmap(40, 40);
            using var g = Graphics.FromImage(bitmap);
            g.GlyphMasksDisabled = !masks;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using var font = new Drawing.Text.Font("Arial", 20f, FontStyle.Regular, GraphicsUnit.Pixel);
            using var black = new SolidBrush(Color.Black);
            g.DrawString("I", font, black, x, y, StringFormat.GenericTypographic);
            return bitmap;
        }

        private static bool Same(Bitmap a, Bitmap b)
        {
            for (int y = 0; y < a.Height; y++)
                for (int x = 0; x < a.Width; x++)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y))
                        return false;
            return true;
        }

        private static string Signature(Bitmap bitmap)
        {
            var text = new System.Text.StringBuilder();
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                    text.Append(bitmap.GetPixel(x, y).A).Append(',');
            return text.ToString();
        }

        [TestMethod]
        public void AntiAliasHint_KeepsPositionsAtEighthsAcrossAndQuartersDown_AsGdiPlusDoes()
        {
            // moving the text through one pixel in 64 steps gives eight different pictures across and four down (GDI+ does the same)
            var across = new System.Collections.Generic.HashSet<string>();
            var down = new System.Collections.Generic.HashSet<string>();
            for (int step = 0; step < 64; step++)
            {
                using (var bitmap = DrawGlyph(true, 10f + step / 64f, 10f))
                    across.Add(Signature(bitmap));
                using (var bitmap = DrawGlyph(true, 10f, 10f + step / 64f))
                    down.Add(Signature(bitmap));
            }
            Assert.AreEqual(8, across.Count);
            Assert.IsTrue(down.Count == 4 || down.Count == 5, $"{down.Count} pictures down");   // five when the baseline is not on a quarter: the first and last cell look alike but sit a pixel apart
        }

        [TestMethod]
        public void AntiAliasHint_CachedGlyphsAreCloseToTheExactFill()
        {
            using var exact = DrawGlyph(false, 10.37f, 10.61f);
            using var cached = DrawGlyph(true, 10.37f, 10.61f);

            // a glyph moved by less than a sample changes the coverage of the pixels on its edges by up to a sample row or column
            long sum = 0; int inked = 0, worst = 0;
            for (int y = 0; y < exact.Height; y++)
                for (int x = 0; x < exact.Width; x++)
                {
                    Color a = exact.GetPixel(x, y), b = cached.GetPixel(x, y);
                    if (a.A != 0 || b.A != 0) inked++;
                    int d = Math.Abs(a.A - b.A);
                    sum += d;
                    worst = Math.Max(worst, d);
                }
            Assert.IsTrue(inked > 20);
            Assert.IsTrue(sum / (double)inked < 40, $"mean difference {sum / (double)inked:F1}");
            Assert.IsTrue(worst <= 128, $"worst difference {worst}");
        }
    }
}
