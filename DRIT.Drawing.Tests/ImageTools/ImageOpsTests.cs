using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.ImageTools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.ImageTools
{
    [TestClass]
    public class ImageOpsTests
    {
        // A 3 by 2 bitmap whose pixels are all different: pixel (x, y) has red = 10 + x, green = 20 + y.
        private static Bitmap Sample()
        {
            var b = new Bitmap(3, 2, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 2; y++) for (int x = 0; x < 3; x++) b.SetPixel(x, y, Color.FromArgb(255, 10 + x, 20 + y, 30));
            return b;
        }

        [TestMethod]
        public void Crop_CopiesTheAreaAndLeavesTheSource()
        {
            using var src = Sample();
            using var crop = ImageOps.Crop(src, new Rectangle(1, 0, 2, 2));
            Assert.AreEqual(2, crop.Width);
            Assert.AreEqual(2, crop.Height);
            Assert.AreEqual(Color.FromArgb(255, 11, 21, 30), crop.GetPixel(0, 1));
            Assert.AreEqual(3, src.Width);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => ImageOps.Crop(src, new Rectangle(2, 0, 2, 1)));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => ImageOps.Crop(src, new Rectangle(0, 0, 0, 1)));
        }

        [TestMethod]
        public void Rotations_ReturnNewBitmapsClockwise()
        {
            using var src = Sample();
            using var r90 = ImageOps.Rotate90(src);
            Assert.AreEqual(2, r90.Width);
            Assert.AreEqual(3, r90.Height);
            // Clockwise: the top-left pixel moves to the top-right.
            Assert.AreEqual(src.GetPixel(0, 0), r90.GetPixel(1, 0));
            Assert.AreEqual(src.GetPixel(2, 0), r90.GetPixel(1, 2));

            using var r180 = ImageOps.Rotate180(src);
            Assert.AreEqual(src.GetPixel(0, 0), r180.GetPixel(2, 1));

            using var r270 = ImageOps.Rotate270(src);
            Assert.AreEqual(src.GetPixel(0, 0), r270.GetPixel(0, 2));
            Assert.AreEqual(3, src.Width, "the source is not changed");
        }

        [TestMethod]
        public void Flip_MirrorsOnTheRequestedAxes()
        {
            using var src = Sample();
            using var h = ImageOps.Flip(src, true, false);
            Assert.AreEqual(src.GetPixel(0, 0), h.GetPixel(2, 0));
            using var v = ImageOps.Flip(src, false, true);
            Assert.AreEqual(src.GetPixel(0, 0), v.GetPixel(0, 1));
            using var both = ImageOps.Flip(src, true, true);
            Assert.AreEqual(src.GetPixel(0, 0), both.GetPixel(2, 1));
            using var none = ImageOps.Flip(src, false, false);
            Assert.AreEqual(src.GetPixel(1, 1), none.GetPixel(1, 1));
        }

        [TestMethod]
        public void ConvertFormat_KeepsTheColors()
        {
            using var src = Sample();
            using var rgb = ImageOps.ConvertFormat(src, PixelFormat.Format24bppRgb);
            Assert.AreEqual(PixelFormat.Format24bppRgb, rgb.PixelFormat);
            Assert.AreEqual(src.GetPixel(2, 1), rgb.GetPixel(2, 1));
            using var pargb = ImageOps.ConvertFormat(src, PixelFormat.Format32bppPArgb);
            Assert.AreEqual(PixelFormat.Format32bppPArgb, pargb.PixelFormat);
            Assert.IsTrue(BitmapComparer.Compare(src, pargb).IsMatch);
        }

        [TestMethod]
        public void Resize_SolidColorStaysSolid()
        {
            using var src = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) src.SetPixel(x, y, Color.FromArgb(255, 200, 100, 50));
            foreach (var mode in new[] { InterpolationMode.NearestNeighbor, InterpolationMode.Bilinear, InterpolationMode.HighQualityBicubic })
            {
                using var big = ImageOps.Resize(src, 9, 7, mode);
                Assert.AreEqual(9, big.Width);
                Assert.AreEqual(7, big.Height);
                using var expected = new Bitmap(9, 7, PixelFormat.Format32bppArgb);
                for (int y = 0; y < 7; y++) for (int x = 0; x < 9; x++) expected.SetPixel(x, y, Color.FromArgb(255, 200, 100, 50));
                var cmp = BitmapComparer.Compare(expected, big, 2);
                Assert.IsTrue(cmp.IsMatch, mode + ": " + cmp);
            }
        }

        [TestMethod]
        public void ResizeToWidthAndHeight_KeepTheAspectRatio()
        {
            using var src = new Bitmap(8, 4);
            using var w = ImageOps.ResizeToWidth(src, 2);
            Assert.AreEqual(2, w.Width);
            Assert.AreEqual(1, w.Height);
            using var h = ImageOps.ResizeToHeight(src, 8);
            Assert.AreEqual(16, h.Width);
            Assert.AreEqual(8, h.Height);
            using var tiny = ImageOps.ResizeToWidth(src, 1);
            Assert.AreEqual(1, tiny.Width);
            Assert.AreEqual(1, tiny.Height, "rounded 0.5 up and never below 1");
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => ImageOps.Resize(src, 0, 1));
            Assert.ThrowsException<ArgumentNullException>(() => ImageOps.Resize(null!, 1, 1));
        }

        [TestMethod]
        public void Resize_KeepsTheResolution()
        {
            using var src = new Bitmap(4, 4);
            src.SetResolution(192f, 192f);
            using var r = ImageOps.Resize(src, 2, 2);
            Assert.AreEqual(192f, r.HorizontalResolution, 1e-3f);
        }
    }
}
