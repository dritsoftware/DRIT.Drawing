using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Two things that GDI+ does with <c>DrawImage</c> and that were recorded from it: the plain filters (<c>Bilinear</c>, <c>Bicubic</c>, <c>Default</c>, <c>Low</c>)
    /// weight the colours by their alpha, so that the colour of a transparent pixel does not leak into its neighbours; and with <c>PixelOffsetMode.Half</c>
    /// the nearest neighbour is taken at the centre of each destination pixel, which decides which pixels a picture placed at a fractional position covers.
    /// </summary>
    [TestClass]
    public class DrawImageAlphaAndNearestNeighbourTests
    {
        // ── colour of transparent pixels ─────────────────────────────────────

        private static Bitmap RedBesideTransparent(Color transparent, PixelFormat format)
        {
            using var plain = new Bitmap(4, 2);
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 4; x++)
                    plain.SetPixel(x, y, x < 2 ? Color.FromArgb(255, 255, 0, 0) : transparent);
            return format == PixelFormat.Format32bppArgb ? (Bitmap)plain.Clone() : plain.Clone(new Rectangle(0, 0, 4, 2), format);
        }

        private static Bitmap Draw(Bitmap source, int width, int height, InterpolationMode mode)
        {
            var target = new Bitmap(width, height);
            using var g = Graphics.FromImage(target);
            g.InterpolationMode = mode;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
            return target;
        }

        [DataTestMethod]
        [DataRow(InterpolationMode.Bilinear, 255, 255, 255)]
        [DataRow(InterpolationMode.Bilinear, 0, 0, 0)]
        [DataRow(InterpolationMode.Bicubic, 255, 255, 255)]
        [DataRow(InterpolationMode.Bicubic, 0, 0, 0)]
        [DataRow(InterpolationMode.Default, 255, 255, 255)]
        [DataRow(InterpolationMode.Low, 0, 0, 0)]
        public void PlainFilters_KeepTheColourOfTheOpaquePixels_AtAnEdgeOfTransparency(InterpolationMode mode, int r, int g, int b)
        {
            using var source = RedBesideTransparent(Color.FromArgb(0, r, g, b), PixelFormat.Format32bppArgb);
            using var result = Draw(source, 32, 16, mode);
            int partial = 0;
            for (int x = 0; x < 32; x++)
            {
                Color pixel = result.GetPixel(x, 8);
                if (pixel.A == 0) continue;
                // every visible pixel is red, whatever the colour of the transparent neighbour (a straight blend gives pink or dark red)
                Assert.IsTrue(pixel.R >= 253 && pixel.G <= 2 && pixel.B <= 2, $"mode {mode}, x {x}: {pixel}");
                if (pixel.A < 255) partial++;
            }
            Assert.IsTrue(partial > 0, "the edge has semi-transparent pixels");
        }

        [TestMethod]
        public void PlainFilters_KeepTheColourOfTheOpaquePixels_OfAPremultipliedSource()
        {
            using var source = RedBesideTransparent(Color.FromArgb(0, 0, 0, 0), PixelFormat.Format32bppPArgb);
            using var result = Draw(source, 32, 16, InterpolationMode.Bilinear);
            for (int x = 0; x < 32; x++)
            {
                Color pixel = result.GetPixel(x, 8);
                if (pixel.A == 0) continue;
                Assert.IsTrue(pixel.R >= 253 && pixel.G <= 2 && pixel.B <= 2, $"x {x}: {pixel}");
            }
        }

        [TestMethod]
        public void PlainFilters_StillAverageOpaquePixelsAsBefore()
        {
            using var source = new Bitmap(2, 1);
            source.SetPixel(0, 0, Color.FromArgb(255, 0, 0, 0));
            source.SetPixel(1, 0, Color.FromArgb(255, 200, 100, 50));
            using var result = Draw(source, 8, 1, InterpolationMode.Bilinear);
            // the centres of the two source pixels are at 1.5 and 5.5 (in destination pixels, minus the half): the colour goes from black to the second colour in between
            Assert.AreEqual(0, result.GetPixel(1, 0).R);
            Assert.AreEqual(200, result.GetPixel(6, 0).R);
            Assert.AreEqual(37.5, result.GetPixel(3, 0).G, 1.0); // 3 is 0.375 of the way
        }

        // ── nearest neighbour at the centre of the destination pixels ────────

        private static Bitmap Ruler(int width)
        {
            var bitmap = new Bitmap(width, 1);
            for (int x = 0; x < width; x++) bitmap.SetPixel(x, 0, Color.FromArgb(255, x, 0, 0));
            return bitmap;
        }

        private static Bitmap DrawNearest(Bitmap source, RectangleF destination, int canvasWidth)
        {
            var target = new Bitmap(canvasWidth, 1);
            using var g = Graphics.FromImage(target);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, destination);
            return target;
        }

        [TestMethod]
        public void NearestNeighbour_WithHalfPixelOffset_TakesTheSourcePixelOfTheCentre_AndBreaksMostTiesAsGdiPlusDoes()
        {
            using var source = Ruler(200);
            // 200 to 110 pixels: the step 200 / 110 is a little above its 1/65536 rounding, and GDI+ takes the lower pixel at 5, 16, 27 ...
            using (var medium = DrawNearest(source, new RectangleF(0, 0, 110, 1), 110))
            {
                Assert.AreEqual(9, medium.GetPixel(5, 0).R);
                Assert.AreEqual(29, medium.GetPixel(16, 0).R);
                Assert.AreEqual(0, medium.GetPixel(0, 0).R);
            }
            // 200 to 100: the centres are on the borders too (2k + 1) and GDI+ takes the upper pixel
            using (var half = DrawNearest(source, new RectangleF(0, 0, 100, 1), 100))
            {
                Assert.AreEqual(1, half.GetPixel(0, 0).R);
                Assert.AreEqual(3, half.GetPixel(1, 0).R);
            }
        }

        [DataTestMethod]
        [DataRow(0.00f, 0, 9)]
        [DataRow(0.25f, 0, 9)]
        [DataRow(0.50f, 0, 9)]   // the centre of column 0 lies exactly on the left edge: it is covered
        [DataRow(0.75f, 1, 10)]
        [DataRow(1.50f, 1, 10)]
        [DataRow(1.75f, 2, 11)]
        [DataRow(-0.50f, 0, 8)]
        [DataRow(-3.25f, 0, 6)]
        public void NearestNeighbour_AtAFractionalPosition_CoversTheColumnsWhoseCentreIsInside(float x, int first, int last)
        {
            using var source = Ruler(10);
            using var result = DrawNearest(source, new RectangleF(x, 0, 10, 1), 16);
            for (int column = 0; column < 16; column++)
            {
                bool covered = result.GetPixel(column, 0).A != 0;
                Assert.AreEqual(column >= first && column <= last, covered, $"x {x}, column {column}");
            }
        }

        [TestMethod]
        public void NearestNeighbour_AtAFractionalPosition_StillMapsSourcePixelsOneToOne()
        {
            using var source = Ruler(10);
            using var result = DrawNearest(source, new RectangleF(1.75f, 0, 10, 1), 16);
            for (int column = 2; column <= 11; column++)
                Assert.AreEqual(column - 2, result.GetPixel(column, 0).R, $"column {column}");
        }
    }
}
