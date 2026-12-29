using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// The WMF that an <see cref="SvgImage"/> saves: that the file is what the format says (headers that agree with the records, the objects and the saved states that GDI keeps), and
    /// that a small player written from the format description (<see cref="WmfPlayer"/>, below: records in, pixels out, nothing shared with the writer) draws the scene as it was
    /// drawn directly. What a WMF cannot hold (alpha, gradients, text, layers, a clip that is not a rectangle) comes back as pixels over what is already on the page.
    /// </summary>
    [TestClass]
    public class WmfWriterTests
    {
        private const int W = 120, H = 80;

        private static byte[] Save(Action<Graphics> draw, int width = W, int height = H, float rasterDpi = 96f)
        {
            var svg = new SvgImage(width, height) { LayerRasterizeDpi = rasterDpi };
            using (var g = svg.CreateGraphics())
            {
                draw(g);
            }

            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Wmf);
            svg.Dispose();
            return stream.ToArray();
        }

        private static Bitmap Direct(Action<Graphics> draw, int width = W, int height = H)
        {
            var bitmap = new Bitmap(width, height);
            using var g = Graphics.FromImage(bitmap);
            draw(g);
            return bitmap;
        }

        private static void Paper(Graphics g)
        {
            using var white = new SolidBrush(Color.White);
            g.FillRectangle(white, 0, 0, W, H);
        }

        private static GraphicsPath Rectangle(float x, float y, float w, float h)
        {
            var path = new GraphicsPath();
            path.AddRectangle(new RectangleF(x, y, w, h));
            return path;
        }

        private static GraphicsPath Circle(float cx, float cy, float r)
        {
            var path = new GraphicsPath();
            path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
            return path;
        }

        private static void AssertColor(Color expected, Color actual, int tolerance, string what)
        {
            Assert.IsTrue(Math.Abs(expected.R - actual.R) <= tolerance && Math.Abs(expected.G - actual.G) <= tolerance && Math.Abs(expected.B - actual.B) <= tolerance,
                what + ": expected " + expected + " but it is " + actual);
        }

        /// <summary>The share of pixels that differ by more than 48 levels after a one pixel tolerance (the measure of the rendering plan's comparison).</summary>
        private static double Difference(Bitmap a, Bitmap b)
        {
            int different = 0;
            for (int y = 0; y < a.Height; y++)
            {
                for (int x = 0; x < a.Width; x++)
                {
                    var c = a.GetPixel(x, y);
                    bool found = false;
                    for (int dy = -1; dy <= 1 && !found; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= b.Width || yy >= b.Height) continue;
                            var d = b.GetPixel(xx, yy);
                            if (Math.Abs(c.R - d.R) <= 48 && Math.Abs(c.G - d.G) <= 48 && Math.Abs(c.B - d.B) <= 48)
                            {
                                found = true;
                                break;
                            }
                        }
                    }

                    if (!found) different++;
                }
            }

            return different / (double)(a.Width * a.Height);
        }

        // ---- the file ---------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void TheFile_HasHeadersThatAgreeWithItsRecords()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var red = new SolidBrush(Color.Red);
                using var path = Rectangle(10, 10, 50, 30);
                g.FillPath(red, path);
            });

            var records = WmfPlayer.Records(wmf);
            Assert.AreEqual(0x9AC6CDD7u, BitConverter.ToUInt32(wmf, 0));
            ushort checksum = 0;
            for (int i = 0; i < 10; i++) checksum ^= BitConverter.ToUInt16(wmf, i * 2);
            Assert.AreEqual(checksum, BitConverter.ToUInt16(wmf, 20), "the checksum of the placeable header");
            Assert.AreEqual(W, BitConverter.ToInt16(wmf, 10), "the bounding box is the page");
            Assert.AreEqual(H, BitConverter.ToInt16(wmf, 12));
            Assert.AreEqual(96, BitConverter.ToUInt16(wmf, 14), "units per inch are the resolution of the page");
            Assert.AreEqual((uint)((wmf.Length - 22) / 2), BitConverter.ToUInt32(wmf, 22 + 6), "the size in words");
            Assert.AreEqual(0, records[records.Count - 1].Function, "META_EOF last");
            Assert.AreEqual((uint)records.Max(r => (long)r.Words), BitConverter.ToUInt32(wmf, 22 + 12), "the largest record");
            Assert.IsTrue(BitConverter.ToUInt16(wmf, 22 + 10) >= 2, "the object table has the objects that the records create");
            Assert.AreEqual(wmf.Length, records[records.Count - 1].Offset + 6, "the records end the file");
        }

        [TestMethod]
        public void ManyShapesOfManyColours_NeedAFewObjectSlots_AndAreDrawnInTheirColours()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                for (int i = 0; i < 40; i++)
                {
                    using var brush = new SolidBrush(Color.FromArgb(255, (i * 37) % 256, (i * 91) % 256, 40));
                    using var path = Rectangle(i % 10 * 12, i / 10 * 20, 10, 18);
                    g.FillPath(brush, path);
                }
            });

            Assert.IsTrue(BitConverter.ToUInt16(wmf, 22 + 10) <= 3, "slots: " + BitConverter.ToUInt16(wmf, 22 + 10));
            using var played = WmfPlayer.Render(wmf, W, H);
            for (int i = 0; i < 40; i++)
            {
                AssertColor(Color.FromArgb(255, (i * 37) % 256, (i * 91) % 256, 40), played.GetPixel(i % 10 * 12 + 5, i / 10 * 20 + 9), 1, "shape " + i);
            }
        }

        // ---- shapes -----------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void AFilledPath_IsAPolygon_InItsPlace()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.FromArgb(255, 20, 120, 220));
                using var triangle = new GraphicsPath();
                triangle.AddPolygon(new[] { new PointF(10, 10), new PointF(90, 10), new PointF(10, 60) });
                g.FillPath(brush, triangle);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.FromArgb(255, 20, 120, 220), played.GetPixel(20, 20), 1, "inside");
            AssertColor(Color.White, played.GetPixel(80, 50), 1, "outside, across the hypotenuse");
            AssertColor(Color.White, played.GetPixel(5, 5), 1, "outside");
        }

        [TestMethod]
        public void TheFillMode_DecidesTheHoleOfNestedShapes()
        {
            Action<Graphics, FillMode> draw = (g, mode) =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Black);
                using var path = new GraphicsPath();
                path.AddRectangle(new RectangleF(10, 10, 60, 60));
                path.AddRectangle(new RectangleF(25, 25, 30, 30)); // the same direction: winding fills the inside, alternate leaves a hole
                g.FillPath(brush, path, mode);
            };

            using var alternate = WmfPlayer.Render(Save(g => draw(g, FillMode.Alternate)), W, H);
            using var winding = WmfPlayer.Render(Save(g => draw(g, FillMode.Winding)), W, H);

            AssertColor(Color.White, alternate.GetPixel(40, 40), 1, "alternate: a hole");
            AssertColor(Color.Black, winding.GetPixel(40, 40), 1, "winding: filled");
            AssertColor(Color.Black, alternate.GetPixel(15, 15), 1, "the ring");
        }

        [TestMethod]
        public void AStroke_IsTheOutlineOfTheStroke_WithItsWidth_UnderATransform()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                g.ScaleTransform(2f, 2f);
                using var pen = new Pen(Color.FromArgb(255, 200, 0, 0), 4f);
                using var line = new GraphicsPath();
                line.AddLine(new PointF(10, 20), new PointF(50, 20));
                g.DrawPath(pen, line);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            // the pen is 4 units wide in a page scaled by 2: 8 pixels, centred on y = 40
            AssertColor(Color.FromArgb(255, 200, 0, 0), played.GetPixel(60, 37), 1, "inside the stroke");
            AssertColor(Color.FromArgb(255, 200, 0, 0), played.GetPixel(60, 43), 1, "inside the stroke");
            AssertColor(Color.White, played.GetPixel(60, 34), 1, "above the stroke");
            AssertColor(Color.White, played.GetPixel(60, 46), 1, "below the stroke");
        }

        [TestMethod]
        public void ARoundCapStroke_HasNoHolesWhereTheCapOverlapsTheBody()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var pen = new Pen(Color.Black, 16f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var line = new GraphicsPath();
                line.AddLine(new PointF(30, 40), new PointF(90, 40));
                g.DrawPath(pen, line);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Black, played.GetPixel(30, 40), 1, "the centre of the cap");
            AssertColor(Color.Black, played.GetPixel(24, 40), 1, "the cap");
            AssertColor(Color.Black, played.GetPixel(34, 35), 1, "where the cap overlaps the body");
        }

        [TestMethod]
        public void AShapeEntirelyOutsideTheClip_WritesNothing()
        {
            var inside = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Red);
                g.SetClip(new RectangleF(0, 0, 40, 40));
                using var path = Rectangle(10, 10, 10, 10);
                g.FillPath(brush, path);
            });
            var outside = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Red);
                g.SetClip(new RectangleF(0, 0, 40, 40));
                using var path = Rectangle(60, 10, 10, 10);
                g.FillPath(brush, path);
            });

            Assert.IsTrue(WmfPlayer.Records(inside).Count > WmfPlayer.Records(outside).Count, "the shape that cannot be seen is not written");
            Assert.AreEqual(0, WmfPlayer.Records(outside).Count(r => r.Function == 0x0416), "and neither is its clip");
        }

        // ---- clips ------------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void ARectangleClip_IsOneClipRectangle_AndClipsWhatIsDrawn()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Blue);
                g.SetClip(new RectangleF(20, 10, 40, 30));
                using var path = Rectangle(0, 0, W, H);
                g.FillPath(brush, path);
            });

            Assert.AreEqual(1, WmfPlayer.Records(wmf).Count(r => r.Function == 0x0416));
            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Blue, played.GetPixel(30, 20), 1, "inside");
            AssertColor(Color.White, played.GetPixel(10, 20), 1, "left of the clip");
            AssertColor(Color.White, played.GetPixel(30, 50), 1, "below the clip");
        }

        [TestMethod]
        public void ARoundClip_IsAppliedToTheShape_NotWrittenAsARegionObject()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Blue);
                using var clip = Circle(60, 40, 30);
                g.SetClip(clip, CombineMode.Replace);
                using var path = Rectangle(0, 0, W, H);
                g.FillPath(brush, path);
            });

            Assert.AreEqual(0, WmfPlayer.Records(wmf).Count(r => r.Function == 0x06FF), "a region object is taken as device pixels by the players: none is written");
            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Blue, played.GetPixel(60, 40), 1, "the centre");
            AssertColor(Color.Blue, played.GetPixel(60, 15), 1, "inside near the top");
            AssertColor(Color.White, played.GetPixel(35, 15), 1, "the corner of the bounds is outside the circle");
            AssertColor(Color.White, played.GetPixel(90, 70), 1, "outside");
        }

        [TestMethod]
        public void AShapedClipInsideAShapedClip_IsTheirIntersection()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Black);
                using var a = Circle(50, 40, 30);
                using var b = Circle(75, 40, 30);
                g.SetClip(a, CombineMode.Replace);
                g.SetClip(b, CombineMode.Intersect);
                using var path = Rectangle(0, 0, W, H);
                g.FillPath(brush, path);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Black, played.GetPixel(62, 40), 1, "in both");
            AssertColor(Color.White, played.GetPixel(30, 40), 1, "only in the first");
            AssertColor(Color.White, played.GetPixel(95, 40), 1, "only in the second");
        }

        [TestMethod]
        public void RestoringTheState_RestoresTheClip_AndTheObjectsStillWork()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var red = new SolidBrush(Color.Red);
                using var green = new SolidBrush(Color.Green);
                var state = g.Save();
                g.SetClip(new RectangleF(0, 0, 30, 30));
                using (var path = Rectangle(0, 0, W, H)) g.FillPath(red, path);
                g.Restore(state);
                using (var path = Rectangle(50, 50, 20, 20)) g.FillPath(green, path);
                using (var path = Rectangle(60, 60, 20, 10)) g.FillPath(red, path);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Red, played.GetPixel(10, 10), 1, "clipped fill");
            AssertColor(Color.White, played.GetPixel(40, 10), 1, "outside the clip");
            AssertColor(Color.Green, played.GetPixel(55, 55), 1, "after the restore, the clip is gone");
            AssertColor(Color.Red, played.GetPixel(70, 65), 1, "the brush that was current when the clip was reset is chosen again");
        }

        // ---- what a WMF cannot hold -------------------------------------------------------------------------------------------

        [TestMethod]
        public void ATranslucentShape_IsBlendedWithWhatIsUnderIt_NotWithWhite()
        {
            Action<Graphics> draw = g =>
            {
                Paper(g);
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                using var blue = new SolidBrush(Color.FromArgb(128, 0, 0, 200));
                using (var path = Rectangle(10, 10, 50, 50)) g.FillPath(red, path);
                using (var path = Rectangle(40, 30, 50, 40)) g.FillPath(blue, path);
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);

            var overlap = played.GetPixel(50, 40);
            AssertColor(direct.GetPixel(50, 40), overlap, 6, "over the red: red and blue blended");
            Assert.IsTrue(overlap.R > 60 && overlap.B > 60, "both show: " + overlap);
            AssertColor(direct.GetPixel(80, 60), played.GetPixel(80, 60), 6, "over the paper");
            AssertColor(Color.FromArgb(255, 200, 0, 0), played.GetPixel(20, 20), 1, "the red is still vector");
        }

        [TestMethod]
        public void AGroupWithOpacity_IsDrawnOverThePage_AndLooksLikeTheDirectDrawing()
        {
            Action<Graphics> draw = g =>
            {
                using var grey = new SolidBrush(Color.FromArgb(255, 200, 220, 200));
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                using (var path = Rectangle(0, 0, W, H)) g.FillPath(grey, path);
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                using (var path = Rectangle(10, 10, 50, 40)) g.FillPath(red, path);
                using (var path = Rectangle(40, 20, 50, 40)) g.FillPath(red, path);
                g.EndLayer();
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);

            Assert.IsTrue(Difference(direct, played) < 0.02, "the group over the grey background, not over white: " + Difference(direct, played));
            AssertColor(direct.GetPixel(50, 30), played.GetPixel(50, 30), 8, "the overlap of the two rectangles in the group is not darker");
        }

        [TestMethod]
        public void AGradient_IsAnImageOfTheGradient_OverThePage()
        {
            Action<Graphics> draw = g =>
            {
                Paper(g);
                using var ramp = new LinearGradientBrush(new PointF(10, 0), new PointF(110, 0), Color.Red, Color.Blue);
                using var path = Rectangle(10, 10, 100, 40);
                g.FillPath(ramp, path);
            };

            var wmf = Save(draw);
            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(wmf, W, H);

            Assert.AreEqual(1, WmfPlayer.Records(wmf).Count(r => r.Function == 0x0F43), "one image");
            Assert.IsTrue(Difference(direct, played) < 0.02, "like the direct drawing: " + Difference(direct, played));
            Assert.IsTrue(played.GetPixel(15, 30).R > played.GetPixel(105, 30).R, "red to blue");
        }

        // ---- images -----------------------------------------------------------------------------------------------------------

        private static Bitmap Checker()
        {
            var bitmap = new Bitmap(2, 2);
            bitmap.SetPixel(0, 0, Color.Red);
            bitmap.SetPixel(1, 0, Color.Green);
            bitmap.SetPixel(0, 1, Color.Blue);
            bitmap.SetPixel(1, 1, Color.FromArgb(255, 250, 250, 0));
            return bitmap;
        }

        [TestMethod]
        public void AnOpaqueImage_IsOneBitmapCopy_WithItsPixels()
        {
            using var image = Checker();
            var wmf = Save(g =>
            {
                Paper(g);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(image, new RectangleF(10, 10, 40, 40));
            });

            Assert.AreEqual(1, WmfPlayer.Records(wmf).Count(r => r.Function == 0x0F43));
            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Red, played.GetPixel(20, 20), 1, "top left");
            AssertColor(Color.Green, played.GetPixel(40, 20), 1, "top right");
            AssertColor(Color.Blue, played.GetPixel(20, 40), 1, "bottom left");
            AssertColor(Color.FromArgb(255, 250, 250, 0), played.GetPixel(40, 40), 1, "bottom right");
        }

        [TestMethod]
        public void AMirroredImage_IsMirrored()
        {
            using var image = Checker();
            var wmf = Save(g =>
            {
                Paper(g);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.TranslateTransform(60, 0);
                g.ScaleTransform(-1f, 1f);
                g.DrawImage(image, new RectangleF(10, 10, 40, 40));
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            // x = 60 - (10..50) = 10..50 again, mirrored: green is on the left
            AssertColor(Color.Green, played.GetPixel(20, 20), 1, "top left is the old top right");
            AssertColor(Color.Red, played.GetPixel(40, 20), 1, "top right is the old top left");
        }

        [TestMethod]
        public void ACroppedImage_ShowsTheCropOnly()
        {
            using var image = Checker();
            var wmf = Save(g =>
            {
                Paper(g);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(image, new RectangleF(10, 10, 40, 40), new RectangleF(1, 0, 1, 2), GraphicsUnit.Pixel, null);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Green, played.GetPixel(30, 15), 1, "the right column: green over yellow");
            AssertColor(Color.FromArgb(255, 250, 250, 0), played.GetPixel(30, 45), 1, "yellow");
        }

        [TestMethod]
        public void AnImageWithAlpha_IsBlendedWithThePage()
        {
            using var image = new Bitmap(2, 2);
            image.SetPixel(0, 0, Color.FromArgb(128, 0, 0, 255));
            image.SetPixel(1, 0, Color.FromArgb(255, 0, 0, 255));
            image.SetPixel(0, 1, Color.FromArgb(0, 0, 0, 255));
            image.SetPixel(1, 1, Color.FromArgb(128, 0, 0, 255));
            Action<Graphics> draw = g =>
            {
                using var red = new SolidBrush(Color.Red);
                using (var path = Rectangle(0, 0, W, H)) g.FillPath(red, path);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(image, new RectangleF(10, 10, 40, 40));
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);

            AssertColor(direct.GetPixel(20, 20), played.GetPixel(20, 20), 6, "half transparent blue over red");
            AssertColor(Color.Red, played.GetPixel(20, 40), 6, "a transparent pixel shows the red, not white");
            AssertColor(Color.Blue, played.GetPixel(40, 20), 6, "an opaque pixel");
        }

        [TestMethod]
        public void ARotatedImage_IsDrawnAsOneBitmapOverThePage()
        {
            using var image = Checker();
            Action<Graphics> draw = g =>
            {
                Paper(g);
                g.RotateTransform(30f);
                g.TranslateTransform(40, 0);
                g.DrawImage(image, new RectangleF(10, 10, 40, 40));
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);
            Assert.IsTrue(Difference(direct, played) < 0.03, "like the direct drawing: " + Difference(direct, played));
        }

        [TestMethod]
        public void ATranslucentShape_OverAnImage_ShowsTheImageThroughIt()
        {
            using var image = Checker();
            Action<Graphics> draw = g =>
            {
                Paper(g);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(image, new RectangleF(10, 10, 60, 60));
                using var white = new SolidBrush(Color.FromArgb(128, 255, 255, 255));
                using var path = Rectangle(0, 0, W, 40);
                g.FillPath(white, path);
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);
            AssertColor(direct.GetPixel(20, 20), played.GetPixel(20, 20), 6, "the red of the image under half white");
            AssertColor(direct.GetPixel(20, 60), played.GetPixel(20, 60), 6, "below the translucent shape: the image itself");
        }

        [TestMethod]
        public void TheBackdrop_IncludesWhatWasDrawnUnderATransformAndAClip()
        {
            Action<Graphics> draw = g =>
            {
                g.Clear(Color.White);
                g.ScaleTransform(2f, 2f);
                g.TranslateTransform(5, 5);
                using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                using var half = new SolidBrush(Color.FromArgb(128, 0, 0, 200));
                using (var clip = Rectangle(0, 0, 40, 30)) g.SetClip(clip, CombineMode.Intersect);
                using (var path = Rectangle(0, 0, 100, 100)) g.FillPath(red, path);
                using (var path = Rectangle(10, 10, 20, 15)) g.FillPath(half, path);
            };

            using var direct = Direct(draw);
            using var played = WmfPlayer.Render(Save(draw), W, H);
            AssertColor(direct.GetPixel(50, 50), played.GetPixel(50, 50), 6, "blue over the red that was drawn under a transform and a clip");
            Assert.IsTrue(Difference(direct, played) < 0.02, "like the direct drawing: " + Difference(direct, played));
        }

        [TestMethod]
        public void TheBackdrop_IsRightWhenTheBitmapIsFinerOrCoarserThanThePage()
        {
            foreach (var dpi in new[] { 24f, 48f, 192f })
            {
                Action<Graphics> draw = g =>
                {
                    g.Clear(Color.White);
                    g.ScaleTransform(6.25f, 6.25f);
                    using var cream = new SolidBrush(Color.FromArgb(255, 240, 240, 200));
                    using var red = new SolidBrush(Color.FromArgb(255, 200, 0, 0));
                    using var half = new SolidBrush(Color.FromArgb(128, 0, 0, 200));
                    var state = g.Save();
                    using (var clip = Rectangle(0, 0, 19, 16)) g.SetClip(clip, CombineMode.Intersect);
                    using (var path = Rectangle(0, 0, 100, 100)) g.FillPath(cream, path);
                    g.Restore(state);
                    using (var path = Rectangle(2, 2, 10, 8)) g.FillPath(red, path);
                    using (var path = Rectangle(8, 6, 10, 8)) g.FillPath(half, path);
                };

                using var direct = Direct(g => draw(g), 120, 100);
                using var played = WmfPlayer.Render(Save(draw, 120, 100, dpi), 120, 100);
                string where = " at " + dpi + " dpi";
                AssertColor(direct.GetPixel(30, 30), played.GetPixel(30, 30), 8, "the red" + where);
                AssertColor(direct.GetPixel(100, 80), played.GetPixel(100, 80), 8, "the blue over the cream that was drawn under a clip" + where);
                AssertColor(direct.GetPixel(5, 90), played.GetPixel(5, 90), 8, "outside everything" + where);
                if (dpi >= 96f) Assert.IsTrue(Difference(direct, played) < 0.03, "like the direct drawing" + where + ": " + Difference(direct, played));
            }
        }

        [TestMethod]
        public void ARestoreAfterATranslucentShape_StillRestores_ThoughTheBackdropReplaysTheSceneInTheMiddleOfIt()
        {
            // the commands keep the token of their last replay: the backdrop is replayed between the save and its restore
            Action<Graphics> draw = g =>
            {
                Paper(g);
                using var half = new SolidBrush(Color.FromArgb(128, 0, 0, 200));
                using var green = new SolidBrush(Color.Green);
                var state = g.Save();
                g.SetClip(new RectangleF(0, 0, 30, 30));
                using (var path = Rectangle(0, 0, 60, 60)) g.FillPath(half, path);
                g.Restore(state);
                using (var path = Rectangle(60, 40, 30, 30)) g.FillPath(green, path);
            };

            using var played = WmfPlayer.Render(Save(draw), W, H);
            AssertColor(Color.Green, played.GetPixel(70, 50), 1, "the clip is gone after the restore");
            AssertColor(Color.White, played.GetPixel(45, 10), 1, "the translucent shape stayed inside its clip");
        }

        // ---- limits -----------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void AShapeFarOutsideThePage_DoesNotBreakTheFile()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Black);
                using var path = Rectangle(-1_000_000, 10, 2_000_000, 20);
                g.FillPath(brush, path);
            });

            using var played = WmfPlayer.Render(wmf, W, H);
            AssertColor(Color.Black, played.GetPixel(60, 20), 1, "the part that is on the page");
            AssertColor(Color.White, played.GetPixel(60, 50), 1, "and nothing else");
        }

        [TestMethod]
        public void ASceneIsPlayedAtAnyScale()
        {
            var wmf = Save(g =>
            {
                Paper(g);
                using var brush = new SolidBrush(Color.Blue);
                g.SetClip(new RectangleF(20, 10, 40, 30));
                using var path = Rectangle(0, 0, W, H);
                g.FillPath(brush, path);
            });

            using var played = WmfPlayer.Render(wmf, W * 3, H * 3);
            AssertColor(Color.Blue, played.GetPixel(100, 60), 1, "inside, at three times the size");
            AssertColor(Color.White, played.GetPixel(50, 60), 1, "left of the clip");
            AssertColor(Color.White, played.GetPixel(100, 140), 1, "below the clip");
        }
    }

    /// <summary>
    /// A player for the WMF that the writer makes, written from the format description and not from the writer: it reads the records as bytes and draws what GDI would. It knows
    /// the records the writer uses and nothing else: the window, the fill mode, brushes and pens in an object table that gives out the lowest free slot, selecting and deleting
    /// them, the saved states (and what a restore brings back), a clip rectangle, polygons and device-independent bitmaps. A record it does not know fails the test.
    /// </summary>
    internal static class WmfPlayer
    {
        internal readonly struct WmfRecord
        {
            internal WmfRecord(ushort function, uint words, int offset)
            {
                Function = function;
                Words = words;
                Offset = offset;
            }

            internal ushort Function { get; }

            internal uint Words { get; }

            internal int Offset { get; }
        }

        internal static List<WmfRecord> Records(byte[] wmf)
        {
            var records = new List<WmfRecord>();
            for (int pos = 22 + 18; pos + 6 <= wmf.Length;)
            {
                uint words = BitConverter.ToUInt32(wmf, pos);
                ushort function = BitConverter.ToUInt16(wmf, pos + 4);
                records.Add(new WmfRecord(function, words, pos));
                if (words < 3 || function == 0) break;
                pos += (int)words * 2;
            }

            return records;
        }

        private sealed class Obj
        {
            internal bool IsBrush;
            internal bool IsNull;
            internal bool IsFont;
            internal int FontHeight;
            internal bool Bold;
            internal bool Italic;
            internal string FaceName = "";
            internal Color Color;
        }

        private sealed class Dc
        {
            internal Obj? Brush;
            internal Obj? Pen;
            internal Obj? Font;
            internal Color TextColor = Color.Black;
            internal int Fill = 1;
            internal Rectangle? Clip;

            internal Dc Copy() => (Dc)MemberwiseClone();
        }

        internal static Bitmap Render(byte[] wmf, int width, int height)
        {
            var bitmap = new Bitmap(width, height);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.None;

            var objects = new List<Obj?>();
            var states = new Stack<Dc>();
            var dc = new Dc();
            int windowW = BitConverter.ToInt16(wmf, 10), windowH = BitConverter.ToInt16(wmf, 12);
            float sx() => width / (float)windowW;
            float sy() => height / (float)windowH;

            int Allocate(Obj o)
            {
                for (int i = 0; i < objects.Count; i++)
                {
                    if (objects[i] == null)
                    {
                        objects[i] = o;
                        return i;
                    }
                }

                objects.Add(o);
                return objects.Count - 1;
            }

            void ApplyClip()
            {
                g.ResetClip();
                if (dc.Clip is Rectangle r)
                {
                    g.SetClip(new RectangleF(r.X * sx(), r.Y * sy(), r.Width * sx(), r.Height * sy()));
                }
            }

            PointF P(short x, short y) => new PointF(x * sx(), y * sy());

            foreach (var record in Records(wmf))
            {
                int p = record.Offset + 6;
                switch (record.Function)
                {
                    case 0x0000: return bitmap;
                    case 0x0103: // SETMAPMODE
                    case 0x0102: // SETBKMODE
                    case 0x0107: // SETSTRETCHBLTMODE
                    case 0x020B: // SETWINDOWORG
                        break;
                    case 0x012E: // SETTEXTALIGN
                        Assert.AreEqual((ushort)24, BitConverter.ToUInt16(wmf, p), "text is placed by its baseline, from the left");
                        break;
                    case 0x0209: // SETTEXTCOLOR
                        dc.TextColor = Color.FromArgb(255, wmf[p], wmf[p + 1], wmf[p + 2]);
                        break;
                    case 0x02FB: // CREATEFONTINDIRECT
                    {
                        int end = p + 18;
                        while (wmf[end] != 0) end++;
                        Allocate(new Obj
                        {
                            IsFont = true,
                            FontHeight = BitConverter.ToInt16(wmf, p),
                            Bold = BitConverter.ToInt16(wmf, p + 8) >= 600,
                            Italic = wmf[p + 10] != 0,
                            FaceName = System.Text.Encoding.ASCII.GetString(wmf, p + 18, end - (p + 18)),
                        });
                        break;
                    }

                    case 0x0A32: // EXTTEXTOUT: y, x, count, options, the string (even length), one advance for every character
                    {
                        int y = BitConverter.ToInt16(wmf, p), x = BitConverter.ToInt16(wmf, p + 2), count = BitConverter.ToInt16(wmf, p + 4);
                        Assert.AreEqual((ushort)0, BitConverter.ToUInt16(wmf, p + 6), "no rectangle, no options");
                        Assert.IsNotNull(dc.Font, "text is drawn with a font that was selected");
                        int at = p + 8;
                        var text = System.Text.Encoding.GetEncoding(28591).GetString(wmf, at, count);
                        at += count + (count & 1);
                        var font = dc.Font!;
                        Assert.IsTrue(font.FontHeight < 0, "the em, not the cell");
                        using var drawFont = new DRIT.Drawing.Text.Font(font.FaceName, -font.FontHeight * sy(), (font.Bold ? FontStyle.Bold : FontStyle.Regular) | (font.Italic ? FontStyle.Italic : FontStyle.Regular), GraphicsUnit.Pixel);
                        using var brush = new SolidBrush(dc.TextColor);
                        float cell = drawFont.FontFamily.GetCellAscent(drawFont.Style) * drawFont.Size / drawFont.FontFamily.GetEmHeight(drawFont.Style);
                        float pen = x * sx();
                        for (int i = 0; i < count; i++)
                        {
                            if (text[i] != ' ')
                                g.DrawString(text[i].ToString(), drawFont, brush, new RectangleF(pen, y * sy() - cell, 1000, drawFont.Size * 2), DRIT.Drawing.Text.StringFormat.GenericTypographic);
                            pen += BitConverter.ToInt16(wmf, at + i * 2) * sx();
                        }

                        break;
                    }
                    case 0x020C: // SETWINDOWEXT: y then x
                        windowH = BitConverter.ToInt16(wmf, p);
                        windowW = BitConverter.ToInt16(wmf, p + 2);
                        break;
                    case 0x0106: // SETPOLYFILLMODE
                        dc.Fill = BitConverter.ToUInt16(wmf, p);
                        break;
                    case 0x001E: // SAVEDC
                        states.Push(dc.Copy());
                        break;
                    case 0x0127: // RESTOREDC
                    {
                        short n = BitConverter.ToInt16(wmf, p);
                        Assert.AreEqual((short)-1, n, "only the relative restore of the last state is used");
                        dc = states.Pop();
                        ApplyClip();
                        break;
                    }

                    case 0x02FA: // CREATEPENINDIRECT
                        Allocate(new Obj { IsBrush = false, IsNull = BitConverter.ToUInt16(wmf, p) == 5, Color = Color.Black });
                        break;
                    case 0x02FC: // CREATEBRUSHINDIRECT
                        Allocate(new Obj
                        {
                            IsBrush = true,
                            IsNull = BitConverter.ToUInt16(wmf, p) == 1,
                            Color = Color.FromArgb(255, wmf[p + 2], wmf[p + 3], wmf[p + 4]),
                        });
                        break;
                    case 0x012D: // SELECTOBJECT
                    {
                        var o = objects[BitConverter.ToUInt16(wmf, p)];
                        Assert.IsNotNull(o, "an object that does not exist is selected");
                        if (o!.IsFont) dc.Font = o;
                        else if (o.IsBrush) dc.Brush = o;
                        else dc.Pen = o;
                        break;
                    }

                    case 0x01F0: // DELETEOBJECT
                    {
                        int slot = BitConverter.ToUInt16(wmf, p);
                        Assert.IsNotNull(objects[slot], "an object that does not exist is deleted");
                        objects[slot] = null;
                        break;
                    }

                    case 0x0416: // INTERSECTCLIPRECT: bottom, right, top, left
                    {
                        short bottom = BitConverter.ToInt16(wmf, p), right = BitConverter.ToInt16(wmf, p + 2), top = BitConverter.ToInt16(wmf, p + 4), left = BitConverter.ToInt16(wmf, p + 6);
                        var r = new Rectangle(left, top, right - left, bottom - top);
                        dc.Clip = dc.Clip is Rectangle old ? Rectangle.Intersect(old, r) : r;
                        ApplyClip();
                        break;
                    }

                    case 0x0324: // POLYGON
                    {
                        int count = BitConverter.ToInt16(wmf, p);
                        FillPolygons(g, dc, new[] { Points(wmf, p + 2, count, P) });
                        break;
                    }

                    case 0x0538: // POLYPOLYGON
                    {
                        int polygons = BitConverter.ToInt16(wmf, p);
                        var counts = Enumerable.Range(0, polygons).Select(i => (int)BitConverter.ToInt16(wmf, p + 2 + i * 2)).ToList();
                        int at = p + 2 + polygons * 2;
                        var list = new List<PointF[]>();
                        foreach (var count in counts)
                        {
                            list.Add(Points(wmf, at, count, P));
                            at += count * 4;
                        }

                        FillPolygons(g, dc, list);
                        break;
                    }

                    case 0x0F43: // STRETCHDIB
                    {
                        Assert.AreEqual(0x00CC0020u, BitConverter.ToUInt32(wmf, p), "SRCCOPY");
                        Assert.AreEqual((ushort)0, BitConverter.ToUInt16(wmf, p + 4), "DIB_RGB_COLORS");
                        int srcH = BitConverter.ToInt16(wmf, p + 6), srcW = BitConverter.ToInt16(wmf, p + 8);
                        int dstH = BitConverter.ToInt16(wmf, p + 14), dstW = BitConverter.ToInt16(wmf, p + 16), dstY = BitConverter.ToInt16(wmf, p + 18), dstX = BitConverter.ToInt16(wmf, p + 20);
                        int dib = p + 22;
                        Assert.AreEqual(40u, BitConverter.ToUInt32(wmf, dib));
                        Assert.AreEqual(srcW, BitConverter.ToInt32(wmf, dib + 4));
                        Assert.AreEqual(srcH, BitConverter.ToInt32(wmf, dib + 8));
                        Assert.AreEqual((ushort)24, BitConverter.ToUInt16(wmf, dib + 14));
                        int stride = (srcW * 3 + 3) & ~3;
                        using var image = new Bitmap(srcW, srcH);
                        for (int y = 0; y < srcH; y++)
                        {
                            for (int x = 0; x < srcW; x++)
                            {
                                int o = dib + 40 + (srcH - 1 - y) * stride + x * 3;
                                image.SetPixel(x, y, Color.FromArgb(255, wmf[o + 2], wmf[o + 1], wmf[o]));
                            }
                        }

                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.DrawImage(image, new RectangleF(dstX * sx(), dstY * sy(), dstW * sx(), dstH * sy()));
                        break;
                    }

                    default:
                        Assert.Fail("the player does not know record 0x" + record.Function.ToString("X4"));
                        break;
                }
            }

            return bitmap;
        }

        private static PointF[] Points(byte[] wmf, int at, int count, Func<short, short, PointF> map)
        {
            var points = new PointF[count];
            for (int i = 0; i < count; i++)
            {
                points[i] = map(BitConverter.ToInt16(wmf, at + i * 4), BitConverter.ToInt16(wmf, at + i * 4 + 2));
            }

            return points;
        }

        private static void FillPolygons(Graphics g, Dc dc, IReadOnlyList<PointF[]> polygons)
        {
            Assert.IsTrue(dc.Pen != null && dc.Pen.IsNull, "a polygon is drawn with the null pen selected: the stroke is its own polygon");
            if (dc.Brush == null || dc.Brush.IsNull) return;
            using var path = new GraphicsPath();
            foreach (var polygon in polygons)
            {
                if (polygon.Length >= 3) path.AddPolygon(polygon);
            }

            using var brush = new SolidBrush(dc.Brush.Color);
            g.FillPath(brush, path, dc.Fill == 2 ? FillMode.Winding : FillMode.Alternate);
        }
    }
}
