using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Codecs
{
    [TestClass]
    public class ResolutionWritingTests
    {
        private static Bitmap RoundTrip(float x, float y, ImageFormat format)
        {
            using var b = new Bitmap(8, 8);
            b.SetResolution(x, y);
            using var ms = new MemoryStream();
            b.Save(ms, format);
            ms.Position = 0;
            return new Bitmap(ms);
        }

        [TestMethod]
        public void Tiff_AFractionalResolution_IsKeptToAThousandth()
        {
            using var b = RoundTrip(72.5f, 143.999f, ImageFormat.Tiff);
            Assert.AreEqual(72.5f, b.HorizontalResolution, 0.001f);
            Assert.AreEqual(144f, b.VerticalResolution, 0.002f);
        }

        [TestMethod]
        public void Tiff_AWholeResolution_IsExact()
        {
            using var b = RoundTrip(300f, 600f, ImageFormat.Tiff);
            Assert.AreEqual(300f, b.HorizontalResolution);
            Assert.AreEqual(600f, b.VerticalResolution);
        }

        [TestMethod]
        public void Jpeg_AHalfDotPerInch_IsRoundedUpAsInGdiPlus()
        {
            using var b = RoundTrip(72.5f, 144.4f, ImageFormat.Jpeg);
            Assert.AreEqual(73f, b.HorizontalResolution);
            Assert.AreEqual(144f, b.VerticalResolution);
        }
    }
}
