using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Where GDI+ puts the text of <c>DrawString</c>: the baseline of the first line is one cell ascent (the OS/2 win ascent, not the hhea ascender)
    /// below the top of the layout rectangle, and the lines are one line spacing apart. The test font has a win ascent of 2233 and an hhea ascender of
    /// 1974 units in an em of 2000, so the two rules are 10 pixels apart at 40 pixels.
    /// </summary>
    [TestClass]
    public class TextBaselineTests
    {
        private const float EmPixels = 40f;
        private const float Top = 10f;

        private static int LowestDarkRow(Bitmap bitmap, int fromRow = 0, int toRow = int.MaxValue)
        {
            int lowest = -1;
            for (int y = fromRow; y < Math.Min(bitmap.Height, toRow); y++)
                for (int x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y).R < 128) { lowest = y; break; }
            return lowest;
        }

        [TestMethod]
        public void DrawString_PutsTheBaselineOneCellAscentBelowTheTopOfTheRectangle()
        {
            using var fonts = new PrivateFontCollection();
            fonts.AddFontFile(TestFont.Path);
            using var family = fonts.Families[0];
            using var font = new Drawing.Text.Font(family, EmPixels, FontStyle.Regular, GraphicsUnit.Pixel);
            using var bitmap = new Bitmap(120, 100);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            using var brush = new SolidBrush(Color.Black);
            g.DrawString("H", font, brush, new RectangleF(10, Top, 100, 80), StringFormat.GenericTypographic);

            double cellAscent = family.GetCellAscent(FontStyle.Regular) * EmPixels / family.GetEmHeight(FontStyle.Regular);
            double hheaAscent = 1974.0 * EmPixels / 2000.0;
            int bottom = LowestDarkRow(bitmap);

            Assert.IsTrue(Math.Abs(bottom + 1 - (Top + cellAscent)) <= 1.0, $"the letter ends on row {bottom}, the baseline is {Top + cellAscent}");
            Assert.IsTrue(bottom + 1 > Top + hheaAscent + 5, "the baseline is not the one of the hhea ascender");
        }

        [TestMethod]
        public void DrawString_PutsTheLinesOneLineSpacingApart()
        {
            using var fonts = new PrivateFontCollection();
            fonts.AddFontFile(TestFont.Path);
            using var family = fonts.Families[0];
            using var font = new Drawing.Text.Font(family, EmPixels, FontStyle.Regular, GraphicsUnit.Pixel);
            using var bitmap = new Bitmap(120, 220);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            using var brush = new SolidBrush(Color.Black);
            g.DrawString("H\nH", font, brush, new RectangleF(10, Top, 100, 200), StringFormat.GenericTypographic);

            double spacing = family.GetLineSpacing(FontStyle.Regular) * EmPixels / family.GetEmHeight(FontStyle.Regular);
            double cellAscent = family.GetCellAscent(FontStyle.Regular) * EmPixels / family.GetEmHeight(FontStyle.Regular);
            int firstBottom = LowestDarkRow(bitmap, 0, (int)(Top + cellAscent + 8));
            int secondBottom = LowestDarkRow(bitmap);

            Assert.IsTrue(Math.Abs(secondBottom - firstBottom - spacing) <= 1.5, $"rows {firstBottom} and {secondBottom}, line spacing {spacing}");
        }
    }
}
