using System;
using System.IO;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Vector.Wmf;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>What a WMF cannot hold (alpha, translucency) is a bitmap drawn over the page as it is so far: here for indexed pictures and for pages with very many such parts.</summary>
    [TestClass]
    public class WmfRasterFallbackTests
    {
        private static byte[] Saved(SvgImage image)
        {
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Wmf);
            return stream.ToArray();
        }

        [TestMethod]
        public void Wmf_IndexedPictureWithATransparentPaletteEntry_IsBlendedOverThePage()
        {
            // the recorded image is used when the page is saved, so the bitmap lives until then
            using var indexed = new Bitmap(10, 10, PixelFormat.Format8bppIndexed);
            var palette = indexed.Palette;
            palette.Entries[0] = Color.FromArgb(0, 0, 0, 0);     // transparent
            palette.Entries[1] = Color.FromArgb(255, 0, 0, 255); // blue
            indexed.Palette = palette;
            var data = indexed.LockBits(new Rectangle(0, 0, 10, 10), ImageLockMode.WriteOnly, PixelFormat.Format8bppIndexed);
            var row = new byte[10];
            for (int x = 5; x < 10; x++) row[x] = 1;
            for (int y = 0; y < 10; y++)
                System.Runtime.InteropServices.Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), 10);
            indexed.UnlockBits(data);

            using var image = new SvgImage(40, 20, 96f, 96f);
            using (var g = image.CreateGraphics())
            {
                using var red = new SolidBrush(Color.FromArgb(255, 255, 0, 0));
                g.FillRectangle(red, 0, 0, 40, 20);

                g.DrawImage(indexed, new Rectangle(10, 5, 10, 10));
            }

            using var played = WmfPlayer.Render(Saved(image), 40, 20);
            var through = played.GetPixel(12, 10);   // palette entry 0: the red of the page shows
            Assert.IsTrue(through.R > 200 && through.B < 60, $"the page shows through: {through}");
            var solid = played.GetPixel(17, 10);     // palette entry 1: blue
            Assert.IsTrue(solid.B > 200 && solid.R < 60, $"the opaque entry is blue: {solid}");
        }

        [TestMethod]
        public void Bitmap_Clone_KeepsThePaletteOfAnIndexedBitmap()
        {
            using var indexed = new Bitmap(4, 4, PixelFormat.Format8bppIndexed);
            var palette = indexed.Palette;
            palette.Entries[0] = Color.FromArgb(0, 1, 2, 3);
            palette.Entries[1] = Color.FromArgb(255, 0, 0, 255);
            indexed.Palette = palette;

            using var copy = (Bitmap)indexed.Clone();

            Assert.AreEqual(Color.FromArgb(0, 1, 2, 3), copy.Palette.Entries[0]);
            Assert.AreEqual(Color.FromArgb(255, 0, 0, 255), copy.Palette.Entries[1]);
        }

        [TestMethod]
        public void Wmf_PageWithVeryManyTranslucentParts_KeepsWhatIsUnderTheLastOnes()
        {
            long before = WmfDrawingContext.BackdropReplayLimit;
            WmfDrawingContext.BackdropReplayLimit = 100;
            try
            {
                using var image = new SvgImage(120, 60, 96f, 96f);
                using (var g = image.CreateGraphics())
                {
                    using var blue = new SolidBrush(Color.FromArgb(255, 0, 0, 255));
                    g.FillRectangle(blue, 0, 0, 120, 60);
                    using var half = new SolidBrush(Color.FromArgb(128, 255, 0, 0));
                    for (int i = 0; i < 40; i++)
                        g.FillRectangle(half, 2 + i * 2, 10, 2, 40);   // 40 translucent strips, side by side
                }

                using var played = WmfPlayer.Render(Saved(image), 120, 60);

                // a strip near the end is red over blue (purple), not red over white (pink), and the blue around the strips is still there
                var late = played.GetPixel(2 + 39 * 2 + 1, 30);
                Assert.IsTrue(late.G < 80, $"the last strip is over the blue: {late}");
                var around = played.GetPixel(60, 5);
                Assert.IsTrue(around.B > 200 && around.R < 60, $"the blue of the page is still there: {around}");
            }
            finally
            {
                WmfDrawingContext.BackdropReplayLimit = before;
            }
        }

        [TestMethod]
        public void Wmf_PageWithVeryManyTranslucentParts_InALayerThatChangesNothing_KeepsWhatIsUnderTheLastOnes()
        {
            long before = WmfDrawingContext.BackdropReplayLimit;
            WmfDrawingContext.BackdropReplayLimit = 100;
            try
            {
                using var image = new SvgImage(120, 60, 96f, 96f);
                using (var g = image.CreateGraphics())
                {
                    using var blue = new SolidBrush(Color.FromArgb(255, 0, 0, 255));
                    g.FillRectangle(blue, 0, 0, 120, 60);
                    using var half = new SolidBrush(Color.FromArgb(128, 255, 0, 0));
                    g.BeginLayer(new DRIT.Drawing.Drawing2D.LayerOptions());   // opacity 1, no mask: the parts go straight to the page
                    for (int i = 0; i < 40; i++)
                        g.FillRectangle(half, 2 + i * 2, 10, 2, 40);
                    g.EndLayer();
                }

                using var played = WmfPlayer.Render(Saved(image), 120, 60);

                var late = played.GetPixel(2 + 39 * 2 + 1, 30);
                Assert.IsTrue(late.G < 80, $"the last strip is over the blue: {late}");
            }
            finally
            {
                WmfDrawingContext.BackdropReplayLimit = before;
            }
        }
    }
}
