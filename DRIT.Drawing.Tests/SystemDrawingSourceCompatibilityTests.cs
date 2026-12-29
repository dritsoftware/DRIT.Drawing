using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    using Font = DRIT.Drawing.Text.Font;

    /// <summary>
    /// Behaviors where code written against System.Drawing would otherwise get a different, silent answer.
    /// Expected values were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class SystemDrawingSourceCompatibilityTests
    {
        // ── Rectangle.IsEmpty ─────────────────────────────────────────────────

        [TestMethod]
        public void Rectangle_IsEmpty_RequiresAllFourValuesToBeZero()
        {
            Assert.IsTrue(new Rectangle(0, 0, 0, 0).IsEmpty);
            Assert.IsTrue(Rectangle.Empty.IsEmpty);
            Assert.IsFalse(new Rectangle(0, 0, -5, 4).IsEmpty, "a negative width is not empty");
            Assert.IsFalse(new Rectangle(0, 0, 0, 4).IsEmpty, "a zero width with a height is not empty");
            Assert.IsFalse(new Rectangle(3, 0, 0, 0).IsEmpty, "a zero size at a position is not empty");
        }

        [TestMethod]
        public void RectangleF_IsEmpty_StillUsesTheSizeRule()
        {
            Assert.IsTrue(new RectangleF(3f, 4f, 0f, 5f).IsEmpty);
            Assert.IsTrue(new RectangleF(0f, 0f, -1f, 5f).IsEmpty);
        }

        // ── Encoder.Compression ───────────────────────────────────────────────

        [TestMethod]
        public void Encoder_Compression_HasTheGdiPlusGuid()
        {
            Assert.AreEqual(new Guid("e09d739d-ccd4-44ee-8eba-3fbf8be4fc58"), Encoder.Compression.Guid);
        }

        // ── Known colors ──────────────────────────────────────────────────────

        [TestMethod]
        public void Color_RebeccaPurple_IsAKnownColor()
        {
            Color c = Color.RebeccaPurple;
            Assert.AreEqual(unchecked((int)0xFF663399), c.ToArgb());
            Assert.AreEqual("RebeccaPurple", c.Name);
            Assert.IsTrue(c.IsNamedColor);
            Assert.IsFalse(c.IsSystemColor);
            Assert.AreEqual((KnownColor)175, KnownColor.RebeccaPurple);
            Assert.AreEqual(c, Color.FromKnownColor(KnownColor.RebeccaPurple));
            Assert.AreEqual(c, Color.FromName("RebeccaPurple"));
        }

        // ── GraphicsPath.Reverse ──────────────────────────────────────────────

        private static byte[] Types(GraphicsPath p) => p.PathTypes;

        [TestMethod]
        public void GraphicsPath_Reverse_KeepsCurveSegmentsAsCurves()
        {
            using var path = new GraphicsPath();
            path.AddBezier(new PointF(0, 0), new PointF(1, 3), new PointF(3, 3), new PointF(4, 0));
            path.Reverse();

            CollectionAssert.AreEqual(new byte[] { 0, 3, 3, 3 }, Types(path));
            CollectionAssert.AreEqual(
                new[] { new PointF(4, 0), new PointF(3, 3), new PointF(1, 3), new PointF(0, 0) }, path.PathPoints);
        }

        [TestMethod]
        public void GraphicsPath_Reverse_ClosedEllipse_StaysClosedWithCurveTypes()
        {
            using var path = new GraphicsPath();
            path.AddEllipse(new RectangleF(0, 0, 8, 6));
            byte[] before = Types(path);
            path.Reverse();

            CollectionAssert.AreEqual(before, Types(path));
        }

        [TestMethod]
        public void GraphicsPath_Reverse_ReversesTheOrderOfFigures()
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(1, 2, 5, 6));
            path.AddRectangle(new RectangleF(10, 12, 3, 4));
            path.Reverse();

            CollectionAssert.AreEqual(new byte[] { 0, 1, 1, 129, 0, 1, 1, 129 }, Types(path));
            CollectionAssert.AreEqual(
                new[]
                {
                    new PointF(10, 16), new PointF(13, 16), new PointF(13, 12), new PointF(10, 12),
                    new PointF(1, 8), new PointF(6, 8), new PointF(6, 2), new PointF(1, 2),
                },
                path.PathPoints);
        }

        // ── Matrix.TransformPoints(Point[]) ───────────────────────────────────

        [TestMethod]
        public void Matrix_TransformPoints_Integer_RoundsHalfUp()
        {
            using var m = new Matrix(1f, 0f, 0f, 1f, 0.5f, 0.5f);
            var pts = new[] { new Point(0, 0), new Point(1, 1), new Point(-1, -1), new Point(2, 3), new Point(-2, 5) };
            m.TransformPoints(pts);

            CollectionAssert.AreEqual(
                new[] { new Point(1, 1), new Point(2, 2), new Point(0, 0), new Point(3, 4), new Point(-1, 6) }, pts);
        }

        [TestMethod]
        public void Matrix_TransformPoints_Integer_NegativeHalfRoundsTowardsPositiveInfinity()
        {
            using var m = new Matrix(1f, 0f, 0f, 1f, -0.5f, -0.5f);
            var pts = new[] { new Point(0, 0), new Point(1, 1), new Point(-1, -1), new Point(3, 4) };
            m.TransformPoints(pts);

            CollectionAssert.AreEqual(new[] { new Point(0, 0), new Point(1, 1), new Point(-1, -1), new Point(3, 4) }, pts);
        }

        // ── Bitmap.MakeTransparent ────────────────────────────────────────────

        [TestMethod]
        public void Bitmap_MakeTransparent_ClearsTheWholePixel()
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            var other = Color.FromArgb(255, 10, 20, 30);
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    bmp.SetPixel(x, y, other);
            bmp.SetPixel(1, 2, Color.FromArgb(255, 33, 66, 99));

            bmp.MakeTransparent(Color.FromArgb(255, 33, 66, 99));

            Assert.AreEqual(0, bmp.GetPixel(1, 2).ToArgb(), "the matching pixel becomes 0x00000000");
            Assert.AreEqual(other.ToArgb(), bmp.GetPixel(0, 0).ToArgb());
        }

        [TestMethod]
        public void Bitmap_MakeTransparent_Default_UsesTheBottomLeftPixel()
        {
            using var bmp = new Bitmap(3, 3, PixelFormat.Format32bppArgb);
            bmp.SetPixel(0, 2, Color.FromArgb(255, 7, 8, 9));
            bmp.SetPixel(1, 1, Color.FromArgb(255, 7, 8, 9));
            bmp.SetPixel(2, 2, Color.FromArgb(255, 200, 1, 2));

            bmp.MakeTransparent();

            Assert.AreEqual(0, bmp.GetPixel(0, 2).ToArgb());
            Assert.AreEqual(0, bmp.GetPixel(1, 1).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 200, 1, 2).ToArgb(), bmp.GetPixel(2, 2).ToArgb());
        }

        // ── Pen.MiterLimit ────────────────────────────────────────────────────

        [TestMethod]
        public void Pen_MiterLimit_IsClampedToAtLeastOneWhenSet()
        {
            using var pen = new Pen(Color.Black, 2f);
            pen.MiterLimit = 0f;
            Assert.AreEqual(1f, pen.MiterLimit);
            pen.MiterLimit = -2.25f;
            Assert.AreEqual(1f, pen.MiterLimit);
            pen.MiterLimit = 7.5f;
            Assert.AreEqual(7.5f, pen.MiterLimit);
        }

        // ── Font with a null or empty family name ─────────────────────────────

        [TestMethod]
        [DataRow("")]
        [DataRow(null)]
        public void Font_NullOrEmptyFamilyName_FallsBackToMicrosoftSansSerif(string? name)
        {
            using var font = new Font(name!, 10f);
            Assert.AreEqual("Microsoft Sans Serif", font.Name);
            Assert.AreEqual(10f, font.Size);
            Assert.AreEqual(name ?? "Microsoft Sans Serif", font.OriginalFontName, "the name is reported as it was passed in");

            using var small = new Font(name!, 1.5f, FontStyle.Bold);
            Assert.AreEqual("Microsoft Sans Serif", small.Name);
            Assert.AreEqual(FontStyle.Bold, small.Style);
        }

        [TestMethod]
        public void Font_NonPositiveSize_StillThrows()
        {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Font("Arial", 0f));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Font("Arial", -1f));
        }

        // ── Graphics.FillClosedCurve ──────────────────────────────────────────

        [TestMethod]
        [DataRow(2, 0.5f)]
        [DataRow(2, -2.25f)]
        [DataRow(1, 0f)]
        [DataRow(0, 0.5f)]
        public void Graphics_FillClosedCurve_FewerThanThreePoints_PaintsNothingAndDoesNotThrow(int count, float tension)
        {
            using var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            var pts = new[] { new PointF(1, 1), new PointF(10, 3) };

            using var red = new SolidBrush(Color.Red);
            g.FillClosedCurve(red, pts.AsSpan(0, count).ToArray(), FillMode.Alternate, tension);

            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    Assert.AreEqual(Color.White.ToArgb(), bmp.GetPixel(x, y).ToArgb());
        }

        [TestMethod]
        public void Graphics_FillClosedCurve_NegativeTension_IsAccepted()
        {
            using var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            var pts = new[] { new PointF(1, 1), new PointF(10, 3), new PointF(4, 12) };

            using var red = new SolidBrush(Color.Red);
            g.FillClosedCurve(red, pts, FillMode.Alternate, -2.25f);

            int painted = 0;
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    if (bmp.GetPixel(x, y).ToArgb() != Color.White.ToArgb()) painted++;
            Assert.IsTrue(painted > 0, "three points with a negative tension still fill a shape");
        }
    }
}
