using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// A stroked line has joins: where two segments meet, the outer side of the corner is filled as the pen's <see cref="Pens.Pen.LineJoin"/> says (a miter
    /// up to <see cref="Pens.Pen.MiterLimit"/>, a bevel, or a round join), and a closed figure is joined where it closes.
    /// </summary>
    [TestClass]
    public class LineJoinRenderingTests
    {
        private static GraphicsPath Polyline(bool closed, params PointF[] points)
        {
            var types = new byte[points.Length];
            for (int i = 1; i < types.Length; i++)
                types[i] = (byte)PathPointType.Line;
            if (closed)
                types[types.Length - 1] |= (byte)PathPointType.CloseSubpath;
            return new GraphicsPath(points, types, FillMode.Alternate);
        }

        private static Bitmap Draw(GraphicsPath path, float width, LineJoin join, float miterLimit = 10f, SmoothingMode smoothing = SmoothingMode.AntiAlias)
        {
            var bmp = new Bitmap(100, 50);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = smoothing == SmoothingMode.None ? PixelOffsetMode.Default : PixelOffsetMode.Half;
            using var pen = new Pen(Color.Black, width) { LineJoin = join, MiterLimit = miterLimit };
            g.DrawPath(pen, path);
            return bmp;
        }

        private static bool Dark(Bitmap bmp, int x, int y) => bmp.GetPixel(x, y).R < 40;

        private static int Ink(Bitmap bmp)
        {
            int n = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y).R < 128)
                        n++;
            return n;
        }

        // a right-angle corner at (20, 10): up the line x = 20 from y = 40, then right along y = 10; the pen is 8 wide, so the outer corner is (16, 6)
        private static GraphicsPath Corner() => Polyline(false, new PointF(20, 40), new PointF(20, 10), new PointF(50, 10));

        [DataTestMethod]
        [DataRow(SmoothingMode.None)]
        [DataRow(SmoothingMode.AntiAlias)]
        public void Miter_FillsTheOuterCorner(SmoothingMode smoothing)
        {
            using Bitmap bmp = Draw(Corner(), 8, LineJoin.Miter, 10, smoothing);

            Assert.IsTrue(Dark(bmp, 16, 6), "the tip of the miter");
            Assert.IsTrue(Dark(bmp, 18, 8));
            Assert.IsFalse(Dark(bmp, 15, 6) || Dark(bmp, 16, 5), "and nothing beyond it");
        }

        [TestMethod]
        public void Bevel_CutsTheCornerOff()
        {
            using Bitmap bmp = Draw(Corner(), 8, LineJoin.Bevel);

            Assert.IsFalse(Dark(bmp, 16, 6), "the corner is not filled");
            Assert.IsTrue(Dark(bmp, 19, 9), "the middle of the join is");
            Assert.IsTrue(Dark(bmp, 18, 9), "a point inside the bevel");
        }

        [TestMethod]
        public void Round_FillsTheCornerWithAnArc()
        {
            using Bitmap bmp = Draw(Corner(), 8, LineJoin.Round);

            Assert.IsFalse(Dark(bmp, 16, 6), "the square corner is not filled");
            Assert.IsTrue(Dark(bmp, 17, 8), "inside the arc of radius 4 around the corner point (20, 10)");
            Assert.IsTrue(Dark(bmp, 19, 7));
        }

        [TestMethod]
        public void TheAreaOfAMiterIsLargerThanThatOfARoundJoin_WhichIsLargerThanThatOfABevel()
        {
            using Bitmap miter = Draw(Corner(), 8, LineJoin.Miter);
            using Bitmap round = Draw(Corner(), 8, LineJoin.Round);
            using Bitmap bevel = Draw(Corner(), 8, LineJoin.Bevel);

            Assert.IsTrue(Ink(miter) > Ink(round), "miter " + Ink(miter) + " round " + Ink(round));
            Assert.IsTrue(Ink(round) > Ink(bevel), "round " + Ink(round) + " bevel " + Ink(bevel));
        }

        [TestMethod]
        public void Miter_BeyondTheLimit_BecomesABevel()
        {
            // an angle of 2 * atan(10 / 70) = 16.3 degrees at (80, 25): the miter is 1 / sin(8.13 degrees) = 7.07 times the width long
            var spike = Polyline(false, new PointF(10, 15), new PointF(80, 25), new PointF(10, 35));

            using Bitmap allowed = Draw(spike, 4, LineJoin.Miter, 10);
            using Bitmap refused = Draw(spike, 4, LineJoin.Miter, 2);

            int Right(Bitmap bmp)
            {
                for (int x = bmp.Width - 1; x >= 0; x--)
                    for (int y = 0; y < bmp.Height; y++)
                        if (bmp.GetPixel(x, y).R < 128)
                            return x;
                return -1;
            }

            Assert.IsTrue(Right(allowed) >= 90, "the tip reaches 14 units beyond the vertex: " + Right(allowed));
            Assert.IsTrue(Right(refused) <= 83, "bevelled at the vertex: " + Right(refused));
        }

        [TestMethod]
        public void ClosedFigure_IsJoinedAtEveryCorner_IncludingWhereItCloses()
        {
            var square = Polyline(true, new PointF(20, 10), new PointF(80, 10), new PointF(80, 40), new PointF(20, 40));

            using Bitmap bmp = Draw(square, 4, LineJoin.Miter);

            Assert.IsTrue(Dark(bmp, 18, 8), "top left, where the figure closes");
            Assert.IsTrue(Dark(bmp, 81, 8), "top right");
            Assert.IsTrue(Dark(bmp, 81, 41), "bottom right");
            Assert.IsTrue(Dark(bmp, 18, 41), "bottom left");
            Assert.IsFalse(Dark(bmp, 50, 25), "the inside is not filled");
        }

        [TestMethod]
        public void ClosedFigure_ThatEndsOnItsStartPoint_IsJoinedThere()
        {
            var square = Polyline(true, new PointF(20, 10), new PointF(80, 10), new PointF(80, 40), new PointF(20, 40), new PointF(20, 10));

            using Bitmap bmp = Draw(square, 4, LineJoin.Miter);

            Assert.IsTrue(Dark(bmp, 18, 8), "top left");
        }

        [TestMethod]
        public void StraightContinuation_NeedsNoJoin()
        {
            var line = Polyline(false, new PointF(10, 25), new PointF(50, 25), new PointF(90, 25));

            using Bitmap bmp = Draw(line, 4, LineJoin.Miter);

            Assert.AreEqual(80 * 4, Ink(bmp), 8, "the area of one straight line");
        }

        [TestMethod]
        public void ThickStrokeAlongACurve_HasNoNotchesOnTheOutside()
        {
            using var curve = new GraphicsPath();
            curve.AddBezier(new PointF(10, 40), new PointF(10, 0), new PointF(60, 0), new PointF(60, 40));

            using Bitmap bmp = Draw(curve, 12, LineJoin.Round);

            // the stroke is 12 wide: along the arc its outer edge is a smooth curve; sample points 5.5 units off the centre line of the arc's top
            Assert.IsTrue(Dark(bmp, 35, 9) && Dark(bmp, 35, 14), "the top of the arc is solid across its width");
            Assert.IsTrue(Dark(bmp, 7, 30) && Dark(bmp, 13, 30), "the left side");
        }
    }
}
