using System;
using System.Collections.Generic;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    /// <summary>The outline of overlapping figures, how two shapes lie to each other, and curve detection.</summary>
    [TestClass]
    public class GraphicsPathOverlayTests
    {
        private static GraphicsPath Rect(float x, float y, float w, float h)
        {
            var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(x, y, w, h));
            return path;
        }

        private static GraphicsPath Data(string pathData) => GraphicsPath.Parse(pathData);

        private static IntersectionDetail Fill(GraphicsPath a, GraphicsPath b)
        {
            using (a) using (b)
                return a.FillContainsWithDetail(b);
        }

        private static IntersectionDetail Fill(string a, string b) => Fill(Data(a), Data(b));

        // ── MayHaveCurves ──────────────────────────────────────────────────────

        [TestMethod]
        public void HasCurves_IsTrueForArcsEllipsesAndRoundedRectanglesOnly()
        {
            using var rect = Rect(0, 0, 10, 10);
            Assert.IsFalse(rect.HasCurves);
            using var ellipse = new GraphicsPath();
            ellipse.AddEllipse(0, 0, 10, 5);
            Assert.IsTrue(ellipse.HasCurves);
            using var rounded = new GraphicsPath();
            rounded.AddRoundedRectangle(0, 0, 10, 10, 2, 2);
            Assert.IsTrue(rounded.HasCurves);
            using var polygon = Data("M 0,0 L 5,0 L 5,5 Z");
            Assert.IsFalse(polygon.HasCurves);
            using var empty = new GraphicsPath();
            Assert.IsFalse(empty.HasCurves);
            using var flat = ellipse.Clone();
            flat.Flatten();
            Assert.IsFalse(flat.HasCurves, "a flattened ellipse has no curve left");
            using var iterator = new GraphicsPathIterator(ellipse);
            Assert.AreEqual(iterator.HasCurve(), ellipse.HasCurves);
        }

        // ── details: values WPF gives for these shapes ─────────────────────────

        [TestMethod]
        public void FillDetail_MatchesWpfForSimpleShapes()
        {
            // values recorded from WPF: a rectangle (0,0,10,10) against these
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill(Rect(0, 0, 10, 10), Rect(2, 2, 3, 3)));
            Assert.AreEqual(IntersectionDetail.FullyInside, Fill(Rect(0, 0, 10, 10), Rect(-5, -5, 30, 30)));
            Assert.AreEqual(IntersectionDetail.Intersects, Fill(Rect(0, 0, 10, 10), Rect(5, 5, 10, 10)));
            Assert.AreEqual(IntersectionDetail.Empty, Fill(Rect(0, 0, 10, 10), Rect(50, 50, 5, 5)));
            Assert.AreEqual(IntersectionDetail.Empty, Fill(Rect(0, 0, 10, 10), Rect(10, 10, 5, 5)), "corner to corner");
            Assert.AreEqual(IntersectionDetail.Intersects, Fill(Rect(0, 0, 10, 10), Rect(0, 0, 10, 10)), "the same area");
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill(Rect(0, 0, 10, 10), Rect(0, 2, 3, 3)), "sharing part of an edge from inside");
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill(Rect(0, 0, 10, 10), Rect(0, 0, 3, 3)), "sharing a corner from inside");
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill("M 0,0 L 10,0 L 10,10 L 0,10 Z", "M 5,0 L 10,5 L 5,10 L 0,5 Z"), "a diamond that touches four edges");
            Assert.AreEqual(IntersectionDetail.Empty, Fill("M 0,0 L 10,0 L 10,10 L 0,10 Z", "M 10,5 L 13,8 L 16,5 L 13,2 Z"), "a tip that touches an edge from outside");
            Assert.AreEqual(IntersectionDetail.Empty, Fill(Rect(0, 0, 10, 10), Rect(10.001f, 0, 5, 10)));
            Assert.AreEqual(IntersectionDetail.Intersects, Fill(Rect(0, 0, 10, 10), Rect(9.999f, 0, 5, 10)));
        }

        [TestMethod]
        public void FillDetail_FollowsTheFillModeAndHoles()
        {
            string ring = "F0 M 0,0 L 20,0 L 20,20 L 0,20 Z M 5,5 L 15,5 L 15,15 L 5,15 Z";
            Assert.AreEqual(IntersectionDetail.Empty, Fill(ring, "M 8,8 L 12,8 L 12,12 L 8,12 Z"), "in the hole");
            Assert.AreEqual(IntersectionDetail.Intersects, Fill(ring, "M 3,8 L 7,8 L 7,12 L 3,12 Z"), "across the edge of the hole");
            Assert.AreEqual(IntersectionDetail.FullyInside, Fill(ring, "M -1,-1 L 21,-1 L 21,21 L -1,21 Z"));
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill(ring, "M 1,1 L 3,1 L 3,3 L 1,3 Z"), "in the ring");
            string doubled = "M 0,0 L 10,0 L 10,10 L 0,10 Z M 2,2 L 8,2 L 8,8 L 2,8 Z";
            Assert.AreEqual(IntersectionDetail.Empty, Fill("F0 " + doubled, "M 3,3 L 5,3 L 5,5 L 3,5 Z"), "even-odd: a hole");
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill("F1 " + doubled, "M 3,3 L 5,3 L 5,5 L 3,5 Z"), "winding: both figures turn the same way, so no hole");
            Assert.AreEqual(IntersectionDetail.Empty, Fill("F1 M 0,0 L 10,0 L 10,10 L 0,10 Z M 2,2 L 2,8 L 8,8 L 8,2 Z", "M 3,3 L 5,3 L 5,5 L 3,5 Z"), "winding: opposite turns make a hole");
        }

        [TestMethod]
        public void FillDetail_TreatsCurvesAsCurves()
        {
            using var circle = new GraphicsPath();
            circle.AddEllipse(-10, -10, 20, 20);
            using var inscribed = Rect(-7, -7, 14, 14);
            Assert.AreEqual(IntersectionDetail.FullyContains, circle.FillContainsWithDetail(inscribed));
            using var outside = Rect(-8, -8, 16, 16);
            Assert.AreEqual(IntersectionDetail.Intersects, circle.FillContainsWithDetail(outside));
            using var around = Rect(-11, -11, 22, 22);
            Assert.AreEqual(IntersectionDetail.FullyInside, circle.FillContainsWithDetail(around));
            using var concentric = new GraphicsPath();
            concentric.AddEllipse(-4, -4, 8, 8);
            Assert.AreEqual(IntersectionDetail.FullyContains, circle.FillContainsWithDetail(concentric));
            using var tangent = new GraphicsPath();
            tangent.AddEllipse(8, -3, 6, 6); // touches at (8, 0)... leaves the circle at its edge
            Assert.AreEqual(IntersectionDetail.Intersects, circle.FillContainsWithDetail(tangent));
            using var apart = new GraphicsPath();
            apart.AddEllipse(10, -3, 6, 6);
            Assert.AreEqual(IntersectionDetail.Empty, circle.FillContainsWithDetail(apart));
            using var same = circle.Clone();
            Assert.AreEqual(IntersectionDetail.Intersects, circle.FillContainsWithDetail(same));
        }

        [TestMethod]
        public void FillDetail_OfLinesAndEmptyPaths()
        {
            using var empty = new GraphicsPath();
            using var square = Rect(0, 0, 10, 10);
            Assert.AreEqual(IntersectionDetail.Empty, empty.FillContainsWithDetail(square));
            Assert.AreEqual(IntersectionDetail.Empty, square.FillContainsWithDetail(empty));
            // WPF: a line inside the rectangle, across it, outside it, and on its edge
            Assert.AreEqual(IntersectionDetail.FullyInside, Fill("M 2,2 L 8,2", "M 0,0 L 10,0 L 10,10 L 0,10 Z"));
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill("M 0,0 L 10,0 L 10,10 L 0,10 Z", "M 2,2 L 8,2"));
            Assert.AreEqual(IntersectionDetail.Intersects, Fill("M -2,5 L 12,5", "M 0,0 L 10,0 L 10,10 L 0,10 Z"));
            Assert.AreEqual(IntersectionDetail.Empty, Fill("M -2,15 L 12,15", "M 0,0 L 10,0 L 10,10 L 0,10 Z"));
            Assert.AreEqual(IntersectionDetail.Intersects, Fill("M -2,10 L 12,10", "M 0,0 L 10,0 L 10,10 L 0,10 Z"));
            Assert.AreEqual(IntersectionDetail.Empty, Fill("M 0,0 L 10,10", "M 0,10 L 10,0"), "two lines have no area");
            Assert.ThrowsException<ArgumentNullException>(() => square.FillContainsWithDetail(null!));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => square.FillContainsWithDetail(square, 0f));
        }

        [TestMethod]
        public void FillDetail_OfAnOpenFigureFillsItClosed()
        {
            // WPF: an open triangle (0,0) (10,0) (10,10); a square near the hypotenuse inside and one outside
            Assert.AreEqual(IntersectionDetail.FullyContains, Fill("M 0,0 L 10,0 L 10,10", "M 8,1 L 9,1 L 9,2 L 8,2 Z"));
            Assert.AreEqual(IntersectionDetail.Empty, Fill("M 0,0 L 10,0 L 10,10", "M 1,8 L 2,8 L 2,9 L 1,9 Z"));
        }

        [TestMethod]
        public void FillDetail_AgreesWithWpfOnRandomShapes()
        {
            // Shapes with whole-number corners often touch each other (a corner on an edge, two edges on one line), and WPF's answer for those depends on
            // rounding and on the corner a figure starts at: the same two shapes can be Empty or Intersects. A case is touching when moving the second
            // shape a thousandth of a unit changes the answer here; the answers must agree for all the other cases.
            var generic = new List<string>();
            int compared = 0, touching = 0, touchingAgree = 0;
            foreach (var (a, b, expected) in WpfGeometryExpectations.Details)
            {
                IntersectionDetail got = Fill(a, b);
                bool stable = true;
                foreach (var (dx, dy) in new[] { (0.001f, 0f), (-0.001f, 0f), (0f, 0.001f), (0f, -0.001f), (0.001f, 0.001f), (-0.001f, -0.001f), (0.001f, -0.001f), (-0.001f, 0.001f) })
                {
                    using var first = Data(a);
                    using var second = Data(b);
                    using var move = new Matrix();
                    move.Translate(dx, dy);
                    second.Transform(move);
                    if (first.FillContainsWithDetail(second) != got) stable = false;
                }

                if (!stable)
                {
                    touching++;
                    if (got.ToString() == expected) touchingAgree++;
                    continue;
                }

                compared++;
                if (got.ToString() != expected)
                    generic.Add($"{a}  |  {b}: WPF {expected}, here {got}");
            }

            Console.WriteLine($"{compared} shapes that do not touch agree with WPF; {touching} touching cases, {touchingAgree} of them agree");
            Assert.IsTrue(compared > 300, compared + " shapes that do not touch");
            Assert.IsTrue(touching < 100, touching + " touching cases (" + touchingAgree + " agree)");
            Assert.AreEqual(0, generic.Count, generic.Count + " of " + compared + " differ:\n" + string.Join("\n", generic.Take(25)));
        }

        // ── stroke ─────────────────────────────────────────────────────────────

        [TestMethod]
        public void StrokeDetail_MatchesWpf()
        {
            // WPF: a pen of width 2 along the line (0,0) (20,0): the stroke is the band y from -1 to 1 (flat caps)
            using var line = Data("M 0,0 L 20,0");
            using var pen = new Pen(Color.Black, 2f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat };
            Assert.AreEqual(IntersectionDetail.FullyContains, line.StrokeContainsWithDetail(pen, Rect(5, -0.5f, 3, 1)));
            Assert.AreEqual(IntersectionDetail.Intersects, line.StrokeContainsWithDetail(pen, Rect(5, -3, 3, 6)));
            Assert.AreEqual(IntersectionDetail.Empty, line.StrokeContainsWithDetail(pen, Rect(5, 5, 3, 1)));
            Assert.AreEqual(IntersectionDetail.Intersects, line.StrokeContainsWithDetail(pen, Rect(5, 0, 3, 4)));
            Assert.AreEqual(IntersectionDetail.FullyContains, line.StrokeContainsWithDetail(pen, Rect(5, -0.5f, 3, 0.5f)));
            Assert.AreEqual(IntersectionDetail.Intersects, line.StrokeContainsWithDetail(pen, Rect(0, -1, 20, 2)), "exactly the stroke");
            // the stroke of a rectangle's outline does not reach a small rectangle inside
            using var outline = Rect(0, 0, 10, 10);
            Assert.AreEqual(IntersectionDetail.Empty, outline.StrokeContainsWithDetail(pen, Rect(2, 2, 3, 3)));
            Assert.AreEqual(IntersectionDetail.FullyInside, outline.StrokeContainsWithDetail(pen, Rect(-5, -5, 30, 30)));
            Assert.AreEqual(IntersectionDetail.Empty, new GraphicsPath().StrokeContainsWithDetail(pen, Rect(0, 0, 1, 1)));
            Assert.ThrowsException<ArgumentNullException>(() => line.StrokeContainsWithDetail(null!, outline));
            Assert.ThrowsException<ArgumentNullException>(() => line.StrokeContainsWithDetail(pen, null!));
        }

        [TestMethod]
        public void StrokeDetail_CountsDashesAndWidth()
        {
            using var line = Data("M 0,0 L 20,0");
            using var dashed = new Pen(Color.Black, 2f) { DashPattern = new[] { 2f, 2f }, StartCap = LineCap.Flat, EndCap = LineCap.Flat };
            // the dashes cover x 0..4, 8..12 (dash length 2 pen widths = 4); a rectangle in a gap is not touched
            Assert.AreEqual(IntersectionDetail.Empty, line.StrokeContainsWithDetail(dashed, Rect(4.5f, -0.5f, 3, 1)));
            Assert.AreEqual(IntersectionDetail.FullyContains, line.StrokeContainsWithDetail(dashed, Rect(0.5f, -0.5f, 3, 1)));
            using var wide = new Pen(Color.Black, 8f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat };
            Assert.AreEqual(IntersectionDetail.FullyContains, line.StrokeContainsWithDetail(wide, Rect(5, -3, 3, 6)));
        }

        // ── outline ────────────────────────────────────────────────────────────

        // true when the point is in the area the path fills, by the fill mode of the path
        private static bool Fills(GraphicsPath path, float x, float y) => path.FillContains(new PointF(x, y), 0f);

        private static void AssertSameArea(GraphicsPath expected, GraphicsPath actual, string context, float step = 0.37f)
        {
            for (float y = -1.13f; y < 18f; y += step)
                for (float x = -1.07f; x < 18f; x += step)
                    Assert.AreEqual(Fills(expected, x, y), Fills(actual, x, y), $"{context}: point ({x}, {y})");
        }

        private static int Figures(GraphicsPath path) => path.PathTypes.Count(t => (t & 0x07) == 0);

        [TestMethod]
        public void Outline_MergesOverlappingRectangles()
        {
            using var path = Data("F1 M 0,0 L 10,0 L 10,10 L 0,10 Z M 5,5 L 15,5 L 15,15 L 5,15 Z");
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.AreEqual(1, Figures(outline));
            Assert.AreEqual(FillMode.Alternate, outline.FillMode);
            AssertSameArea(path, outline, "union");
            Assert.AreEqual(path.GetArea(), outline.GetArea(), 0.001f);
            Assert.AreEqual(175f, outline.GetArea(), 0.001f);
            var corners = outline.PathPoints.Select(p => (p.X, p.Y)).ToHashSet();
            foreach (var corner in new[] { (0f, 0f), (10f, 0f), (10f, 5f), (15f, 5f), (15f, 15f), (5f, 15f), (5f, 10f), (0f, 10f) })
                Assert.IsTrue(corners.Contains(corner), $"corner {corner}");
        }

        [TestMethod]
        public void Outline_OfEvenOddOverlapIsTwoFigures()
        {
            using var path = Data("F0 M 0,0 L 10,0 L 10,10 L 0,10 Z M 5,5 L 15,5 L 15,15 L 5,15 Z");
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.AreEqual(2, Figures(outline));
            AssertSameArea(path, outline, "even-odd");
            Assert.AreEqual(150f, outline.GetArea(), 0.001f);
        }

        [TestMethod]
        public void Outline_DropsAFigureThatIsInsideAnotherOne()
        {
            using var path = Data("F1 M 0,0 L 10,0 L 10,10 L 0,10 Z M 2,2 L 8,2 L 8,8 L 2,8 Z");
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.AreEqual(1, Figures(outline));
            Assert.AreEqual(100f, outline.GetArea(), 0.001f);
            using var holes = Data("F1 M 0,0 L 10,0 L 10,10 L 0,10 Z M 2,2 L 2,8 L 8,8 L 8,2 Z");
            using GraphicsPath ring = holes.GetOutlinedPath();
            Assert.AreEqual(2, Figures(ring));
            Assert.AreEqual(64f, ring.GetArea(), 0.001f);
            AssertSameArea(holes, ring, "ring");
        }

        [TestMethod]
        public void Outline_CutsAFigureThatCrossesItself()
        {
            using var bowtie = Data("F1 M 0,0 L 10,10 L 10,0 L 0,10 Z");
            using GraphicsPath outline = bowtie.GetOutlinedPath();
            Assert.AreEqual(2, Figures(outline));
            AssertSameArea(bowtie, outline, "bow-tie");
            using var star = Data("F0 M 50,0 L 20,95 L 95,35 L 5,35 L 80,95 Z");
            using GraphicsPath tips = star.GetOutlinedPath();
            Assert.AreEqual(5, Figures(tips), "even-odd: the five tips, the middle is a hole");
            using var solid = Data("F1 M 50,0 L 20,95 L 95,35 L 5,35 L 80,95 Z");
            using GraphicsPath whole = solid.GetOutlinedPath();
            Assert.AreEqual(1, Figures(whole), "winding: one outline");
            Assert.AreEqual(10, whole.PointCount, "ten corners");
        }

        [TestMethod]
        public void Outline_MergesFiguresThatShareAnEdge()
        {
            using var path = Data("F1 M 0,0 L 5,0 L 5,5 L 0,5 Z M 5,0 L 10,0 L 10,5 L 5,5 Z");
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.AreEqual(1, Figures(outline));
            Assert.AreEqual(50f, outline.GetArea(), 0.001f);
            AssertSameArea(path, outline, "two halves");
        }

        [TestMethod]
        public void Outline_KeepsTheCurvesOfFiguresThatMeetNoOther()
        {
            using var path = new GraphicsPath();
            path.AddEllipse(0, 0, 10, 6);
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.IsTrue(outline.HasCurves);
            CollectionAssert.AreEqual(path.PathPoints.Select(p => (p.X, p.Y)).ToArray(), outline.PathPoints.Select(p => (p.X, p.Y)).ToArray());
            using var rounded = new GraphicsPath();
            rounded.AddRoundedRectangle(0, 0, 10, 10, 2, 2);
            rounded.AddRoundedRectangle(20, 0, 10, 10, 2, 2);
            using GraphicsPath two = rounded.GetOutlinedPath();
            Assert.AreEqual(2, Figures(two));
            Assert.IsTrue(two.HasCurves);
        }

        [TestMethod]
        public void Outline_FlattensCurvesWhereFiguresMeet()
        {
            using var path = new GraphicsPath(FillMode.Winding);
            path.AddEllipse(0, 0, 10, 10);
            path.AddEllipse(6, 0, 10, 10);
            using GraphicsPath outline = path.GetOutlinedPath();
            Assert.AreEqual(1, Figures(outline));
            Assert.IsFalse(outline.HasCurves);
            AssertSameArea(path, outline, "two circles", 0.5f);
            Assert.AreEqual(path.GetArea(), outline.GetArea(), 0.3f);
            using GraphicsPath coarse = path.GetOutlinedPath(1f);
            Assert.IsTrue(coarse.PointCount < outline.PointCount);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => path.GetOutlinedPath(0f));
        }

        [TestMethod]
        public void Outline_OfEmptyAndDegenerateInput()
        {
            using var empty = new GraphicsPath();
            using GraphicsPath none = empty.GetOutlinedPath();
            Assert.AreEqual(0, none.PointCount);
            using var line = Data("M 0,0 L 10,0");
            Assert.AreEqual(0, line.GetOutlinedPath().PointCount, "a line has no area");
            using var open = Data("M 0,0 L 10,0 L 10,10");
            using GraphicsPath triangle = open.GetOutlinedPath();
            Assert.AreEqual(1, Figures(triangle));
            Assert.AreEqual(50f, triangle.GetArea(), 0.001f);
            using var doubled = Data("F0 M 0,0 L 10,0 L 10,10 L 0,10 Z M 0,0 L 10,0 L 10,10 L 0,10 Z");
            Assert.AreEqual(0, doubled.GetOutlinedPath().PointCount, "covered twice with even-odd");
        }

        [TestMethod]
        public void Outline_DoesNotChangeThePath()
        {
            using var path = Data("F1 M 0,0 L 10,0 L 10,10 L 0,10 Z M 5,5 L 15,5 L 15,15 L 5,15 Z");
            byte[] types = path.PathTypes;
            PointF[] points = path.PathPoints;
            path.GetOutlinedPath().Dispose();
            CollectionAssert.AreEqual(types, path.PathTypes);
            CollectionAssert.AreEqual(points, path.PathPoints);
        }

        [TestMethod]
        public void Outline_AgreesWithWpfOnRandomShapes()
        {
            var failures = new List<string>();
            foreach (var (source, wpfOutline) in WpfGeometryExpectations.Outlines)
            {
                using GraphicsPath path = Data(source);
                using GraphicsPath expected = Data(wpfOutline);
                using GraphicsPath got = path.GetOutlinedPath();
                int wrong = 0;
                for (float y = -0.9f; y < 16f; y += 0.53f)
                    for (float x = -0.9f; x < 16f; x += 0.53f)
                        if (Fills(expected, x, y) != Fills(got, x, y))
                            wrong++;
                if (wrong > 0 || Math.Abs(expected.GetArea() - got.GetArea()) > 0.01f)
                    failures.Add($"{source}: {wrong} points differ, area WPF {expected.GetArea()}, here {got.GetArea()}");
            }

            Assert.AreEqual(0, failures.Count, failures.Count + " differ:\n" + string.Join("\n", failures.Take(15)));
        }

        // ── combining ──────────────────────────────────────────────────────────

        private static CombineMode ModeOf(string wpfMode) => wpfMode switch
        {
            "Union" => CombineMode.Union,
            "Intersect" => CombineMode.Intersect,
            "Exclude" => CombineMode.Exclude,
            "Xor" => CombineMode.Xor,
            _ => throw new ArgumentException(wpfMode),
        };

        [TestMethod]
        public void Combine_AgreesWithWpfOnRandomShapes()
        {
            var failures = new List<string>();
            int touching = 0;
            foreach (var (mode, a, b, wpfResult) in WpfGeometryExpectations.Combines)
            {
                using GraphicsPath first = Data(a);
                using GraphicsPath second = Data(b);
                using GraphicsPath expected = Data(wpfResult);
                using GraphicsPath got = GraphicsPath.Combine(first, second, ModeOf(mode));
                Assert.AreEqual(FillMode.Alternate, got.FillMode);
                int wrong = 0;
                for (float y = -0.9f; y < 16f; y += 0.53f)
                    for (float x = -0.9f; x < 16f; x += 0.53f)
                        if (Fills(expected, x, y) != Fills(got, x, y))
                            wrong++;
                if (wrong > 0 || Math.Abs(expected.GetArea() - got.GetArea()) > 0.01f)
                    failures.Add($"{mode}: {a}  |  {b}: {wrong} points differ, area WPF {expected.GetArea()}, here {got.GetArea()}");
            }

            Assert.AreEqual(0, failures.Count, touching + " " + failures.Count + " differ:\n" + string.Join("\n", failures.Take(15)));
        }

        [TestMethod]
        public void Combine_OfCirclesHasTheAreasWpfGives()
        {
            using var first = new GraphicsPath();
            first.AddEllipse(-10, -10, 20, 20);
            using var second = new GraphicsPath();
            second.AddEllipse(-4, -10, 20, 20);
            // circles of radius 10 whose centres are 6 apart: the lens is 2 r^2 acos(d / 2r) - d / 2 sqrt(4 r^2 - d^2) = 195.98, so the areas are
            // (WPF's own GetArea gives 427.17, 192.60, 117.28 and 234.57: it flattens with a tolerance of 0.25)
            Assert.AreEqual(432.34f, GraphicsPath.Combine(first, second, CombineMode.Union).GetArea(), 0.3f);
            Assert.AreEqual(195.98f, GraphicsPath.Combine(first, second, CombineMode.Intersect).GetArea(), 0.3f);
            Assert.AreEqual(118.18f, GraphicsPath.Combine(first, second, CombineMode.Exclude).GetArea(), 0.3f);
            Assert.AreEqual(236.36f, GraphicsPath.Combine(first, second, CombineMode.Xor).GetArea(), 0.3f);
            Assert.AreEqual(118.18f, GraphicsPath.Combine(second, first, CombineMode.Complement).GetArea(), 0.3f);
            Assert.AreEqual(2, Figures(GraphicsPath.Combine(first, second, CombineMode.Xor)));
        }

        [TestMethod]
        public void Combine_KeepsTheCurvesOfFiguresThatMeetNoOther()
        {
            using var circle = new GraphicsPath();
            circle.AddEllipse(-10, -10, 20, 20);
            using var inner = Rect(-3, -3, 6, 6);
            using GraphicsPath ring = GraphicsPath.Combine(circle, inner, CombineMode.Exclude);
            Assert.AreEqual(2, Figures(ring));
            Assert.IsTrue(ring.HasCurves, "the circle is copied as it is");
            Assert.AreEqual(278.16f, ring.GetArea(), 0.3f); // pi 100 - 36 (WPF's GetArea says 273.39 for its coarser circle)
            Assert.IsFalse(Fills(ring, 0, 0));
            Assert.IsTrue(Fills(ring, 6, 0));
            using var far = Rect(40, 40, 6, 6);
            using GraphicsPath apart = GraphicsPath.Combine(circle, far, CombineMode.Union);
            Assert.AreEqual(2, Figures(apart));
            Assert.IsTrue(apart.HasCurves);
        }

        [TestMethod]
        public void Combine_ModesSelectTheAreas()
        {
            using var a = Rect(0, 0, 10, 10);
            using var b = Rect(5, 5, 10, 10);
            Assert.AreEqual(175f, GraphicsPath.Combine(a, b, CombineMode.Union).GetArea(), 0.001f);
            Assert.AreEqual(25f, GraphicsPath.Combine(a, b, CombineMode.Intersect).GetArea(), 0.001f);
            Assert.AreEqual(75f, GraphicsPath.Combine(a, b, CombineMode.Exclude).GetArea(), 0.001f);
            Assert.AreEqual(75f, GraphicsPath.Combine(a, b, CombineMode.Complement).GetArea(), 0.001f);
            Assert.AreEqual(150f, GraphicsPath.Combine(a, b, CombineMode.Xor).GetArea(), 0.001f);
            Assert.AreEqual(100f, GraphicsPath.Combine(a, b, CombineMode.Replace).GetArea(), 0.001f);
            using GraphicsPath exclude = GraphicsPath.Combine(a, b, CombineMode.Exclude);
            Assert.IsTrue(Fills(exclude, 2, 2));
            Assert.IsFalse(Fills(exclude, 7, 7));
            using GraphicsPath complement = GraphicsPath.Combine(a, b, CombineMode.Complement);
            Assert.IsTrue(Fills(complement, 12, 12));
            Assert.IsFalse(Fills(complement, 2, 2));
            using GraphicsPath none = GraphicsPath.Combine(a, Rect(50, 50, 1, 1), CombineMode.Intersect);
            Assert.AreEqual(0, none.PointCount);
            using var empty = new GraphicsPath();
            Assert.AreEqual(0, GraphicsPath.Combine(empty, empty, CombineMode.Union).PointCount);
            Assert.AreEqual(100f, GraphicsPath.Combine(a, empty, CombineMode.Union).GetArea(), 0.001f);
            Assert.AreEqual(0, GraphicsPath.Combine(a, empty, CombineMode.Intersect).PointCount);
        }

        [TestMethod]
        public void Combine_MergesTouchingShapesAndKeepsHoles()
        {
            using var left = Rect(0, 0, 5, 5);
            using var right = Rect(5, 0, 5, 5);
            using GraphicsPath joined = GraphicsPath.Combine(left, right, CombineMode.Union);
            Assert.AreEqual(1, Figures(joined));
            Assert.AreEqual(50f, joined.GetArea(), 0.001f);
            Assert.AreEqual(0, GraphicsPath.Combine(left, right, CombineMode.Intersect).PointCount, "sharing an edge is no overlap");
            using var big = Rect(0, 0, 20, 20);
            using var hole = Rect(5, 5, 10, 10);
            using GraphicsPath frame = GraphicsPath.Combine(big, hole, CombineMode.Exclude);
            using GraphicsPath filled = GraphicsPath.Combine(frame, hole, CombineMode.Union);
            Assert.AreEqual(1, Figures(filled));
            Assert.AreEqual(400f, filled.GetArea(), 0.001f);
        }

        [TestMethod]
        public void Combine_ValidatesItsArguments()
        {
            using var a = Rect(0, 0, 1, 1);
            Assert.ThrowsException<ArgumentNullException>(() => GraphicsPath.Combine(null!, a, CombineMode.Union));
            Assert.ThrowsException<ArgumentNullException>(() => GraphicsPath.Combine(a, null!, CombineMode.Union));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => GraphicsPath.Combine(a, a, (CombineMode)99));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => GraphicsPath.Combine(a, a, CombineMode.Union, 0f));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => GraphicsPath.Combine(a, a, CombineMode.Union, 0.1f, (ToleranceType)7));
        }

        // ── relative tolerance ─────────────────────────────────────────────────

        [TestMethod]
        public void RelativeHitRadius_IsAFractionOfTheLargerSide()
        {
            // recorded from WPF: a rectangle 100 by 40 with a relative tolerance of 0.01 hits up to 1 unit away, one of 0.05 up to 5
            using var rect = Rect(0, 0, 100, 40);
            Assert.IsTrue(rect.FillContains(new PointF(-0.9f, 20), 0.01f, ToleranceType.Relative));
            Assert.IsFalse(rect.FillContains(new PointF(-1.1f, 20), 0.01f, ToleranceType.Relative));
            Assert.IsTrue(rect.FillContains(new PointF(-4.1f, 20), 0.05f, ToleranceType.Relative));
            Assert.IsFalse(rect.FillContains(new PointF(-5.1f, 20), 0.05f, ToleranceType.Relative));
            Assert.IsFalse(rect.FillContains(new PointF(-0.4f, 20), 0.25f, ToleranceType.Absolute));
            Assert.IsTrue(rect.FillContains(new PointF(-0.2f, 20), 0.25f, ToleranceType.Absolute));
            // the larger side counts, whichever it is
            using var wide = Rect(0, 0, 1000, 10);
            Assert.IsTrue(wide.FillContains(new PointF(500, -9), 0.01f, ToleranceType.Relative));
            Assert.IsFalse(wide.FillContains(new PointF(500, -11), 0.01f, ToleranceType.Relative));
            using var tall = Rect(0, 0, 10, 1000);
            Assert.IsTrue(tall.FillContains(new PointF(-9, 500), 0.01f, ToleranceType.Relative));
            Assert.IsFalse(tall.FillContains(new PointF(-11, 500), 0.01f, ToleranceType.Relative));
            using var pen = new Pen(Color.Black, 2f);
            using var line = Data("M 0,0 L 100,0");
            Assert.IsTrue(line.StrokeContains(pen, new PointF(50, 3.9f), 0.03f, ToleranceType.Relative), "1 unit of stroke half width and 3 of radius");
            Assert.IsFalse(line.StrokeContains(pen, new PointF(50, 4.1f), 0.03f, ToleranceType.Relative));
        }

        [TestMethod]
        public void RelativeFlatness_IsAFractionOfTheLargerSide()
        {
            using var path = new GraphicsPath(FillMode.Winding);
            path.AddEllipse(0, 0, 20, 20);
            path.AddEllipse(12, 0, 20, 20);
            // the bounds are 32 wide: 0.01 is 0.32 units
            using GraphicsPath relative = path.GetOutlinedPath(0.01f, ToleranceType.Relative);
            using GraphicsPath absolute = path.GetOutlinedPath(0.32f);
            Assert.AreEqual(absolute.PointCount, relative.PointCount);
            using GraphicsPath fine = path.GetOutlinedPath(0.0005f, ToleranceType.Relative);
            Assert.IsTrue(fine.PointCount > relative.PointCount);
            using GraphicsPath combined = GraphicsPath.Combine(path, Rect(5, 5, 4, 4), CombineMode.Exclude, 0.01f, ToleranceType.Relative);
            Assert.IsTrue(combined.PointCount > 0);
            using var circle = new GraphicsPath();
            circle.AddEllipse(-10, -10, 20, 20);
            using var square = Rect(-7.05f, -7.05f, 14.1f, 14.1f);
            Assert.AreEqual(IntersectionDetail.FullyContains, circle.FillContainsWithDetail(square, 0.01f, ToleranceType.Absolute));
            Assert.AreEqual(IntersectionDetail.Intersects, circle.FillContainsWithDetail(square, 0.5f, ToleranceType.Relative), "WPF: a coarse flattening shrinks the circle");
            using var pen = new Pen(Color.Black, 2f);
            using var small = Rect(-6, -6, 12, 12);
            Assert.AreEqual(IntersectionDetail.Empty, circle.StrokeContainsWithDetail(pen, small, 0.01f, ToleranceType.Relative), "the corners are 8.5 from the centre, the stroke is 9 to 11");
            Assert.AreEqual(IntersectionDetail.Intersects, circle.StrokeContainsWithDetail(pen, square, 0.01f, ToleranceType.Relative));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => path.GetOutlinedPath(0f, ToleranceType.Relative));
        }

        [TestMethod]
        public void Outline_OfManyFiguresIsFastEnough()
        {
            using var path = new GraphicsPath(FillMode.Winding);
            for (int i = 0; i < 400; i++)
                path.AddRectangle(new RectangleF(i * 3f, (i % 7) * 2f, 10f, 10f));
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using GraphicsPath outline = path.GetOutlinedPath();
            timer.Stop();
            Assert.IsTrue(timer.ElapsedMilliseconds < 5000, timer.ElapsedMilliseconds + " ms");
            Assert.AreEqual(path.GetArea(), outline.GetArea(), path.GetArea() * 1e-4f);
        }
    }
}
