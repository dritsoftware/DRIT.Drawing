using System;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;
using DrawingFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// <see cref="Graphics.MeasureString(string, DrawingFont)"/> and the font metrics follow System.Drawing (GDI+). Expected values were
    /// recorded from System.Drawing.Common 8.0 on Windows with a 96 dpi bitmap. They need the Windows fonts, so each test skips without them.
    /// </summary>
    [TestClass]
    public class TextMeasurementCompatibilityTests
    {
        private static void RequireFont(string fileName)
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fileName);
            if (!File.Exists(path)) Assert.Inconclusive("The font file " + fileName + " is not installed.");
        }

        private static Graphics NewGraphics(out Bitmap bmp)
        {
            bmp = new Bitmap(100, 100);
            bmp.SetResolution(96f, 96f);
            return Graphics.FromImage(bmp);
        }

        private static void AssertSize(float width, float height, SizeF actual, float tolerance = 0.02f)
        {
            Assert.AreEqual(width, actual.Width, tolerance, "width");
            Assert.AreEqual(height, actual.Height, tolerance, "height");
        }

        [TestMethod]
        public void MeasureString_DefaultFormat_AddsPaddingAndGrowsTheAdvances()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            AssertSize(90.497f, 19.875f, g.MeasureString("Hello World", font));
            AssertSize(38.302f, 19.875f, g.MeasureString("Arial", font));
            AssertSize(20.888f, 19.875f, g.MeasureString("W", font));
            AssertSize(464.271f, 19.875f, g.MeasureString("The quick brown fox jumps over the lazy dog 0123456789 ,.;:!?", font));
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_TypographicFormat_UsesTheDesignAdvancesWithoutPadding()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            using var typographic = StringFormat.GenericTypographic;
            AssertSize(82.687f, 17.875f, g.MeasureString("Hello World", font, new SizeF(0, 0), typographic));
            AssertSize(15.102f, 17.875f, g.MeasureString("W", font, new SizeF(0, 0), typographic));
            AssertSize(0f, 17.875f, g.MeasureString(" ", font, new SizeF(0, 0), typographic));
            AssertSize(17.797f, 17.875f, g.MeasureString("ab  ", font, new SizeF(0, 0), typographic), 0.02f);
            using var copy = new StringFormat(typographic);
            AssertSize(82.687f, 17.875f, g.MeasureString("Hello World", font, new SizeF(0, 0), copy));
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_ASpaceOnlyTextIsThePaddingAndTrailingSpacesDoNotCount()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            Assert.AreEqual(16f / 3f, g.MeasureString("   ", font).Width, 0.01f);
            Assert.AreEqual(g.MeasureString("ab", font).Width, g.MeasureString("ab   ", font).Width, 0.001f);
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_Lines_StepByTheLineSpacing()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            using var typographic = StringFormat.GenericTypographic;
            Assert.AreEqual(19.875f, g.MeasureString("a", font).Height, 0.01f);
            Assert.AreEqual(38.797f, g.MeasureString("a\nb", font).Height, 0.01f);
            Assert.AreEqual(57.195f, g.MeasureString("a\nb\nc", font).Height, 0.01f);
            Assert.AreEqual(57.195f, g.MeasureString("a\n\nb", font).Height, 0.01f);
            Assert.AreEqual(38.797f, g.MeasureString("a\r\nb", font).Height, 0.01f);
            Assert.AreEqual(36.797f, g.MeasureString("a\nb", font, new SizeF(0, 0), typographic).Height, 0.01f);
            Assert.AreEqual(147.187f, g.MeasureString("a\nb\nc\nd\ne\nf\ng\nh", font, new SizeF(0, 0), typographic).Height, 0.01f);
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_MoreThanOneLine_IsKernedAndHasRoundedPadding()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            using var typographic = StringFormat.GenericTypographic;
            // 'Wo' is kerned by -37 font units in two or more lines, not in one line
            AssertSize(41.781f, 17.875f, g.MeasureString("World", font, new SizeF(0, 0), typographic));
            AssertSize(41.492f, 36.797f, g.MeasureString("Hello\nWorld", font, new SizeF(0, 0), typographic));
            AssertSize(48.063f, 38.797f, g.MeasureString("Hello\nWorld", font), 0.03f);
            AssertSize(14.492f, 57.195f, g.MeasureString("a\nb\nc", font), 0.01f);
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_WithALayoutWidth_WrapsAtTheWidthMinusThePadding()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            const string text = "Hello World Foo Bar";
            Assert.AreEqual(19.875f, g.MeasureString(text, font, 160).Height, 0.01f);   // 153.693 wide fits
            Assert.AreEqual(38.797f, g.MeasureString(text, font, 140).Height, 0.01f);
            Assert.AreEqual(38.797f, g.MeasureString(text, font, 100).Height, 0.01f);
            Assert.AreEqual(57.195f, g.MeasureString(text, font, 80).Height, 0.01f);
            Assert.AreEqual(75.594f, g.MeasureString(text, font, 60).Height, 0.01f);
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_ALimitedLayoutHeight_IsTheResultHeight()
        {
            RequireFont("arial.ttf");
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("Arial", 12f);
            Assert.AreEqual(5f, g.MeasureString("Hello World", font, new SizeF(500, 5)).Height, 0.001f);
            Assert.AreEqual(30f, g.MeasureString("Hello\nWorld", font, new SizeF(500, 30)).Height, 0.001f);
            bmp.Dispose();
        }

        [TestMethod]
        public void MeasureString_ScalesWithDpiStyleAndSize()
        {
            RequireFont("arial.ttf");
            RequireFont("arialbd.ttf");
            using var bmp = new Bitmap(100, 100);
            bmp.SetResolution(120f, 120f);
            using var g120 = Graphics.FromImage(bmp);
            using var font = new DrawingFont("Arial", 12f);
            AssertSize(113.122f, 24.844f, g120.MeasureString("Hello World", font));

            using var g = NewGraphics(out var bmp96);
            using var bold = new DrawingFont("Arial", 8f, FontStyle.Bold);
            AssertSize(64.592f, 13.25f, g.MeasureString("Hello World", bold));
            using var big = new DrawingFont("Arial", 36f);
            AssertSize(271.492f, 59.625f, g.MeasureString("Hello World", big));
            using var pixels = new DrawingFont("Arial", 16f, FontStyle.Regular, GraphicsUnit.Pixel);
            AssertSize(90.497f, 19.875f, g.MeasureString("Hello World", pixels));
            bmp96.Dispose();
        }

        [TestMethod]
        public void MeasureString_OtherFamilies()
        {
            RequireFont("times.ttf");
            RequireFont("calibri.ttf");
            RequireFont("tahoma.ttf");
            using var g = NewGraphics(out var bmp);
            using (var f = new DrawingFont("Times New Roman", 10f)) AssertSize(73.468f, 16.432f, g.MeasureString("Hello World", f));
            using (var f = new DrawingFont("Calibri", 11f)) AssertSize(78.201f, 19.737f, g.MeasureString("Hello World", f));
            using (var f = new DrawingFont("Tahoma", 10f)) AssertSize(74.477f, 17.76f, g.MeasureString("Hello World", f));
            bmp.Dispose();
        }

        [TestMethod]
        public void FontHeight_UsesTheLargerOfTheHheaAndWinLineSpacing()
        {
            RequireFont("arial.ttf");
            RequireFont("calibri.ttf");
            RequireFont("tahoma.ttf");
            RequireFont("segoeui.ttf");
            using var g = NewGraphics(out var bmp);
            using (var f = new DrawingFont("Arial", 12f)) { Assert.AreEqual(18.398f, f.GetHeight(g), 0.001f); Assert.AreEqual(19, f.Height); }
            using (var f = new DrawingFont("Calibri", 11f)) { Assert.AreEqual(17.9036f, f.GetHeight(g), 0.001f); Assert.AreEqual(18, f.Height); }
            using (var f = new DrawingFont("Tahoma", 10f)) { Assert.AreEqual(16.0937f, f.GetHeight(g), 0.001f); Assert.AreEqual(17, f.Height); }
            using (var f = new DrawingFont("Segoe UI", 9f)) { Assert.AreEqual(15.9609f, f.GetHeight(g), 0.001f); Assert.AreEqual(16, f.Height); }
            bmp.Dispose();
        }

        [TestMethod]
        public void FontFamilyCellMetrics_AreTheOs2WinMetrics()
        {
            RequireFont("calibri.ttf");
            RequireFont("consola.ttf");
            RequireFont("arial.ttf");
            using (var calibri = new FontFamily("Calibri"))
            {
                Assert.AreEqual(1950, calibri.GetCellAscent(FontStyle.Regular));
                Assert.AreEqual(550, calibri.GetCellDescent(FontStyle.Regular));
                Assert.AreEqual(2500, calibri.GetLineSpacing(FontStyle.Regular));
            }

            using (var consolas = new FontFamily("Consolas"))
            {
                Assert.AreEqual(1884, consolas.GetCellAscent(FontStyle.Regular));
                Assert.AreEqual(514, consolas.GetCellDescent(FontStyle.Regular));
                Assert.AreEqual(2398, consolas.GetLineSpacing(FontStyle.Regular));
            }

            using (var arial = new FontFamily("Arial"))
            {
                Assert.AreEqual(1854, arial.GetCellAscent(FontStyle.Regular));
                Assert.AreEqual(434, arial.GetCellDescent(FontStyle.Regular));
                Assert.AreEqual(2355, arial.GetLineSpacing(FontStyle.Regular));
            }
        }

        [TestMethod]
        public void GenericSansSerif_IsMicrosoftSansSerifOnWindows()
        {
            RequireFont("micross.ttf");
            using var sans = FontFamily.GenericSansSerif;
            Assert.AreEqual(1888, sans.GetCellAscent(FontStyle.Regular));
            Assert.AreEqual(430, sans.GetCellDescent(FontStyle.Regular));
            Assert.AreEqual(2318, sans.GetLineSpacing(FontStyle.Regular));
        }

        [TestMethod]
        public void MeasureString_WithoutAFace_StillReturnsASize()
        {
            using var g = NewGraphics(out var bmp);
            using var font = new DrawingFont("No Such Family Anywhere", 12f);
            SizeF size = g.MeasureString("Hello", font);
            Assert.IsTrue(size.Width > 0 && size.Height > 0);
            Assert.AreEqual(SizeF.Empty, g.MeasureString("", font));
            bmp.Dispose();
        }
    }
}
