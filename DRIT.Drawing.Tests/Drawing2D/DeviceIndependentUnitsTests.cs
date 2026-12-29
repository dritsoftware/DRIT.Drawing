using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Units;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Drawing2D
{
    [TestClass]
    public class DeviceIndependentUnitsTests
    {
        [TestMethod]
        public void Conversions_UseTheResolutionOver96()
        {
            Assert.AreEqual(8f, DeviceIndependentUnits.ToUnits(16f, 192f), 1e-4f);
            Assert.AreEqual(16f, DeviceIndependentUnits.ToPixels(8f, 192f), 1e-4f);
            Assert.AreEqual(10f, DeviceIndependentUnits.ToUnits(10f, 96f), 1e-4f);
            Assert.ThrowsException<ArgumentException>(() => DeviceIndependentUnits.ToUnits(1f, 0f));
            Assert.ThrowsException<ArgumentException>(() => DeviceIndependentUnits.ToPixels(1f, float.NaN));
        }

        [TestMethod]
        public void ImageSizeInUnits_FollowsItsResolution()
        {
            using var bitmap = new Bitmap(16, 8);
            bitmap.SetResolution(192f, 96f);

            Assert.AreEqual(8f, bitmap.GetWidthInUnits(), 1e-4f);
            Assert.AreEqual(8f, bitmap.GetHeightInUnits(), 1e-4f);
            Assert.AreEqual(new SizeF(8f, 8f), bitmap.GetSizeInUnits());
        }

        [TestMethod]
        public void CreateBitmap_HasThePixelSizeOfTheResolution()
        {
            using var bitmap = DeviceIndependentUnits.CreateBitmap(8f, 4.2f, 192f);

            Assert.AreEqual(16, bitmap.Width);
            Assert.AreEqual(8, bitmap.Height);
            Assert.AreEqual(192f, bitmap.HorizontalResolution);
            Assert.AreEqual(192f, bitmap.VerticalResolution);
            Assert.AreEqual(8f, bitmap.GetWidthInUnits(), 1e-4f);
            Assert.ThrowsException<ArgumentException>(() => DeviceIndependentUnits.CreateBitmap(0f, 1f, 96f));
            Assert.ThrowsException<ArgumentException>(() => DeviceIndependentUnits.CreateBitmap(1f, 1f, -1f));
        }

        [TestMethod]
        public void UseDeviceIndependentUnits_DrawsAtTheSameSizeOnEveryResolution()
        {
            foreach (float dpi in new[] { 96f, 192f })
            {
                using var bitmap = DeviceIndependentUnits.CreateBitmap(8f, 8f, dpi);
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.UseDeviceIndependentUnits();
                    using var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Red);
                    g.FillRectangle(brush, 1f, 1f, 3f, 3f);
                }

                int scale = (int)(dpi / 96f);
                Assert.AreEqual(255, bitmap.GetPixel(1 * scale, 1 * scale).A, $"{dpi} dpi, first painted pixel");
                Assert.AreEqual(255, bitmap.GetPixel(4 * scale - 1, 4 * scale - 1).A, $"{dpi} dpi, last painted pixel");
                Assert.AreEqual(0, bitmap.GetPixel(4 * scale, 4 * scale).A, $"{dpi} dpi, outside");
                Assert.AreEqual(0, bitmap.GetPixel(1 * scale - 1, 1 * scale - 1).A, $"{dpi} dpi, before");
            }
        }

        [TestMethod]
        public void UseDeviceIndependentUnits_WithAResolution_IgnoresTheOneOfTheTarget()
        {
            using var bitmap = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.UseDeviceIndependentUnits(192f);
                using var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.Red);
                g.FillRectangle(brush, 1f, 1f, 3f, 3f);
            }

            Assert.AreEqual(255, bitmap.GetPixel(2, 2).A);
            Assert.AreEqual(255, bitmap.GetPixel(7, 7).A);
            Assert.AreEqual(0, bitmap.GetPixel(8, 8).A);
        }
    }
}
