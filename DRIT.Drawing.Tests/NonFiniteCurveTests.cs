using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// A Bézier with a NaN or infinite coordinate, or flattened with a NaN flatness, can never pass the flatness test.
    /// Flattening must still end (it used to subdivide until the stack overflowed, which ends the process and cannot
    /// be caught), and drawing such a curve must not crash.
    /// </summary>
    [TestClass]
    public class NonFiniteCurveTests
    {
        /// <summary>The most points one curve may flatten to: 2^16 segments.</summary>
        private const int MaxSegmentsPerCurve = 1 << 16;

        private static GraphicsPath Bezier(PointF p0, PointF c1, PointF c2, PointF p1)
        {
            var path = new GraphicsPath();
            path.AddBezier(p0, c1, c2, p1);
            return path;
        }

        [TestMethod]
        public void Flatten_BezierWithNaNControlPoint_BecomesOneSegmentToItsEndPoint()
        {
            using var path = Bezier(new PointF(0, 0), new PointF(float.NaN, 10), new PointF(20, 10), new PointF(30, 0));

            path.Flatten();

            PointF[] pts = path.PathPoints;
            Assert.AreEqual(2, pts.Length);
            Assert.AreEqual(new PointF(0, 0), pts[0]);
            Assert.AreEqual(new PointF(30, 0), pts[1]);
            Assert.AreEqual((byte)PathPointType.Line, path.PathTypes[1]);
        }

        [TestMethod]
        public void Flatten_BezierWithInfiniteEndPoint_Ends()
        {
            using var path = Bezier(new PointF(0, 0), new PointF(10, 10), new PointF(20, 10),
                                    new PointF(float.PositiveInfinity, float.NegativeInfinity));

            path.Flatten();

            Assert.AreEqual(2, path.PointCount);
            Assert.IsTrue(float.IsPositiveInfinity(path.PathPoints[1].X));
        }

        [TestMethod]
        public void Flatten_BezierWithNaNStartPoint_Ends()
        {
            using var path = Bezier(new PointF(float.NaN, float.NaN), new PointF(10, 10), new PointF(20, 10), new PointF(30, 0));

            path.Flatten();

            Assert.AreEqual(2, path.PointCount);
            Assert.AreEqual(new PointF(30, 0), path.PathPoints[1]);
        }

        [TestMethod]
        public void Flatten_ClosedBezierWithNaN_KeepsTheCloseFlag()
        {
            using var path = Bezier(new PointF(0, 0), new PointF(10, float.NaN), new PointF(20, 10), new PointF(30, 0));
            path.CloseFigure();

            path.Flatten();

            Assert.AreEqual((byte)PathPointType.CloseSubpath,
                            (byte)(path.PathTypes[path.PointCount - 1] & (byte)PathPointType.CloseSubpath));
        }

        [TestMethod]
        public void Flatten_NaNFlatness_StopsAtTheSubdivisionLimit()
        {
            using var path = Bezier(new PointF(0, 0), new PointF(10, 40), new PointF(20, -40), new PointF(30, 0));

            path.Flatten(null, float.NaN);

            Assert.AreEqual(1 + MaxSegmentsPerCurve, path.PointCount);
            Assert.AreEqual(new PointF(30, 0), path.PathPoints[path.PointCount - 1]);
        }

        [TestMethod]
        public void Flatten_FiniteCurve_IsStillApproximatedWithinTheFlatness()
        {
            using var path = Bezier(new PointF(0, 0), new PointF(0, 100), new PointF(100, 100), new PointF(100, 0));

            path.Flatten(null, 0.25f);

            // More than one segment, far fewer than the limit, and the middle of the curve (50, 75) is on the polyline.
            Assert.IsTrue(path.PointCount > 4 && path.PointCount < 1000, $"{path.PointCount} points");
            float best = float.MaxValue;
            PointF[] pts = path.PathPoints;
            for (int i = 1; i < pts.Length; i++)
                best = Math.Min(best, DistanceToSegment(new PointF(50, 75), pts[i - 1], pts[i]));
            Assert.IsTrue(best <= 0.25f, $"distance {best}");
        }

        [TestMethod]
        public void DrawBezier_WithNaNAndInfinitePoints_DoesNotCrash()
        {
            using var bmp = new Bitmap(40, 40);
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.Black, 2f);

            g.DrawBezier(pen, new PointF(0, 0), new PointF(float.NaN, 10), new PointF(20, 10), new PointF(30, 30));
            g.DrawBezier(pen, new PointF(0, 0), new PointF(10, 10), new PointF(20, 10), new PointF(float.PositiveInfinity, 30));
            g.DrawBezier(pen, new PointF(-1e30f, 0), new PointF(1e30f, 1e30f), new PointF(-1e30f, 1e30f), new PointF(1e30f, 0));
        }

        [TestMethod]
        public void FillPath_WithNaNBezier_DoesNotCrash()
        {
            using var bmp = new Bitmap(40, 40);
            using var g = Graphics.FromImage(bmp);
            using var brush = new SolidBrush(Color.Black);
            using var path = Bezier(new PointF(0, 0), new PointF(10, float.NaN), new PointF(20, 30), new PointF(30, 0));
            path.CloseFigure();

            g.FillPath(brush, path);
        }

        private static float DistanceToSegment(PointF p, PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float lenSq = dx * dx + dy * dy;
            float t = lenSq == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0, 1);
            float x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            return (float)Math.Sqrt(x * x + y * y);
        }
    }
}
