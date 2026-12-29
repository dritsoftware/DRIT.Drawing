using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>A hatch is a pattern of device pixels that starts at the rendering origin; the patterns are the ones that GDI+ draws (measured with System.Drawing).</summary>
    [TestClass]
    public class HatchPatternTests
    {
        private static Bitmap Fill(HatchStyle style, SmoothingMode smoothing, Point origin, float scale)
        {
            var bitmap = new Bitmap(48, 48);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing;
            g.RenderingOrigin = origin;
            g.ScaleTransform(scale, scale);
            using var brush = new HatchBrush(style, Color.Black, Color.White);
            g.FillRectangle(brush, 0, 0, 48 / scale, 48 / scale);
            return bitmap;
        }

        [TestMethod]
        [DataRow(SmoothingMode.None, 1f)]
        [DataRow(SmoothingMode.AntiAlias, 1f)]
        [DataRow(SmoothingMode.AntiAlias, 3f)]
        public void Vertical_IsOneBlackColumnInEight_WhateverTheSmoothingAndTheScale(SmoothingMode smoothing, float scale)
        {
            using var bitmap = Fill(HatchStyle.Vertical, smoothing, new Point(0, 0), scale);

            for (int x = 8; x < 40; x++)
                Assert.AreEqual(x % 8 == 0 ? 0 : 255, bitmap.GetPixel(x, 20).R, $"column {x}");
        }

        [TestMethod]
        public void RenderingOrigin_MovesThePattern()
        {
            using var bitmap = Fill(HatchStyle.Vertical, SmoothingMode.AntiAlias, new Point(3, 0), 1f);

            Assert.AreEqual(0, bitmap.GetPixel(11, 20).R);
            Assert.AreEqual(0, bitmap.GetPixel(19, 20).R);
            Assert.AreEqual(255, bitmap.GetPixel(16, 20).R);
        }

        [TestMethod]
        public void ForwardDiagonal_HasSoftEdges_AsInGdiPlus()
        {
            using var bitmap = Fill(HatchStyle.ForwardDiagonal, SmoothingMode.AntiAlias, new Point(0, 0), 1f);

            // the row of cells 8..15: core 234 of 255 with 64 of 255 on both sides
            Assert.AreEqual(255 - 234, bitmap.GetPixel(16, 16).R, 1);
            Assert.AreEqual(255 - 64, bitmap.GetPixel(17, 16).R, 1);
            Assert.AreEqual(255 - 64, bitmap.GetPixel(23, 16).R, 1);
            Assert.AreEqual(255, bitmap.GetPixel(20, 16).R);
        }

        [TestMethod]
        public void Weave_LastRowIsTheOneOfGdiPlus()
        {
            using var bitmap = Fill(HatchStyle.Weave, SmoothingMode.None, new Point(0, 0), 1f);

            // row 7 of the cell: .X.X...X
            int[] expected = { 255, 0, 255, 0, 255, 255, 255, 0 };
            for (int x = 0; x < 8; x++)
                Assert.AreEqual(expected[x], bitmap.GetPixel(16 + x, 23).R, $"column {x}");
        }
    }
}
