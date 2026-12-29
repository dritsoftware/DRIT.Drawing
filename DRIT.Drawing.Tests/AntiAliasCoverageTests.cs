using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// The coverage of an anti-aliased edge: 8 by 4 samples per pixel (33 levels), a sample inside from the left and top edge of a shape
    /// to just before its right and bottom edge, and the samples of pixel i at i - 0.5 + j/8 (and i - 0.5 + k/4 down) unless
    /// <see cref="PixelOffsetMode.Half"/> puts them at i + j/8. The expected rows are the values GDI+ 8.0 gave for the same rectangles.
    /// </summary>
    [TestClass]
    public class AntiAliasCoverageTests
    {
        private static readonly SolidBrush Black = new SolidBrush(Color.Black);

        private enum Edge { Left, Top, Right, Bottom }

        /// <summary>The red value of the pixel next to an edge of a black rectangle on white, for the edge at 16ths from a whole number.</summary>
        private static int[] Sweep(Edge edge, PixelOffsetMode offset, int steps)
        {
            var result = new int[steps + 1];
            for (int k = 0; k <= steps; k++)
            {
                using var bitmap = new Bitmap(12, 12);
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = offset;
                    float v = k / 16f;
                    switch (edge)
                    {
                        case Edge.Left: g.FillRectangle(Black, 2f + v, 3f, 6f, 6f); break;
                        case Edge.Top: g.FillRectangle(Black, 3f, 2f + v, 6f, 6f); break;
                        case Edge.Right: g.FillRectangle(Black, 2f, 3f, 4f + v, 6f); break;
                        default: g.FillRectangle(Black, 3f, 2f, 6f, 4f + v); break;
                    }
                }
                result[k] = edge == Edge.Left ? bitmap.GetPixel(2, 5).R
                          : edge == Edge.Top ? bitmap.GetPixel(5, 2).R
                          : edge == Edge.Right ? bitmap.GetPixel(6, 5).R
                          : bitmap.GetPixel(5, 6).R;
            }
            return result;
        }

        [TestMethod]
        public void TheLeftEdgeOfARectangle_HasEightLevelsAcrossAPixel_AsInGdiPlus()
        {
            CollectionAssert.AreEqual(new[] { 0, 32, 32, 64, 64, 96, 96, 127, 127, 159, 159, 191, 191, 223, 223, 255, 255 }, Sweep(Edge.Left, PixelOffsetMode.Half, 16));
            CollectionAssert.AreEqual(new[] { 127, 159, 159, 191, 191, 223, 223, 255, 255 }, Sweep(Edge.Left, PixelOffsetMode.Default, 8));
        }

        [TestMethod]
        public void TheTopEdgeOfARectangle_HasFourLevelsDownAPixel_AsInGdiPlus()
        {
            CollectionAssert.AreEqual(new[] { 0, 64, 64, 64, 64, 127, 127, 127, 127, 191, 191, 191, 191, 255, 255, 255, 255 }, Sweep(Edge.Top, PixelOffsetMode.Half, 16));
            CollectionAssert.AreEqual(new[] { 127, 191, 191, 191, 191, 255, 255, 255, 255 }, Sweep(Edge.Top, PixelOffsetMode.None, 8));
        }

        [TestMethod]
        public void TheRightAndBottomEdges_CountASampleOnTheEdgeAsOutside()
        {
            CollectionAssert.AreEqual(new[] { 255, 223, 223, 191, 191, 159, 159, 127, 127, 96, 96, 64, 64, 32, 32, 0, 0 }, Sweep(Edge.Right, PixelOffsetMode.Half, 16));
            CollectionAssert.AreEqual(new[] { 255, 191, 191, 191, 191, 127, 127, 127, 127, 64, 64, 64, 64, 0, 0, 0, 0 }, Sweep(Edge.Bottom, PixelOffsetMode.HighQuality, 16));
            CollectionAssert.AreEqual(new[] { 127, 96, 96, 64, 64, 32, 32, 0, 0 }, Sweep(Edge.Right, PixelOffsetMode.HighSpeed, 8));
        }

        [TestMethod]
        public void TheDefaultPixelOffsetMode_PutsAShapeHalfAPixelUpAndLeft_LikeGdiPlus()
        {
            using var bitmap = new Bitmap(12, 12);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(Black, 2f, 2f, 4f, 4f);
            }
            // the pixel i spans from i - 0.5 to i + 0.5: the rectangle from 2 to 6 covers half of the pixels 2 and 6 and the pixels 3 to 5
            Assert.AreEqual(255, bitmap.GetPixel(1, 3).R);
            Assert.AreEqual(127, bitmap.GetPixel(2, 3).R, 1);
            Assert.AreEqual(0, bitmap.GetPixel(3, 3).R);
            Assert.AreEqual(0, bitmap.GetPixel(5, 3).R);
            Assert.AreEqual(127, bitmap.GetPixel(6, 3).R, 1);
            Assert.AreEqual(255, bitmap.GetPixel(7, 3).R);
            Assert.AreEqual(191, bitmap.GetPixel(2, 2).R, 1, "a quarter of the corner pixel");
        }

        [TestMethod]
        public void WithHalf_ARectangleOfWholeNumbers_CoversWholePixelsOnly()
        {
            using var bitmap = new Bitmap(12, 12);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.FillRectangle(Black, 2f, 2f, 4f, 4f);
            }
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 12; x++)
                    Assert.AreEqual(x is >= 2 and < 6 && y is >= 2 and < 6 ? 0 : 255, bitmap.GetPixel(x, y).R, $"{x},{y}");
        }

        [TestMethod]
        public void ACircle_HasMoreThanTwentyLevelsOfCoverageAtItsEdge()
        {
            using var bitmap = new Bitmap(80, 80);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.FillEllipse(Black, 6.3f, 7.1f, 56f, 56f);
            }
            var levels = new HashSet<int>();
            for (int y = 0; y < 80; y++)
                for (int x = 0; x < 80; x++)
                {
                    int r = bitmap.GetPixel(x, y).R;
                    if (r != 0 && r != 255) levels.Add(r);
                }
            Assert.IsTrue(levels.Count > 20, $"{levels.Count} levels");
            Assert.IsTrue(levels.Count <= 31, $"{levels.Count} levels");
        }

        [TestMethod]
        public void WithHalf_ShapesWithoutAntiAliasingCoverThePixelsWhoseMiddleTheyHold()
        {
            using var bitmap = new Bitmap(12, 12);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.FillRectangle(Black, 2.3f, 3f, 3.4f, 2f);
            }
            // the middles 2.5, 3.5, 4.5 and 5.5 lie in [2.3, 5.7)
            for (int x = 0; x < 12; x++)
                Assert.AreEqual(x is >= 2 and <= 5 ? 0 : 255, bitmap.GetPixel(x, 3).R, $"x = {x}");
        }

        [TestMethod]
        public void TheOffsetModeDoesNotMoveText()
        {
            using var none = DrawnText(PixelOffsetMode.None);
            using var half = DrawnText(PixelOffsetMode.Half);
            for (int y = 0; y < none.Height; y++)
                for (int x = 0; x < none.Width; x++)
                    Assert.AreEqual(none.GetPixel(x, y), half.GetPixel(x, y), $"{x},{y}");
        }

        private static Bitmap DrawnText(PixelOffsetMode offset)
        {
            var bitmap = new Bitmap(120, 40);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.PixelOffsetMode = offset;
            using var font = new DRIT.Drawing.Text.Font("Arial", 20f, FontStyle.Regular, GraphicsUnit.Pixel);
            g.DrawString("Hig", font, Black, 4.3f, 5.6f);
            return bitmap;
        }

        [TestMethod]
        public void AShapeThatIsClippedAndLargerThanTheClip_StaysInsideTheClip()
        {
            using var bitmap = new Bitmap(40, 40);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.SetClip(new Rectangle(10, 10, 12, 12));
                g.FillEllipse(Black, -20f, -20f, 100f, 100f);
            }
            Assert.AreEqual(255, bitmap.GetPixel(9, 15).R);
            Assert.AreEqual(0, bitmap.GetPixel(15, 15).R);
            Assert.AreEqual(255, bitmap.GetPixel(22, 15).R);
        }

        [TestMethod]
        public void ATranslucentBrush_ScalesItsAlphaByTheCoverage()
        {
            using var bitmap = new Bitmap(12, 12);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using var brush = new SolidBrush(Color.FromArgb(200, 10, 20, 30));
                g.FillRectangle(brush, 2.5f, 2f, 5f, 4f);
            }
            var edge = bitmap.GetPixel(2, 3);
            Assert.AreEqual(100, edge.A, 1.5, "half of 200");
            Assert.AreEqual(10, edge.R);
            Assert.AreEqual(200, bitmap.GetPixel(4, 3).A);
        }
    }
}
