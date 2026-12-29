using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs
{
    [TestClass]
    public class BmpTests
    {
        // ─────────────────────────────────────────────────────────────────────
        // BMP via CodecRegistry
        // ─────────────────────────────────────────────────────────────────────

        [TestMethod]
        public void Bmp_RoundTrip_ViaCodecRegistry()
        {
            using var src = CodecsTestHelpers.MakeRgb(4, 4, Color.FromArgb(255, 80, 160, 240));
            using var dst = CodecsTestHelpers.RoundTrip(src, ImageFormat.Bmp);

            Assert.AreEqual(4, dst.Width);
            Assert.AreEqual(4, dst.Height);
            var px = dst.GetPixel(2, 2);
            Assert.AreEqual(80, px.R);
            Assert.AreEqual(160, px.G);
            Assert.AreEqual(240, px.B);
        }

        [TestMethod]
        public void Bmp_FromStream_SetsRawFormatToBmp()
        {
            using var src = CodecsTestHelpers.MakeRgb(2, 2, Color.Green);
            using var ms = new MemoryStream();
            src.Save(ms, ImageFormat.Bmp);
            ms.Position = 0;
            using var dst = new Bitmap(ms);
            Assert.IsTrue(dst.RawFormat.Equals(ImageFormat.Bmp));
        }



        // ─────────────────────────────────────────────────────────────────────
        // Bitmap.Save extension
        // ─────────────────────────────────────────────────────────────────────

        // ─────────────────────────────────────────────────────────────────────
        // 32-bit alpha: the V4 header, and bitfield masks on read
        // ─────────────────────────────────────────────────────────────────────

        private static int ReadInt(byte[] file, int offset) => BitConverter.ToInt32(file, offset);

        [TestMethod]
        public void Bmp_PictureThatIsTransparentEverywhere_ReloadsTransparent()
        {
            // The fourth byte of a plain 32-bit BMP is padding to most readers, so the writer says where the alpha is.
            using var src = CodecsTestHelpers.MakeArgb(3, 2, Color.FromArgb(0, 10, 20, 30));
            using var dst = CodecsTestHelpers.RoundTrip(src, ImageFormat.Bmp);
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
            {
                var px = dst.GetPixel(x, y);
                Assert.AreEqual(0, px.A, $"({x},{y})");
                Assert.AreEqual(Color.FromArgb(0, 10, 20, 30).ToArgb() & 0x00FFFFFF, px.ToArgb() & 0x00FFFFFF);
            }
        }

        [TestMethod]
        public void Bmp_WithTranslucentPixels_IsWrittenWithAV4HeaderAndAnAlphaMask()
        {
            using var src = new Bitmap(3, 1, PixelFormat.Format32bppArgb);
            src.SetPixel(0, 0, Color.FromArgb(255, 200, 100, 50));
            src.SetPixel(1, 0, Color.FromArgb(128, 200, 100, 50));
            src.SetPixel(2, 0, Color.FromArgb(0, 200, 100, 50));
            using var ms = new MemoryStream();
            src.Save(ms, ImageFormat.Bmp);
            byte[] file = ms.ToArray();

            Assert.AreEqual(108, ReadInt(file, 14), "BITMAPV4HEADER");
            Assert.AreEqual(122, ReadInt(file, 10), "pixel data after the 14 + 108 bytes of headers");
            Assert.AreEqual(3, ReadInt(file, 30), "BI_BITFIELDS");
            Assert.AreEqual(0x00FF0000, ReadInt(file, 54), "red mask");
            Assert.AreEqual(0x0000FF00, ReadInt(file, 58), "green mask");
            Assert.AreEqual(0x000000FF, ReadInt(file, 62), "blue mask");
            Assert.AreEqual(0xFF000000u, (uint)ReadInt(file, 66), "alpha mask");
            Assert.AreEqual(122 + 12, file.Length);

            ms.Position = 0;
            using var dst = new Bitmap(ms);
            Assert.AreEqual(Color.FromArgb(255, 200, 100, 50).ToArgb(), dst.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(128, 200, 100, 50).ToArgb(), dst.GetPixel(1, 0).ToArgb());
            Assert.AreEqual(0, dst.GetPixel(2, 0).A);
        }

        [TestMethod]
        public void Bmp_ThatIsOpaqueEverywhere_KeepsTheFortyByteHeader()
        {
            using var src = CodecsTestHelpers.MakeArgb(2, 2, Color.FromArgb(255, 1, 2, 3));
            using var ms = new MemoryStream();
            src.Save(ms, ImageFormat.Bmp);
            byte[] file = ms.ToArray();
            Assert.AreEqual(40, ReadInt(file, 14));
            Assert.AreEqual(54, ReadInt(file, 10));
            Assert.AreEqual(0, ReadInt(file, 30), "BI_RGB");
        }

        /// <summary>A 32-bit BMP of one row of pixel words, with the masks after a 40-byte header or inside a 108-byte one.</summary>
        private static byte[] BitfieldBmp(int headerSize, uint compression, uint[] masks, params uint[] words)
        {
            int maskBytes = headerSize == 40 ? masks.Length * 4 : 0;
            int pixelOffset = 14 + headerSize + maskBytes;
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)'B'); w.Write((byte)'M');
            w.Write(pixelOffset + words.Length * 4);
            w.Write(0); w.Write(pixelOffset);
            w.Write(headerSize); w.Write(words.Length); w.Write(1);
            w.Write((ushort)1); w.Write((ushort)32); w.Write(compression);
            w.Write(words.Length * 4); w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);
            if (headerSize == 40)
                foreach (uint mask in masks) w.Write(mask);
            else
            {
                foreach (uint mask in masks) w.Write(mask);
                w.Write(new byte[headerSize - 40 - masks.Length * 4]);
            }
            foreach (uint word in words) w.Write(word);
            return ms.ToArray();
        }

        [TestMethod]
        public void Bmp_ReadsMasksAfterTheHeaderAndInsideAV4Header()
        {
            // channels in the order R, G, B, A from the top byte down: not the order of the standard layout
            uint[] masks = { 0xFF000000, 0x00FF0000, 0x0000FF00, 0x000000FF };
            uint word = (10u << 24) | (20u << 16) | (30u << 8) | 40u;
            foreach (byte[] file in new[] { BitfieldBmp(40, 6, masks, word), BitfieldBmp(108, 3, masks, word) })
            {
                using var bmp = new Bitmap(new MemoryStream(file));
                Assert.AreEqual(Color.FromArgb(40, 10, 20, 30).ToArgb(), bmp.GetPixel(0, 0).ToArgb());
            }
        }

        [TestMethod]
        public void Bmp_ScalesChannelsOfOtherWidthsTo8Bits()
        {
            // A2R10G10B10: 10-bit colour channels and a 2-bit alpha
            uint[] masks = { 0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000 };
            uint full = (3u << 30) | (1023u << 20) | (512u << 10) | 0u;
            uint twoThirds = (2u << 30) | (0u << 20) | (1023u << 10) | 1023u;
            using var bmp = new Bitmap(new MemoryStream(BitfieldBmp(108, 3, masks, full, twoThirds)));
            Assert.AreEqual(Color.FromArgb(255, 255, 128, 0).ToArgb(), bmp.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(170, 0, 255, 255).ToArgb(), bmp.GetPixel(1, 0).ToArgb());
        }

        [TestMethod]
        public void Bmp_BitfieldsWithoutAnAlphaMask_AreOpaque_AndAnAlphaMaskKeepsAZeroAlpha()
        {
            uint[] rgb = { 0x00FF0000, 0x0000FF00, 0x000000FF };
            using (var bmp = new Bitmap(new MemoryStream(BitfieldBmp(40, 3, rgb, 0x00112233u, 0xFF445566u))))
            {
                Assert.AreEqual(255, bmp.GetPixel(0, 0).A);
                Assert.AreEqual(255, bmp.GetPixel(1, 0).A, "without an alpha mask the fourth byte is padding");
                Assert.AreEqual(Color.FromArgb(255, 0x11, 0x22, 0x33).ToArgb(), bmp.GetPixel(0, 0).ToArgb());
            }

            uint[] argb = { 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000 };
            using (var bmp = new Bitmap(new MemoryStream(BitfieldBmp(108, 3, argb, 0x00112233u, 0x00445566u))))
                Assert.AreEqual(0, bmp.GetPixel(0, 0).A, "an alpha mask says the alpha is real, even when it is zero everywhere");
        }

        [TestMethod]
        public void Bmp_MasksThatCannotBeRead_AreReportedAsNotSupported()
        {
            // new Bitmap(Stream) reports input that cannot be decoded as an ArgumentException holding the codec's exception.
            uint[] gap = { 0x00F0F000, 0x0000FF00, 0x000000FF };
            var first = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(BitfieldBmp(40, 3, gap, 0u))));
            Assert.IsInstanceOfType(first.InnerException, typeof(NotSupportedException));

            byte[] jpegInside = BitfieldBmp(40, 3, new uint[] { 0xFF0000, 0x00FF00, 0x0000FF }, 0u);
            jpegInside[30] = 4; // compression BI_JPEG
            var second = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(jpegInside)));
            Assert.IsInstanceOfType(second.InnerException, typeof(NotSupportedException));
        }

        [TestMethod]
        public void Bitmap_Save_AsPng_RoundTrips()
        {
            using var src = CodecsTestHelpers.MakeArgb(5, 5, Color.FromArgb(200, 30, 60, 90));
            using var ms = new MemoryStream();
            src.Save(ms, ImageFormat.Png);
            ms.Position = 0;
            using var dst = new Bitmap(ms);
            Assert.AreEqual(5, dst.Width);
            Assert.AreEqual(5, dst.Height);
            var px = dst.GetPixel(2, 2);
            Assert.AreEqual(30, px.R);
            Assert.AreEqual(60, px.G);
            Assert.AreEqual(90, px.B);
            Assert.AreEqual(200, px.A);
        }

        [TestMethod]
        public void Bitmap_Save_AsTiff_RoundTrips()
        {
            using var src = CodecsTestHelpers.MakeRgb(5, 5, Color.FromArgb(255, 70, 140, 210));
            using var ms = new MemoryStream();
            src.Save(ms, ImageFormat.Tiff);
            ms.Position = 0;
            using var dst = new Bitmap(ms);
            Assert.AreEqual(5, dst.Width);
            Assert.AreEqual(5, dst.Height);
            var px = dst.GetPixel(2, 2);
            Assert.AreEqual(70, px.R);
            Assert.AreEqual(140, px.G);
            Assert.AreEqual(210, px.B);
        }
    }
}
