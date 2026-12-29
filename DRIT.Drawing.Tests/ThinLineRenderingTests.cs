using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Pens up to 1.5 device pixels wide, drawn without anti-aliasing, are one-pixel lines (as in GDI+).
    /// Expected pixels for whole-number end points were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class ThinLineRenderingTests
    {
        private static Bitmap NewBitmap(int size = 16)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            return bmp;
        }

        private static List<(int X, int Y)> Painted(Bitmap bmp)
        {
            var list = new List<(int, int)>();
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb())
                        list.Add((x, y));
            return list;
        }

        private static List<(int X, int Y)> DrawLine(float x0, float y0, float x1, float y1, float width,
            SmoothingMode smoothing = SmoothingMode.None, DashStyle dash = DashStyle.Solid)
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = smoothing;
            using var pen = new Pen(Color.Black, width) { DashStyle = dash };
            g.DrawLine(pen, x0, y0, x1, y1);
            return Painted(bmp);
        }

        [TestMethod]
        public void ThinLine_Diagonal_PaintsOnePixelPerStepIncludingBothEnds()
        {
            var px = DrawLine(2, 2, 13, 13, 1f);
            var expected = new List<(int, int)>();
            for (int i = 2; i <= 13; i++) expected.Add((i, i));
            CollectionAssert.AreEquivalent(expected, px);
        }

        [TestMethod]
        public void ThinLine_ShallowLine_RoundsTheMinorAxisToTheNearestPixel()
        {
            var px = DrawLine(2, 2, 13, 5, 1f);
            int[] rows = { 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5 };
            var expected = new List<(int, int)>();
            for (int i = 0; i < rows.Length; i++) expected.Add((2 + i, rows[i]));
            CollectionAssert.AreEquivalent(expected, px);
        }

        [TestMethod]
        public void ThinLine_SteepLine_IsTheTransposeOfTheShallowLine()
        {
            var shallow = DrawLine(2, 2, 13, 5, 1f);
            var steep = DrawLine(2, 2, 5, 13, 1f);
            var transposed = shallow.ConvertAll(p => (p.Y, p.X));
            CollectionAssert.AreEquivalent(transposed, steep);
        }

        [TestMethod]
        public void ThinLine_ReversedDirection_GivesTheSamePixels()
        {
            CollectionAssert.AreEquivalent(DrawLine(2, 2, 13, 5, 1f), DrawLine(13, 5, 2, 2, 1f));
            CollectionAssert.AreEquivalent(DrawLine(3, 12, 11, 1, 1f), DrawLine(11, 1, 3, 12, 1f));
        }

        [TestMethod]
        public void ThinLine_Horizontal_CoversBothEndPixels()
        {
            var px = DrawLine(2, 8.5f, 13, 8.5f, 1f);
            var row = px[0].Y;
            Assert.AreEqual(12, px.Count);
            for (int x = 2; x <= 13; x++)
                Assert.IsTrue(px.Contains((x, row)), $"pixel {x},{row}");
        }

        [TestMethod]
        public void ThinLine_ZeroLength_PaintsNothing()
        {
            Assert.AreEqual(0, DrawLine(5, 5, 5, 5, 1f).Count);
        }

        [TestMethod]
        public void ThinLine_CapsAreIgnored()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.Black, 1f) { StartCap = LineCap.Round, EndCap = LineCap.Square };
            g.DrawLine(pen, 4, 8, 11, 8);
            Assert.AreEqual(8, Painted(bmp).Count);
        }

        [TestMethod]
        public void ThinLine_WidthOnePointFive_IsThin_AndWiderIsAPolygon()
        {
            Assert.AreEqual(12, DrawLine(2, 8, 13, 8, 1.5f).Count, "1.5 is still a one-pixel line");
            Assert.IsTrue(DrawLine(2, 8, 13, 8, 1.6f).Count > 12, "1.6 is filled as a polygon");
        }

        [TestMethod]
        public void ThinLine_WorldScale_ChangesWhichPensAreThin()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.None;
            g.ScaleTransform(1.4f, 1.4f);
            using var pen = new Pen(Color.Black, 1f);
            g.DrawLine(pen, 1, 5, 9, 5);
            var painted = Painted(bmp);
            var rows = new HashSet<int>();
            foreach (var p in painted) rows.Add(p.Y);
            Assert.AreEqual(1, rows.Count, "a 1.4 px wide stroke is a one-pixel line");

            using var bmp2 = NewBitmap();
            using var g2 = Graphics.FromImage(bmp2);
            g2.SmoothingMode = SmoothingMode.None;
            g2.ScaleTransform(1.8f, 1.8f);
            g2.DrawLine(pen, 1, 5, 7, 5);
            rows.Clear();
            foreach (var p in Painted(bmp2)) rows.Add(p.Y);
            Assert.IsTrue(rows.Count >= 2, "a 1.8 px wide stroke is a polygon");
        }

        [TestMethod]
        public void ThinLine_AntiAliased_IsStillShaded()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.Black, 1f);
            g.DrawLine(pen, 2, 2, 13, 6);
            bool partial = false;
            foreach (var p in Painted(bmp))
            {
                int v = bmp.GetPixel(p.X, p.Y).R;
                if (v != 0 && v != 255) partial = true;
            }
            Assert.IsTrue(partial, "anti-aliased strokes keep their partial coverage");
        }

        [TestMethod]
        public void ThinLine_DashedPen_KeepsItsPattern()
        {
            var solid = DrawLine(1, 8, 14, 8, 1f);
            var dashed = DrawLine(1, 8, 14, 8, 1f, SmoothingMode.None, DashStyle.Dash);
            Assert.IsTrue(dashed.Count > 0 && dashed.Count < solid.Count, "gaps remain in a dashed line");
        }

        [TestMethod]
        public void ThinLine_Polyline_BlendsEachPixelOnce()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.None;
            using var pen = new Pen(Color.FromArgb(128, 0, 0, 0), 1f);
            g.DrawLines(pen, new[] { new PointF(2, 2), new PointF(10, 2), new PointF(10, 10), new PointF(2, 2) });

            int joint = bmp.GetPixel(10, 2).R;
            int plain = bmp.GetPixel(6, 2).R;
            Assert.AreEqual(plain, joint, "the shared corner pixel is not blended twice");
        }

        [TestMethod]
        public void ThinLine_Rectangle_ForOnePixelPen_IsTheOutlineOfWholePixels()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.None;
            using var pen = new Pen(Color.Black, 1f);
            g.DrawRectangle(pen, 2, 2, 8, 8);
            Assert.AreEqual(32, Painted(bmp).Count);
        }

        [TestMethod]
        public void ThinLine_RespectsTheClip()
        {
            using var bmp = NewBitmap();
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.None;
            g.SetClip(new Rectangle(0, 0, 8, 16));
            using var pen = new Pen(Color.Black, 1f);
            g.DrawLine(pen, 2, 4, 14, 4);
            foreach (var p in Painted(bmp))
                Assert.IsTrue(p.X < 8, $"pixel {p.X},{p.Y} is outside the clip");
            Assert.AreEqual(6, Painted(bmp).Count);
        }
    }
}
