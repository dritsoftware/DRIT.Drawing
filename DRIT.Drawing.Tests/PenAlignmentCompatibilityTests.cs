using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Imaging;
using DrawingPen = DRIT.Drawing.Pens.Pen;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// <see cref="PenAlignment.Inset"/> keeps the stroke of a closed figure inside the figure. Expected pictures were
    /// recorded from System.Drawing.Common 8.0 (aliased drawing).
    /// </summary>
    [TestClass]
    public class PenAlignmentCompatibilityTests
    {
        private static string Draw(float width, PenAlignment alignment)
        {
            using var bitmap = new Bitmap(30, 22);
            using var g = Graphics.FromImage(bitmap);
            using var pen = new DrawingPen(Color.Black, width) { Alignment = alignment };
            g.DrawRectangle(pen, 4, 4, 20, 12);
            var sb = new StringBuilder();
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++) sb.Append(bitmap.GetPixel(x, y).A == 0 ? '.' : '#');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        [TestMethod]
        public void InsetRectangle_StrokeLiesInsideTheRectangle()
        {
            string expected =
                "..............................\n" + "..............................\n" + "..............................\n" + "..............................\n" +
                "....####################......\n" + "....####################......\n" + "....####################......\n" +
                "....###..............###......\n" + "....###..............###......\n" + "....###..............###......\n" +
                "....###..............###......\n" + "....###..............###......\n" + "....###..............###......\n" +
                "....####################......\n" + "....####################......\n" + "....####################......\n" +
                "..............................\n" + "..............................\n" + "..............................\n" +
                "..............................\n" + "..............................\n" + "..............................\n";
            Assert.AreEqual(expected, Draw(3, PenAlignment.Inset));
        }

        [TestMethod]
        public void ThinInsetPen_IsDrawnLikeTheCentredOnePixelLine()
        {
            Assert.AreEqual(Draw(1, PenAlignment.Center), Draw(1, PenAlignment.Inset));
        }
    }
}
