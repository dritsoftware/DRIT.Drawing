using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests.Codecs.Jpeg
{
    /// <summary>A JPEG file states its resolution in the JFIF header and, in camera files, in the Exif block.</summary>
    [TestClass]
    public class JpegExifResolutionTests
    {
        private static byte[] Encoded()
        {
            using var b = new Bitmap(16, 16, PixelFormat.Format24bppRgb);
            b.SetResolution(72, 72);
            using var ms = new MemoryStream();
            b.Save(ms, ImageFormat.Jpeg);
            return ms.ToArray();
        }

        // An Exif block with the first directory holding XResolution, YResolution and (when unit >= 0) ResolutionUnit.
        private static byte[] Exif(bool little, int unit, uint xNum, uint xDen, uint yNum, uint yDen)
        {
            var tiff = new List<byte>();
            void U16(int v) { if (little) { tiff.Add((byte)v); tiff.Add((byte)(v >> 8)); } else { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); } }
            void U32(uint v) { if (little) for (int i = 0; i < 4; i++) tiff.Add((byte)(v >> (8 * i))); else for (int i = 3; i >= 0; i--) tiff.Add((byte)(v >> (8 * i))); }
            tiff.Add((byte)(little ? 'I' : 'M')); tiff.Add((byte)(little ? 'I' : 'M'));
            U16(42); U32(8);
            int entries = unit >= 0 ? 3 : 2;
            U16(entries);
            uint dataAt = (uint)(8 + 2 + 12 * entries + 4);
            U16(0x011A); U16(5); U32(1); U32(dataAt);
            U16(0x011B); U16(5); U32(1); U32(dataAt + 8);
            if (unit >= 0) { U16(0x0128); U16(3); U32(1); U16(unit); U16(0); }
            U32(0);
            U32(xNum); U32(xDen); U32(yNum); U32(yDen);
            var payload = new List<byte> { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
            payload.AddRange(tiff);
            var segment = new List<byte> { 0xFF, 0xE1, (byte)((payload.Count + 2) >> 8), (byte)(payload.Count + 2) };
            segment.AddRange(payload);
            return segment.ToArray();
        }

        // jfifUnit: -1 removes the JFIF segment, otherwise the unit byte is set.
        private static Bitmap Load(int jfifUnit, byte[] exifSegment)
        {
            byte[] jpeg = Encoded();
            int jfifLength = (jpeg[4] << 8) | jpeg[5];
            var result = new List<byte> { 0xFF, 0xD8 };
            if (jfifUnit >= 0)
            {
                for (int i = 2; i < 4 + jfifLength; i++) result.Add(jpeg[i]);
                result[2 + 11] = (byte)jfifUnit;   // marker (2) + length (2) + "JFIF\0" (5) + version (2) = 11
            }
            result.AddRange(exifSegment);
            for (int i = 4 + jfifLength; i < jpeg.Length; i++) result.Add(jpeg[i]);
            return new Bitmap(new MemoryStream(result.ToArray()));
        }

        [TestMethod]
        public void Resolution_JfifWithoutUnit_TakesTheExifResolution()
        {
            using var b = Load(0, Exif(true, 2, 240, 1, 240, 1));
            Assert.AreEqual(240f, b.HorizontalResolution);
            Assert.AreEqual(240f, b.VerticalResolution);
        }

        [TestMethod]
        public void Resolution_NoJfifHeader_TakesTheExifResolution()
        {
            using var b = Load(-1, Exif(true, 2, 300, 1, 150, 1));
            Assert.AreEqual(300f, b.HorizontalResolution);
            Assert.AreEqual(150f, b.VerticalResolution);
        }

        [TestMethod]
        public void Resolution_ExifAndJfifDisagree_ExifWinsAsInGdiPlus()
        {
            using var b = Load(1, Exif(true, 2, 300, 1, 300, 1));
            Assert.AreEqual(300f, b.HorizontalResolution);
            Assert.AreEqual(300f, b.VerticalResolution);
        }

        [TestMethod]
        public void Resolution_ExifWithOneAxis_TakesTheOtherAxisFromJfif()
        {
            using var b = Load(1, Exif(true, 2, 150, 1, 0, 1));
            Assert.AreEqual(150f, b.HorizontalResolution);
            Assert.AreEqual(72f, b.VerticalResolution);
        }

        [TestMethod]
        public void Resolution_ExifUnitNoneWithAJfifUnit_KeepsTheJfifDensity()
        {
            using var b = Load(1, Exif(true, 1, 300, 1, 300, 1));
            Assert.AreEqual(72f, b.HorizontalResolution);
        }

        [TestMethod]
        public void Resolution_BigEndianExifWithARationalValue_IsRead()
        {
            using var b = Load(-1, Exif(false, 2, 7200, 25, 7200, 25));
            Assert.AreEqual(288f, b.HorizontalResolution);
        }

        [TestMethod]
        public void Resolution_ExifPerCentimetre_IsConverted()
        {
            using var b = Load(-1, Exif(true, 3, 100, 1, 100, 1));
            Assert.AreEqual(254f, b.HorizontalResolution, 0.01f);
        }

        [TestMethod]
        public void Resolution_ExifWithoutAUnitTag_MeansInches()
        {
            using var b = Load(-1, Exif(true, -1, 200, 1, 200, 1));
            Assert.AreEqual(200f, b.HorizontalResolution);
        }

        [TestMethod]
        public void Resolution_ExifUnitNone_KeepsTheDefault()
        {
            using var b = Load(-1, Exif(true, 1, 200, 1, 200, 1));
            Assert.AreEqual(96f, b.HorizontalResolution);
        }

        [TestMethod]
        public void Resolution_ExifWithAZeroDenominator_KeepsTheDefault()
        {
            using var b = Load(-1, Exif(true, 2, 200, 0, 200, 0));
            Assert.AreEqual(96f, b.HorizontalResolution);
        }
    }
}
