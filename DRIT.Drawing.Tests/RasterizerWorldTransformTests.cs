using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    [TestClass]
    public class RasterizerWorldTransformTests
    {
        private static Bitmap RenderGradient(SmoothingMode smoothing, float scale)
        {
            var bmp = new Bitmap(200, 100);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing; g.PixelOffsetMode = smoothing == SmoothingMode.None ? PixelOffsetMode.Default : PixelOffsetMode.Half;
            g.ScaleTransform(scale, scale);
            using var brush = new LinearGradientBrush(
                new PointF(0, 0), new PointF(200 / scale, 0), Color.Black, Color.White);
            g.FillRectangle(brush, 0, 0, 200 / scale, 100 / scale);
            return bmp;
        }

        [DataTestMethod]
        [DataRow(SmoothingMode.None, 1f)]
        [DataRow(SmoothingMode.None, 2f)]
        [DataRow(SmoothingMode.AntiAlias, 1f)]
        [DataRow(SmoothingMode.AntiAlias, 2f)]
        [DataRow(SmoothingMode.AntiAlias, 0.5f)]
        public void LinearGradient_FollowsTheWorldTransformAndSmoothingMode(SmoothingMode smoothing, float scale)
        {
            using Bitmap bmp = RenderGradient(smoothing, scale);
            Assert.AreEqual(64, bmp.GetPixel(50, 10).R, 3);
            Assert.AreEqual(128, bmp.GetPixel(100, 10).R, 3);
            Assert.AreEqual(192, bmp.GetPixel(150, 10).R, 3);
        }

        [DataTestMethod]
        [DataRow(SmoothingMode.None, 1f, 4)]
        [DataRow(SmoothingMode.None, 2f, 8)]
        [DataRow(SmoothingMode.AntiAlias, 3f, 12)]
        public void PenWidth_ScalesWithTheWorldTransform(SmoothingMode smoothing, float scale, int expectedRows)
        {
            using var bmp = new Bitmap(200, 100);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing; g.PixelOffsetMode = smoothing == SmoothingMode.None ? PixelOffsetMode.Default : PixelOffsetMode.Half;
            g.ScaleTransform(scale, scale);
            using var pen = new Pen(Color.Black, 4f);
            g.DrawLine(pen, 10 / scale, 50 / scale, 190 / scale, 50 / scale);

            int rows = 0;
            for (int y = 0; y < bmp.Height; y++)
                if (bmp.GetPixel(100, y).R < 128)
                    rows++;
            Assert.AreEqual(expectedRows, rows, 1);
        }

        [TestMethod]
        public void PenWidth_UnderNonUniformScale_StretchesLikeTheGeometry()
        {
            using var bmp = new Bitmap(200, 200);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.ScaleTransform(1f, 3f);
            using var pen = new Pen(Color.Black, 4f);
            g.DrawLine(pen, 20, 10, 180, 10);   // horizontal: thickness is stretched vertically
            g.DrawLine(pen, 100, 20, 100, 60);  // vertical: thickness is not stretched horizontally

            int rows = 0;
            for (int y = 0; y < 60; y++)
                if (bmp.GetPixel(50, y).R < 128) rows++;
            int columns = 0;
            for (int x = 0; x < 200; x++)
                if (bmp.GetPixel(x, 120).R < 128) columns++;
            Assert.AreEqual(12, rows, 1);
            Assert.AreEqual(4, columns, 1);
        }

        [TestMethod]
        public void PenWidth_NeverDropsBelowOneDevicePixel()
        {
            using var bmp = new Bitmap(200, 100);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.ScaleTransform(0.1f, 0.1f);
            using var pen = new Pen(Color.Black, 1f);
            g.DrawLine(pen, 100, 500, 1900, 500);

            int rows = 0;
            for (int y = 0; y < bmp.Height; y++)
                if (bmp.GetPixel(100, y).R < 128) rows++;
            Assert.AreEqual(1, rows, 1);
        }
    

        [DataTestMethod]
        [DataRow(SmoothingMode.None)]
        [DataRow(SmoothingMode.AntiAlias)]
        [DataRow(SmoothingMode.HighQuality)]
        public void FillPath_UnderATranslationAndAScale_LandsWhereTheTransformPutsIt(SmoothingMode smoothing)
        {
            using var bmp = new Bitmap(100, 50);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing; g.PixelOffsetMode = smoothing == SmoothingMode.None ? PixelOffsetMode.Default : PixelOffsetMode.Half;
            g.TranslateTransform(10, 10);
            g.ScaleTransform(2, 2); // a point is scaled first and then moved: x -> 2x + 10
            using var brush = new SolidBrush(Color.Black);
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(0, 0, 10, 10));
            g.FillPath(brush, path);

            Assert.AreEqual(0, bmp.GetPixel(10, 10).R, "first covered pixel");
            Assert.AreEqual(0, bmp.GetPixel(29, 29).R, "last covered pixel");
            Assert.AreEqual(255, bmp.GetPixel(9, 10).R, "left of it");
            Assert.AreEqual(255, bmp.GetPixel(30, 10).R, "right of it");
            Assert.AreEqual(255, bmp.GetPixel(10, 30).R, "below it");
        }

        [DataTestMethod]
        [DataRow(SmoothingMode.None)]
        [DataRow(SmoothingMode.AntiAlias)]
        public void FillPath_UnderARotation_IsTurned(SmoothingMode smoothing)
        {
            using var bmp = new Bitmap(100, 50);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing; g.PixelOffsetMode = smoothing == SmoothingMode.None ? PixelOffsetMode.Default : PixelOffsetMode.Half;
            using (var turn = new Matrix(0, 1, -1, 0, 50, 0)) // a quarter turn about the origin, then 50 to the right
                g.MultiplyTransform(turn);
            using var brush = new SolidBrush(Color.Black);
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(0, 0, 20, 10));
            g.FillPath(brush, path);

            // the 20 x 10 rectangle becomes 10 wide and 20 high, from x = 40 to 49 and y = 0 to 19
            Assert.AreEqual(0, bmp.GetPixel(40, 0).R);
            Assert.AreEqual(0, bmp.GetPixel(49, 19).R);
            Assert.AreEqual(255, bmp.GetPixel(39, 5).R);
            Assert.AreEqual(255, bmp.GetPixel(45, 20).R);
        }

        [TestMethod]
        public void DrawPath_UnderATranslationAndAScale_StrokesWhereTheTransformPutsIt()
        {
            using var bmp = new Bitmap(100, 50);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TranslateTransform(10, 10);
            g.ScaleTransform(2, 2);
            using var pen = new Pen(Color.Black, 2f); // 4 pixels wide after the scale
            g.DrawLine(pen, 0, 5, 20, 5);              // the line is at y = 20, from x = 10 to 50

            Assert.AreEqual(0, bmp.GetPixel(30, 18).R, 8, "inside the stroke");
            Assert.AreEqual(0, bmp.GetPixel(30, 21).R, 8, "inside the stroke");
            Assert.AreEqual(255, bmp.GetPixel(30, 16).R, "above it");
            Assert.AreEqual(255, bmp.GetPixel(30, 23).R, "below it");
            Assert.AreEqual(255, bmp.GetPixel(8, 20).R, "before its start");
        }
    }
}
