using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// A clipping region that is a path (or a union or an exclusion) lets through exactly the pixels it covers: drawing is not limited to the bounding
    /// rectangle of the region.
    /// </summary>
    [TestClass]
    public class PathClipTests
    {
        private static GraphicsPath Polygon(params PointF[] points)
        {
            var types = new byte[points.Length];
            for (int i = 1; i < types.Length; i++)
                types[i] = (byte)PathPointType.Line;
            types[types.Length - 1] |= (byte)PathPointType.CloseSubpath;
            return new GraphicsPath(points, types, FillMode.Alternate);
        }

        private static Bitmap NewWhite(int width = 100, int height = 50)
        {
            var bmp = new Bitmap(width, height);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            return bmp;
        }

        private static bool IsBlack(Bitmap bmp, int x, int y) => bmp.GetPixel(x, y).R < 40;

        private static int CountBlack(Bitmap bmp)
        {
            int n = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y).R < 128)
                        n++;
            return n;
        }

        [TestMethod]
        public void ARegionNarrowedByThousandsOfRectangles_StaysARectangle()
        {
            var region = new Region();
            for (int i = 0; i < 50_000; i++)
                region.Intersect(new RectangleF(i % 7, i % 5, 500 - i % 11, 400 - i % 13));

            var bounds = region.GetBounds();
            Assert.AreEqual(6f, bounds.X);
            Assert.AreEqual(4f, bounds.Y);
            Assert.AreEqual(484f, bounds.Width);
            Assert.AreEqual(384f, bounds.Height);
        }

        [TestMethod]
        public void APathClipNarrowedByThousandsOfRectangles_KeepsThePathAndOneRectangle()
        {
            var region = new Region();
            using var circle = new GraphicsPath();
            circle.AddEllipse(10, 10, 300, 300);
            region.Intersect(circle);
            for (int i = 0; i < 50_000; i++)
                region.Intersect(new RectangleF(0, 0, 400 - i % 5, 400 - i % 7));

            Assert.IsTrue(region.IsVisible(160, 160));
            Assert.IsFalse(region.IsVisible(5, 5));
            Assert.IsFalse(region.IsVisible(309, 309));
        }

        [TestMethod]
        public void AClipThatIsBuiltFromEndlessShapes_DoesNotExhaustTheStack()
        {
            using var bmp = NewWhite(30, 30);
            using var g = Graphics.FromImage(bmp);
            var context = (IDrawingContext)g;
            for (int i = 0; i < 20_000; i++)
            {
                using var shape = new GraphicsPath();
                shape.AddEllipse(-1000 + i % 3, -1000 + i % 5, 3000, 3000);
                context.SetClip(shape, CombineMode.Intersect);
            }

            // the clip is the last one that could be built; drawing under it works
            g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 10, 10, 10, 10);
            Assert.IsTrue(IsBlack(bmp, 15, 15));
        }

        [TestMethod]
        public void ARegionBuiltFromMoreThanTheLimitOfNestedOperations_RefusesTheNextOne()
        {
            var region = new Region(new Rectangle(0, 0, 100, 100));
            int refused = -1;
            for (int i = 0; i < 5_000; i++)
            {
                using var shape = new GraphicsPath();
                shape.AddEllipse(-1000 + i % 3, -1000 + i % 5, 3000, 3000);
                try { region.Intersect(shape); }
                catch (InvalidOperationException) { refused = i; break; }
            }

            Assert.IsTrue(refused > 100 && refused < 1_000, "refused at " + refused);
            Assert.IsTrue(region.IsVisible(50, 50), "the region is as it was");
        }

        [TestMethod]
        public void RestoredState_KeepsThePathClipItWasSavedWith()
        {
            using var bmp = NewWhite();
            using var g = Graphics.FromImage(bmp);
            using var triangle = Polygon(new PointF(0, 0), new PointF(60, 0), new PointF(0, 40));
            g.SetClip(triangle);
            g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 1, 1, 2, 2); // the mask of the clip is built here

            var state = g.Save();
            g.SetClip(new Rectangle(0, 0, 10, 10), CombineMode.Intersect);
            g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 20, 1, 5, 5); // outside the narrowed clip
            g.Restore(state);

            g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 20, 1, 5, 5); // inside the triangle, outside the rectangle that was cut away again
            g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 50, 30, 5, 5); // outside the triangle

            Assert.IsTrue(IsBlack(bmp, 22, 3), "the restored clip is the triangle again");
            Assert.IsFalse(IsBlack(bmp, 52, 32), "and only the triangle");
        }

        [TestMethod]
        public void RestoredState_DoesNotRasteriseTheClipAgainForEveryDrawing()
        {
            using var bmp = NewWhite(800, 800);
            using var g = Graphics.FromImage(bmp);
            using var ellipse = new GraphicsPath();
            ellipse.AddEllipse(10, 10, 700, 700);
            g.SetClip(ellipse);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++)
            {
                var state = g.Save();
                g.FillRectangle(DRIT.Drawing.Brushes.Brushes.Black, 300, 300, 2, 2);
                g.Restore(state);
            }

            // a mask of 800 x 800 pixels is about 3 ms to build, so building it again for every one of the 2,000 drawings is 6 s and more
            Assert.IsTrue(watch.ElapsedMilliseconds < 2000, "2,000 saves, drawings and restores took " + watch.ElapsedMilliseconds + " ms");
            Assert.IsTrue(IsBlack(bmp, 300, 300));
        }

        [DataTestMethod]
        [DataRow(SmoothingMode.None)]
        [DataRow(SmoothingMode.AntiAlias)]
        public void TriangleClip_LetsThroughOnlyTheTriangle(SmoothingMode smoothing)
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = smoothing;
                using var clip = Polygon(new PointF(10, 40), new PointF(50, 40), new PointF(30, 10));
                g.SetClip(clip, CombineMode.Intersect);
                using var brush = new SolidBrush(Color.Black);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            Assert.IsTrue(IsBlack(bmp, 30, 30), "inside the triangle");
            Assert.IsTrue(IsBlack(bmp, 30, 12), "near the apex");
            Assert.IsFalse(IsBlack(bmp, 12, 15), "in the bounding box, outside the triangle");
            Assert.IsFalse(IsBlack(bmp, 48, 15), "in the bounding box, outside the triangle");
            Assert.IsFalse(IsBlack(bmp, 60, 30), "outside the bounding box");
            int area = CountBlack(bmp);
            Assert.IsTrue(Math.Abs(area - 600) < 30, "the area of the triangle (40 x 30 / 2) and not of its bounding box (1200): " + area);
        }

        [TestMethod]
        public void RotatedSquareClip_IsADiamond()
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var clip = Polygon(new PointF(50, 0), new PointF(64, 14), new PointF(50, 28), new PointF(36, 14));
                g.SetClip(clip, CombineMode.Intersect);
                using var brush = new SolidBrush(Color.Black);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            Assert.IsTrue(IsBlack(bmp, 50, 14) && IsBlack(bmp, 42, 14) && IsBlack(bmp, 58, 14));
            Assert.IsFalse(IsBlack(bmp, 40, 5) || IsBlack(bmp, 60, 5) || IsBlack(bmp, 40, 24) || IsBlack(bmp, 60, 24), "the corners of the bounding box");
        }

        [TestMethod]
        public void Restore_BringsBackTheWholeSurface()
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                using var brush = new SolidBrush(Color.Black);
                var state = g.Save();
                using (var clip = Polygon(new PointF(10, 40), new PointF(50, 40), new PointF(30, 10)))
                    g.SetClip(clip, CombineMode.Intersect);
                g.FillRectangle(brush, 0, 0, 100, 10); // above the triangle: nothing
                g.Restore(state);
                g.FillRectangle(brush, 60, 0, 40, 10); // after the restore: everything
            }

            Assert.IsFalse(IsBlack(bmp, 20, 5), "clipped away");
            Assert.IsTrue(IsBlack(bmp, 70, 5), "drawn after the restore");
        }

        [TestMethod]
        public void ExcludedPath_LeavesAHole()
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                using var hole = new Region(Polygon(new PointF(30, 10), new PointF(50, 40), new PointF(10, 40)));
                g.ExcludeClip(hole);
                using var brush = new SolidBrush(Color.Black);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            Assert.IsFalse(IsBlack(bmp, 30, 30), "inside the excluded triangle");
            Assert.IsTrue(IsBlack(bmp, 12, 15), "beside it");
            Assert.IsTrue(IsBlack(bmp, 80, 25), "far from it");
        }

        [TestMethod]
        public void UnionOfAPathAndARectangle_LetsThroughBoth()
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                using var region = new Region(Polygon(new PointF(10, 40), new PointF(30, 40), new PointF(20, 10)));
                region.Union(new RectangleF(60, 10, 20, 20));
                g.SetClip(region, CombineMode.Replace);
                using var brush = new SolidBrush(Color.Black);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            Assert.IsTrue(IsBlack(bmp, 20, 30) && IsBlack(bmp, 70, 20));
            Assert.IsFalse(IsBlack(bmp, 12, 15) || IsBlack(bmp, 45, 25), "outside both");
        }

        [TestMethod]
        public void PathClip_AlsoLimitsADrawnImage()
        {
            using Bitmap source = new Bitmap(40, 40);
            using (var gs = Graphics.FromImage(source))
                gs.Clear(Color.Black);

            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                using var clip = Polygon(new PointF(10, 40), new PointF(50, 40), new PointF(30, 10));
                g.SetClip(clip, CombineMode.Intersect);
                g.DrawImage(source, 0, 0);
            }

            Assert.IsTrue(IsBlack(bmp, 30, 30));
            Assert.IsFalse(IsBlack(bmp, 12, 15), "inside the image, outside the clip");
        }

        [TestMethod]
        public void RectangleClip_StillClipsToTheRectangle()
        {
            using Bitmap bmp = NewWhite();
            using (var g = Graphics.FromImage(bmp))
            {
                g.SetClip(new RectangleF(10, 10, 20, 20), CombineMode.Intersect);
                using var brush = new SolidBrush(Color.Black);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            Assert.AreEqual(400, CountBlack(bmp));
            Assert.IsTrue(IsBlack(bmp, 10, 10) && IsBlack(bmp, 29, 29));
            Assert.IsFalse(IsBlack(bmp, 9, 10) || IsBlack(bmp, 30, 29));
        }

        [TestMethod]
        public void ClipOfADisposedGraphics_DoesNotLimitALaterOne()
        {
            using Bitmap bmp = NewWhite();
            using (var first = Graphics.FromImage(bmp))
            {
                using var clip = Polygon(new PointF(10, 40), new PointF(50, 40), new PointF(30, 10));
                first.SetClip(clip, CombineMode.Intersect);
                using var brush = new SolidBrush(Color.Black);
                first.FillRectangle(brush, 0, 0, 5, 5); // draws (and so installs the mask); the clip excludes it
            }

            using (var second = Graphics.FromImage(bmp))
            {
                using var brush = new SolidBrush(Color.Black);
                second.FillRectangle(brush, 60, 10, 20, 20);
            }

            Assert.IsTrue(IsBlack(bmp, 70, 20), "the second graphics has no clip");
        }
    }
}
