using System;
using System.IO;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.ImageTools;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Imaging
{
    [TestClass]
    public class DrawSceneImageTests
    {
        private static readonly Color Red = Color.FromArgb(255, 255, 0, 0);
        private static readonly Color Blue = Color.FromArgb(255, 0, 0, 255);

        // An 8 by 8 scene: a red square in the upper-left quarter and a blue one in the lower-right quarter.
        private static SvgImage Scene(Action<Graphics>? extra = null)
        {
            var scene = new SvgImage(8, 8);
            using (var g = scene.CreateGraphics())
            {
                using (var red = new SolidBrush(Red)) g.FillRectangle(red, 0f, 0f, 4f, 4f);
                using (var blue = new SolidBrush(Blue)) g.FillRectangle(blue, 4f, 4f, 4f, 4f);
                extra?.Invoke(g);
            }
            return scene;
        }

        private static Bitmap Canvas(int size, Action<Graphics> draw)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bitmap);
            draw(g);
            return bitmap;
        }

        [TestMethod]
        public void DrawImage_ReplaysTheSceneIntoTheRectangleAtTheTargetResolution()
        {
            using var scene = Scene();
            using var drawn = Canvas(32, g => g.DrawImage(scene, new RectangleF(0f, 0f, 32f, 32f)));
            using var rendered = scene.RenderToBitmap(32, 32);

            var result = BitmapComparer.Compare(rendered, drawn, 0);
            Assert.IsTrue(result.IsMatch, result.ToString());
            Assert.AreEqual(Red, drawn.GetPixel(2, 2));
            Assert.AreEqual(Blue, drawn.GetPixel(30, 30));
            Assert.AreEqual(0, drawn.GetPixel(30, 2).A);
        }

        [TestMethod]
        public void DrawImage_PlacesAndScalesIntoAnyRectangle()
        {
            using var scene = Scene();
            using var drawn = Canvas(32, g => g.DrawImage(scene, new RectangleF(8f, 4f, 16f, 8f)));

            Assert.AreEqual(0, drawn.GetPixel(7, 6).A, "left of the rectangle");
            Assert.AreEqual(Red, drawn.GetPixel(9, 5));              // upper-left quarter of the rectangle
            Assert.AreEqual(Blue, drawn.GetPixel(22, 11));           // lower-right quarter
            Assert.AreEqual(0, drawn.GetPixel(22, 13).A, "below the rectangle");
        }

        [TestMethod]
        public void DrawImage_DrawsTheSelectedPartOfTheScene()
        {
            using var scene = Scene();
            // the lower-right quarter of the scene, enlarged to the whole canvas
            using var drawn = Canvas(16, g => g.DrawImage(scene, new RectangleF(0f, 0f, 16f, 16f), new RectangleF(4f, 4f, 4f, 4f), GraphicsUnit.Pixel));
            Assert.AreEqual(Blue, drawn.GetPixel(1, 1));
            Assert.AreEqual(Blue, drawn.GetPixel(14, 14));
        }

        [TestMethod]
        public void DrawImage_FollowsTheTransformOfTheGraphics()
        {
            using var scene = Scene();
            using var drawn = Canvas(32, g =>
            {
                g.TranslateTransform(16f, 0f);
                g.DrawImage(scene, new RectangleF(0f, 0f, 16f, 16f));
            });
            Assert.AreEqual(0, drawn.GetPixel(2, 2).A);
            Assert.AreEqual(Red, drawn.GetPixel(18, 2));
            Assert.AreEqual(Blue, drawn.GetPixel(30, 14));
        }

        [TestMethod]
        public void DrawImage_ClipsToTheSceneArea()
        {
            // the scene paints beyond its own 8 by 8 area
            using var scene = Scene(g =>
            {
                using var brush = new SolidBrush(Color.FromArgb(255, 0, 255, 0));
                g.FillRectangle(brush, 6f, 0f, 20f, 2f);
            });
            using var drawn = Canvas(32, g => g.DrawImage(scene, new RectangleF(0f, 0f, 16f, 16f)));
            Assert.AreEqual(Color.FromArgb(255, 0, 255, 0), drawn.GetPixel(14, 1));
            Assert.AreEqual(0, drawn.GetPixel(20, 1).A, "outside the destination rectangle");
        }

        [TestMethod]
        public void SceneThatResetsTheTransform_StillLandsInTheRectangle()
        {
            using var scene = new SvgImage(8, 8);
            using (var g = scene.CreateGraphics())
            {
                g.TranslateTransform(100f, 100f);
                g.ResetTransform();
                using var brush = new SolidBrush(Red);
                g.FillRectangle(brush, 0f, 0f, 4f, 4f);
            }
            using var drawn = Canvas(32, g =>
            {
                g.TranslateTransform(8f, 8f);
                g.DrawImage(scene, new RectangleF(0f, 0f, 16f, 16f));
            });
            Assert.AreEqual(Red, drawn.GetPixel(10, 10));
            Assert.AreEqual(0, drawn.GetPixel(2, 2).A);
        }

        [TestMethod]
        public void DrawImage_IntoAParallelogram()
        {
            using var scene = Scene();
            // rotated a quarter turn clockwise: the upper-left corner of the scene goes to the upper-right
            var points = new[] { new PointF(16f, 0f), new PointF(16f, 16f), new PointF(0f, 0f) };
            using var drawn = Canvas(16, g => g.DrawImage(scene, points, new RectangleF(0f, 0f, 8f, 8f), GraphicsUnit.Pixel));
            Assert.AreEqual(Red, drawn.GetPixel(14, 2));
            Assert.AreEqual(Blue, drawn.GetPixel(2, 14));
        }

        [TestMethod]
        public void DrawImage_WithImageAttributes_UsesTheRenderedPixels()
        {
            using var scene = Scene();
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix(new[]
            {
                new[] { 1f, 0f, 0f, 0f, 0f },
                new[] { 0f, 1f, 0f, 0f, 0f },
                new[] { 0f, 0f, 1f, 0f, 0f },
                new[] { 0f, 0f, 0f, 0.5f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f },
            }));
            using var drawn = Canvas(8, g => g.DrawImage(scene, new Rectangle(0, 0, 8, 8), 0, 0, 8, 8, GraphicsUnit.Pixel, attributes));
            Color c = drawn.GetPixel(1, 1);
            Assert.IsTrue(Math.Abs(c.A - 128) <= 2 && c.R > 250, c.ToString());
        }

        [TestMethod]
        public void DrawingASceneIntoARecording_KeepsItVector()
        {
            using var inner = Scene();
            using var outer = new SvgImage(32, 32);
            using (var g = outer.CreateGraphics())
                g.DrawImage(inner, new RectangleF(0f, 0f, 32f, 32f));

            using var stream = new MemoryStream();
            outer.Save(stream, ImageFormat.Svg);
            string text = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            Assert.IsFalse(text.Contains("<image"), "the scene was embedded as a picture");
            Assert.IsTrue(text.Contains("<rect") || text.Contains("<path"), "no shapes were written");

            using var rendered = outer.RenderToBitmap();
            using var direct = inner.RenderToBitmap(32, 32);
            Assert.IsTrue(BitmapComparer.Compare(direct, rendered, 0).IsMatch);
        }
    }
}
