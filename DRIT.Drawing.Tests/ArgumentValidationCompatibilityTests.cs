using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;
using DRIT.Drawing.Vector.Svg;
using DrawingPen = DRIT.Drawing.Pens.Pen;
using DrawingBrushes = DRIT.Drawing.Brushes.Brushes;
using DrawingPens = DRIT.Drawing.Pens.Pens;
using AdjustableArrowCap = DRIT.Drawing.Pens.AdjustableArrowCap;
using CustomLineCap = DRIT.Drawing.Pens.CustomLineCap;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Argument rules that System.Drawing 8.0 enforces and DRIT.Drawing now enforces too (each rule was probed against
    /// System.Drawing.Common on Windows), and the defaults aligned with it.
    /// </summary>
    [TestClass]
    public class ArgumentValidationCompatibilityTests
    {
        private static PointF[] Points(int n)
        {
            var p = new PointF[n];
            for (int i = 0; i < n; i++) p[i] = new PointF(i * 10, (i % 2) * 10);
            return p;
        }

        private static Graphics NewGraphics(out Bitmap bmp)
        {
            bmp = new Bitmap(20, 20);
            return Graphics.FromImage(bmp);
        }

        // ── GraphicsPath ─────────────────────────────────────────────────────

        [TestMethod]
        public void AddBeziers_NeedsFourPointsOrThreeMoreForEachCurve()
        {
            foreach (int n in new[] { 0, 1, 2, 3, 5, 6, 8 })
                Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddBeziers(Points(n)), n + " points");
            foreach (int n in new[] { 4, 7, 10 })
            {
                var path = new GraphicsPath();
                path.AddBeziers(Points(n));
                Assert.AreEqual(n, path.PointCount);
            }
            Assert.ThrowsException<ArgumentNullException>(() => new GraphicsPath().AddBeziers((PointF[])null!));
        }

        [TestMethod]
        public void AddPolygon_NeedsThreePoints()
        {
            foreach (int n in new[] { 0, 1, 2 })
                Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddPolygon(Points(n)), n + " points");
            new GraphicsPath().AddPolygon(Points(3));
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddPolygon(new Point[2]));
        }

        [TestMethod]
        public void AddLines_RejectsAnEmptyArray()
        {
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddLines(Array.Empty<PointF>()));
            var path = new GraphicsPath();
            path.AddLines(Points(1));
            Assert.AreEqual(1, path.PointCount);
        }

        [TestMethod]
        public void AddArc_RejectsAZeroOrNegativeSize()
        {
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddArc(0, 0, 0, 10, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddArc(0, 0, 10, 0, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddArc(0, 0, -10, 10, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddArc(new Rectangle(0, 0, 0, 5), 0, 90));
            new GraphicsPath().AddArc(0, 0, 10, 10, 0, 90);
        }

        [TestMethod]
        public void AddPath_RejectsAnEmptyPath()
        {
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddPath(new GraphicsPath(), false));
            Assert.ThrowsException<ArgumentNullException>(() => new GraphicsPath().AddPath(null!, false));
        }

        // ── Graphics ─────────────────────────────────────────────────────────

        [TestMethod]
        public void DrawArcPieAndFillPie_RejectAnEmptyRectangle()
        {
            using var g = NewGraphics(out var bmp);
            using var pen = new DrawingPen(Color.Black);
            using var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Black);
            var flat = new RectangleF(0, 0, 0, 10);
            Assert.ThrowsException<ArgumentException>(() => g.DrawArc(pen, flat, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => g.DrawPie(pen, flat, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => g.FillPie(brush, flat, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => g.DrawArc(pen, new RectangleF(0, 0, 10, -5), 0, 90));
            g.DrawArc(pen, new RectangleF(0, 0, 10, 10), 0, 90);
            bmp.Dispose();
        }

        [TestMethod]
        public void BeginContainer_RejectsWorldAndDisplayUnits()
        {
            using var g = NewGraphics(out var bmp);
            var r = new RectangleF(0, 0, 1, 1);
            Assert.ThrowsException<ArgumentException>(() => g.BeginContainer(r, r, GraphicsUnit.World));
            Assert.ThrowsException<ArgumentException>(() => g.BeginContainer(r, r, GraphicsUnit.Display));
            g.EndContainer(g.BeginContainer(r, r, GraphicsUnit.Pixel));
            bmp.Dispose();
        }

        [TestMethod]
        public void DrawImage_NeedsExactlyThreePointsAndNoWorldSourceUnit()
        {
            using var g = NewGraphics(out var bmp);
            foreach (int n in new[] { 0, 1, 2, 4, 5 })
                Assert.ThrowsException<ArgumentException>(() => g.DrawImage(bmp, Points(n)), n + " points");
            g.DrawImage(bmp, new[] { new PointF(0, 0), new PointF(10, 0), new PointF(0, 10) });
            var rect = new RectangleF(0, 0, 5, 5);
            Assert.ThrowsException<ArgumentException>(() => g.DrawImage(bmp, rect, rect, GraphicsUnit.World));
            bmp.Dispose();
        }

        [TestMethod]
        public void PageScaleAndPageUnit_RejectInvalidValues()
        {
            using var g = NewGraphics(out var bmp);
            Assert.ThrowsException<ArgumentException>(() => g.PageScale = 0f);
            Assert.ThrowsException<ArgumentException>(() => g.PageScale = -1f);
            Assert.ThrowsException<ArgumentException>(() => g.PageScale = float.PositiveInfinity);
            Assert.ThrowsException<ArgumentException>(() => g.PageUnit = GraphicsUnit.World);
            g.PageScale = 2f;
            g.PageUnit = GraphicsUnit.Millimeter;
            Assert.AreEqual(2f, g.PageScale);
            bmp.Dispose();
        }

        [TestMethod]
        public void DrawPolygonAndDrawBeziers_StayLenientAboutShortArrays()
        {
            using var g = NewGraphics(out var bmp);
            using var pen = new DrawingPen(Color.Black);
            g.DrawPolygon(pen, Points(2));
            g.DrawBeziers(pen, Points(3));
            bmp.Dispose();
        }

        // ── Pen ──────────────────────────────────────────────────────────────

        [TestMethod]
        public void DashPattern_RejectsEmptyAndNonPositiveLengths()
        {
            using var pen = new DrawingPen(Color.Black);
            Assert.ThrowsException<ArgumentException>(() => pen.DashPattern = Array.Empty<float>());
            Assert.ThrowsException<ArgumentException>(() => pen.DashPattern = new[] { -1f, 1f });
            Assert.ThrowsException<ArgumentException>(() => pen.DashPattern = new[] { 0f, 1f });
            Assert.ThrowsException<ArgumentNullException>(() => pen.DashPattern = null!);
            pen.DashPattern = new[] { 3f };
            CollectionAssert.AreEqual(new[] { 3f }, pen.DashPattern);
        }

        [TestMethod]
        public void CompoundArray_IsEmptyByDefaultAndValidatesItsValues()
        {
            using var pen = new DrawingPen(Color.Black);
            Assert.AreEqual(0, pen.CompoundArray.Length);

            Assert.ThrowsException<ArgumentException>(() => pen.CompoundArray = Array.Empty<float>());
            Assert.ThrowsException<ArgumentException>(() => pen.CompoundArray = new[] { 0f, 0.5f, 1f });
            Assert.ThrowsException<ArgumentException>(() => pen.CompoundArray = new[] { 0f, 2f });
            Assert.ThrowsException<ArgumentException>(() => pen.CompoundArray = new[] { -0.1f, 0.5f });
            Assert.ThrowsException<ArgumentException>(() => pen.CompoundArray = new[] { 0.5f, 0.2f });
            pen.CompoundArray = new[] { 0f, 0.5f, 0.5f, 1f };
            CollectionAssert.AreEqual(new[] { 0f, 0.5f, 0.5f, 1f }, pen.CompoundArray);
            using var clone = (DrawingPen)pen.Clone();
            CollectionAssert.AreEqual(pen.CompoundArray, clone.CompoundArray);
        }

        [TestMethod]
        public void ImportedZeroLengthDashes_StillRender()
        {
            // SVG allows a zero-length dash (a dot with round caps); the importer must not hit the System.Drawing rule.
            var scene = SvgReader.ReadString(
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\">" +
                "<line x1=\"0\" y1=\"5\" x2=\"20\" y2=\"5\" stroke=\"black\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-dasharray=\"0 4\"/></svg>");
            Assert.IsNotNull(scene);
        }

        // ── Other value types ────────────────────────────────────────────────

        [TestMethod]
        public void ColorMatrix_NeedsFiveRowsOfFiveValues()
        {
            Assert.ThrowsException<ArgumentException>(() => new ColorMatrix(new[] { new float[5], new float[5], new float[5], new float[5] }));
            Assert.ThrowsException<ArgumentException>(() => new ColorMatrix(new[] { new float[4], new float[5], new float[5], new float[5], new float[5] }));
            Assert.ThrowsException<ArgumentNullException>(() => new ColorMatrix(null!));
            var rows = new float[5][];
            for (int i = 0; i < 5; i++) { rows[i] = new float[5]; rows[i][i] = 1f; }
            Assert.AreEqual(1f, new ColorMatrix(rows)[4, 4]);
        }

        [TestMethod]
        public void MatrixInvert_OfASingularMatrixThrowsArgumentException()
        {
            Assert.ThrowsException<ArgumentException>(() => new Matrix(0, 0, 0, 0, 0, 0).Invert());
            Assert.ThrowsException<ArgumentException>(() => new Matrix(float.NaN, 0, 0, 1, 0, 0).Invert());
            var m = new Matrix(2, 0, 0, 2, 0, 0);
            m.Invert();
            Assert.AreEqual(0.5f, m.Elements[0]);
        }

        [TestMethod]
        public void StringFormat_FirstTabOffsetMustNotBeNegative()
        {
            Assert.ThrowsException<ArgumentException>(() => new StringFormat().SetTabStops(-1f, new[] { 1f }));
            new StringFormat().SetTabStops(0f, new[] { 1f, 2f });
        }

        [TestMethod]
        public void HatchBrush_RejectsAnUndefinedStyle()
        {
            Assert.ThrowsException<ArgumentException>(() => new HatchBrush((HatchStyle)99, Color.Red, Color.Blue));
            Assert.ThrowsException<ArgumentException>(() => new HatchBrush((HatchStyle)(-1), Color.Red, Color.Blue));
            new HatchBrush(HatchStyle.SolidDiamond, Color.Red, Color.Blue);
        }

        // ── Gradient brushes ─────────────────────────────────────────────────

        [TestMethod]
        public void LinearGradientBrush_RejectsAnEmptyRectangle()
        {
            Assert.ThrowsException<ArgumentException>(() => new LinearGradientBrush(new RectangleF(0, 0, 0, 10), Color.Red, Color.Blue, 0f));
            Assert.ThrowsException<ArgumentException>(() => new LinearGradientBrush(new RectangleF(0, 0, 10, 0), Color.Red, Color.Blue, LinearGradientMode.Horizontal));
            new LinearGradientBrush(new RectangleF(0, 0, 10, 10), Color.Red, Color.Blue, 0f);
        }

        [TestMethod]
        public void BlendShapes_RejectFocusAndScaleOutsideZeroToOne()
        {
            var linear = new LinearGradientBrush(new RectangleF(0, 0, 10, 10), Color.Red, Color.Blue, 0f);
            Assert.ThrowsException<ArgumentException>(() => linear.SetBlendTriangularShape(2f));
            Assert.ThrowsException<ArgumentException>(() => linear.SetBlendTriangularShape(-1f));
            Assert.ThrowsException<ArgumentException>(() => linear.SetBlendTriangularShape(0.5f, 2f));
            Assert.ThrowsException<ArgumentException>(() => linear.SetSigmaBellShape(2f));
            Assert.ThrowsException<ArgumentException>(() => linear.SetSigmaBellShape(0.5f, 2f));
            linear.SetBlendTriangularShape(0.5f);
            linear.SetSigmaBellShape(0.5f, 0.5f);

            var path = new PathGradientBrush(Points(3));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => path.SetBlendTriangularShape(2f));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => path.SetSigmaBellShape(2f));
        }

        [TestMethod]
        public void BlendAndInterpolationColors_AreValidatedWhenAssigned()
        {
            var linear = new LinearGradientBrush(new RectangleF(0, 0, 10, 10), Color.Red, Color.Blue, 0f);
            Assert.ThrowsException<ArgumentException>(() => linear.Blend = new Blend(2) { Factors = new[] { 0f, 1f }, Positions = new[] { 0.2f, 1f } });
            Assert.ThrowsException<ArgumentException>(() => linear.Blend = new Blend(2) { Factors = new[] { 0f, 1f }, Positions = new[] { 0f, 0.5f, 1f } });
            linear.Blend = new Blend(2) { Factors = new[] { 0f, 2f }, Positions = new[] { 0f, 1f } };

            Assert.ThrowsException<ArgumentException>(() => linear.InterpolationColors = new ColorBlend(1));
            Assert.ThrowsException<ArgumentException>(() => linear.InterpolationColors = new ColorBlend(2)
                { Colors = new[] { Color.Red, Color.Blue }, Positions = new[] { 0.1f, 1f } });
            Assert.ThrowsException<ArgumentNullException>(() => linear.InterpolationColors = null!);
            linear.InterpolationColors = new ColorBlend(3)
                { Colors = new[] { Color.Red, Color.Green, Color.Blue }, Positions = new[] { 0f, 0.5f, 1f } };

            var path = new PathGradientBrush(Points(3));
            Assert.ThrowsException<ArgumentException>(() => path.InterpolationColors = new ColorBlend(1));
            Assert.ThrowsException<ArgumentException>(() => path.SurroundColors = Array.Empty<Color>());
        }

        [TestMethod]
        public void SvgGradientStops_NotSpanningZeroToOne_StillImport()
        {
            var scene = SvgReader.ReadString(
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\"><defs>" +
                "<linearGradient id=\"g\"><stop offset=\"0.2\" stop-color=\"red\"/><stop offset=\"0.5\" stop-color=\"green\"/><stop offset=\"0.8\" stop-color=\"blue\"/></linearGradient></defs>" +
                "<rect width=\"20\" height=\"20\" fill=\"url(#g)\"/></svg>");
            Assert.IsNotNull(scene);
        }

        // ── Defaults ─────────────────────────────────────────────────────────

        [TestMethod]
        public void NewBlendAndColorBlend_HaveOneElement()
        {
            Assert.AreEqual(1, new Blend().Factors.Length);
            Assert.AreEqual(1, new Blend().Positions.Length);
            Assert.AreEqual(1, new ColorBlend().Colors.Length);
            Assert.AreEqual(1, new ColorBlend().Positions.Length);
        }

        [TestMethod]
        public void LineCaps_StartWithTheSystemDrawingBaseCapAndJoin()
        {
            var arrow = new AdjustableArrowCap(3f, 3f);
            Assert.AreEqual(LineCap.Triangle, arrow.BaseCap);
            Assert.AreEqual(LineJoin.Miter, arrow.StrokeJoin);
            Assert.AreEqual(LineJoin.Miter, new CustomLineCap(null, null).StrokeJoin);
        }

        [TestMethod]
        public void ColorName_AndToString_FollowSystemDrawing()
        {
            Assert.AreEqual("Red", Color.Red.Name);
            Assert.AreEqual("Color [Red]", Color.Red.ToString());
            Assert.AreEqual("ffff0000", Color.FromArgb(255, 255, 0, 0).Name);
            Assert.AreEqual("a010203", Color.FromArgb(10, 1, 2, 3).Name, "no leading zeros");
            Assert.AreEqual("80ff0000", Color.FromArgb(128, Color.Red).Name);
            Assert.AreEqual("0", Color.Empty.Name);
            Assert.AreEqual("Color [Empty]", Color.Empty.ToString());
            Assert.AreEqual("Color [A=255, R=255, G=0, B=0]", Color.FromArgb(255, 255, 0, 0).ToString());
            Assert.AreEqual("Color [Transparent]", Color.Transparent.ToString());
        }

        [TestMethod]
        public void HatchStyleMax_IsTheSystemDrawingValue()
        {
            Assert.AreEqual(4, (int)HatchStyle.Max);
            Assert.AreEqual(0, (int)HatchStyle.Min);
        }

        [TestMethod]
        public void MetafileFrameUnitAndEmfType_HaveTheSystemDrawingValues()
        {
            Assert.AreEqual(2, (int)MetafileFrameUnit.Pixel);
            Assert.AreEqual(3, (int)MetafileFrameUnit.Point);
            Assert.AreEqual(4, (int)MetafileFrameUnit.Inch);
            Assert.AreEqual(5, (int)MetafileFrameUnit.Document);
            Assert.AreEqual(6, (int)MetafileFrameUnit.Millimeter);
            Assert.AreEqual(7, (int)MetafileFrameUnit.GdiCompatible);
            Assert.AreEqual(3, (int)EmfType.EmfOnly);
            Assert.AreEqual(4, (int)EmfType.EmfPlusOnly);
            Assert.AreEqual(5, (int)EmfType.EmfPlusDual);
        }
    }
}
