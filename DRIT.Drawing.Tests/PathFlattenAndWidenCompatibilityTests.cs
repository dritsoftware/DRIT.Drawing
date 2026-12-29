using System;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DrawingPen = DRIT.Drawing.Pens.Pen;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// <see cref="GraphicsPath.Flatten()"/> and <see cref="GraphicsPath.Widen(DrawingPen)"/> follow GDI+. Expected values were recorded from
    /// System.Drawing.Common 8.0.
    /// </summary>
    [TestClass]
    public class PathFlattenAndWidenCompatibilityTests
    {
        private static void Check(float[] expected, GraphicsPath path, float tolerance = 0.0001f)
        {
            var pts = path.PathPoints;
            Assert.AreEqual(expected.Length / 2, pts.Length, "point count");
            for (int i = 0; i < pts.Length; i++)
            {
                Assert.AreEqual(expected[2 * i], pts[i].X, tolerance, "X of point " + i);
                Assert.AreEqual(expected[2 * i + 1], pts[i].Y, tolerance, "Y of point " + i);
            }
        }

        [TestMethod]
        public void Flatten_MovesTheCurvePointsOntoAGridOfAQuarterOfTheFlatness()
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Flatten();
                Check(new float[]
                {
                    8, 3, 7.6875f, 4.1875f, 6.875f, 5.125f, 5.5625f, 5.75f, 4, 6, 2.4375f, 5.75f, 1.1875f, 5.125f, 0.3125f, 4.1875f, 0, 3,
                    0.3125f, 1.875f, 1.1875f, 0.875f, 2.4375f, 0.25f, 4, 0, 5.5625f, 0.25f, 6.875f, 0.875f, 7.6875f, 1.875f, 8, 3,
                }, path);
                Assert.AreEqual((byte)PathPointType.Start, path.PathTypes[0]);
                Assert.IsTrue(path.PathTypes.Skip(1).Take(15).All(t => t == (byte)PathPointType.Line));
                Assert.AreEqual((byte)((byte)PathPointType.Line | (byte)PathPointType.CloseSubpath), path.PathTypes[16]);
            }
        }

        [TestMethod]
        public void Flatten_WithAMatrixAndAFlatness()
        {
            using (var path = new GraphicsPath())
            using (var m = new Matrix(1, 0, 0, 1, 5, 6))
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Flatten(m);
                Assert.AreEqual(17, path.PointCount);
                Assert.AreEqual(11.875f, path.PathPoints[2].X, 0.0001f);
                Assert.AreEqual(11.125f, path.PathPoints[2].Y, 0.0001f);
            }

            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Flatten(null, 10f);
                Check(new float[] { 10, 5, 5, 7.5f, 0, 5, 5, 0, 10, 5 }, path);
            }

            using (var path = new GraphicsPath())
            using (var m = new Matrix(1.5f, 0.5f, -0.5f, 1.5f, 0, 0))
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Flatten(m, 1.5f);
                Assert.AreEqual(9, path.PointCount);
                Check(new float[] { 10.5f, 8.625f, 7.875f, 11.25f, 3, 11.25f, -0.75f, 8.625f, -1.5f, 4.5f, 1.5f, 2.25f, 6, 2.25f, 10.125f, 4.875f, 10.5f, 8.625f }, path);
            }
        }

        [TestMethod]
        public void Flatten_WithANegativeFlatness_SnapsTheOtherWay()
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Flatten(null, -2.25f);
                Check(new float[] { 7.875f, 2.8125f, 3.9375f, 5.625f, 0, 2.8125f, 3.9375f, 0, 7.875f, 2.8125f }, path);
            }
        }

        [TestMethod]
        public void Flatten_MovesTheLinePointsOfAPathThatHasACurve_ButNotOfOtherPaths()
        {
            using (var lines = new GraphicsPath())
            {
                lines.AddLine(1.3f, 2.7f, 10, 3);
                lines.Flatten();
                Assert.AreEqual(1.3f, lines.PathPoints[0].X, 0.00001f);
                Assert.AreEqual(2.7f, lines.PathPoints[0].Y, 0.00001f);
            }

            using (var mixed = new GraphicsPath())
            {
                mixed.StartFigure();
                mixed.AddLine(1.3f, 2.7f, 10, 3);
                mixed.AddBezier(10, 3, 15, 20.5f, 25, -10.25f, 30, 10);
                mixed.Flatten();
                Assert.AreEqual(1.3125f, mixed.PathPoints[0].X, 0.00001f);
                Assert.AreEqual(2.75f, mixed.PathPoints[0].Y, 0.00001f);
            }
        }

        [TestMethod]
        public void Flatten_OfABezier_WithoutAFlatnessOfZero_ReturnsOnlyTheEndPoints()
        {
            using (var path = new GraphicsPath())
            {
                path.AddBezier(0, 0, 5, 20, 15, -10, 20, 10);
                path.Flatten(null, 0f);
                Assert.AreEqual(2, path.PointCount);
                Assert.AreEqual(20f, path.PathPoints[1].X, 0.0001f);
                Assert.AreEqual(10f, path.PathPoints[1].Y, 0.0001f);
            }
        }

        private static int CoveredPixels(GraphicsPath path)
        {
            int n = 0;
            for (int y = -10; y < 30; y++)
                for (int x = -10; x < 30; x++)
                    if (path.IsVisible(x, y)) n++;
            return n;
        }

        [TestMethod]
        public void Widen_ReturnsAWindingOutline_ThatFillsWithoutHoles()
        {
            // the pen covers 22, 66 and 110 pixels around the rectangle; an even-odd fill would leave holes where the pieces of the outline overlap
            int[] expected = { 22, 66, 110 };
            float[] widths = { 1, 3, 5 };
            for (int i = 0; i < widths.Length; i++)
            {
                using (var path = new GraphicsPath())
                using (var pen = new DrawingPen(Color.Black, widths[i]))
                {
                    path.AddRectangle(new RectangleF(1, 2, 5, 6));
                    path.Widen(pen);
                    Assert.AreEqual(FillMode.Winding, path.FillMode);
                    Assert.AreEqual(expected[i], CoveredPixels(path), "width " + widths[i]);
                }
            }
        }

        [TestMethod]
        public void Widen_WithAMatrix_ScalesThePen()
        {
            using (var path = new GraphicsPath())
            using (var pen = new DrawingPen(Color.Black, 1))
            using (var m = new Matrix(1.5f, 0.5f, -0.5f, 1.5f, 0, 0))
            {
                path.AddRectangle(new RectangleF(1, 2, 5, 6));
                path.Widen(pen, m);
                Assert.AreEqual(55, CoveredPixels(path));
            }

            using (var path = new GraphicsPath())
            using (var pen = new DrawingPen(Color.Black, 1))
            using (var m = new Matrix(2, 0, 0, 2, 0, 0))
            {
                path.AddRectangle(new RectangleF(1, 2, 5, 6));
                path.Widen(pen, m);
                Assert.AreEqual(88, CoveredPixels(path));
            }
        }

        [TestMethod]
        public void Widen_OfAnEllipseAndAThinPen()
        {
            using (var path = new GraphicsPath())
            using (var pen = new DrawingPen(Color.Black, 1))
            {
                path.AddEllipse(0, 0, 8, 6);
                path.Widen(pen);
                Assert.AreEqual(22, CoveredPixels(path));
            }

            // a pen narrower than a pixel is one pixel wide
            using (var path = new GraphicsPath())
            using (var pen = new DrawingPen(Color.Black, 0.3f))
            {
                path.AddLine(2, 2, 20, 2);
                path.Widen(pen);
                Assert.AreEqual(18, CoveredPixels(path));
            }
        }
    }
}
