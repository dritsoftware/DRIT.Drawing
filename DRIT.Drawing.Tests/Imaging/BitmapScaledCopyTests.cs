using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Imaging
{
    [TestClass]
    public class BitmapScaledCopyTests
    {
        private static Bitmap Source()
        {
            var b = new Bitmap(40, 30, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 30; y++)
                for (int x = 0; x < 40; x++)
                    b.SetPixel(x, y, Color.FromArgb(x < 20 ? 255 : 128, x * 6, y * 8, (x + y) * 3));
            b.SetResolution(300, 300);
            b.SetPropertyItem(new PropertyItem { Id = 0x010F, Type = 2, Len = 5, Value = new byte[] { (byte)'A', (byte)'c', (byte)'m', (byte)'e', 0 } });
            return b;
        }

        [TestMethod]
        public void ScaledCopy_HasTheRequestedSizeAndSystemDrawingDefaults()
        {
            using var source = Source();
            using var copy = new Bitmap(source, 20, 10);
            Assert.AreEqual(20, copy.Width);
            Assert.AreEqual(10, copy.Height);
            Assert.AreEqual(PixelFormat.Format32bppArgb, copy.PixelFormat);
            Assert.AreEqual(96f, copy.HorizontalResolution);
            Assert.AreEqual(0, copy.PropertyIdList.Length);
        }

        [TestMethod]
        public void ScaledCopy_EqualsDrawingTheImageIntoANewBitmap()
        {
            using var source = Source();
            using var copy = new Bitmap(source, 17, 23);
            using var drawn = new Bitmap(17, 23);
            using (var g = Graphics.FromImage(drawn))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(source, 0, 0, 17, 23);
            }

            for (int y = 0; y < 23; y++)
                for (int x = 0; x < 17; x++)
                    Assert.AreEqual(drawn.GetPixel(x, y).ToArgb(), copy.GetPixel(x, y).ToArgb(), $"{x},{y}");
        }

        [TestMethod]
        public void ScaledCopy_FromASize_IsTheSameAsFromAWidthAndHeight()
        {
            using var source = Source();
            using var a = new Bitmap(source, new Size(12, 9));
            using var b = new Bitmap(source, 12, 9);
            Assert.AreEqual(12, a.Width);
            Assert.AreEqual(9, a.Height);
            Assert.AreEqual(b.GetPixel(5, 5).ToArgb(), a.GetPixel(5, 5).ToArgb());
        }

        [TestMethod]
        public void ScaledCopy_WithBadArguments_Throws()
        {
            using var source = Source();
            Assert.ThrowsException<ArgumentNullException>(() => new Bitmap((Image)null!, 10, 10));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Bitmap(source, 0, 10));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Bitmap(source, 10, -1));
        }
    }
}
