using System;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests
{
    using Font = DRIT.Drawing.Text.Font;

    /// <summary>
    /// Font height, equality and text form. Expected values were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class FontCompatibilityTests
    {
        // family, size, unit, em, line spacing (design units), Height, GetHeight(96), GetHeight(72)
        private static readonly object[][] HeightCases =
        {
            new object[] { "Arial", 12f, GraphicsUnit.Point, 2048, 2355, 19, 18.398438f, 13.798828f },
            new object[] { "Arial", 16f, GraphicsUnit.Pixel, 2048, 2355, 19, 18.398438f, 18.398438f },
            new object[] { "Arial", 10.5f, GraphicsUnit.Point, 2048, 2355, 17, 16.098633f, 12.073975f },
            new object[] { "Arial", 1f, GraphicsUnit.Inch, 2048, 2355, 111, 110.390625f, 82.79297f },
            new object[] { "Times New Roman", 9f, GraphicsUnit.Point, 2048, 2355, 14, 13.798828f, 10.349121f },
            new object[] { "Courier New", 12f, GraphicsUnit.Point, 2048, 2320, 19, 18.125f, 13.59375f },
            new object[] { "Segoe UI", 12f, GraphicsUnit.Point, 2048, 2724, 22, 21.28125f, 15.9609375f },
            new object[] { "Verdana", 12f, GraphicsUnit.Point, 2048, 2489, 20, 19.445312f, 14.583984f },
            new object[] { "Microsoft Sans Serif", 9f, GraphicsUnit.Point, 2048, 2318, 14, 13.582031f, 10.186523f },
        };

        [TestMethod]
        public void NewFont_WithASizeThatIsNotAPositiveFiniteNumber_Throws()
        {
            // System.Drawing throws ArgumentException for all of these; the subclass is caught by the same handler
            foreach (var size in new[] { 0f, -2.25f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Font("Arial", size), $"size {size}");
                Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Font(FontFamily.GenericSerif, size), $"family, size {size}");
            }
        }

        [TestMethod]
        public void GetHeight_FollowsTheLineSpacingOfTheFamily()
        {
            int verified = 0;
            foreach (var c in HeightCases)
            {
                using var font = new Font((string)c[0], (float)c[1], FontStyle.Regular, (GraphicsUnit)c[2]);
                // The check needs the same family metrics as the machine that recorded the values.
                if (font.FontFamily.GetEmHeight(FontStyle.Regular) != (int)c[3] || font.FontFamily.GetLineSpacing(FontStyle.Regular) != (int)c[4])
                    continue;

                verified++;
                Assert.AreEqual((int)c[5], font.Height, $"{c[0]} {c[1]} {c[2]} Height");
                Assert.AreEqual((float)c[6], font.GetHeight(), 0.001f, $"{c[0]} GetHeight()");
                Assert.AreEqual((float)c[6], font.GetHeight(96f), 0.001f, $"{c[0]} GetHeight(96)");
                Assert.AreEqual((float)c[7], font.GetHeight(72f), 0.001f, $"{c[0]} GetHeight(72)");
            }

            if (verified == 0)
                Assert.Inconclusive("None of the recorded families has the recorded metrics on this machine.");
        }

        [TestMethod]
        public void GetHeight_Graphics_UsesThePageUnitButNotTheWorldTransform()
        {
            using var bmp = new Bitmap(10, 10, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            using var font = new Font("Arial", 12f);
            float pixels = font.GetHeight(g.DpiY);

            Assert.AreEqual(pixels, font.GetHeight(g), 0.0001f);

            g.ScaleTransform(2f, 2f);
            Assert.AreEqual(pixels, font.GetHeight(g), 0.0001f, "the world transform is ignored");

            g.ResetTransform();
            g.PageUnit = GraphicsUnit.Point;
            Assert.AreEqual(pixels * 72f / g.DpiY, font.GetHeight(g), 0.0001f);
            g.PageUnit = GraphicsUnit.Millimeter;
            Assert.AreEqual(pixels * 25.4f / g.DpiY, font.GetHeight(g), 0.0001f);
        }

        [TestMethod]
        public void GetHeight_NullGraphics_Throws()
        {
            using var font = new Font("Arial", 12f);
            Assert.ThrowsException<ArgumentNullException>(() => font.GetHeight(null!));
        }

        [TestMethod]
        public void Font_ToString_UsesTheSystemDrawingForm()
        {
            using var font = new Font("Arial", 12f);
            Assert.AreEqual("[Font: Name=Arial, Size=12, Units=3, GdiCharSet=1, GdiVerticalFont=False]", font.ToString());

            using var pixel = new Font("Arial", 9f, FontStyle.Underline | FontStyle.Strikeout, GraphicsUnit.Pixel);
            Assert.AreEqual("[Font: Name=Arial, Size=9, Units=2, GdiCharSet=1, GdiVerticalFont=False]", pixel.ToString());
        }

        [TestMethod]
        public void Font_Equals_ComparesFamilySizeStyleUnitAndCharSet()
        {
            using var a = new Font("Arial", 12f);
            using var b = new Font("Arial", 12f);
            using var size = new Font("Arial", 12.5f);
            using var bold = new Font("Arial", 12f, FontStyle.Bold);
            using var lower = new Font("arial", 12f);
            using var charSet0 = new Font(new FontFamily("Arial"), 12f, FontStyle.Regular, GraphicsUnit.Point, 0);

            Assert.IsTrue(a.Equals(b));
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a.Equals(size));
            Assert.IsFalse(a.Equals(bold));
            Assert.IsTrue(a.Equals(lower), "family names are compared without case");
            Assert.IsFalse(a.Equals(charSet0), "the GDI character set takes part");
            Assert.IsFalse(a.Equals(null));
            Assert.IsFalse(a.Equals("Arial"));
            Assert.IsTrue(a.Equals(a.Clone()));
        }

        [TestMethod]
        public void Font_IsNotASystemFont()
        {
            using var font = new Font("Arial", 12f);
            Assert.IsFalse(font.IsSystemFont);
            Assert.AreEqual(string.Empty, font.SystemFontName);
        }

        [TestMethod]
        public void Font_DefaultCharSetIsOne_AsInSystemDrawing()
        {
            using var font = new Font("Arial", 12f);
            Assert.AreEqual(1, font.GdiCharSet);
        }

        [TestMethod]
        public void FontFamily_Equals_ToString_GetName_Families()
        {
            using var a = new FontFamily("Arial");
            using var b = new FontFamily("arial");
            Assert.IsTrue(a.Equals(b));
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.IsFalse(a.Equals(null));
            Assert.AreEqual("[FontFamily: Name=" + a.Name + "]", a.ToString());
            Assert.AreEqual(a.Name, a.GetName(1033));

            var families = FontFamily.Families;
            Assert.IsNotNull(families);
            using var bmp = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            Assert.AreEqual(families.Length, FontFamily.GetFamilies(g).Length);
            Assert.ThrowsException<ArgumentNullException>(() => FontFamily.GetFamilies(null!));
        }
    }
}
