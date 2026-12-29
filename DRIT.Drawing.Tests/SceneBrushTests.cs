using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// A brush made from a recorded scene (<see cref="TextureBrush.FromScene(SvgImage)"/>, the counterpart of WPF's DrawingBrush): tiled as vector, drawn at the
    /// resolution of the surface, written to SVG as the content of a pattern, and read back from it.
    /// </summary>
    [TestClass]
    public class SceneBrushTests
    {
        private static readonly Color Red = Color.FromArgb(255, 200, 0, 0);
        private static readonly Color Blue = Color.FromArgb(255, 0, 0, 200);

        // 8 by 8 units: red on the left two columns, blue on the other six
        private static SvgImage Tile()
        {
            var scene = new SvgImage(8, 8);
            using var g = scene.CreateGraphics();
            using var red = new SolidBrush(Red);
            using var blue = new SolidBrush(Blue);
            g.FillRectangle(red, 0, 0, 2, 8);
            g.FillRectangle(blue, 2, 0, 6, 8);
            return scene;
        }

        private static Bitmap Fill(TextureBrush brush, int width, int height, Action<Graphics>? setUp = null, SmoothingMode smoothing = SmoothingMode.None)
        {
            var bitmap = new Bitmap(width, height);
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = smoothing;
            setUp?.Invoke(g);
            g.FillRectangle(brush, 0, 0, width, height);
            return bitmap;
        }

        private static void AreColor(Color expected, Color actual, string where, int tolerance = 0)
        {
            Assert.IsTrue(Math.Abs(expected.A - actual.A) <= tolerance && Math.Abs(expected.R - actual.R) <= tolerance
                && Math.Abs(expected.G - actual.G) <= tolerance && Math.Abs(expected.B - actual.B) <= tolerance,
                where + ": expected " + expected + ", found " + actual);
        }

        [TestMethod]
        public void SceneBrush_RepeatsTheSceneLikeATile()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            using var filled = Fill(brush, 32, 16);

            AreColor(Red, filled.GetPixel(0, 0), "first tile, left");
            AreColor(Red, filled.GetPixel(1, 7), "first tile, left, bottom");
            AreColor(Blue, filled.GetPixel(2, 0), "first tile, right");
            AreColor(Blue, filled.GetPixel(7, 7), "first tile, last column");
            AreColor(Red, filled.GetPixel(8, 0), "second tile starts again");
            AreColor(Blue, filled.GetPixel(10, 3), "second tile");
            AreColor(Red, filled.GetPixel(24, 8), "fourth tile, second row");
            AreColor(Blue, filled.GetPixel(31, 15), "last pixel");
        }

        [TestMethod]
        public void SceneBrush_IsDrawnAtTheResolutionOfTheSurface()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            brush.ScaleTransform(4f, 4f);

            // a tile is 32 pixels wide and its red part 8: the edge is where the scene puts it, with no blurred pixel next to it
            using var filled = Fill(brush, 96, 32);
            AreColor(Red, filled.GetPixel(7, 10), "last red pixel");
            AreColor(Blue, filled.GetPixel(8, 10), "first blue pixel");
            AreColor(Blue, filled.GetPixel(31, 10), "last pixel of the tile");
            AreColor(Red, filled.GetPixel(32, 10), "next tile");

            // the same through the transform of the Graphics
            using var plain = TextureBrush.FromScene(scene);
            using var viaGraphics = Fill(plain, 96, 32, g => g.ScaleTransform(4f, 4f));
            for (int x = 0; x < 96; x++)
                AreColor(filled.GetPixel(x, 10), viaGraphics.GetPixel(x, 10), "x " + x);
        }

        [TestMethod]
        public void SceneBrush_ScaledUp_IsSharperThanTheBitmapItWouldBe()
        {
            // a circle: scaled up by 8 the edge has to be an antialiased edge of the large circle, not the enlarged pixels of a small one
            var scene = new SvgImage(8, 8);
            using (var g = scene.CreateGraphics())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var blue = new SolidBrush(Blue);
                g.FillEllipse(blue, 0, 0, 8, 8);
            }

            using var brush = TextureBrush.FromScene(scene, WrapMode.Clamp);
            brush.ScaleTransform(8f, 8f);
            using var filled = Fill(brush, 64, 64, null, SmoothingMode.AntiAlias);

            // along the row through the middle the circle's edge is crossed once on each side, and between them the colour is exact
            AreColor(Blue, filled.GetPixel(32, 32), "centre");
            AreColor(Color.FromArgb(0, 0, 0, 0), filled.GetPixel(0, 0), "corner is outside the circle", 0);
            int partial = 0;
            for (int x = 0; x < 64; x++)
            {
                Color c = filled.GetPixel(x, 32);
                if (c.A > 0 && c.A < 255) partial++;
            }

            Assert.IsTrue(partial <= 4, "an edge that was drawn at the large size crosses at most a few partly covered pixels per side; found " + partial);
        }

        [TestMethod]
        public void SceneBrush_FlipModes_MirrorTheNeighbouringTiles()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene, WrapMode.TileFlipX);
            using var filled = Fill(brush, 32, 16);

            AreColor(Red, filled.GetPixel(1, 0), "tile 0");
            AreColor(Blue, filled.GetPixel(9, 0), "tile 1 is mirrored: its left side is the scene's right side");
            AreColor(Red, filled.GetPixel(14, 0), "tile 1: the red part is on the right");
            AreColor(Red, filled.GetPixel(17, 0), "tile 2 is not mirrored");
            AreColor(Red, filled.GetPixel(1, 9), "FlipX does not mirror vertically");
        }

        [TestMethod]
        public void SceneBrush_Clamp_DrawsOneTileAndNothingAround()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene, WrapMode.Clamp);
            brush.TranslateTransform(4f, 4f);
            using var filled = Fill(brush, 32, 32);

            AreColor(Color.FromArgb(0, 0, 0, 0), filled.GetPixel(2, 2), "before the tile");
            AreColor(Red, filled.GetPixel(4, 4), "upper left corner of the tile");
            AreColor(Blue, filled.GetPixel(11, 11), "lower right corner of the tile");
            AreColor(Color.FromArgb(0, 0, 0, 0), filled.GetPixel(12, 12), "after the tile");
            AreColor(Color.FromArgb(0, 0, 0, 0), filled.GetPixel(30, 5), "far to the right");
        }

        [TestMethod]
        public void SceneBrush_Viewbox_SelectsThePartOfTheSceneThatIsTheTile()
        {
            using var scene = Tile();
            // the two columns from x = 1: one red, one blue; a tile is 2 pixels wide
            using var brush = TextureBrush.FromScene(scene, new RectangleF(1f, 0f, 2f, 8f), WrapMode.Tile);
            using var filled = Fill(brush, 8, 4);

            AreColor(Red, filled.GetPixel(0, 0), "x 0");
            AreColor(Blue, filled.GetPixel(1, 0), "x 1");
            AreColor(Red, filled.GetPixel(2, 0), "x 2");
            AreColor(Blue, filled.GetPixel(7, 3), "x 7");
        }

        [TestMethod]
        public void SceneBrush_FillsTheShapeAndNotTheBoundingBox()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            using var bitmap = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(brush, 0, 0, 32, 32);
            }

            Assert.AreEqual(0, bitmap.GetPixel(0, 0).A, "outside the ellipse");
            Assert.AreEqual(255, bitmap.GetPixel(16, 16).A, "inside the ellipse");
        }

        [TestMethod]
        public void SceneBrush_ThePenCanUseIt()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            using var pen = new DRIT.Drawing.Pens.Pen(brush, 8f);
            using var bitmap = new Bitmap(32, 16);
            using (var g = Graphics.FromImage(bitmap))
                g.DrawLine(pen, 0, 8, 32, 8);

            AreColor(Blue, bitmap.GetPixel(5, 8), "inside the stroke");
            Assert.AreEqual(0, bitmap.GetPixel(5, 1).A, "outside the stroke");
        }

        [TestMethod]
        public void SceneBrush_Image_IsTheSceneAtOnePixelPerUnit()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);

            var image = (Bitmap)brush.Image;
            Assert.AreEqual(8, image.Width);
            Assert.AreEqual(8, image.Height);
            AreColor(Red, image.GetPixel(0, 0), "left");
            AreColor(Blue, image.GetPixel(7, 7), "right");
        }

        [TestMethod]
        public void SceneBrush_Clone_KeepsTheSceneTheViewboxTheModeAndTheTransform()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene, new RectangleF(1f, 1f, 4f, 4f), WrapMode.TileFlipXY);
            brush.TranslateTransform(3f, 5f);

            using var clone = (TextureBrush)brush.Clone();
            Assert.AreSame(scene, clone.Scene);
            Assert.AreEqual(new RectangleF(1f, 1f, 4f, 4f), clone.SceneViewbox);
            Assert.AreEqual(WrapMode.TileFlipXY, clone.WrapMode);
            CollectionAssert.AreEqual(brush.Transform.Elements, clone.Transform.Elements);
        }

        [TestMethod]
        public void SceneBrush_RejectsWhatItCannotUse()
        {
            using var scene = Tile();
            Assert.ThrowsException<ArgumentNullException>(() => TextureBrush.FromScene(null!));
            Assert.ThrowsException<ArgumentException>(() => TextureBrush.FromScene(scene, new RectangleF(0f, 0f, 0f, 4f), WrapMode.Tile));
            Assert.ThrowsException<ArgumentException>(() => TextureBrush.FromScene(scene, new RectangleF(0f, 0f, float.NaN, 4f), WrapMode.Tile));
            Assert.ThrowsException<ArgumentException>(() => TextureBrush.FromScene(scene, new RectangleF(0f, 0f, 4f, float.PositiveInfinity), WrapMode.Tile));
        }

        [TestMethod]
        public void SceneBrush_UsedInsideItsOwnScene_Throws()
        {
            var scene = new SvgImage(8, 8);
            using var brush = TextureBrush.FromScene(scene);
            using (var g = scene.CreateGraphics())
                g.FillRectangle(brush, 0, 0, 8, 8);

            using var target = new Bitmap(16, 16);
            using var surface = Graphics.FromImage(target);
            Assert.ThrowsException<InvalidOperationException>(() => surface.FillRectangle(brush, 0, 0, 16, 16));
        }

        [TestMethod]
        public void SceneBrush_ShowsWhatWasDrawnIntoTheSceneAfterTheBrushWasMade()
        {
            using var scene = new SvgImage(4, 4);
            using var brush = TextureBrush.FromScene(scene);
            using var before = Fill(brush, 8, 8);
            Assert.AreEqual(0, before.GetPixel(1, 1).A);

            using (var g = scene.CreateGraphics())
            using (var red = new SolidBrush(Red))
                g.FillRectangle(red, 0, 0, 4, 4);

            using var after = Fill(brush, 8, 8);
            AreColor(Red, after.GetPixel(1, 1), "after drawing into the scene");
        }

        // ---- SVG ---------------------------------------------------------------------------------------------------

        private static string Svg(SvgImage image)
        {
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Svg);
            return System.Text.Encoding.UTF8.GetString(stream.ToArray()).TrimStart((char)0xFEFF);
        }

        private static SvgImage Recorded(TextureBrush brush)
        {
            var svg = new SvgImage(32, 16);
            using var g = svg.CreateGraphics();
            g.FillRectangle(brush, 0, 0, 32, 16);
            return svg;
        }

        [TestMethod]
        public void SceneBrush_InSvg_IsAPatternThatHoldsTheDrawing()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            using var svg = Recorded(brush);

            XNamespace ns = "http://www.w3.org/2000/svg";
            var document = XDocument.Parse(Svg(svg));
            var pattern = document.Descendants(ns + "pattern").Single();
            Assert.AreEqual("8", pattern.Attribute("width")!.Value);
            Assert.AreEqual("8", pattern.Attribute("height")!.Value);
            Assert.AreEqual("0 0 8 8", pattern.Attribute("viewBox")!.Value);
            Assert.AreEqual(2, pattern.Descendants(ns + "path").Count(), "the two rectangles of the scene are drawn inside the pattern");
            Assert.AreEqual(0, document.Descendants(ns + "image").Count(), "the tile is not a picture");
        }

        [TestMethod]
        public void SceneBrush_InSvg_RendersAsTheBrushDoes()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            brush.ScaleTransform(2f, 2f);
            using var svg = Recorded(brush);

            using var direct = Fill(brush, 32, 16);
            using var replayed = svg.RenderToBitmap();
            Assert.AreEqual(0, Differing(direct, replayed), "pixels that differ between the brush drawn directly and the recorded one");

            // and after a trip through the SVG text: the pattern is read back as a scene
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Svg(svg)));
            using var read = new SvgImage(stream);
            using var fromText = read.RenderToBitmap();
            Assert.AreEqual(0, Differing(direct, fromText), "pixels that differ after writing and reading the SVG");
        }

        [TestMethod]
        public void SceneBrush_InSvg_FlipModesSurviveTheTrip()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene, WrapMode.TileFlipXY);
            using var svg = Recorded(brush);
            using var direct = Fill(brush, 32, 16);

            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Svg(svg)));
            using var read = new SvgImage(stream);
            using var fromText = read.RenderToBitmap();
            Assert.AreEqual(0, Differing(direct, fromText), "pixels that differ after writing and reading the SVG");
            AreColor(Blue, fromText.GetPixel(9, 0), "the second tile is mirrored");
        }

        [TestMethod]
        public void SceneBrush_InSvg_KeepsGradientsOfTheSceneDefined()
        {
            var scene = new SvgImage(8, 8);
            using (var g = scene.CreateGraphics())
            using (var ramp = new LinearGradientBrush(new PointF(0, 0), new PointF(8, 0), Red, Blue))
                g.FillRectangle(ramp, 0, 0, 8, 8);

            using var brush = TextureBrush.FromScene(scene);
            using var svg = Recorded(brush);
            string text = Svg(svg);

            XNamespace ns = "http://www.w3.org/2000/svg";
            var document = XDocument.Parse(text);
            string id = document.Descendants(ns + "pattern").Single().Descendants(ns + "path").Single().Attribute("fill")!.Value;
            StringAssert.StartsWith(id, "url(#");
            Assert.AreEqual(1, document.Descendants(ns + "linearGradient").Count());
            using var replayed = svg.RenderToBitmap();
            Assert.IsTrue(replayed.GetPixel(1, 4).R > replayed.GetPixel(6, 4).R, "the ramp runs from red to blue inside the tile");
            scene.Dispose();
        }

        [TestMethod]
        public void SceneBrush_InAnEmfAndAWmf_CanBeWritten()
        {
            using var scene = Tile();
            using var brush = TextureBrush.FromScene(scene);
            using var svg = Recorded(brush);

            using var stream = new MemoryStream();
            svg.Save(stream, ImageFormat.Emf);
            Assert.IsTrue(stream.Length > 100, "an EMF was written");

            using var wmf = new MemoryStream();
            svg.Save(wmf, ImageFormat.Wmf);
            Assert.IsTrue(wmf.Length > 100, "a WMF was written");
        }

        // ---- the SVG as a browser draws it -------------------------------------------------------------

        // Drawn on white, because a browser shows the page and not the transparency; the pattern of the brush is the oracle's own implementation of tiling.
        private static void BrowserAgrees(WrapMode mode, float scale, bool withCircle, double allowedShare)
        {
            var scene = new SvgImage(8, 8);
            using (var g = scene.CreateGraphics())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var red = new SolidBrush(Red);
                using var blue = new SolidBrush(Blue);
                using var green = new SolidBrush(Color.FromArgb(255, 0, 140, 0));
                g.FillRectangle(red, 0, 0, 3, 8);
                g.FillRectangle(blue, 3, 0, 5, 3);
                if (withCircle) g.FillEllipse(green, 3, 3, 5, 5);
                else g.FillRectangle(green, 3, 3, 5, 5);
            }

            using var brush = TextureBrush.FromScene(scene, mode);
            brush.ScaleTransform(scale, scale);
            using var white = new SolidBrush(Color.White);

            using var direct = new Bitmap(100, 50);
            using (var g = Graphics.FromImage(direct))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillRectangle(white, 0, 0, 100, 50);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            using var svg = new SvgImage(100, 50);
            using (var g = svg.CreateGraphics())
            {
                g.FillRectangle(white, 0, 0, 100, 50);
                g.FillRectangle(brush, 0, 0, 100, 50);
            }

            using var browser = LayerSceneTests.RenderWithBrowser(svg, out var reason);
            if (browser == null)
            {
                LayerSceneTests.NoBrowser(reason);
                return;
            }

            int off = 0;
            for (int y = 0; y < 50; y++)
                for (int x = 0; x < 100; x++)
                {
                    Color a = direct.GetPixel(x, y), b = browser.GetPixel(x, y);
                    if (Math.Abs(a.R - b.R) > 24 || Math.Abs(a.G - b.G) > 24 || Math.Abs(a.B - b.B) > 24)
                        off++;
                }

            Assert.IsTrue(off <= allowedShare * 100 * 50, off + " of 5000 pixels differ between the bitmap and the browser");
            scene.Dispose();
        }

        [TestMethod]
        [TestCategory("BrowserOracle")]
        public void SceneBrush_InSvg_DrawnByABrowser_MatchesTheBitmap() => BrowserAgrees(WrapMode.Tile, 3f, true, 0.03);

        [TestMethod]
        [TestCategory("BrowserOracle")]
        public void SceneBrush_InSvg_FlipModeDrawnByABrowser_MatchesTheBitmap() => BrowserAgrees(WrapMode.TileFlipXY, 2f, false, 0.002);

        private static int Differing(Bitmap a, Bitmap b)
        {
            Assert.AreEqual(a.Width, b.Width);
            Assert.AreEqual(a.Height, b.Height);
            int count = 0;
            for (int y = 0; y < a.Height; y++)
                for (int x = 0; x < a.Width; x++)
                {
                    Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                    if (Math.Abs(p.A - q.A) > 2 || Math.Abs(p.R - q.R) > 2 || Math.Abs(p.G - q.G) > 2 || Math.Abs(p.B - q.B) > 2)
                        count++;
                }

            return count;
        }
    }
}
