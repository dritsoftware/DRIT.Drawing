using System;
using System.Diagnostics;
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
    /// Layers on a bitmap surface (<see cref="Graphics.BeginLayer"/>, <see cref="Graphics.EndLayer"/>): what is drawn inside is composited as one object with an opacity
    /// and the alpha of a mask. The pages are 100 x 50 pixels, white, and the content black, so the value of a pixel is 255 times what is left of the white.
    /// </summary>
    [TestClass]
    public class LayerTests
    {
        private static Bitmap NewPage()
        {
            var bitmap = new Bitmap(100, 50);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            return bitmap;
        }

        private static void AssertGray(Bitmap bitmap, int x, int y, double expected, double tolerance = 2.5)
        {
            var c = bitmap.GetPixel(x, y);
            Assert.AreEqual(expected, c.R, tolerance, "R of " + x + "," + y);
            Assert.AreEqual(expected, c.G, tolerance, "G of " + x + "," + y);
            Assert.AreEqual(expected, c.B, tolerance, "B of " + x + "," + y);
            Assert.AreEqual(255, c.A);
        }

        private static readonly Brush Black = new SolidBrush(Color.Black);

        // ---- opacity -------------------------------------------------------------------------------

        [TestMethod]
        public void LayerOpacity_AppliesToTheLayerAsAWhole()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 127.5);
            AssertGray(page, 60, 20, 255);
        }

        [TestMethod]
        public void OverlappingShapesInALayer_AreNotDarkerWhereTheyOverlap()
        {
            using var layered = NewPage();
            using (var g = Graphics.FromImage(layered))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.FillRectangle(Black, 25, 10, 30, 30);
                g.EndLayer();
            }

            using var each = NewPage();
            using (var g = Graphics.FromImage(each))
            using (var half = new SolidBrush(Color.FromArgb(128, 0, 0, 0)))
            {
                g.FillRectangle(half, 10, 10, 30, 30);
                g.FillRectangle(half, 25, 10, 30, 30);
            }

            // as a layer the overlap (x 25..39) is as grey as the rest; with opacity on each shape it is darker
            AssertGray(layered, 15, 20, 127.5);
            AssertGray(layered, 32, 20, 127.5);
            AssertGray(layered, 50, 20, 127.5);
            AssertGray(each, 15, 20, 127.5);
            AssertGray(each, 32, 20, 64, 3);
        }

        [TestMethod]
        public void ALayerThatChangesNothing_GivesTheSamePixelsAsNoLayer()
        {
            using var plain = NewPage();
            using var layered = NewPage();
            foreach (var (bitmap, layer) in new[] { (plain, false), (layered, true) })
            {
                using var g = Graphics.FromImage(bitmap);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (layer) g.BeginLayer(new LayerOptions());
                using var half = new SolidBrush(Color.FromArgb(128, 200, 0, 0));
                g.FillEllipse(half, new RectangleF(10, 5, 50, 30));
                g.FillRectangle(half, 30, 20, 40, 20);
                if (layer) g.EndLayer();
            }

            for (var y = 0; y < 50; y++)
            {
                for (var x = 0; x < 100; x++)
                {
                    Assert.AreEqual(plain.GetPixel(x, y), layered.GetPixel(x, y), "pixel " + x + "," + y);
                }
            }
        }

        [TestMethod]
        public void OpacityZero_DrawsNothing_AndOpacityIsClamped()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
                g.BeginLayer(new LayerOptions { Opacity = 7f });
                g.FillRectangle(Black, 50, 10, 30, 30);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 255);
            AssertGray(page, 60, 20, 0);
            Assert.AreEqual(1f, new LayerOptions { Opacity = float.NaN }.Opacity);
            Assert.AreEqual(0f, new LayerOptions { Opacity = -3f }.Opacity);
        }

        [TestMethod]
        public void ContentWithAlpha_IsScaledByTheOpacity()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var half = new SolidBrush(Color.FromArgb(128, 0, 0, 0)))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(half, 10, 10, 30, 30);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 255 * (1 - 0.5 * 128 / 255.0), 2);
        }

        [TestMethod]
        public void NestedLayers_MultiplyTheirOpacities()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
                g.FillRectangle(Black, 50, 10, 30, 30); // in the outer layer only
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 255 * 0.75, 2.5);
            AssertGray(page, 60, 20, 127.5);
        }

        [TestMethod]
        public void LayerInsideALayer_WithOverlap_StaysOneObjectAtEachLevel()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.8f });
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.FillRectangle(Black, 25, 10, 30, 30);
                g.EndLayer();
                g.EndLayer();
            }

            AssertGray(page, 15, 20, 255 * (1 - 0.4), 2.5);
            AssertGray(page, 32, 20, 255 * (1 - 0.4), 2.5);
        }

        // ---- masks -----------------------------------------------------------------------------------

        private static LinearGradientBrush AlphaRamp() =>
            new LinearGradientBrush(new PointF(0, 0), new PointF(100, 0), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(255, 255, 255, 255));

        [TestMethod]
        public void MaskWithAHorizontalAlphaRamp_ScalesTheLayerColumnByColumn()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var ramp = AlphaRamp())
            {
                g.BeginLayer(new LayerOptions { OpacityMask = ramp });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            foreach (var x in new[] { 2, 10, 25, 50, 75, 90, 98 })
            {
                var alpha = (x + 0.5) / 100.0;
                AssertGray(page, x, 25, 255 * (1 - alpha), 3);
            }
        }

        [TestMethod]
        public void MaskAndOpacity_Multiply()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var ramp = AlphaRamp())
            {
                g.BeginLayer(new LayerOptions { OpacityMask = ramp, Opacity = 0.5f });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 49, 25, 255 * (1 - 0.495 * 0.5), 3);
        }

        [TestMethod]
        public void SolidMask_ScalesByItsAlpha_AndItsColourIsNotUsed()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var mask = new SolidBrush(Color.FromArgb(64, 255, 0, 0)))
            {
                g.BeginLayer(new LayerOptions { OpacityMask = mask });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 255 * (1 - 64 / 255.0), 2.5);
        }

        [TestMethod]
        public void MaskIsDefinedInTheCoordinatesCurrentAtBeginLayer()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var ramp = AlphaRamp())
            {
                ramp.WrapMode = WrapMode.Clamp; // the default wraps (tiles), which would repeat the ramp to the left of its start
                g.TranslateTransform(50, 0);
                g.BeginLayer(new LayerOptions { OpacityMask = ramp });
                g.ResetTransform(); // changing the transform inside does not move the mask
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 20, 25, 255, 2); // left of the ramp (the ramp starts at x = 50): alpha of the gradient before its start
            AssertGray(page, 99, 25, 255 * (1 - 0.495), 4);
        }

        [TestMethod]
        public void TextureMask_UsesTheAlphaOfTheImage()
        {
            using var image = new Bitmap(2, 2);
            image.SetPixel(0, 0, Color.FromArgb(255, 9, 9, 9));
            image.SetPixel(1, 0, Color.FromArgb(0, 9, 9, 9));
            image.SetPixel(0, 1, Color.FromArgb(0, 9, 9, 9));
            image.SetPixel(1, 1, Color.FromArgb(255, 9, 9, 9));
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var texture = new TextureBrush(image, WrapMode.Clamp))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor; // blocks, so that the alpha of each pixel of the image shows
                texture.ScaleTransform(50, 25);
                g.BeginLayer(new LayerOptions { OpacityMask = texture });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 10, 8, 0, 3); // top left: alpha 255
            AssertGray(page, 80, 8, 255, 3); // top right: alpha 0
            AssertGray(page, 10, 40, 255, 3);
            AssertGray(page, 80, 40, 0, 3);
        }

        // ---- brushes in the coordinates of the surface, whatever part of it the layer covers --------------

        [TestMethod]
        public void AGradientFilledInsideALayer_KeepsItsPlaceWhenTheLayerStartsAwayFromTheOrigin()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var ramp = new LinearGradientBrush(new PointF(0, 0), new PointF(100, 0), Color.Black, Color.White))
            {
                g.SetClip(new RectangleF(40, 0, 40, 50));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(ramp, 0, 0, 100, 50);
                g.EndLayer();
            }

            // the ramp is 0 at x = 0 and 255 at x = 100: at x = 50 it is about 127, half of it over white is about 191
            AssertGray(page, 50, 20, 191, 6);
            AssertGray(page, 70, 20, 217, 6);
        }

        [TestMethod]
        public void AGradientMask_KeepsItsPlaceWhenTheLayerStartsAwayFromTheOrigin()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var ramp = AlphaRamp())
            {
                g.SetClip(new RectangleF(40, 0, 40, 50));
                g.BeginLayer(new LayerOptions { OpacityMask = ramp });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 50, 20, 255 * (1 - 0.505), 6);
            AssertGray(page, 70, 20, 255 * (1 - 0.705), 6);
        }

        // ---- clip, transform, bounds -----------------------------------------------------------------

        [TestMethod]
        public void TheClipAndTransformAtBeginLayer_ApplyToTheComposition()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.SetClip(new RectangleF(0, 0, 30, 50));
                g.ScaleTransform(2, 2);
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 5, 5, 20, 10); // device 10..50 x 10..30
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 127.5);
            AssertGray(page, 40, 20, 255); // beyond the clip
        }

        [TestMethod]
        public void AClipSetInsideTheLayer_CutsTheContent()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                var state = g.Save();
                g.SetClip(new RectangleF(0, 0, 30, 50));
                g.FillRectangle(Black, 10, 10, 50, 30);
                g.Restore(state);
                g.FillRectangle(Black, 10, 45, 50, 5); // after the restore: not clipped
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 127.5);
            AssertGray(page, 40, 20, 255);
            AssertGray(page, 40, 47, 127.5);
        }

        [TestMethod]
        public void ANonRectangularClip_AppliesToTheLayer()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var triangle = new GraphicsPath())
            {
                triangle.AddPolygon(new[] { new PointF(10, 5), new PointF(90, 5), new PointF(10, 45) });
                g.SetClip(triangle);
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 20, 10, 127.5);
            AssertGray(page, 80, 40, 255);
        }

        [TestMethod]
        public void BoundsSmallerThanTheContent_CutTheContentOff_ButNotThePixelsInside()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f, Bounds = new RectangleF(10, 10, 20, 20) });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 127.5);
            AssertGray(page, 60, 25, 255);
            AssertGray(page, 5, 5, 255);
        }

        [TestMethod]
        public void BoundsAreInTheCurrentCoordinates()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.TranslateTransform(40, 0);
                g.BeginLayer(new LayerOptions { Opacity = 0.5f, Bounds = new RectangleF(0, 0, 20, 50) });
                g.FillRectangle(Black, -40, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 50, 20, 127.5);
            AssertGray(page, 20, 20, 255);
            AssertGray(page, 80, 20, 255);
        }

        [TestMethod]
        public void ALayerEntirelyOutsideTheClip_DrawsNothingAndDoesNotThrow()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.SetClip(new RectangleF(0, 0, 0, 0));
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 0, 0, 100, 50);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 255);
        }

        // ---- other drawing in a layer ----------------------------------------------------------------

        [TestMethod]
        public void PenImageAndPathDrawingInALayer_AreAllComposited()
        {
            using var page = NewPage();
            using var picture = new Bitmap(10, 10);
            using (var pg = Graphics.FromImage(picture)) pg.Clear(Color.FromArgb(255, 255, 0, 0));
            using (var g = Graphics.FromImage(page))
            using (var pen = new Pen(Color.Black, 4f))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.DrawLine(pen, 10, 10, 60, 10);
                g.DrawImage(picture, new RectangleF(70, 20, 10, 10));
                g.EndLayer();
            }

            AssertGray(page, 30, 10, 127.5);
            var c = page.GetPixel(75, 25);
            Assert.IsTrue(c.R > 250 && c.G is > 120 and < 135 && c.B is > 120 and < 135, c.ToString());
        }

        [TestMethod]
        public void AntiAliasedEdges_AreScaledToo()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillEllipse(Black, new RectangleF(20, 5, 40, 40));
                g.EndLayer();
            }

            AssertGray(page, 40, 25, 127.5);
            var edge = page.GetPixel(26, 10); // on the edge of the circle: partial coverage at half opacity
            Assert.IsTrue(edge.R is > 128 and < 254, edge.ToString());
        }

        [TestMethod]
        public void DrawingAfterTheLayer_IsOnTop()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var red = new SolidBrush(Color.FromArgb(255, 255, 0, 0)))
            {
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
                g.FillRectangle(red, 20, 20, 10, 10);
            }

            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0), page.GetPixel(25, 25));
            AssertGray(page, 15, 15, 127.5);
        }

        [TestMethod]
        public void LayerOnAPageWithContent_BlendsWithIt()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            using (var red = new SolidBrush(Color.FromArgb(255, 255, 0, 0)))
            {
                g.FillRectangle(red, 0, 0, 100, 50);
                g.BeginLayer(new LayerOptions { Opacity = 0.5f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
            }

            var c = page.GetPixel(20, 20);
            Assert.AreEqual(127.5, c.R, 2.5);
            Assert.AreEqual(0, c.G);
        }

        // ---- misuse ----------------------------------------------------------------------------------

        [TestMethod]
        public void EndLayerWithoutBeginLayer_Throws()
        {
            using var page = NewPage();
            using var g = Graphics.FromImage(page);

            Assert.ThrowsException<InvalidOperationException>(() => g.EndLayer());
        }

        [TestMethod]
        public void BeginLayerWithoutOptions_Throws()
        {
            using var page = NewPage();
            using var g = Graphics.FromImage(page);

            Assert.ThrowsException<ArgumentNullException>(() => g.BeginLayer(null!));
        }

        [TestMethod]
        public void SaveWithoutRestoreInsideALayer_MakesEndLayerThrow_AndTheLayerCanStillBeEnded()
        {
            using var page = NewPage();
            using var g = Graphics.FromImage(page);
            g.BeginLayer(new LayerOptions { Opacity = 0.5f });
            var state = g.Save();
            g.FillRectangle(Black, 10, 10, 30, 30);

            Assert.ThrowsException<InvalidOperationException>(() => g.EndLayer());
            g.Restore(state);
            g.EndLayer();

            AssertGray(page, 20, 20, 127.5);
        }

        [TestMethod]
        public void RestoreBeyondTheLayer_MakesEndLayerThrow()
        {
            using var page = NewPage();
            var g = Graphics.FromImage(page);
            var outer = g.Save();
            g.BeginLayer(new LayerOptions { Opacity = 0.5f });
            g.Restore(outer);

            Assert.ThrowsException<InvalidOperationException>(() => g.EndLayer());
            Assert.ThrowsException<InvalidOperationException>(() => g.Dispose()); // the layer is still open
        }

        [TestMethod]
        public void DisposingWithAnOpenLayer_Throws()
        {
            using var page = NewPage();
            var g = Graphics.FromImage(page);
            g.BeginLayer(new LayerOptions { Opacity = 0.5f });

            Assert.ThrowsException<InvalidOperationException>(() => g.Dispose());
            g.Dispose(); // disposed now: a second call does nothing
        }

        [TestMethod]
        public void TheSameOptionsCanBeUsedAgain_AndChangingThemLaterChangesNothing()
        {
            using var page = NewPage();
            var options = new LayerOptions { Opacity = 0.5f };
            using (var g = Graphics.FromImage(page))
            {
                g.BeginLayer(options);
                options.Opacity = 1f; // after BeginLayer: the layer has its own opacity
                g.FillRectangle(Black, 10, 10, 30, 30);
                g.EndLayer();
                options.Opacity = 0.25f;
                g.BeginLayer(options);
                g.FillRectangle(Black, 50, 10, 30, 30);
                g.EndLayer();
            }

            AssertGray(page, 20, 20, 127.5);
            AssertGray(page, 60, 20, 255 * 0.75, 2.5);
        }

        [TestMethod]
        public void LayerOptionsClone_DoesNotShareTheMask()
        {
            using var mask = new SolidBrush(Color.FromArgb(100, 1, 2, 3));
            var original = new LayerOptions { Opacity = 0.3f, OpacityMask = mask, Bounds = new RectangleF(1, 2, 3, 4) };

            var copy = original.Clone();

            Assert.AreEqual(0.3f, copy.Opacity);
            Assert.AreEqual(new RectangleF(1, 2, 3, 4), copy.Bounds);
            Assert.AreNotSame(mask, copy.OpacityMask);
            Assert.AreEqual(Color.FromArgb(100, 1, 2, 3), ((SolidBrush)copy.OpacityMask!).Color);
            Assert.IsFalse(original.IsTransparent);
            Assert.IsTrue(new LayerOptions().IsTransparent);
        }

        // ---- size and speed --------------------------------------------------------------------------

        [TestMethod]
        public void ManySmallLayersOnABigPage_AreCheap()
        {
            using var page = new Bitmap(2000, 2000);
            var watch = Stopwatch.StartNew();
            using (var g = Graphics.FromImage(page))
            {
                g.Clear(Color.White);
                for (var i = 0; i < 300; i++)
                {
                    var x = i % 20 * 100;
                    var y = i / 20 * 100;
                    g.BeginLayer(new LayerOptions { Opacity = 0.5f, Bounds = new RectangleF(x, y, 90, 90) });
                    g.FillRectangle(Black, x, y, 60, 60);
                    g.FillRectangle(Black, x + 30, y + 30, 60, 60);
                    g.EndLayer();
                }
            }

            Console.WriteLine("300 layers on 2000 x 2000: " + watch.Elapsed);
            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(20), "took " + watch.Elapsed);
            AssertGray(page, 45, 45, 127.5);
        }

        [TestMethod]
        public void DeeplyNestedLayers_Work()
        {
            using var page = NewPage();
            using (var g = Graphics.FromImage(page))
            {
                for (var i = 0; i < 30; i++) g.BeginLayer(new LayerOptions { Opacity = 0.95f });
                g.FillRectangle(Black, 10, 10, 30, 30);
                for (var i = 0; i < 30; i++) g.EndLayer();
            }

            AssertGray(page, 20, 20, 255 * (1 - Math.Pow(0.95, 30)), 4);
        }
    }
}
