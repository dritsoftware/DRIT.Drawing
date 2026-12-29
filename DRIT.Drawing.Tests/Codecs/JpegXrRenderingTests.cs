using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs
{
    /// <summary>
    /// A JPEG XR image is an image like the others: it is opened through every door, drawn with Graphics (also scaled and over a background, with its alpha),
    /// saved in the other formats, cloned and made into a thumbnail. The files are the ones of <see cref="JpegXrFixtures"/>.
    /// </summary>
    [TestClass]
    [TestCategory("JpegXrOracle")]
    public sealed class JpegXrRenderingTests
    {
        private static Bitmap Open(string name) => new Bitmap(new MemoryStream(JpegXrFixtures.Read(name, ".wdp")));

        [TestMethod]
        public void EveryDoor_OpensTheFile()
        {
            JpegXrFixtures.Require();
            byte[] file = JpegXrFixtures.Read("bgr24_q90_444", ".wdp");
            string path = Path.Combine(Path.GetTempPath(), "jxr-door-" + Guid.NewGuid().ToString("N") + ".wdp");
            File.WriteAllBytes(path, file);
            try
            {
                using var fromStream = new Bitmap(new MemoryStream(file));
                using var fromPath = new Bitmap(path);
                using Image fromImageStream = Image.FromStream(new MemoryStream(file));
                using Image fromImageFile = Image.FromFile(path);

                foreach (Image image in new Image[] { fromStream, fromPath, fromImageStream, fromImageFile })
                {
                    Assert.AreEqual(67, image.Width);
                    Assert.AreEqual(45, image.Height);
                    Assert.AreEqual(ImageFormat.JpegXr, image.RawFormat);
                    Assert.AreEqual(1, image.GetFrameCount(FrameDimension.Page));
                    Assert.AreEqual(PixelFormat.Format32bppArgb, image.PixelFormat);
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        [DataTestMethod]
        [DataRow("bgr24_lossless")]
        [DataRow("bgr24_q90_420")]
        [DataRow("gray8_q100")]
        [DataRow("bgra32_q90")]
        public void DrawnOneToOne_ThePixelsAreTheDecodedPixels(string name)
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open(name);
            using var canvas = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.FromArgb(255, 255, 255, 255));
                g.DrawImage(image, 0, 0, image.Width, image.Height);
            }

            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    Color expected = image.GetPixel(x, y), actual = canvas.GetPixel(x, y);
                    if (expected.A == 255)
                        Assert.AreEqual(expected.ToArgb(), actual.ToArgb(), name + " at " + x + "," + y);
                }
            }
        }

        [DataTestMethod]
        [DataRow("bgra32_lossless")]
        [DataRow("bgra32_q90")]
        [DataRow("bgra32_interleaved")]
        public void ThePixelsOfAnAlphaFile_AreBlendedOverTheBackground_AsStraightAlpha(string name)
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open(name);
            byte[] bgra = JpegXrFixtures.Read(name, ".bgra"); // what the Windows decoder returns: straight (not premultiplied) alpha
            using var canvas = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.FromArgb(255, 0, 0, 255));
                g.DrawImage(image, 0, 0, image.Width, image.Height);
            }

            int worst = 0;
            bool sawTransparency = false;
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    int o = (y * image.Width + x) * 4;
                    double a = bgra[o + 3] / 255.0;
                    sawTransparency |= bgra[o + 3] < 250;
                    Color c = canvas.GetPixel(x, y);
                    double r = bgra[o + 2] * a, g = bgra[o + 1] * a, b = bgra[o] * a + 255 * (1 - a);
                    worst = Math.Max(worst, (int)Math.Max(Math.Abs(c.R - r), Math.Max(Math.Abs(c.G - g), Math.Abs(c.B - b))));
                }
            }

            Assert.IsTrue(sawTransparency, "the file has partly transparent pixels, or the test shows nothing");
            Assert.IsTrue(worst <= 2, "worst difference " + worst);
        }

        [TestMethod]
        public void ThePictureMadeSmall_ShowsTheAverageOfWhatEachPixelStandsFor()
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open("bgr24_big");
            using Image small = image.GetThumbnailImage(64, 48, null, IntPtr.Zero);
            var canvas = (Bitmap)small;

            // a pixel of the small picture is the average of the 10 by 10 pixels it stands for
            foreach ((int x, int y) in new[] { (2, 2), (61, 2), (2, 45), (61, 45), (30, 24) })
            {
                double r = 0, g = 0, b = 0;
                for (int dy = 0; dy < 10; dy++)
                {
                    for (int dx = 0; dx < 10; dx++)
                    {
                        Color s = image.GetPixel(x * 10 + dx, y * 10 + dy);
                        r += s.R; g += s.G; b += s.B;
                    }
                }

                Color scaled = canvas.GetPixel(x, y);
                Assert.IsTrue(Math.Abs(scaled.R - r / 100) < 30 && Math.Abs(scaled.G - g / 100) < 30 && Math.Abs(scaled.B - b / 100) < 30,
                    "at " + x + "," + y + ": " + scaled + " against " + (int)(r / 100) + "," + (int)(g / 100) + "," + (int)(b / 100));
            }
        }

        [TestMethod]
        public void RotatedAndDrawn_NothingIsLeftOut()
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open("bgr24_q90_444");
            using var canvas = new Bitmap(120, 120, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.FromArgb(255, 255, 255, 255));
                g.TranslateTransform(60, 60);
                g.RotateTransform(30);
                g.DrawImage(image, -33, -22, 67, 45);
            }

            Color centre = canvas.GetPixel(60, 60);
            Assert.IsFalse(centre.R == 255 && centre.G == 255 && centre.B == 255, "the picture is at the centre");
            Assert.AreEqual(255, canvas.GetPixel(2, 2).R, "and not in the corner");
        }

        [DataTestMethod]
        [DataRow("png")]
        [DataRow("bmp")]
        [DataRow("tiff")]
        public void SavedInAnotherFormat_ItComesBackWithTheSamePixels(string format)
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open("bgr24_lossless");
            ImageFormat target = format == "png" ? ImageFormat.Png : format == "bmp" ? ImageFormat.Bmp : ImageFormat.Tiff;
            using var saved = new MemoryStream();
            image.Save(saved, target);

            using var back = new Bitmap(new MemoryStream(saved.ToArray()));

            Assert.AreEqual(target, back.RawFormat);
            Assert.AreEqual(image.Width, back.Width);
            for (int y = 0; y < image.Height; y += 3)
                for (int x = 0; x < image.Width; x += 3)
                    Assert.AreEqual(image.GetPixel(x, y).ToArgb(), back.GetPixel(x, y).ToArgb(), "at " + x + "," + y);
        }

        [TestMethod]
        public void ACloneAndAThumbnail_KeepWhatIsShown()
        {
            JpegXrFixtures.Require();
            using Bitmap image = Open("bgr24_q90_444");

            using var clone = (Bitmap)image.Clone();
            using Image thumbnail = image.GetThumbnailImage(34, 22, null, IntPtr.Zero);

            Assert.AreEqual(image.GetPixel(10, 10).ToArgb(), clone.GetPixel(10, 10).ToArgb());
            Assert.AreEqual(34, thumbnail.Width);
            Color thumb = ((Bitmap)thumbnail).GetPixel(5, 5), source = image.GetPixel(10, 10);
            Assert.IsTrue(Math.Abs(thumb.R - source.R) < 60 && Math.Abs(thumb.G - source.G) < 60 && Math.Abs(thumb.B - source.B) < 60, thumb + " against " + source);
        }

        [TestMethod]
        public void TheDecodedImage_NeedsNoMoreThanABudgetOfMemoryPerPixel()
        {
            JpegXrFixtures.Require();
            byte[] file = JpegXrFixtures.Read("bgr24_big", ".wdp");
            using (new Bitmap(new MemoryStream(file))) { } // the first decode loads the code and the tables

            long before = GC.GetAllocatedBytesForCurrentThread();
            using var image = new Bitmap(new MemoryStream(file));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            double perPixel = allocated / (double)(image.Width * image.Height);
            Console.WriteLine("JPEG XR decode: " + perPixel.ToString("0.0") + " bytes allocated per pixel");
            Assert.IsTrue(perPixel < BudgetBytesPerPixel, "allocated " + perPixel.ToString("0.0") + " bytes per pixel, the budget is " + BudgetBytesPerPixel);
        }

        /// <summary>What a three-channel 4:4:4 decode may allocate per pixel: the coefficients, the planes, and the bitmap (written into directly).</summary>
        private const double BudgetBytesPerPixel = 40;
    }
}
