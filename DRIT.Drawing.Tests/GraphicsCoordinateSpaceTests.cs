using System;
using DRIT.Drawing;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Enums;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Coordinate-space conversion, text contrast and visible-clip members of <see cref="Graphics"/>.
    /// Expected values were recorded from System.Drawing 8.0 on a 96 dpi bitmap.
    /// </summary>
    [TestClass]
    public class GraphicsCoordinateSpaceTests
    {
        private static Graphics Create(out Bitmap bmp)
        {
            bmp = new Bitmap(100, 100);
            bmp.SetResolution(96, 96);
            var g = Graphics.FromImage(bmp);
            g.TranslateTransform(10, 20);
            g.ScaleTransform(2, 3);
            return g;
        }

        private static void Check(CoordinateSpace dest, CoordinateSpace src, PointF a, PointF b, Graphics g)
        {
            var pts = new[] { new PointF(1, 1), new PointF(5, 7.5f) };
            g.TransformPoints(dest, src, pts);
            Assert.AreEqual(a.X, pts[0].X, 0.001f, dest + "<-" + src);
            Assert.AreEqual(a.Y, pts[0].Y, 0.001f, dest + "<-" + src);
            Assert.AreEqual(b.X, pts[1].X, 0.001f, dest + "<-" + src);
            Assert.AreEqual(b.Y, pts[1].Y, 0.001f, dest + "<-" + src);
        }

        [TestMethod]
        public void TransformPoints_PixelPageUnit()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                Check(CoordinateSpace.Device, CoordinateSpace.World, new PointF(12, 23), new PointF(20, 42.5f), g);
                Check(CoordinateSpace.World, CoordinateSpace.Device, new PointF(-4.5f, -6.3333f), new PointF(-2.5f, -4.1667f), g);
                Check(CoordinateSpace.Page, CoordinateSpace.World, new PointF(12, 23), new PointF(20, 42.5f), g);
                Check(CoordinateSpace.World, CoordinateSpace.Page, new PointF(-4.5f, -6.3333f), new PointF(-2.5f, -4.1667f), g);
                Check(CoordinateSpace.Device, CoordinateSpace.Page, new PointF(1, 1), new PointF(5, 7.5f), g);
                Check(CoordinateSpace.Page, CoordinateSpace.Device, new PointF(1, 1), new PointF(5, 7.5f), g);
                Check(CoordinateSpace.World, CoordinateSpace.World, new PointF(1, 1), new PointF(5, 7.5f), g);
            }
        }

        [TestMethod]
        public void TransformPoints_MillimeterPageUnitWithPageScale()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.PageUnit = GraphicsUnit.Millimeter;
                g.PageScale = 2;
                Check(CoordinateSpace.Device, CoordinateSpace.World, new PointF(90.7087f, 173.8582f), new PointF(151.1811f, 321.2598f), g);
                Check(CoordinateSpace.Page, CoordinateSpace.World, new PointF(12, 23), new PointF(20, 42.5f), g);
                Check(CoordinateSpace.Device, CoordinateSpace.Page, new PointF(7.5591f, 7.5591f), new PointF(37.7953f, 56.6929f), g);
                Check(CoordinateSpace.World, CoordinateSpace.Device, new PointF(-4.9339f, -6.6226f), new PointF(-4.6693f, -6.3359f), g);
            }
        }

        [TestMethod]
        public void TransformPoints_IntegerPointsAreRounded()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.PageUnit = GraphicsUnit.Millimeter;
                g.PageScale = 2;
                var pts = new[] { new Point(1, 1), new Point(5, 8) };
                g.TransformPoints(CoordinateSpace.Device, CoordinateSpace.World, pts);
                Assert.AreEqual(new Point(91, 174), pts[0]);
                Assert.AreEqual(new Point(151, 333), pts[1]);
            }
        }

        [TestMethod]
        public void TransformPoints_RejectsBadArguments()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                Assert.ThrowsException<ArgumentException>(() => g.TransformPoints((CoordinateSpace)5, CoordinateSpace.World, new[] { new PointF(1, 1) }));
                Assert.ThrowsException<ArgumentNullException>(() => g.TransformPoints(CoordinateSpace.World, CoordinateSpace.World, (PointF[])null!));
            }
        }

        [TestMethod]
        public void TextContrast_DefaultRangeAndSaveRestore()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                Assert.AreEqual(4, g.TextContrast);
                g.TextContrast = 8;
                Assert.AreEqual(8, g.TextContrast);
                Assert.ThrowsException<ArgumentException>(() => g.TextContrast = 13);
                Assert.ThrowsException<ArgumentException>(() => g.TextContrast = -1);
                var state = g.Save();
                g.TextContrast = 3;
                g.Restore(state);
                Assert.AreEqual(8, g.TextContrast);
            }
        }

        [TestMethod]
        public void IsVisibleClipEmpty_FollowsTheClipAndTheSurface()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.ResetTransform();
                Assert.IsFalse(g.IsVisibleClipEmpty);
                g.SetClip(new Rectangle(200, 200, 10, 10));
                Assert.IsTrue(g.IsVisibleClipEmpty);
                Assert.IsFalse(g.IsClipEmpty);
                g.SetClip(new Rectangle(0, 0, 0, 0));
                Assert.IsTrue(g.IsVisibleClipEmpty);
                Assert.IsTrue(g.IsClipEmpty);
                g.ResetClip();
                Assert.IsFalse(g.IsVisibleClipEmpty);
            }
        }
    }
}
