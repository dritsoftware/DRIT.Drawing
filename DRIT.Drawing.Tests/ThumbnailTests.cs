using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>Image.GetThumbnailImage: the whole image scaled to the size asked for.</summary>
    [TestClass]
    public class ThumbnailTests
    {
        private static Bitmap TwoHalves()
        {
            var bitmap = new Bitmap(200, 100, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Red);
                g.FillRectangle(new SolidBrush(Color.Blue), 100, 0, 100, 100);
            }
            return bitmap;
        }

        [TestMethod]
        public void TheThumbnail_HasTheSizeAskedFor_AndShowsTheWholeImage()
        {
            using Bitmap source = TwoHalves();

            using Image thumbnail = source.GetThumbnailImage(50, 20, null, IntPtr.Zero);

            Assert.AreEqual(50, thumbnail.Width);
            Assert.AreEqual(20, thumbnail.Height);
            var bitmap = (Bitmap)thumbnail;
            Color left = bitmap.GetPixel(5, 10), right = bitmap.GetPixel(45, 10);
            Assert.IsTrue(left.R > 240 && left.B < 15, "the left half is red: " + left);
            Assert.IsTrue(right.B > 240 && right.R < 15, "the right half is blue: " + right);
        }

        [TestMethod]
        public void TheThumbnail_IsA32BitPremultipliedBitmap_At96Dpi()
        {
            using Bitmap source = TwoHalves();
            source.SetResolution(300, 300);

            using Image thumbnail = source.GetThumbnailImage(10, 10, null, IntPtr.Zero);

            Assert.AreEqual(PixelFormat.Format32bppPArgb, thumbnail.PixelFormat);
            Assert.AreEqual(ImageFormat.MemoryBmp, thumbnail.RawFormat);
            Assert.AreEqual(96f, thumbnail.HorizontalResolution);
        }

        [TestMethod]
        public void NoSize_MeansTheDefaultOf120By120()
        {
            using Bitmap source = TwoHalves();

            using Image thumbnail = source.GetThumbnailImage(0, 0, null, IntPtr.Zero);

            Assert.AreEqual(120, thumbnail.Width);
            Assert.AreEqual(120, thumbnail.Height);
        }

        [DataTestMethod]
        [DataRow(0, 50)]
        [DataRow(50, 0)]
        [DataRow(-1, 5)]
        [DataRow(5, -1)]
        public void ASizeThatIsNotPositive_IsRefused(int width, int height)
        {
            using Bitmap source = TwoHalves();

            Assert.ThrowsException<ArgumentOutOfRangeException>(() => source.GetThumbnailImage(width, height, null, IntPtr.Zero));
        }

        [TestMethod]
        public void AMuchSmallerThumbnail_IsTheAverageOfTheAreaItStandsFor()
        {
            // a checkerboard of single pixels: every thumbnail pixel must be the mean grey, not one of the two colours
            using var source = new Bitmap(100, 100, PixelFormat.Format24bppRgb);
            for (int y = 0; y < 100; y++)
                for (int x = 0; x < 100; x++)
                    source.SetPixel(x, y, (x + y) % 2 == 0 ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255));

            using Image thumbnail = source.GetThumbnailImage(10, 10, null, IntPtr.Zero);

            for (int y = 0; y < 10; y++)
            {
                for (int x = 0; x < 10; x++)
                {
                    Color c = ((Bitmap)thumbnail).GetPixel(x, y);
                    Assert.IsTrue(Math.Abs(c.R - 128) <= 2 && Math.Abs(c.G - 128) <= 2 && Math.Abs(c.B - 128) <= 2, x + "," + y + ": " + c);
                }
            }
        }

        [TestMethod]
        public void TheAverage_WeighsColoursByTheirAlpha()
        {
            // half of the area is opaque red, the other half fully transparent (with a colour that must not leak in)
            using var source = new Bitmap(20, 10, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 20; x++)
                    source.SetPixel(x, y, x < 10 ? Color.FromArgb(255, 255, 0, 0) : Color.FromArgb(0, 0, 255, 0));

            using Image thumbnail = source.GetThumbnailImage(1, 1, null, IntPtr.Zero);

            Color c = ((Bitmap)thumbnail).GetPixel(0, 0);
            Assert.IsTrue(Math.Abs(c.A - 128) <= 2, "half transparent: " + c);
            Assert.IsTrue(c.R >= 250 && c.G <= 3 && c.B <= 3, "and still red: " + c);
        }

        [TestMethod]
        public void AThumbnailLargerThanTheImage_IsMadeToo()
        {
            using Bitmap source = TwoHalves();

            using Image thumbnail = source.GetThumbnailImage(400, 300, null, IntPtr.Zero);

            Assert.AreEqual(400, thumbnail.Width);
            Assert.AreEqual(300, thumbnail.Height);
        }
    }
}
