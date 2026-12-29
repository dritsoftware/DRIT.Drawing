using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>A gradient brush with gamma correction on mixes the two colours as light, the way GDI+ does: the values were measured with System.Drawing.</summary>
    [TestClass]
    public class GradientGammaTests
    {
        [TestMethod]
        public void LinearGradient_WithGammaCorrection_MixesBothEndsAsLight()
        {
            using var bitmap = new Bitmap(256, 10);
            using var g = Graphics.FromImage(bitmap);
            using var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(256, 0), Color.FromArgb(255, 100, 50, 200), Color.FromArgb(255, 250, 200, 20)) { GammaCorrection = true };
            g.FillRectangle(brush, 0, 0, 256, 10);

            // GDI+: x = 64 -> (155, 113, 176), 128 -> (193, 149, 146), 192 -> (224, 177, 108)
            (int X, int R, int G, int B)[] expected = { (64, 155, 113, 176), (128, 193, 149, 146), (192, 224, 177, 108) };
            foreach (var (x, r, gr, b) in expected)
            {
                Color c = bitmap.GetPixel(x, 5);
                Assert.AreEqual(r, c.R, 2, $"red at {x}");
                Assert.AreEqual(gr, c.G, 2, $"green at {x}");
                Assert.AreEqual(b, c.B, 2, $"blue at {x}");
            }
        }

        [TestMethod]
        public void LinearGradient_WithoutGammaCorrection_MixesTheStoredValues()
        {
            using var bitmap = new Bitmap(256, 10);
            using var g = Graphics.FromImage(bitmap);
            using var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(256, 0), Color.FromArgb(255, 100, 50, 200), Color.FromArgb(255, 250, 200, 20));
            g.FillRectangle(brush, 0, 0, 256, 10);

            Color c = bitmap.GetPixel(128, 5);
            Assert.AreEqual(175, c.R, 2);
            Assert.AreEqual(125, c.G, 2);
            Assert.AreEqual(110, c.B, 2);
        }
    }
}
