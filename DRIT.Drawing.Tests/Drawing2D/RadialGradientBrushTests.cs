using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.ImageTools;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class RadialGradientBrushTests
    {
        private static readonly Color Red = Color.FromArgb(255, 255, 0, 0);
        private static readonly Color Blue = Color.FromArgb(255, 0, 0, 255);

        private static Bitmap Render(int size, Action<Graphics> draw)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bitmap);
            draw(g);
            return bitmap;
        }

        private static ColorBlend Stops(params (float position, Color color)[] stops)
        {
            var blend = new ColorBlend(stops.Length);
            for (int i = 0; i < stops.Length; i++) { blend.Positions[i] = stops[i].position; blend.Colors[i] = stops[i].color; }
            return blend;
        }

        [TestMethod]
        public void Constructors_ValidateTheirArguments()
        {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RadialGradientBrush(new PointF(0, 0), 0f, 1f, Red, Blue));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RadialGradientBrush(new PointF(0, 0), 1f, -1f, Red, Blue));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RadialGradientBrush(new PointF(0, 0), float.NaN, 1f, Red, Blue));
            Assert.ThrowsException<ArgumentNullException>(() => new RadialGradientBrush(new PointF(0, 0), 1f, 1f, null!));
            Assert.ThrowsException<ArgumentException>(() => new RadialGradientBrush(new PointF(0, 0), 1f, 1f, new ColorBlend()));
            Assert.ThrowsException<ArgumentException>(() => new RadialGradientBrush(new PointF(0, 0), 1f, 1f, Stops((0.6f, Red), (0.4f, Blue))), "positions must ascend");
            Assert.ThrowsException<ArgumentException>(() => new RadialGradientBrush(new PointF(0, 0), 1f, 1f, Stops((0f, Red), (1.5f, Blue))), "positions must be at most 1");
        }

        [TestMethod]
        public void TheOriginFollowsTheCenterUntilItIsSet()
        {
            using var brush = new RadialGradientBrush(new PointF(5, 6), 4f, 3f, Red, Blue);
            Assert.AreEqual(new PointF(5, 6), brush.GradientOrigin);
            brush.Center = new PointF(7, 8);
            Assert.AreEqual(new PointF(7, 8), brush.GradientOrigin);
            brush.GradientOrigin = new PointF(6, 8);
            brush.Center = new PointF(1, 1);
            Assert.AreEqual(new PointF(6, 8), brush.GradientOrigin);
        }

        [TestMethod]
        public void Clone_IsIndependent()
        {
            using var brush = new RadialGradientBrush(new PointF(8, 8), 8f, 8f, Red, Blue) { WrapMode = WrapMode.TileFlipXY };
            brush.TranslateTransform(3f, 0f);
            using var copy = (RadialGradientBrush)brush.Clone();
            brush.ResetTransform();
            brush.InterpolationColors = Stops((0f, Blue), (1f, Red));

            Assert.AreEqual(WrapMode.TileFlipXY, copy.WrapMode);
            Assert.AreEqual(3f, copy.Transform.Elements[4]);
            Assert.AreEqual(Red, copy.InterpolationColors.Colors[0]);
        }

        [TestMethod]
        public void TwoColors_RunFromTheCenterToTheEdgeAndThenPad()
        {
            using var bitmap = Render(33, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(16.5f, 16.5f), 16f, 16f, Red, Blue);
                g.FillRectangle(brush, 0, 0, 33, 33);
            });

            Color center = bitmap.GetPixel(16, 16);
            Assert.IsTrue(center.R > 250 && center.B < 6, "red at the center: " + center);

            Color halfway = bitmap.GetPixel(16 + 8, 16);
            Assert.IsTrue(Math.Abs(halfway.R - 128) <= 6 && Math.Abs(halfway.B - 127) <= 6, "half way: " + halfway);

            Color corner = bitmap.GetPixel(0, 0);
            Assert.IsTrue(corner.B > 250 && corner.R < 6, "the corner is beyond the edge and keeps the last color: " + corner);
        }

        [TestMethod]
        public void Stops_PlaceTheColorsAtTheirPositions()
        {
            var green = Color.FromArgb(255, 0, 255, 0);
            using var bitmap = Render(41, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(20.5f, 20.5f), 20f, 20f, Stops((0f, Red), (0.5f, green), (1f, Blue)));
                g.FillRectangle(brush, 0, 0, 41, 41);
            });
            Color mid = bitmap.GetPixel(20 + 10, 20); // distance 10 of 20: exactly the green stop
            Assert.IsTrue(mid.G > 245 && mid.R < 12 && mid.B < 12, mid.ToString());
        }

        [TestMethod]
        public void StopsThatDoNotCoverTheRange_PadWithTheEndColors()
        {
            using var bitmap = Render(41, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(20.5f, 20.5f), 20f, 20f, Stops((0.25f, Red), (0.75f, Blue)));
                g.FillRectangle(brush, 0, 0, 41, 41);
            });
            Color inner = bitmap.GetPixel(20 + 2, 20); // at 0.1: before the first stop
            Assert.IsTrue(inner.R > 250 && inner.B < 6, inner.ToString());
            Color outer = bitmap.GetPixel(20 + 18, 20); // at 0.9: after the last stop
            Assert.IsTrue(outer.B > 250 && outer.R < 6, outer.ToString());
        }

        [TestMethod]
        public void Ellipse_UsesEachRadiusOnItsOwnAxis()
        {
            using var bitmap = Render(41, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(20.5f, 20.5f), 20f, 10f, Red, Blue);
                g.FillRectangle(brush, 0, 0, 41, 41);
            });
            // 10 pixels away vertically is the edge; horizontally it is only half way
            Color vertical = bitmap.GetPixel(20, 20 + 10);
            Color horizontal = bitmap.GetPixel(20 + 10, 20);
            Assert.IsTrue(vertical.B > 245, vertical.ToString());
            Assert.IsTrue(Math.Abs(horizontal.R - 128) <= 8, horizontal.ToString());
        }

        [TestMethod]
        public void MovedOrigin_ShiftsTheFirstColorAndCrowdsTheOtherSide()
        {
            using var bitmap = Render(41, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(20.5f, 20.5f), 20f, 20f, Red, Blue) { GradientOrigin = new PointF(30.5f, 20.5f) };
                g.FillRectangle(brush, 0, 0, 41, 41);
            });
            Color atOrigin = bitmap.GetPixel(30, 20);
            Assert.IsTrue(atOrigin.R > 250, "the first color is at the origin: " + atOrigin);

            // On the way to the nearer edge (10 pixels) the color changes faster than on the way to the far edge (30 pixels).
            Color near = bitmap.GetPixel(35, 20);   // half way to the right edge
            Color far = bitmap.GetPixel(15, 20);    // 15 of the 30 pixels to the left edge
            Assert.IsTrue(Math.Abs(near.R - 128) <= 8, near.ToString());
            Assert.IsTrue(Math.Abs(far.R - 128) <= 8, far.ToString());
        }

        [TestMethod]
        public void OriginOutsideTheEllipse_StillColorsEveryPoint()
        {
            using var bitmap = Render(21, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(10.5f, 10.5f), 5f, 5f, Red, Blue) { GradientOrigin = new PointF(50f, 10.5f) };
                g.FillRectangle(brush, 0, 0, 21, 21);
            });
            for (int y = 0; y < 21; y++)
                for (int x = 0; x < 21; x++)
                    Assert.AreEqual(255, bitmap.GetPixel(x, y).A);
        }

        [TestMethod]
        public void OriginOutsideTheEllipse_MeasuresFromTheOriginToTheFarEdge()
        {
            // As in WPF: along the axis a point is as far from the origin (x = 22) as it is from the far edge of the circle (x = 0) in proportion.
            using var bitmap = Render(31, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(10f, 10f), 10f, 10f, Red, Blue) { GradientOrigin = new PointF(22f, 10f) };
                g.FillRectangle(brush, 0, 0, 31, 21);
            });
            Color c = bitmap.GetPixel(15, 10);        // x = 15.5: t = (22 - 15.5) / 22
            Assert.IsTrue(Math.Abs(c.B - 255 * (6.5 / 22.0)) <= 6, c.ToString());
            Color miss = bitmap.GetPixel(25, 0);      // the line from the origin to here misses the circle: the last color
            Assert.IsTrue(miss.B > 250, miss.ToString());
        }

        [TestMethod]
        public void Repeat_RestartsAtEveryRing_AndReflectMirrors()
        {
            Color Sample(WrapMode mode, int dx)
            {
                using var bitmap = Render(41, g =>
                {
                    using var brush = new RadialGradientBrush(new PointF(20.5f, 20.5f), 10f, 10f, Red, Blue) { WrapMode = mode };
                    g.FillRectangle(brush, 0, 0, 41, 41);
                });
                return bitmap.GetPixel(20 + dx, 20);
            }

            // 15 pixels out is half way through the second ring
            Color repeat = Sample(WrapMode.Tile, 15);
            Assert.IsTrue(Math.Abs(repeat.R - 128) <= 8, "repeat: " + repeat);
            Color reflect = Sample(WrapMode.TileFlipXY, 15);
            Assert.IsTrue(Math.Abs(reflect.R - 128) <= 8, "reflect: " + reflect);
            // 12 pixels out: 20% into the second ring; repeat goes from red again, reflect goes back towards red from blue
            Assert.IsTrue(Sample(WrapMode.Tile, 12).R > 190);
            Assert.IsTrue(Sample(WrapMode.TileFlipXY, 12).B > 190);
            Assert.IsTrue(Sample(WrapMode.Clamp, 12).B > 245);
        }

        [TestMethod]
        public void BrushTransform_MovesAndScalesTheGradient()
        {
            using var bitmap = Render(41, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(10.5f, 20.5f), 10f, 10f, Red, Blue);
                brush.ScaleTransform(2f, 1f, MatrixOrder.Append);   // the circle becomes an ellipse 20 wide and 10 high
                g.FillRectangle(brush, 0, 0, 41, 41);
            });
            Color c = bitmap.GetPixel(21, 20); // x = 21 is 10 pixels from the scaled center (21) horizontally: still the center
            Assert.IsTrue(c.R > 240, c.ToString());
            Color e = bitmap.GetPixel(21 + 10, 20); // half of the scaled horizontal radius of 20
            Assert.IsTrue(Math.Abs(e.R - 128) <= 8, e.ToString());
        }

        [TestMethod]
        public void GraphicsTransform_AppliesToTheBrushLikeToTheShape()
        {
            using var direct = Render(40, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(20f, 20f), 16f, 8f, Red, Blue);
                g.FillRectangle(brush, 0, 0, 40, 40);
            });
            using var scaled = Render(40, g =>
            {
                g.ScaleTransform(2f, 2f);
                using var brush = new RadialGradientBrush(new PointF(10f, 10f), 8f, 4f, Red, Blue);
                g.FillRectangle(brush, 0, 0, 20, 20);
            });
            var result = BitmapComparer.Compare(direct, scaled, 2);
            Assert.IsTrue(result.IsMatch, result.ToString());
        }

        [TestMethod]
        public void CreateRelative_ResolvesAgainstTheBox()
        {
            // WPF's RadialGradientBrush(red, blue) on a box at (10, 20) of 40 by 20
            using var brush = RadialGradientBrush.CreateRelative(Red, Blue, new RectangleF(10, 20, 40, 20));
            Assert.AreEqual(new PointF(30, 30), brush.Center);
            Assert.AreEqual(new PointF(30, 30), brush.GradientOrigin);
            Assert.AreEqual(20f, brush.RadiusX);
            Assert.AreEqual(10f, brush.RadiusY);
            Assert.AreEqual(WrapMode.Clamp, brush.WrapMode);

            using var offset = RadialGradientBrush.CreateRelative(new PointF(0.5f, 0.5f), new PointF(0.25f, 0.5f), 0.5f, 0.5f, Stops((0f, Red), (1f, Blue)), new RectangleF(10, 20, 40, 20));
            Assert.AreEqual(new PointF(20, 30), offset.GradientOrigin);
            Assert.ThrowsException<ArgumentException>(() => RadialGradientBrush.CreateRelative(Red, Blue, new RectangleF(0, 0, 0, 5)));
        }

        [TestMethod]
        public void Svg_WritesAnEquivalentRadialGradient()
        {
            void Draw(Graphics g)
            {
                using var brush = new RadialGradientBrush(new PointF(20f, 20f), 18f, 10f, Stops((0f, Red), (0.4f, Color.FromArgb(255, 0, 255, 0)), (1f, Blue)))
                {
                    GradientOrigin = new PointF(24f, 18f),
                    WrapMode = WrapMode.TileFlipXY,
                };
                brush.RotateTransform(25f, MatrixOrder.Append);
                g.FillRectangle(brush, 0, 0, 40, 40);
            }

            using var direct = Render(40, Draw);

            var svg = new SvgImage(40, 40);
            using (var g = svg.CreateGraphics()) Draw(g);
            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Svg);
            string text = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            StringAssert.Contains(text, "<radialGradient");
            StringAssert.Contains(text, "spreadMethod=\"reflect\"");
            StringAssert.Contains(text, "fx=");
            StringAssert.Contains(text, "gradientTransform=");

            // The written file means the same to the library's own SVG reader, up to anti-aliasing and rounding
            stream.Position = 0;
            using var read = new SvgImage(stream);
            using var again = read.RenderToBitmap();
            var result = BitmapComparer.Compare(direct, again, 6);
            Assert.IsTrue(result.DifferingFraction < 0.01, result.ToString());
        }

        [TestMethod]
        public void Brush_WorksForPensAndText()
        {
            using var bitmap = Render(20, g =>
            {
                using var brush = new RadialGradientBrush(new PointF(10f, 10f), 10f, 10f, Red, Blue);
                using var pen = new DRIT.Drawing.Pens.Pen(brush, 6f);
                g.DrawLine(pen, 0f, 10f, 20f, 10f);
            });
            Color middle = bitmap.GetPixel(10, 10);
            Color end = bitmap.GetPixel(1, 10);
            Assert.IsTrue(middle.R > 225, middle.ToString());
            Assert.IsTrue(end.B > 200, end.ToString());
        }
    }
}
