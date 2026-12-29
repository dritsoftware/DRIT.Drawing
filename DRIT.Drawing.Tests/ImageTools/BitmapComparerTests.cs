using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.ImageTools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.ImageTools
{
    [TestClass]
    public class BitmapComparerTests
    {
        private static Bitmap Filled(int w, int h, Color c)
        {
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) b.SetPixel(x, y, c);
            return b;
        }

        [TestMethod]
        public void IdenticalBitmaps_Match()
        {
            using var a = Filled(4, 3, Color.FromArgb(255, 10, 20, 30));
            using var b = Filled(4, 3, Color.FromArgb(255, 10, 20, 30));
            var r = BitmapComparer.Compare(a, b);
            Assert.IsTrue(r.IsMatch);
            Assert.AreEqual(0, r.DifferingPixels);
            Assert.AreEqual(12, r.TotalPixels);
            Assert.AreEqual(0, r.MaxDelta);
            Assert.IsNull(r.DiffImage);
        }

        [TestMethod]
        public void Tolerance_DecidesWhichPixelsDiffer()
        {
            using var a = Filled(2, 2, Color.FromArgb(255, 100, 100, 100));
            using var b = Filled(2, 2, Color.FromArgb(255, 100, 100, 100));
            b.SetPixel(1, 0, Color.FromArgb(255, 103, 100, 100)); // delta 3
            b.SetPixel(0, 1, Color.FromArgb(255, 100, 100, 110)); // delta 10

            var exact = BitmapComparer.Compare(a, b, 0);
            Assert.AreEqual(2, exact.DifferingPixels);
            Assert.AreEqual(10, exact.MaxDelta);
            Assert.AreEqual(new Point(0, 1), exact.MaxDeltaLocation);

            var loose = BitmapComparer.Compare(a, b, 3);
            Assert.AreEqual(1, loose.DifferingPixels);
            Assert.AreEqual(10, loose.MaxDelta);

            var looser = BitmapComparer.Compare(a, b, 10);
            Assert.IsTrue(looser.IsMatch);
            Assert.AreEqual(10, looser.MaxDelta, "the delta is reported even when it is within the tolerance");
        }

        [TestMethod]
        public void AlphaCountsAsAChannel()
        {
            using var a = Filled(1, 1, Color.FromArgb(255, 5, 5, 5));
            using var b = Filled(1, 1, Color.FromArgb(200, 5, 5, 5));
            Assert.AreEqual(55, BitmapComparer.Compare(a, b).MaxDelta);
        }

        [TestMethod]
        public void PixelFormatsAreComparedAsArgb()
        {
            using var a = Filled(2, 1, Color.FromArgb(255, 1, 2, 3));
            using var b = new Bitmap(2, 1, PixelFormat.Format24bppRgb);
            b.SetPixel(0, 0, Color.FromArgb(255, 1, 2, 3));
            b.SetPixel(1, 0, Color.FromArgb(255, 1, 2, 3));
            Assert.IsTrue(BitmapComparer.Compare(a, b).IsMatch);
        }

        [TestMethod]
        public void DifferentSizes_CompareTheUnion()
        {
            using var a = Filled(2, 2, Color.FromArgb(255, 9, 9, 9));
            using var b = Filled(3, 2, Color.FromArgb(255, 9, 9, 9));
            var r = BitmapComparer.Compare(a, b);
            Assert.IsFalse(r.SizesMatch);
            Assert.IsFalse(r.IsMatch);
            Assert.AreEqual(3, r.Width);
            Assert.AreEqual(6, r.TotalPixels);
            Assert.AreEqual(2, r.DifferingPixels, "the extra column");
            Assert.AreEqual(255, r.MaxDelta);
        }

        [TestMethod]
        public void DiffImage_MarksDifferingPixelsRed()
        {
            using var a = Filled(2, 1, Color.FromArgb(255, 0, 0, 0));
            using var b = Filled(2, 1, Color.FromArgb(255, 0, 0, 0));
            b.SetPixel(1, 0, Color.FromArgb(255, 0, 40, 0));
            var r = BitmapComparer.Compare(a, b, 5, createDiffImage: true);
            using var diff = r.DiffImage!;
            Assert.AreEqual(2, diff.Width);
            Assert.AreEqual(0, diff.GetPixel(0, 0).A);
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0), diff.GetPixel(1, 0));
        }

        [TestMethod]
        public void BadArguments_Throw()
        {
            using var a = new Bitmap(1, 1);
            Assert.ThrowsException<ArgumentNullException>(() => BitmapComparer.Compare(null!, a));
            Assert.ThrowsException<ArgumentNullException>(() => BitmapComparer.Compare(a, null!));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => BitmapComparer.Compare(a, a, 256));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => BitmapComparer.Compare(a, a, -1));
        }
    }
}
