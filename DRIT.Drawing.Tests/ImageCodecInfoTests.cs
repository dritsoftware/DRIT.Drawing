using System;
using System.IO;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Expected values were recorded from System.Drawing.Common 8.0 on Windows
    /// (<c>ImageCodecInfo.GetImageEncoders/GetImageDecoders</c> and the <c>ImageFormat</c> constants).
    /// </summary>
    [TestClass]
    public class ImageCodecInfoTests
    {
        // codec name | description | extensions | mime | clsid | format id | flags | signature patterns | masks
        private static readonly string[] Encoders =
        {
            "Built-in BMP Codec|BMP|*.BMP;*.DIB;*.RLE|image/bmp|557cf400-1a04-11d3-9a73-0000f81ef32e|b96b3cab-0728-11d3-9d7b-0000f81ef32e|Encoder, Decoder, SupportBitmap, Builtin|42-4D|FF-FF",
            "Built-in JPEG Codec|JPEG|*.JPG;*.JPEG;*.JPE;*.JFIF|image/jpeg|557cf401-1a04-11d3-9a73-0000f81ef32e|b96b3cae-0728-11d3-9d7b-0000f81ef32e|Encoder, Decoder, SupportBitmap, Builtin|FF-D8|FF-FF",
            "Built-in GIF Codec|GIF|*.GIF|image/gif|557cf402-1a04-11d3-9a73-0000f81ef32e|b96b3cb0-0728-11d3-9d7b-0000f81ef32e|Encoder, Decoder, SupportBitmap, Builtin|47-49-46-38-39-61;47-49-46-38-37-61|FF-FF-FF-FF-FF-FF;FF-FF-FF-FF-FF-FF",
            "Built-in TIFF Codec|TIFF|*.TIF;*.TIFF|image/tiff|557cf405-1a04-11d3-9a73-0000f81ef32e|b96b3cb1-0728-11d3-9d7b-0000f81ef32e|Encoder, Decoder, SupportBitmap, Builtin|49-49;4D-4D|FF-FF;FF-FF",
            "Built-in PNG Codec|PNG|*.PNG|image/png|557cf406-1a04-11d3-9a73-0000f81ef32e|b96b3caf-0728-11d3-9d7b-0000f81ef32e|Encoder, Decoder, SupportBitmap, Builtin|89-50-4E-47-0D-0A-1A-0A|FF-FF-FF-FF-FF-FF-FF-FF",
        };

        private static readonly string[] Decoders =
        {
            Encoders[0], Encoders[1], Encoders[2],
            "Built-in EMF Codec|EMF|*.EMF|image/x-emf|557cf403-1a04-11d3-9a73-0000f81ef32e|b96b3cac-0728-11d3-9d7b-0000f81ef32e|Decoder, SupportBitmap, Builtin|" + string.Join("-", Enumerable.Repeat("00", 40)) + "-20-45-4D-46|" + string.Join("-", Enumerable.Repeat("00", 40)) + "-FF-FF-FF-FF",
            "Built-in WMF Codec|WMF|*.WMF|image/x-wmf|557cf404-1a04-11d3-9a73-0000f81ef32e|b96b3cad-0728-11d3-9d7b-0000f81ef32e|Decoder, SupportBitmap, Builtin|D7-CD-C6-9A|FF-FF-FF-FF",
            Encoders[3], Encoders[4],
            "Built-in ICO Codec|ICO|*.ICO|image/x-icon|557cf407-1a04-11d3-9a73-0000f81ef32e|b96b3cb5-0728-11d3-9d7b-0000f81ef32e|Decoder, SupportBitmap, Builtin|00-00-01-00|FF-FF-FF-FF",
        };

        private static string Describe(ImageCodecInfo c)
            => string.Join("|", c.CodecName, c.FormatDescription, c.FilenameExtension, c.MimeType, c.Clsid, c.FormatID, c.Flags,
                string.Join(";", c.SignaturePatterns!.Select(p => BitConverter.ToString(p))),
                string.Join(";", c.SignatureMasks!.Select(p => BitConverter.ToString(p))));

        [TestMethod]
        public void GetImageEncoders_ListsTheFiveEncodersOfSystemDrawing()
        {
            CollectionAssert.AreEqual(Encoders, ImageCodecInfo.GetImageEncoders().Select(Describe).ToArray());
        }

        [TestMethod]
        public void GetImageDecoders_ListsTheEightDecodersOfSystemDrawingFirst()
        {
            CollectionAssert.AreEqual(Decoders, ImageCodecInfo.GetImageDecoders().Take(8).Select(Describe).ToArray());
        }

        [TestMethod]
        public void GetImageDecoders_ListsJpegXrAfterThem_AsADecoderOnly()
        {
            ImageCodecInfo[] decoders = ImageCodecInfo.GetImageDecoders();
            Assert.AreEqual(9, decoders.Length);
            ImageCodecInfo xr = decoders[8];
            Assert.AreEqual(ImageFormat.JpegXr.Guid, xr.FormatID);
            Assert.AreEqual("image/vnd.ms-photo", xr.MimeType);
            Assert.AreEqual("*.JXR;*.WDP;*.HDP", xr.FilenameExtension);
            Assert.AreEqual(ImageCodecFlags.Decoder | ImageCodecFlags.SupportBitmap | ImageCodecFlags.Builtin, xr.Flags);
            Assert.IsFalse(ImageCodecInfo.GetImageEncoders().Any(e => e.FormatID == ImageFormat.JpegXr.Guid));
            Assert.AreEqual(decoders.Length, decoders.Select(d => d.Clsid).Distinct().Count());
        }

        [TestMethod]
        public void JpegXrSignature_MatchesTheFilesTheDecoderAccepts()
        {
            ImageCodecInfo xr = ImageCodecInfo.GetImageDecoders().Single(d => d.FormatID == ImageFormat.JpegXr.Guid);
            Assert.IsTrue(xr.SignaturePatterns!.Length == 2);
            foreach (byte version in new byte[] { 0, 1 })
            {
                var header = new byte[] { 0x49, 0x49, 0xBC, version, 8, 0, 0, 0 };
                Assert.IsTrue(Enumerable.Range(0, xr.SignaturePatterns.Length).Any(i =>
                    Enumerable.Range(0, 4).All(b => (header[b] & xr.SignatureMasks![i][b]) == xr.SignaturePatterns[i][b])), $"version {version}");
            }
            var tiff = new byte[] { 0x49, 0x49, 0x2A, 0x00 };
            Assert.IsFalse(Enumerable.Range(0, xr.SignaturePatterns.Length).Any(i =>
                Enumerable.Range(0, 4).All(b => (tiff[b] & xr.SignatureMasks![i][b]) == xr.SignaturePatterns[i][b])), "a TIFF is not a JPEG XR file");
        }

        [TestMethod]
        public void ImageCodecInfo_VersionAndDllName_AsInSystemDrawing()
        {
            foreach (var c in ImageCodecInfo.GetImageDecoders())
            {
                Assert.AreEqual(1, c.Version);
                Assert.IsNull(c.DllName);
            }
        }

        [TestMethod]
        public void GetImageEncoders_ReturnsNewObjectsEachTime()
        {
            var a = ImageCodecInfo.GetImageEncoders();
            a[0].MimeType = "changed";
            Assert.AreEqual("image/bmp", ImageCodecInfo.GetImageEncoders()[0].MimeType);
        }

        // name, guid, ToString
        [DataTestMethod]
        [DataRow("Bmp", "b96b3cab-0728-11d3-9d7b-0000f81ef32e", "Bmp")]
        [DataRow("Emf", "b96b3cac-0728-11d3-9d7b-0000f81ef32e", "Emf")]
        [DataRow("Exif", "b96b3cb2-0728-11d3-9d7b-0000f81ef32e", "Exif")]
        [DataRow("Gif", "b96b3cb0-0728-11d3-9d7b-0000f81ef32e", "Gif")]
        [DataRow("Heif", "b96b3cb6-0728-11d3-9d7b-0000f81ef32e", "Heif")]
        [DataRow("Icon", "b96b3cb5-0728-11d3-9d7b-0000f81ef32e", "Icon")]
        [DataRow("Jpeg", "b96b3cae-0728-11d3-9d7b-0000f81ef32e", "Jpeg")]
        [DataRow("MemoryBmp", "b96b3caa-0728-11d3-9d7b-0000f81ef32e", "MemoryBMP")]
        [DataRow("Png", "b96b3caf-0728-11d3-9d7b-0000f81ef32e", "Png")]
        [DataRow("Tiff", "b96b3cb1-0728-11d3-9d7b-0000f81ef32e", "Tiff")]
        [DataRow("Webp", "b96b3cb7-0728-11d3-9d7b-0000f81ef32e", "Webp")]
        [DataRow("Wmf", "b96b3cad-0728-11d3-9d7b-0000f81ef32e", "Wmf")]
        public void ImageFormat_Constants_HaveSystemDrawingGuidAndText(string property, string guid, string text)
        {
            var format = (ImageFormat)typeof(ImageFormat).GetProperty(property)!.GetValue(null)!;
            Assert.AreEqual(new Guid(guid), format.Guid);
            Assert.AreEqual(text, format.ToString());
        }

        [TestMethod]
        public void ImageFormat_FromGuid_EqualsTheKnownFormat_AndPrintsUnknownOnesAsGuid()
        {
            var png = new ImageFormat(ImageFormat.Png.Guid);
            Assert.AreEqual(ImageFormat.Png, png);
            Assert.AreEqual("Png", png.ToString());

            var other = new ImageFormat(new Guid("11111111-2222-3333-4444-555555555555"));
            Assert.AreEqual("[ImageFormat: 11111111-2222-3333-4444-555555555555]", other.ToString());
            Assert.AreEqual(other.Guid.GetHashCode(), other.GetHashCode());
            Assert.IsFalse(ImageFormat.Png.Equals(null));
            Assert.IsFalse(ImageFormat.Png.Equals("Png"));
        }

        private static Bitmap Sample()
        {
            var bmp = new Bitmap(8, 8, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
                g.Clear(Color.CornflowerBlue);
            return bmp;
        }

        [TestMethod]
        public void Save_WithTheJpegEncoderFromGetImageEncoders_WritesJpeg()
        {
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
            var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(Encoder.Quality, 60L);

            using var bmp = Sample();
            using var ms = new MemoryStream();
            bmp.Save(ms, jpeg, parameters);

            var bytes = ms.ToArray();
            Assert.IsTrue(bytes.Length > 4);
            Assert.AreEqual(0xFF, bytes[0]);
            Assert.AreEqual(0xD8, bytes[1]);
        }

        [TestMethod]
        public void Save_ToFile_WithEveryEncoder_RoundTrips()
        {
            string dir = Path.Combine(Path.GetTempPath(), "drit-codec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var bmp = Sample();
                foreach (var enc in ImageCodecInfo.GetImageEncoders())
                {
                    string path = Path.Combine(dir, enc.FormatDescription + ".bin");
                    bmp.Save(path, enc, null);
                    using var back = new Bitmap(path);
                    Assert.AreEqual(8, back.Width, enc.FormatDescription);
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [TestMethod]
        public void Save_WithNullEncoder_Throws()
        {
            using var bmp = Sample();
            using var ms = new MemoryStream();
            Assert.ThrowsException<ArgumentNullException>(() => bmp.Save(ms, (ImageCodecInfo)null!, null));
        }

        [TestMethod]
        public void Save_InAFormatWithoutEncoder_ThrowsNotSupported()
        {
            using var bmp = Sample();
            foreach (var format in new[] { ImageFormat.Exif, ImageFormat.Heif, ImageFormat.Webp })
            {
                using var ms = new MemoryStream();
                Assert.ThrowsException<NotSupportedException>(() => bmp.Save(ms, format), format.ToString());
            }
        }
    }
}
