using System;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Text
{
    using Font = DRIT.Drawing.Text.Font;
    using FontFamily = DRIT.Drawing.Text.FontFamily;
    using StringFormat = DRIT.Drawing.Text.StringFormat;

    [TestClass]
    public class MeasureTextTests
    {
        private static Graphics NewGraphics(out Bitmap bitmap)
        {
            bitmap = new Bitmap(100, 50);
            return Graphics.FromImage(bitmap);
        }

        [TestMethod]
        public void Width_IsTheTypographicAdvance_AndHeightIsTheLineSpacing()
        {
            using var g = NewGraphics(out var bitmap);
            using var _ = bitmap;
            using var font = new Font("Arial", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

            SizeF measured = g.MeasureText("hello", font);
            SizeF typographic = g.MeasureString("hello", font, new SizeF(1000f, 1000f), StringFormat.GenericTypographic);

            Assert.AreEqual(typographic.Width, measured.Width, 0.01f, "the width is the one without the GDI+ padding");
            Assert.AreEqual(font.GetHeight(g.DpiY), measured.Height, 0.001f, "the height is one line of the font's line spacing");
            Assert.IsTrue(measured.Width < g.MeasureString("hello", font).Width, "the default measure is wider");
        }

        [TestMethod]
        public void Wrapping_AddsLines_AndNeverExceedsTheWidth()
        {
            using var g = NewGraphics(out var bitmap);
            using var _ = bitmap;
            using var font = new Font("Arial", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            const string text = "The quick brown fox jumps over the lazy dog";

            SizeF one = g.MeasureText(text, font);
            SizeF wrapped = g.MeasureText(text, font, 80f);
            float line = font.GetHeight(g.DpiY);

            Assert.AreEqual(line, one.Height, 0.001f);
            Assert.IsTrue(wrapped.Width <= 80f + 0.01f, "wrapped width " + wrapped.Width);
            Assert.IsTrue(wrapped.Height >= 3 * line - 0.01f, "wrapped height " + wrapped.Height);
            Assert.AreEqual(0f, (wrapped.Height / line) - Math.Round(wrapped.Height / line), 0.001f, "a whole number of lines");
        }

        [TestMethod]
        public void LineBreaks_StartNewLines()
        {
            using var g = NewGraphics(out var bitmap);
            using var _ = bitmap;
            using var font = new Font("Arial", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

            SizeF size = g.MeasureText("one\nsecond line", font);
            Assert.AreEqual(2f * font.GetHeight(g.DpiY), size.Height, 0.01f);
            Assert.AreEqual(g.MeasureText("second line", font).Width, size.Width, 0.01f, "the widest line");
        }

        [TestMethod]
        public void TrailingSpaces_AreNotMeasured()
        {
            using var g = NewGraphics(out var bitmap);
            using var _ = bitmap;
            using var font = new Font("Arial", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

            Assert.AreEqual(g.MeasureText("hello", font).Width, g.MeasureText("hello   ", font).Width, 0.01f);
            Assert.IsTrue(g.MeasureText("a b", font).Width > g.MeasureText("ab", font).Width, "spaces inside a line count");
        }

        [TestMethod]
        public void EmptyText_HasNoSize_AndBadArgumentsThrow()
        {
            using var g = NewGraphics(out var bitmap);
            using var _ = bitmap;
            using var font = new Font("Arial", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

            Assert.AreEqual(SizeF.Empty, g.MeasureText("", font));
            Assert.ThrowsException<ArgumentNullException>(() => g.MeasureText(null!, font));
            Assert.ThrowsException<ArgumentNullException>(() => g.MeasureText("a", null!));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => g.MeasureText("a", font, 0f));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => g.MeasureText("a", font, float.NaN));
        }

        [TestMethod]
        public void FontFamilyLineMetrics_FollowTheCellAndTheGap()
        {
            using var family = new FontFamily("Arial");
            double lineSpacing = family.GetLineSpacingInEm(FontStyle.Regular);
            double baseline = family.GetBaselineInEm(FontStyle.Regular);
            double ascent = (double)family.GetCellAscent(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular);
            double descent = (double)family.GetCellDescent(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular);

            Assert.AreEqual((double)family.GetLineSpacing(FontStyle.Regular) / family.GetEmHeight(FontStyle.Regular), lineSpacing, 1e-9);
            Assert.IsTrue(baseline >= ascent, "the baseline is below the top of the cell by half of the line gap");
            Assert.AreEqual(ascent + (lineSpacing - ascent - descent) / 2.0, baseline, 1e-3);
            Assert.IsTrue(baseline < lineSpacing);
        }
    }
}
