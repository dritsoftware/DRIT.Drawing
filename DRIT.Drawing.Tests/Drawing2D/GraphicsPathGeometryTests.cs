using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class GraphicsPathGeometryTests
    {
        private static void AssertRect(RectangleF expected, RectangleF actual, float delta = 0.01f)
        {
            Assert.AreEqual(expected.X, actual.X, delta, "X");
            Assert.AreEqual(expected.Y, actual.Y, delta, "Y");
            Assert.AreEqual(expected.Width, actual.Width, delta, "Width");
            Assert.AreEqual(expected.Height, actual.Height, delta, "Height");
        }

        // ---- rounded rectangle ----

        [TestMethod]
        public void RoundedRectangle_IsOneClosedFigureInsideItsRectangle()
        {
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(2f, 3f, 12f, 8f, 3f, 2f);

            AssertRect(new RectangleF(2f, 3f, 12f, 8f), path.GetTightBounds());
            int starts = 0;
            foreach (byte t in path.PathTypes) if ((t & 0x07) == 0) starts++;
            Assert.AreEqual(1, starts);
            Assert.AreNotEqual(0, path.PathTypes[path.PathTypes.Length - 1] & (byte)PathPointType.CloseSubpath);
        }

        [TestMethod]
        public void RoundedRectangle_CutsTheCorners()
        {
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(0f, 0f, 20f, 20f, 6f, 6f);

            Assert.IsTrue(path.FillContains(new PointF(10f, 10f)));
            Assert.IsTrue(path.FillContains(new PointF(10f, 0.5f)));
            Assert.IsFalse(path.FillContains(new PointF(0.5f, 0.5f), 0f), "the corner is rounded off");
            Assert.IsTrue(path.FillContains(new PointF(6f - 6f * 0.7071f + 0.2f, 6f - 6f * 0.7071f + 0.2f)), "inside the quarter circle");
        }

        [TestMethod]
        public void RoundedRectangle_LimitsRadiiToHalfTheSides()
        {
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(0f, 0f, 10f, 4f, 99f, 99f);

            AssertRect(new RectangleF(0f, 0f, 10f, 4f), path.GetTightBounds());
            Assert.IsFalse(path.FillContains(new PointF(0.2f, 0.2f), 0f));
            Assert.IsTrue(path.FillContains(new PointF(5f, 2f)));
        }

        [TestMethod]
        public void RoundedRectangle_WithoutRadiiIsTheRectangle()
        {
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(1f, 2f, 5f, 6f, 0f, 3f);

            Assert.AreEqual(4, path.PathPoints.Length);
            Assert.IsTrue(path.FillContains(new PointF(1.05f, 2.05f)));
        }

        [TestMethod]
        public void FillAndDrawRoundedRectangle_PaintTheShape()
        {
            using var bitmap = new Bitmap(20, 20);
            using (var g = Graphics.FromImage(bitmap))
            {
                using var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Red);
                g.FillRoundedRectangle(brush, 2f, 2f, 16f, 16f, 6f, 6f);
            }

            Assert.AreEqual(255, bitmap.GetPixel(10, 10).A);
            Assert.AreEqual(0, bitmap.GetPixel(2, 2).A, "the corner pixel stays unpainted");
            Assert.AreEqual(255, bitmap.GetPixel(10, 2).A);

            using var outline = new Bitmap(20, 20);
            using (var g = Graphics.FromImage(outline))
            using (var pen = new Pen(Color.Blue, 2f))
                g.DrawRoundedRectangle(pen, 2f, 2f, 16f, 16f, 6f, 6f);
            Assert.AreEqual(0, outline.GetPixel(10, 10).A, "only the outline is drawn");
            Assert.AreEqual(255, outline.GetPixel(10, 2).A);
        }

        // ---- elliptical arc between two points ----

        [TestMethod]
        public void Arc_ClockwiseSemicircleRunsOverTheTop()
        {
            using var path = new GraphicsPath();
            path.AddArc(new PointF(0f, 0f), new PointF(10f, 0f), new SizeF(5f, 5f), 0f, false, true);
            AssertRect(new RectangleF(0f, -5f, 10f, 5f), path.GetTightBounds());
            Assert.AreEqual(new PointF(10f, 0f), path.GetLastPoint());
        }

        [TestMethod]
        public void Arc_CounterClockwiseSemicircleRunsUnderneath()
        {
            using var path = new GraphicsPath();
            path.AddArc(new PointF(0f, 0f), new PointF(10f, 0f), new SizeF(5f, 5f), 0f, false, false);
            AssertRect(new RectangleF(0f, 0f, 10f, 5f), path.GetTightBounds());
        }

        [TestMethod]
        public void Arc_LargeArcTakesTheLongWay()
        {
            using var small = new GraphicsPath();
            small.AddArc(new PointF(0f, 0f), new PointF(6f, 0f), new SizeF(5f, 5f), 0f, false, true);
            using var large = new GraphicsPath();
            large.AddArc(new PointF(0f, 0f), new PointF(6f, 0f), new SizeF(5f, 5f), 0f, true, true);

            Assert.IsTrue(small.GetTightBounds().Height < large.GetTightBounds().Height);
            // the large arc of a circle with radius 5 through (0,0) and (6,0) reaches a height of 5 + 4 = 9 above the chord
            Assert.AreEqual(9f, large.GetTightBounds().Height, 0.01f);
            Assert.AreEqual(1f, small.GetTightBounds().Height, 0.01f);
        }

        [TestMethod]
        public void Arc_TooSmallRadiiAreScaledUp()
        {
            using var path = new GraphicsPath();
            path.AddArc(new PointF(0f, 0f), new PointF(10f, 0f), new SizeF(1f, 1f), 0f, false, true);
            AssertRect(new RectangleF(0f, -5f, 10f, 5f), path.GetTightBounds());
        }

        [TestMethod]
        public void Arc_RotatedEllipseKeepsItsEndPoints()
        {
            using var path = new GraphicsPath();
            path.AddArc(new PointF(0f, 0f), new PointF(8f, 6f), new SizeF(10f, 4f), 30f, false, true);
            Assert.AreEqual(new PointF(0f, 0f), path.PathPoints[0]);
            Assert.AreEqual(new PointF(8f, 6f), path.GetLastPoint());
        }

        [TestMethod]
        public void Arc_ZeroRadiusIsALine_AndEqualPointsAddNothing()
        {
            using var line = new GraphicsPath();
            line.AddArc(new PointF(0f, 0f), new PointF(4f, 4f), new SizeF(0f, 3f), 0f, false, true);
            Assert.AreEqual(2, line.PathPoints.Length);

            using var nothing = new GraphicsPath();
            nothing.AddArc(new PointF(2f, 2f), new PointF(2f, 2f), new SizeF(3f, 3f), 0f, false, true);
            Assert.AreEqual(0, nothing.PathPoints.Length);
        }

        [TestMethod]
        public void Arc_ContinuesTheOpenFigure()
        {
            using var path = new GraphicsPath();
            path.AddLine(new PointF(-5f, 0f), new PointF(0f, 0f));
            path.AddArc(new PointF(0f, 0f), new PointF(10f, 0f), new SizeF(5f, 5f), 0f, false, true);
            int starts = 0;
            foreach (byte t in path.PathTypes) if ((t & 0x07) == 0) starts++;
            Assert.AreEqual(1, starts);
        }

        // ---- quadratic Bézier ----

        [TestMethod]
        public void QuadraticBezier_PassesThroughTheMiddleAtHalfTheControlHeight()
        {
            using var path = new GraphicsPath();
            path.AddQuadraticBezier(new PointF(0f, 0f), new PointF(5f, 10f), new PointF(10f, 0f));
            AssertRect(new RectangleF(0f, 0f, 10f, 5f), path.GetTightBounds());
            Assert.AreEqual(4, path.PathPoints.Length);
        }

        // ---- exact hit tests ----

        [TestMethod]
        public void FillContains_CountsTheEdgeAndCornersAsInside()
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(2f, 3f, 4f, 5f));

            Assert.IsTrue(path.FillContains(new PointF(2f, 3f), 0f));
            Assert.IsTrue(path.FillContains(new PointF(6f, 8f), 0f));
            Assert.IsTrue(path.FillContains(new PointF(5.99f, 7.99f), 0f));
            Assert.IsFalse(path.FillContains(new PointF(6.01f, 8f), 0f));
            Assert.IsFalse(path.FillContains(new PointF(1.99f, 5f), 0f));
        }

        [TestMethod]
        public void FillContains_WithoutATolerance_UsesTheWpfHitRadius()
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(2f, 3f, 4f, 5f));

            Assert.IsTrue(path.FillContains(new PointF(6.2f, 5f)));
            Assert.IsFalse(path.FillContains(new PointF(6.3f, 5f)));
            Assert.IsTrue(path.FillContains(new PointF(1.8f, 5f)));
            Assert.IsFalse(path.FillContains(new PointF(1.6f, 5f)));
            Assert.IsFalse(path.FillContains(new PointF(6.2f, 5f), -1f), "a negative tolerance counts as zero");
        }

        [TestMethod]
        public void FillContains_DoesNotRoundToAPixel_WhileIsVisibleDoes()
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(2f, 3f, 4f, 5f));

            var nearEdge = new PointF(1.6f, 5f);
            Assert.IsFalse(path.FillContains(nearEdge, 0f));
            Assert.IsTrue(path.IsVisible(nearEdge), "IsVisible keeps the nearest-pixel rule of GDI+");
        }

        [TestMethod]
        public void FillContains_ToleranceReachesAroundTheShape()
        {
            using var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(0f, 0f, 10f, 10f));

            Assert.IsFalse(path.FillContains(new PointF(11f, 5f)));
            Assert.IsFalse(path.FillContains(new PointF(11f, 5f), 0.5f));
            Assert.IsTrue(path.FillContains(new PointF(11f, 5f), 1.5f));
            Assert.IsFalse(path.FillContains(new PointF(13f, 5f), 1.5f));
        }

        [TestMethod]
        public void FillContains_FollowsTheFillMode()
        {
            foreach (var mode in new[] { FillMode.Alternate, FillMode.Winding })
            {
                using var path = new GraphicsPath(mode);
                path.AddRectangle(new RectangleF(0f, 0f, 10f, 10f));
                path.AddRectangle(new RectangleF(2f, 2f, 6f, 6f));
                Assert.AreEqual(mode == FillMode.Winding, path.FillContains(new PointF(5f, 5f)), mode.ToString());
                Assert.IsTrue(path.FillContains(new PointF(1f, 1f)));
            }
        }

        [TestMethod]
        public void FillContains_OfALineHasNoArea()
        {
            using var path = new GraphicsPath();
            path.AddLine(0f, 0f, 10f, 0f);
            Assert.IsFalse(path.FillContains(new PointF(5f, 0f), 0f));
            Assert.IsFalse(path.FillContains(new PointF(5f, 0f)));
        }

        [TestMethod]
        public void StrokeContains_UsesTheExactWidthOfThePen()
        {
            using var path = new GraphicsPath();
            path.AddLine(2f, 4f, 12f, 4f);
            using var pen = new Pen(Color.Red, 4f);

            Assert.IsTrue(path.StrokeContains(pen, new PointF(6f, 5.5f)));
            Assert.IsFalse(path.StrokeContains(pen, new PointF(6f, 6.5f)));
            Assert.IsFalse(path.StrokeContains(pen, new PointF(13f, 4f)), "flat caps end at the line");
            Assert.IsTrue(path.StrokeContains(pen, new PointF(6f, 6.2f)), "within the default hit radius of 0.25");
            Assert.IsFalse(path.StrokeContains(pen, new PointF(6f, 6.2f), 0f));
            Assert.IsTrue(path.StrokeContains(pen, new PointF(6f, 6.5f), 1f));
        }

        [TestMethod]
        public void StrokeContains_ThinPenIsNotWidenedToAPixel()
        {
            using var path = new GraphicsPath();
            path.AddLine(0f, 5f, 10f, 5f);
            using var pen = new Pen(Color.Black, 0.2f);

            Assert.IsTrue(path.StrokeContains(pen, new PointF(5f, 5.05f), 0f));
            Assert.IsFalse(path.StrokeContains(pen, new PointF(5f, 5.2f), 0f));
            Assert.IsFalse(path.StrokeContains(pen, new PointF(5f, 5.4f)));
        }

        [TestMethod]
        public void StrokeContains_HonoursDashesAndCaps()
        {
            using var path = new GraphicsPath();
            path.AddLine(0f, 5f, 20f, 5f);
            using var dashed = new Pen(Color.Black, 2f) { DashPattern = new[] { 2f, 2f } };
            Assert.IsTrue(path.StrokeContains(dashed, new PointF(1f, 5f)), "inside the first dash (0..4)");
            Assert.IsFalse(path.StrokeContains(dashed, new PointF(6f, 5f)), "in the gap (4..8)");

            using var round = new Pen(Color.Black, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            Assert.IsTrue(path.StrokeContains(round, new PointF(-1.5f, 5f)));
            Assert.IsFalse(path.StrokeContains(round, new PointF(-2.5f, 5f)));
        }

        [TestMethod]
        public void StrokeContains_RequiresAPen()
        {
            using var path = new GraphicsPath();
            path.AddLine(0f, 0f, 1f, 1f);
            Assert.ThrowsException<ArgumentNullException>(() => path.StrokeContains(null!, new PointF(0f, 0f)));
            Assert.ThrowsException<ArgumentNullException>(() => path.GetRenderBounds(null!));
        }

        // ---- tight bounds ----

        [TestMethod]
        public void TightBounds_FollowTheCurveNotTheControlPoints()
        {
            using var path = new GraphicsPath();
            path.AddBezier(0f, 0f, 0f, 10f, 10f, 10f, 10f, 0f);

            AssertRect(new RectangleF(0f, 0f, 10f, 7.5f), path.GetTightBounds());
            AssertRect(new RectangleF(0f, 0f, 10f, 10f), path.GetBounds());
        }

        [TestMethod]
        public void TightBounds_OfAnEllipseAreItsBox_AndFollowAMatrix()
        {
            using var path = new GraphicsPath();
            path.AddEllipse(1f, 2f, 6f, 4f);
            AssertRect(new RectangleF(1f, 2f, 6f, 4f), path.GetTightBounds());

            using var scale = new Matrix(2f, 0f, 0f, 3f, 10f, 0f);
            AssertRect(new RectangleF(12f, 6f, 12f, 12f), path.GetTightBounds(scale));
        }

        [TestMethod]
        public void TightBounds_EmptyPathIsEmpty()
        {
            using var path = new GraphicsPath();
            Assert.AreEqual(RectangleF.Empty, path.GetTightBounds());
            using var pen = new Pen(Color.Black, 2f);
            Assert.AreEqual(RectangleF.Empty, path.GetRenderBounds(pen));
        }

        [TestMethod]
        public void RenderBounds_AreTheStrokeWithoutTheGdiPlusAllowance()
        {
            using var path = new GraphicsPath();
            path.AddLine(2f, 2f, 10f, 2f);
            using var pen = new Pen(Color.Red, 4f);

            AssertRect(new RectangleF(2f, 0f, 8f, 4f), path.GetRenderBounds(pen));
            Assert.IsTrue(path.GetBounds(null, pen).Width > 8f, "GetBounds adds its cap allowance");

            using var round = new Pen(Color.Red, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            AssertRect(new RectangleF(0f, 0f, 12f, 4f), path.GetRenderBounds(round));
        }

        // ---- preset dash patterns ----

        [TestMethod]
        public void DashPattern_ReadsBackThePresetOfTheStyle()
        {
            using var pen = new Pen(Color.Black);
            Assert.AreEqual(0, pen.DashPattern.Length);

            pen.DashStyle = DashStyle.Dash;
            CollectionAssert.AreEqual(new[] { 3f, 1f }, pen.DashPattern);
            pen.DashStyle = DashStyle.Dot;
            CollectionAssert.AreEqual(new[] { 1f, 1f }, pen.DashPattern);
            pen.DashStyle = DashStyle.DashDot;
            CollectionAssert.AreEqual(new[] { 3f, 1f, 1f, 1f }, pen.DashPattern);
            pen.DashStyle = DashStyle.DashDotDot;
            CollectionAssert.AreEqual(new[] { 3f, 1f, 1f, 1f, 1f, 1f }, pen.DashPattern);
            pen.DashStyle = DashStyle.Solid;
            Assert.AreEqual(0, pen.DashPattern.Length);
        }

        [TestMethod]
        public void DashPattern_ReadBackCanBeAssignedAndKeepsTheStyleCustom()
        {
            using var pen = new Pen(Color.Black, 2f) { DashStyle = DashStyle.Dash };
            pen.DashPattern = pen.DashPattern;
            Assert.AreEqual(DashStyle.Custom, pen.DashStyle);
            CollectionAssert.AreEqual(new[] { 3f, 1f }, pen.DashPattern);
        }
    }
}
