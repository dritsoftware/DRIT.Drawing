using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    using Font = DRIT.Drawing.Text.Font;

    /// <summary>
    /// Expected values were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class ImageMembersCompatibilityTests
    {
        [TestMethod]
        public void SetResolution_ChangesTheResolutionAndGraphicsDpi()
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            bmp.SetResolution(300f, 150f);
            Assert.AreEqual(300f, bmp.HorizontalResolution);
            Assert.AreEqual(150f, bmp.VerticalResolution);
            Assert.AreEqual(4f, bmp.PhysicalDimension.Width, "physical dimension is in pixels");

            using var g = Graphics.FromImage(bmp);
            Assert.AreEqual(300f, g.DpiX);
            Assert.AreEqual(150f, g.DpiY);

            using var clone = (Bitmap)bmp.Clone();
            Assert.AreEqual(300f, clone.HorizontalResolution);
        }

        [DataTestMethod]
        [DataRow(0f, 96f)]
        [DataRow(96f, -1f)]
        [DataRow(float.NaN, 96f)]
        [DataRow(96f, float.NaN)]
        public void SetResolution_ZeroNegativeOrNaN_Throws(float x, float y)
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            Assert.ThrowsException<ArgumentException>(() => bmp.SetResolution(x, y));
            Assert.AreEqual(96f, bmp.HorizontalResolution, "unchanged");
        }

        [TestMethod]
        public void SetResolution_IsStoredByTheFormatsThatHaveAResolutionField()
        {
            using var bmp = new Bitmap(8, 8, PixelFormat.Format32bppArgb);
            bmp.SetResolution(192f, 192f);

            // The values System.Drawing stores and reads back (pixels per meter and whole dpi round the BMP and PNG values).
            foreach (var (format, expected, tolerance) in new[]
            {
                (ImageFormat.Bmp, 192f, 0.02f), (ImageFormat.Png, 192f, 0.02f), (ImageFormat.Jpeg, 192f, 0.001f),
                (ImageFormat.Tiff, 192f, 0.001f), (ImageFormat.Gif, 96f, 0.001f),
            })
            {
                using var ms = new MemoryStream();
                bmp.Save(ms, format);
                ms.Position = 0;
                using var back = new Bitmap(ms);
                Assert.AreEqual(expected, back.HorizontalResolution, tolerance, format + " horizontal");
                Assert.AreEqual(expected, back.VerticalResolution, tolerance, format + " vertical");
            }
        }

        [TestMethod]
        public void Jpeg_DefaultResolution_Is96Dpi()
        {
            using var bmp = new Bitmap(8, 8, PixelFormat.Format32bppArgb);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Jpeg);
            ms.Position = 0;
            using var back = new Bitmap(ms);
            Assert.AreEqual(96f, back.HorizontalResolution, 0.001f);
        }

        [TestMethod]
        public void GetHeight_Graphics_UsesTheResolutionOfTheBitmap()
        {
            using var bmp = new Bitmap(10, 10, PixelFormat.Format32bppArgb);
            bmp.SetResolution(144f, 144f);
            using var g = Graphics.FromImage(bmp);
            using var font = new Font("Arial", 12f);

            // Recorded: Arial 12 pt at 144 dpi is 27.597656 pixels, 13.798828 points, 4.8679194 millimeters.
            float lineSpacing = font.FontFamily.GetLineSpacing(FontStyle.Regular) / (float)font.FontFamily.GetEmHeight(FontStyle.Regular);
            Assert.AreEqual(24f * lineSpacing, font.GetHeight(g), 0.0001f);
            g.PageUnit = GraphicsUnit.Point;
            Assert.AreEqual(12f * lineSpacing, font.GetHeight(g), 0.0001f);
            if (font.FontFamily.GetLineSpacing(FontStyle.Regular) == 2355)
            {
                g.PageUnit = GraphicsUnit.Pixel;
                Assert.AreEqual(27.597656f, font.GetHeight(g), 0.0001f);
                g.PageUnit = GraphicsUnit.Point;
                Assert.AreEqual(13.798828f, font.GetHeight(g), 0.0001f);
                g.PageUnit = GraphicsUnit.Millimeter;
                Assert.AreEqual(4.8679194f, font.GetHeight(g), 0.0001f);
            }
        }

        [TestMethod]
        public void Tag_IsNullByDefault_AndNotCopiedByClone()
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            Assert.IsNull(bmp.Tag);
            bmp.Tag = "x";
            Assert.AreEqual("x", bmp.Tag);
            using var clone = (Bitmap)bmp.Clone();
            Assert.IsNull(clone.Tag);
        }

        [TestMethod]
        public void Palette_OfAnImageWithoutIndexedFormat_IsEmptyAndCannotBeSet()
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            Assert.AreEqual(0, bmp.Palette.Entries.Length);
            Assert.AreEqual(0, bmp.Palette.Flags);
            Assert.ThrowsException<ArgumentException>(() => bmp.Palette = bmp.Palette);
            Assert.ThrowsException<ArgumentNullException>(() => bmp.Palette = null!);
        }

        [TestMethod]
        public void Palette_DefaultsOfTheIndexedFormats()
        {
            foreach (var (format, count, flags, second) in new[]
            {
                (PixelFormat.Format8bppIndexed, 256, 4, unchecked((int)0xFF800000)),
                (PixelFormat.Format4bppIndexed, 16, 0, unchecked((int)0xFF800000)),
                (PixelFormat.Format1bppIndexed, 2, 2, unchecked((int)0xFFFFFFFF)),
            })
            {
                Bitmap bmp;
                try { bmp = new Bitmap(4, 4, format); }
                catch (NotSupportedException) { continue; }
                using (bmp)
                {
                    Assert.AreEqual(count, bmp.Palette.Entries.Length, format.ToString());
                    Assert.AreEqual(flags, bmp.Palette.Flags, format.ToString());
                    Assert.AreEqual(unchecked((int)0xFF000000), bmp.Palette.Entries[0].ToArgb(), format + " entry 0");
                    Assert.AreEqual(second, bmp.Palette.Entries[1].ToArgb(), format + " entry 1");

                    var changed = new ColorPalette(bmp.Palette.Flags, bmp.Palette.Entries);
                    changed.Entries[1] = Color.Red;
                    bmp.Palette = changed;
                    Assert.AreEqual(Color.Red.ToArgb(), bmp.Palette.Entries[1].ToArgb());
                    Assert.AreNotSame(changed.Entries, bmp.Palette.Entries, "the palette is copied");
                }
            }
        }

        // format, size, alpha, canonical, extended
        [DataTestMethod]
        [DataRow(PixelFormat.Format16bppRgb555, 16, false, false, false)]
        [DataRow(PixelFormat.Format16bppRgb565, 16, false, false, false)]
        [DataRow(PixelFormat.Format24bppRgb, 24, false, false, false)]
        [DataRow(PixelFormat.Format32bppRgb, 32, false, false, false)]
        [DataRow(PixelFormat.Format1bppIndexed, 1, false, false, false)]
        [DataRow(PixelFormat.Format4bppIndexed, 4, false, false, false)]
        [DataRow(PixelFormat.Format8bppIndexed, 8, false, false, false)]
        [DataRow(PixelFormat.Format16bppArgb1555, 16, true, false, false)]
        [DataRow(PixelFormat.Format32bppPArgb, 32, true, false, false)]
        [DataRow(PixelFormat.Format48bppRgb, 48, false, false, true)]
        [DataRow(PixelFormat.Format64bppPArgb, 64, true, false, true)]
        [DataRow(PixelFormat.Format32bppArgb, 32, true, true, false)]
        [DataRow(PixelFormat.Format64bppArgb, 64, true, true, true)]
        [DataRow(PixelFormat.DontCare, 0, false, false, false)]
        public void PixelFormatHelpers_MatchSystemDrawing(PixelFormat format, int size, bool alpha, bool canonical, bool extended)
        {
            Assert.AreEqual(size, Image.GetPixelFormatSize(format));
            Assert.AreEqual(alpha, Image.IsAlphaPixelFormat(format));
            Assert.AreEqual(canonical, Image.IsCanonicalPixelFormat(format));
            Assert.AreEqual(extended, Image.IsExtendedPixelFormat(format));
        }

        [TestMethod]
        public void FrameDimensionsList_IsPageForASingleImage()
        {
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            CollectionAssert.AreEqual(new[] { new Guid("7462dc86-6180-4c7e-8e3f-ee7333a7a483") }, bmp.FrameDimensionsList);
            Assert.AreEqual(0, bmp.PropertyIdList.Length);
        }

        [TestMethod]
        public void FrameDimension_ToString_AndGuidConstructor()
        {
            Assert.AreEqual("Page", FrameDimension.Page.ToString());
            Assert.AreEqual("Time", FrameDimension.Time.ToString());
            Assert.AreEqual("Resolution", FrameDimension.Resolution.ToString());
            Assert.AreEqual(FrameDimension.Time, new FrameDimension(FrameDimension.Time.Guid));
            Guid g = Guid.NewGuid();
            Assert.AreEqual("[FrameDimension: " + g + "]", new FrameDimension(g).ToString());
        }
    }
}
