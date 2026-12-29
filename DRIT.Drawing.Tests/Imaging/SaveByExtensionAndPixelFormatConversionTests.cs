using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.ImageTools;

namespace DRIT.Drawing.Tests.Imaging
{
    /// <summary>
    /// <c>Save(path)</c> takes the format from the extension and refuses an extension it does not know, and a picture can be cloned
    /// into the indexed and 16-bit formats. The pixel values of the conversions were recorded from System.Drawing.Common 8.0
    /// (GDI+): the 16-bit formats cut the low bits and widen by repeating the high ones, the indexed formats take the default
    /// palette of the format and the nearest colour of it.
    /// </summary>
    [TestClass]
    public class SaveByExtensionAndPixelFormatConversionTests
    {
        private static string NewFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "drit-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static Bitmap Picture(int width, int height, params Color[] colours)
        {
            var bitmap = new Bitmap(width, height);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    bitmap.SetPixel(x, y, colours[(y * width + x) % colours.Length]);
            return bitmap;
        }

        // ── Save(path) ──────────────────────────────────────────────────────

        [DataTestMethod]
        [DataRow("a.png", new byte[] { 0x89, 0x50, 0x4E, 0x47 })]
        [DataRow("a.PNG", new byte[] { 0x89, 0x50, 0x4E, 0x47 })]
        [DataRow("a.jpg", new byte[] { 0xFF, 0xD8, 0xFF })]
        [DataRow("a.JPEG", new byte[] { 0xFF, 0xD8, 0xFF })]
        [DataRow("a.jpe", new byte[] { 0xFF, 0xD8, 0xFF })]
        [DataRow("a.jfif", new byte[] { 0xFF, 0xD8, 0xFF })]
        [DataRow("a.gif", new byte[] { 0x47, 0x49, 0x46 })]
        [DataRow("a.bmp", new byte[] { 0x42, 0x4D })]
        [DataRow("a.dib", new byte[] { 0x42, 0x4D })]
        [DataRow("a.tif", new byte[] { 0x49, 0x49, 0x2A, 0x00 })]
        [DataRow("a.tiff", new byte[] { 0x49, 0x49, 0x2A, 0x00 })]
        public void Save_ThePathExtensionPicksTheFormat(string name, byte[] signature)
        {
            string folder = NewFolder();
            try
            {
                using var bitmap = Picture(4, 4, Color.Red, Color.Blue);
                string path = Path.Combine(folder, name);
                bitmap.Save(path);

                byte[] written = File.ReadAllBytes(path);
                CollectionAssert.AreEqual(signature, written[..signature.Length]);
            }
            finally { Directory.Delete(folder, true); }
        }

        [DataTestMethod]
        [DataRow("a.webp")]
        [DataRow("a.xyz")]
        [DataRow("a.png.tmp")]
        [DataRow("a")]
        [DataRow("a.")]
        public void Save_AnExtensionItDoesNotKnow_ThrowsAndWritesNothing(string name)
        {
            string folder = NewFolder();
            try
            {
                using var bitmap = Picture(4, 4, Color.Red);
                string path = Path.Combine(folder, name);

                var error = Assert.ThrowsException<NotSupportedException>(() => bitmap.Save(path));
                StringAssert.Contains(error.Message, "ImageFormat");
                Assert.IsFalse(File.Exists(path), "no file may be left behind");
                Assert.AreEqual(0, Directory.GetFiles(folder).Length);
            }
            finally { Directory.Delete(folder, true); }
        }

        [TestMethod]
        public void Save_WithAnExplicitFormat_DoesNotLookAtTheExtension()
        {
            string folder = NewFolder();
            try
            {
                using var bitmap = Picture(4, 4, Color.Red);
                string path = Path.Combine(folder, "picture.webp");
                bitmap.Save(path, ImageFormat.Png);
                Assert.AreEqual(0x89, File.ReadAllBytes(path)[0]);
            }
            finally { Directory.Delete(folder, true); }
        }

        // ── 16 bits per pixel ───────────────────────────────────────────────

        [TestMethod]
        public void Clone_ToRgb565_CutsTheLowBitsAndWidensByRepeatingTheHighOnes()
        {
            // 255,128,64 -> 31, 32, 8 -> 255, 130, 66: the values GDI+ gives
            using var source = Picture(2, 1, Color.FromArgb(255, 255, 128, 64), Color.FromArgb(255, 7, 3, 7));
            using var clone = source.Clone(new Rectangle(0, 0, 2, 1), PixelFormat.Format16bppRgb565);

            Assert.AreEqual(PixelFormat.Format16bppRgb565, clone.PixelFormat);
            Assert.AreEqual(Color.FromArgb(255, 255, 130, 66).ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 0, 0, 0).ToArgb(), clone.GetPixel(1, 0).ToArgb(), "the low bits go");
        }

        [TestMethod]
        public void Clone_ToRgb555_CutsTheLowBitsAndWidensByRepeatingTheHighOnes()
        {
            // 255,128,64 -> 31, 16, 8 -> 255, 132, 66
            using var source = Picture(1, 1, Color.FromArgb(255, 255, 128, 64));
            using var clone = source.Clone(new Rectangle(0, 0, 1, 1), PixelFormat.Format16bppRgb555);
            Assert.AreEqual(Color.FromArgb(255, 255, 132, 66).ToArgb(), clone.GetPixel(0, 0).ToArgb());
        }

        [TestMethod]
        public void SixteenBitPixels_White_IsStillWhite_AndIsWrittenSo()
        {
            using var source = Picture(1, 1, Color.White);
            foreach (PixelFormat format in new[] { PixelFormat.Format16bppRgb565, PixelFormat.Format16bppRgb555 })
            {
                using var clone = source.Clone(new Rectangle(0, 0, 1, 1), format);
                Assert.AreEqual(Color.White.ToArgb(), clone.GetPixel(0, 0).ToArgb(), format.ToString());
                using var stream = new MemoryStream();
                clone.Save(stream, ImageFormat.Png);
                using var back = new Bitmap(new MemoryStream(stream.ToArray()));
                Assert.AreEqual(Color.White.ToArgb(), back.GetPixel(0, 0).ToArgb(), format.ToString());
            }
        }

        // ── indexed formats ─────────────────────────────────────────────────

        [TestMethod]
        public void Clone_ToIndexed1_TakesBlackAndWhite()
        {
            using var source = Picture(3, 1, Color.FromArgb(255, 20, 30, 40), Color.FromArgb(255, 200, 210, 220), Color.FromArgb(255, 128, 128, 128));
            using var clone = source.Clone(new Rectangle(0, 0, 3, 1), PixelFormat.Format1bppIndexed);

            Assert.AreEqual(PixelFormat.Format1bppIndexed, clone.PixelFormat);
            Assert.AreEqual(2, clone.Palette.Entries.Length);
            Assert.AreEqual(Color.Black.ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.White.ToArgb(), clone.GetPixel(1, 0).ToArgb());
            Assert.AreEqual(Color.White.ToArgb(), clone.GetPixel(2, 0).ToArgb(), "128 is nearer to white (the distance to 255 is 127, to 0 it is 128)");
        }

        [TestMethod]
        public void Clone_ToIndexed4_TakesTheNearestOfTheSixteenStandardColours()
        {
            using var source = Picture(5, 1,
                Color.FromArgb(255, 250, 10, 10),     // red
                Color.FromArgb(255, 10, 250, 20),     // lime
                Color.FromArgb(255, 20, 20, 140),     // navy (0,0,128)
                Color.FromArgb(255, 190, 190, 190),   // silver (192,192,192)
                Color.FromArgb(255, 120, 120, 10));   // olive (128,128,0)
            using var clone = source.Clone(new Rectangle(0, 0, 5, 1), PixelFormat.Format4bppIndexed);

            Assert.AreEqual(16, clone.Palette.Entries.Length);
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0).ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 0, 255, 0).ToArgb(), clone.GetPixel(1, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 0, 0, 128).ToArgb(), clone.GetPixel(2, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 192, 192, 192).ToArgb(), clone.GetPixel(3, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 128, 128, 0).ToArgb(), clone.GetPixel(4, 0).ToArgb(), "an odd width ends in the high half of a byte");
        }

        [TestMethod]
        public void Clone_ToIndexed8_TakesTheNearestColourOfTheHalftonePalette()
        {
            using var source = Picture(3, 1,
                Color.FromArgb(255, 204, 51, 255),    // on the palette
                Color.FromArgb(255, 205, 49, 250),    // near it
                Color.FromArgb(255, 1, 2, 3));        // near black
            using var clone = source.Clone(new Rectangle(0, 0, 3, 1), PixelFormat.Format8bppIndexed);

            Assert.AreEqual(PixelFormat.Format8bppIndexed, clone.PixelFormat);
            Assert.AreEqual(Color.FromArgb(255, 204, 51, 255).ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 204, 51, 255).ToArgb(), clone.GetPixel(1, 0).ToArgb());
            Assert.AreEqual(Color.Black.ToArgb(), clone.GetPixel(2, 0).ToArgb());
        }

        [TestMethod]
        public void Clone_ToIndexed8_IgnoresAlpha_AsGdiPlusDoes()
        {
            using var source = Picture(1, 1, Color.FromArgb(0, 255, 0, 0));
            using var clone = source.Clone(new Rectangle(0, 0, 1, 1), PixelFormat.Format8bppIndexed);
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0).ToArgb(), clone.GetPixel(0, 0).ToArgb(), "the colour of a transparent pixel is kept, never a transparent palette entry");
        }

        [TestMethod]
        public void Clone_OfAnIndexedBitmapToTheSameFormat_KeepsIndicesAndPalette()
        {
            using var source = new Bitmap(3, 2, PixelFormat.Format4bppIndexed);
            var palette = source.Palette;
            palette.Entries[5] = Color.FromArgb(255, 1, 2, 3);
            palette.Entries[9] = Color.FromArgb(255, 9, 8, 7);
            source.Palette = palette;
            var data = source.LockBits(new Rectangle(0, 0, 3, 2), ImageLockMode.WriteOnly, PixelFormat.Format4bppIndexed);
            try
            {
                System.Runtime.InteropServices.Marshal.WriteByte(data.Scan0, 0, 0x59);
                System.Runtime.InteropServices.Marshal.WriteByte(data.Scan0, 1, 0x50);
                System.Runtime.InteropServices.Marshal.WriteByte(data.Scan0, data.Stride, 0x95);
            }
            finally { source.UnlockBits(data); }

            using var clone = source.Clone(new Rectangle(0, 0, 3, 2), PixelFormat.Format4bppIndexed);

            Assert.AreEqual(Color.FromArgb(255, 1, 2, 3).ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 9, 8, 7).ToArgb(), clone.GetPixel(1, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 1, 2, 3).ToArgb(), clone.GetPixel(2, 0).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 9, 8, 7).ToArgb(), clone.GetPixel(0, 1).ToArgb());
            Assert.AreEqual(Color.FromArgb(255, 1, 2, 3).ToArgb(), clone.GetPixel(1, 1).ToArgb());
        }

        [TestMethod]
        public void Clone_OfARectangleToIndexed_CopiesThatRectangle()
        {
            using var source = Picture(4, 4, Color.Red, Color.Blue, Color.Lime, Color.Black, Color.White);
            using var clone = source.Clone(new Rectangle(1, 2, 2, 1), PixelFormat.Format4bppIndexed);

            Assert.AreEqual(2, clone.Width);
            Assert.AreEqual(1, clone.Height);
            Assert.AreEqual(source.GetPixel(1, 2).ToArgb(), clone.GetPixel(0, 0).ToArgb());
            Assert.AreEqual(source.GetPixel(2, 2).ToArgb(), clone.GetPixel(1, 0).ToArgb());
        }

        [TestMethod]
        public void ImageOps_ConvertFormat_ReachesTheIndexedFormats()
        {
            using var source = Picture(4, 4, Color.Red, Color.Blue);
            foreach (PixelFormat format in new[] { PixelFormat.Format1bppIndexed, PixelFormat.Format4bppIndexed, PixelFormat.Format8bppIndexed, PixelFormat.Format16bppRgb565 })
            {
                using var converted = ImageOps.ConvertFormat(source, format);
                Assert.AreEqual(format, converted.PixelFormat);
            }
        }

        [DataTestMethod]
        [DataRow("png")]
        [DataRow("bmp")]
        [DataRow("gif")]
        [DataRow("tif")]
        public void IndexedClones_AreWrittenWithTheirColours(string extension)
        {
            using var source = Picture(7, 3, Color.Red, Color.Lime, Color.Blue, Color.White, Color.Black);
            ImageFormat format = extension == "png" ? ImageFormat.Png : extension == "bmp" ? ImageFormat.Bmp : extension == "gif" ? ImageFormat.Gif : ImageFormat.Tiff;
            foreach (PixelFormat indexed in new[] { PixelFormat.Format1bppIndexed, PixelFormat.Format4bppIndexed, PixelFormat.Format8bppIndexed })
            {
                using var clone = source.Clone(new Rectangle(0, 0, 7, 3), indexed);
                using var stream = new MemoryStream();
                clone.Save(stream, format);
                using var back = new Bitmap(new MemoryStream(stream.ToArray()));
                for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 7; x++)
                        Assert.AreEqual(clone.GetPixel(x, y).ToArgb(), back.GetPixel(x, y).ToArgb(), $"{indexed} {extension} ({x},{y})");
            }
        }

        [TestMethod]
        public void SetPixel_OnAnIndexedBitmap_SaysHowToGetOne()
        {
            using var indexed = new Bitmap(2, 2, PixelFormat.Format8bppIndexed);
            var error = Assert.ThrowsException<NotSupportedException>(() => indexed.SetPixel(0, 0, Color.Red));
            StringAssert.Contains(error.Message, "Clone");
            StringAssert.Contains(error.Message, "LockBits");
        }

        [TestMethod]
        public void Save_ToANullStreamOrWithANullFormat_ThrowsArgumentNull()
        {
            using var bitmap = new Bitmap(2, 2);
            Assert.ThrowsException<ArgumentNullException>(() => bitmap.Save((Stream)null!, ImageFormat.Png));
            Assert.ThrowsException<ArgumentNullException>(() => bitmap.Save((Stream)null!, ImageFormat.Png, null));
            Assert.ThrowsException<ArgumentNullException>(() => bitmap.Save(new MemoryStream(), (ImageFormat)null!));
            Assert.ThrowsException<ArgumentNullException>(() => bitmap.Save(new MemoryStream(), (ImageFormat)null!, null));
            string path = Path.Combine(Path.GetTempPath(), "null-format-" + Guid.NewGuid().ToString("N") + ".png");
            Assert.ThrowsException<ArgumentNullException>(() => bitmap.Save(path, (ImageFormat)null!));
            Assert.IsFalse(File.Exists(path), "no file is created for a null format");
        }

        [TestMethod]
        public void Save_OverTheFileItWasLoadedFrom_Works()
        {
            string path = Path.Combine(Path.GetTempPath(), "same-file-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (var first = Picture(4, 3, Color.Red, Color.Blue))
                    first.Save(path);
                using (var loaded = new Bitmap(path))
                    loaded.Save(path);
                using var back = new Bitmap(path);
                Assert.AreEqual(4, back.Width);
            }
            finally { File.Delete(path); }
        }
    }
}
