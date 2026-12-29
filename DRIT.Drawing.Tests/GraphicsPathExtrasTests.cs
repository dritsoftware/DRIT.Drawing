using System;
using System.Linq;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// AddPie, GetLastPoint, markers, Warp and GraphicsPathIterator. Expected values were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class GraphicsPathExtrasTests
    {
        private static void AssertPath(GraphicsPath path, (float X, float Y, byte Type)[] expected, float tolerance = 0.001f)
        {
            Assert.AreEqual(expected.Length, path.PointCount, "point count");
            var pts = path.PathPoints;
            var types = path.PathTypes;
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i].X, pts[i].X, tolerance, "x" + i);
                Assert.AreEqual(expected[i].Y, pts[i].Y, tolerance, "y" + i);
                Assert.AreEqual(expected[i].Type, types[i], "type" + i);
            }
        }

        [TestMethod]
        public void AddPie_QuarterCircle()
        {
            var p = new GraphicsPath();
            p.AddPie(0, 0, 10, 10, 0, 90);
            AssertPath(p, new[] { (5f, 5f, (byte)0x00), (10f, 5f, (byte)0x01), (10f, 7.761f, (byte)0x03), (7.761f, 10f, (byte)0x03), (5f, 10f, (byte)0x83) });
        }

        [TestMethod]
        public void AddPie_OnAnEllipse()
        {
            var p = new GraphicsPath();
            p.AddPie(0, 0, 20, 10, 30, 120);
            // The arc of an ellipse is split at different points than a circle's, so only the ends are compared.
            Assert.AreEqual(new PointF(10f, 5f), p.PathPoints[0]);
            Assert.AreEqual(16.547f, p.PathPoints[1].X, 0.01f);
            Assert.AreEqual(8.78f, p.PathPoints[1].Y, 0.01f);
            Assert.AreEqual(3.453f, p.PathPoints[p.PointCount - 1].X, 0.01f);
            Assert.AreEqual(8.78f, p.PathPoints[p.PointCount - 1].Y, 0.01f);
            Assert.AreEqual(0x83, p.PathTypes[p.PointCount - 1]);
        }

        [TestMethod]
        public void AddPie_FullCircle_HasTwelveCurvePoints()
        {
            foreach (float sweep in new[] { 360f, 450f })
            {
                var p = new GraphicsPath();
                p.AddPie(0, 0, 10, 10, 0, sweep);
                Assert.AreEqual(14, p.PointCount, "sweep " + sweep);
                Assert.AreEqual(0x83, p.PathTypes[13]);
            }
        }

        [TestMethod]
        public void AddPie_ZeroSweep_IsTheCenterOnly()
        {
            var p = new GraphicsPath();
            p.AddPie(0, 0, 10, 10, 0, 0);
            AssertPath(p, new[] { (5f, 5f, (byte)0x80) });
        }

        [TestMethod]
        public void AddPie_StartsANewFigure_AndZeroSizeThrows()
        {
            var p = new GraphicsPath();
            p.AddLines(new[] { new PointF(1, 1), new PointF(5, 5) });
            p.AddPie(0, 0, 10, 10, 0, 90);
            AssertPath(p, new[] { (1f, 1f, (byte)0x00), (5f, 5f, (byte)0x01), (5f, 5f, (byte)0x00), (10f, 5f, (byte)0x01), (10f, 7.761f, (byte)0x03), (7.761f, 10f, (byte)0x03), (5f, 10f, (byte)0x83) });

            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddPie(0, 0, 0, 10, 0, 90));
            Assert.ThrowsException<ArgumentException>(() => new GraphicsPath().AddPie(0, 0, 10, -1, 0, 90));
        }

        [TestMethod]
        public void AddPie_IntegerAndRectangleOverloads()
        {
            var a = new GraphicsPath(); a.AddPie(1, 2, 10, 10, 0, 90);
            var b = new GraphicsPath(); b.AddPie(new Rectangle(1, 2, 10, 10), 0, 90);
            var c = new GraphicsPath(); c.AddPie(1f, 2f, 10f, 10f, 0f, 90f);
            CollectionAssert.AreEqual(a.PathPoints, b.PathPoints);
            CollectionAssert.AreEqual(a.PathPoints, c.PathPoints);
        }

        [TestMethod]
        public void GetLastPoint()
        {
            var p = new GraphicsPath();
            Assert.ThrowsException<ArgumentException>(() => p.GetLastPoint());
            p.AddLines(new[] { new PointF(1, 2), new PointF(3, 4) });
            Assert.AreEqual(new PointF(3, 4), p.GetLastPoint());
            p.CloseFigure();
            Assert.AreEqual(new PointF(3, 4), p.GetLastPoint());
            p.AddRectangle(new RectangleF(5, 5, 2, 2));
            Assert.AreEqual(new PointF(5, 7), p.GetLastPoint());
        }

        [TestMethod]
        public void SetMarkers_MarksTheLastPoint_ClearMarkersRemovesThem()
        {
            var p = new GraphicsPath();
            p.SetMarkers(); // empty path: nothing happens
            p.ClearMarkers();
            p.AddRectangle(new RectangleF(0, 0, 10, 10));
            p.SetMarkers();
            CollectionAssert.AreEqual(new byte[] { 0x00, 0x01, 0x01, 0xA1 }, p.PathTypes);

            p.AddLines(new[] { new PointF(20, 0), new PointF(30, 0) });
            p.SetMarkers();
            Assert.AreEqual(0x21, p.PathTypes[p.PointCount - 1]);

            p.ClearMarkers();
            CollectionAssert.AreEqual(new byte[] { 0x00, 0x01, 0x01, 0x81, 0x00, 0x01 }, p.PathTypes);
        }

        private static GraphicsPath Square()
        {
            var p = new GraphicsPath();
            p.AddRectangle(new RectangleF(0, 0, 10, 10));
            return p;
        }

        private static readonly PointF[] Quad = { new PointF(0, 0), new PointF(20, 0), new PointF(0, 10), new PointF(15, 12) };

        [TestMethod]
        public void Warp_Perspective_FourPoints_MapsTheCorners()
        {
            var p = Square();
            p.Warp(Quad, new RectangleF(0, 0, 10, 10));
            AssertPath(p, new[] { (0f, 0f, (byte)0x00), (20f, 0f, (byte)0x01), (15f, 12f, (byte)0x01), (0f, 10f, (byte)0x81) });
        }

        [TestMethod]
        public void Warp_ThreePoints_IsAnAffineMap()
        {
            foreach (var mode in new[] { WarpMode.Perspective, WarpMode.Bilinear })
            {
                var p = Square();
                p.Warp(new[] { new PointF(5, 5), new PointF(15, 10), new PointF(0, 20) }, new RectangleF(0, 0, 10, 10), null, mode);
                var pts = p.PathPoints;
                Assert.AreEqual(new PointF(5, 5), pts[0]);
                Assert.AreEqual(new PointF(15, 10), pts[1]);
                Assert.AreEqual(new PointF(10, 25), pts[2]);
                Assert.AreEqual(new PointF(0, 20), pts[3]);
            }
        }

        [TestMethod]
        public void Warp_InteriorPoints_PerspectiveAndBilinear()
        {
            var lines = new[] { new PointF(0, 0), new PointF(10, 5), new PointF(3, 7) };
            var types = new byte[] { 0, 1, 1 };

            var persp = new GraphicsPath(lines, types);
            persp.Warp(Quad, new RectangleF(0, 0, 10, 10), null, WarpMode.Perspective);
            AssertPath(persp, new[] { (0f, 0f, (byte)0), (17.1429f, 6.8571f, (byte)1), (4.2254f, 7.8873f, (byte)1) }, 0.001f);

            var bilinear = new GraphicsPath(lines, types);
            bilinear.Warp(Quad, new RectangleF(0, 0, 10, 10), null, WarpMode.Bilinear);
            AssertPath(bilinear, new[] { (0f, 0f, (byte)0), (17.5f, 6f, (byte)1), (4.95f, 7.42f, (byte)1) }, 0.001f);
        }

        [TestMethod]
        public void Warp_SourceRectangleOffsetAndPointsOutsideIt()
        {
            var offset = new GraphicsPath(new[] { new PointF(0, 0), new PointF(10, 5) }, new byte[] { 0, 1 });
            offset.Warp(Quad, new RectangleF(2, 3, 5, 4));
            AssertPath(offset, new[] { (-7.1217f, -10.6825f, (byte)0), (31.7881f, 7.947f, (byte)1) }, 0.001f);

            var outside = new GraphicsPath(new[] { new PointF(-5, -5), new PointF(15, 15) }, new byte[] { 0, 1 });
            outside.Warp(Quad, new RectangleF(0, 0, 10, 10));
            AssertPath(outside, new[] { (-8.1081f, -6.4865f, (byte)0), (21.9512f, 17.561f, (byte)1) }, 0.001f);
        }

        [TestMethod]
        public void Warp_AppliesTheMatrixAfterTheWarp()
        {
            var p = new GraphicsPath(new[] { new PointF(2, 2), new PointF(8, 8) }, new byte[] { 0, 1 });
            p.Warp(new[] { new PointF(0, 0), new PointF(20, 0), new PointF(0, 20) }, new RectangleF(0, 0, 10, 10), new Matrix(1, 0, 0, 1, 10, 0));
            AssertPath(p, new[] { (14f, 4f, (byte)0), (26f, 16f, (byte)1) });
        }

        [TestMethod]
        public void Warp_MoreThanFourPoints_UsesTheFirstThree_AndFewerThanThreeIsAnError()
        {
            var p = new GraphicsPath(new[] { new PointF(0, 0), new PointF(10, 5) }, new byte[] { 0, 1 });
            p.Warp(new[] { Quad[0], Quad[1], Quad[2], Quad[3], new PointF(99, 99) }, new RectangleF(0, 0, 10, 10));
            Assert.AreEqual(20f, p.PathPoints[1].X, 0.001f);
            Assert.AreEqual(5f, p.PathPoints[1].Y, 0.001f);

            Assert.ThrowsException<ArgumentNullException>(() => Square().Warp(null!, new RectangleF(0, 0, 1, 1)));
            Assert.ThrowsException<ArgumentException>(() => Square().Warp(new[] { Quad[0], Quad[1] }, new RectangleF(0, 0, 1, 1)));
        }

        [TestMethod]
        public void Warp_FlattensCurves()
        {
            var p = new GraphicsPath();
            p.AddEllipse(0, 0, 10, 10);
            p.Warp(Quad, new RectangleF(0, 0, 10, 10));
            Assert.IsTrue(p.PathTypes.All(t => (t & 7) != 3), "no curve segments remain");
            Assert.AreEqual(17.1429f, p.PathPoints[0].X, 0.001f);
            Assert.AreEqual(6.8571f, p.PathPoints[0].Y, 0.001f);
        }

        // The path the iterator numbers below were recorded from: a square, an open figure with a marker and a curve, and a line.
        private static GraphicsPath IteratorPath()
        {
            var pts = new[]
            {
                new PointF(0, 0), new PointF(10, 0), new PointF(10, 10), new PointF(0, 10),
                new PointF(20, 0), new PointF(30, 0), new PointF(30, 10), new PointF(25, 20), new PointF(22, 20), new PointF(20, 10),
                new PointF(40, 0), new PointF(50, 10),
            };
            var types = new byte[] { 0, 1, 1, 0x81, 0, 1, 0x21, 3, 3, 3, 0, 1 };
            return new GraphicsPath(pts, types);
        }

        [TestMethod]
        public void Iterator_CountsAndCurve()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            Assert.AreEqual(12, it.Count);
            Assert.AreEqual(3, it.SubpathCount);
            Assert.IsTrue(it.HasCurve());

            using var empty = new GraphicsPathIterator(new GraphicsPath());
            Assert.AreEqual(0, empty.Count);
            Assert.AreEqual(0, empty.SubpathCount);
            Assert.IsFalse(empty.HasCurve());
            Assert.AreEqual(0, empty.NextSubpath(out _, out _, out _));
        }

        [TestMethod]
        public void Iterator_NextSubpath()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            Assert.AreEqual(4, it.NextSubpath(out int s, out int e, out bool closed));
            Assert.AreEqual((0, 3, true), (s, e, closed));
            Assert.AreEqual(6, it.NextSubpath(out s, out e, out closed));
            Assert.AreEqual((4, 9, false), (s, e, closed));
            Assert.AreEqual(2, it.NextSubpath(out s, out e, out closed));
            Assert.AreEqual((10, 11, false), (s, e, closed));
            Assert.AreEqual(0, it.NextSubpath(out s, out e, out closed));
            Assert.AreEqual((0, 0, true), (s, e, closed));

            it.Rewind();
            Assert.AreEqual(4, it.NextSubpath(out _, out _, out _));
        }

        [TestMethod]
        public void Iterator_NextSubpath_IntoAPath()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            var target = new GraphicsPath();
            Assert.AreEqual(4, it.NextSubpath(target, out bool closed));
            Assert.IsTrue(closed);
            CollectionAssert.AreEqual(new byte[] { 0, 1, 1, 0x81 }, target.PathTypes);
            Assert.AreEqual(6, it.NextSubpath(target, out closed));
            Assert.IsFalse(closed);
            Assert.AreEqual(6, target.PointCount, "the path is replaced, not appended to");
            Assert.AreEqual(new PointF(20, 0), target.PathPoints[0]);
            Assert.AreEqual(2, it.NextSubpath(target, out closed));
            Assert.AreEqual(0, it.NextSubpath(target, out closed));
            Assert.AreEqual(2, target.PointCount, "unchanged at the end");
        }

        [TestMethod]
        public void Iterator_NextPathType_WalksTheRunsOfTheLastFigure()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            Assert.AreEqual(0, it.NextPathType(out _, out _, out _), "no figure fetched yet");

            it.NextSubpath(out _, out _, out _);
            Assert.AreEqual(4, it.NextPathType(out byte t, out int s, out int e));
            Assert.AreEqual((1, 0, 3), ((int)t, s, e));
            Assert.AreEqual(0, it.NextPathType(out t, out s, out e));

            it.NextSubpath(out _, out _, out _);
            Assert.AreEqual(3, it.NextPathType(out t, out s, out e));
            Assert.AreEqual((1, 4, 6), ((int)t, s, e));
            Assert.AreEqual(4, it.NextPathType(out t, out s, out e), "the next run starts at the last point of the run before");
            Assert.AreEqual((3, 6, 9), ((int)t, s, e));
            Assert.AreEqual(0, it.NextPathType(out _, out _, out _));
        }

        [TestMethod]
        public void Iterator_NextMarker()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            Assert.AreEqual(7, it.NextMarker(out int s, out int e));
            Assert.AreEqual((0, 6), (s, e));
            Assert.AreEqual(5, it.NextMarker(out s, out e));
            Assert.AreEqual((7, 11), (s, e));
            Assert.AreEqual(0, it.NextMarker(out _, out _));

            // Markers on the second and fourth point: the section after a marker starts at the next point and ends at the next marker or the end.
            var marked = new GraphicsPath(new[] { new PointF(0, 0), new PointF(1, 1), new PointF(2, 2), new PointF(3, 3) }, new byte[] { 0, 0x21, 0x21, 1 });
            using var it2 = new GraphicsPathIterator(marked);
            Assert.AreEqual(2, it2.NextMarker(out s, out e));
            Assert.AreEqual((0, 1), (s, e));
            Assert.AreEqual(2, it2.NextMarker(out s, out e));
            Assert.AreEqual((2, 3), (s, e));
            Assert.AreEqual(0, it2.NextMarker(out _, out _));

            using var it3 = new GraphicsPathIterator(new GraphicsPath(new[] { new PointF(0, 0), new PointF(1, 1) }, new byte[] { 0, 1 }));
            Assert.AreEqual(2, it3.NextMarker(out s, out e), "no marker: the whole path");
            Assert.AreEqual((0, 1), (s, e));
        }

        [TestMethod]
        public void Iterator_EnumerateAndCopyData()
        {
            using var it = new GraphicsPathIterator(IteratorPath());
            var pts = new PointF[12];
            var types = new byte[12];
            Assert.AreEqual(12, it.Enumerate(ref pts, ref types));
            Assert.AreEqual(new PointF(50, 10), pts[11]);
            Assert.AreEqual(0x21, types[6]);

            var p2 = new PointF[5];
            var t2 = new byte[5];
            Assert.AreEqual(3, it.CopyData(ref p2, ref t2, 2, 4));
            Assert.AreEqual(new PointF(10, 10), p2[0]);
            Assert.AreEqual(0x81, t2[1]);
            Assert.AreEqual(new PointF(20, 0), p2[2]);
            Assert.AreEqual(new PointF(0, 0), p2[3], "the rest is untouched");

            var small = new PointF[2];
            var smallTypes = new byte[2];
            Assert.ThrowsException<ArgumentException>(() => it.CopyData(ref small, ref smallTypes, 0, 5));
            Assert.AreEqual(0, it.CopyData(ref small, ref smallTypes, 3, 1));
            var mismatched = new byte[3];
            Assert.ThrowsException<ArgumentException>(() => it.CopyData(ref small, ref mismatched, 0, 1));
        }

        [TestMethod]
        public void Iterator_IsASnapshot_AndDisposedIteratorThrows()
        {
            var path = new GraphicsPath(new[] { new PointF(0, 0), new PointF(1, 1) }, new byte[] { 0, 1 });
            var it = new GraphicsPathIterator(path);
            path.AddLines(new[] { new PointF(5, 5), new PointF(6, 6) });
            Assert.AreEqual(2, it.Count);

            it.Dispose();
            it.Dispose();
            Assert.ThrowsException<ArgumentException>(() => it.Count);
            Assert.AreEqual(0, new GraphicsPathIterator(null).Count);
        }
    }
}
