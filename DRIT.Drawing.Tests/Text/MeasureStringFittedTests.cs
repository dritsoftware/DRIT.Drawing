using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>MeasureString with charactersFitted and linesFilled. The expected values were measured with System.Drawing (GDI+) for Arial at 16 px.</summary>
    [TestClass]
    public class MeasureStringFittedTests
    {
        private const string Sentence = "The quick brown fox jumps over the lazy dog and keeps running through the long grass";

        private static (SizeF Size, int Chars, int Lines) Measure(string text, SizeF area, StringFormat? format)
        {
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            using var font = new Drawing.Text.Font("Arial", 16f, FontStyle.Regular, GraphicsUnit.Pixel);
            SizeF size = g.MeasureString(text, font, area, format, out int chars, out int lines);
            return (size, chars, lines);
        }

        [TestMethod]
        public void EmptyText_FitsNothing()
        {
            var m = Measure("", new SizeF(100, 100), null);
            Assert.AreEqual(0, m.Chars);
            Assert.AreEqual(0, m.Lines);
        }

        [TestMethod]
        public void TallBox_FitsAllTextOnWrappedLines()
        {
            var m = Measure(Sentence, new SizeF(150, 1000), null);
            Assert.AreEqual(Sentence.Length, m.Chars);
            Assert.AreEqual(5, m.Lines);
        }

        [TestMethod]
        public void LineBreaksCountAsCharacters()
        {
            var m = Measure("ab\ncd\r\nef", new SizeF(300, 1000), null);
            Assert.AreEqual(9, m.Chars);
            Assert.AreEqual(3, m.Lines);
        }

        [TestMethod]
        public void FinalLineBreakDoesNotStartAnotherLine()
        {
            var m = Measure("ab\ncd\n", new SizeF(300, 1000), null);
            Assert.AreEqual(6, m.Chars);
            Assert.AreEqual(2, m.Lines);
        }

        [TestMethod]
        [DataRow(25f, 36, 2)]
        [DataRow(40f, 36, 2)]
        [DataRow(43f, 54, 3)]
        [DataRow(61f, 74, 4)]
        public void ShortBoxWithTrimming_FitsTheLinesThatAreVisibleInIt(float height, int chars, int lines)
        {
            var format = new StringFormat { Trimming = StringTrimming.Character };
            var m = Measure(Sentence, new SizeF(150, height), format);
            Assert.AreEqual(chars, m.Chars, "characters");
            Assert.AreEqual(lines, m.Lines, "lines");
        }

        [TestMethod]
        [DataRow(19f, 18, 1)]
        [DataRow(37f, 36, 2)]
        [DataRow(58f, 54, 3)]
        public void LineLimit_FitsOnlyWholeLines(float height, int chars, int lines)
        {
            var format = new StringFormat(StringFormatFlags.LineLimit) { Trimming = StringTrimming.Character };
            var m = Measure(Sentence, new SizeF(150, height), format);
            Assert.AreEqual(chars, m.Chars, "characters");
            Assert.AreEqual(lines, m.Lines, "lines");
        }

        [TestMethod]
        public void LineLimit_BoxShorterThanALine_FitsNothing()
        {
            var m = Measure(Sentence, new SizeF(150, 16), new StringFormat(StringFormatFlags.LineLimit));
            Assert.AreEqual(0, m.Chars);
            Assert.AreEqual(0, m.Lines);
        }

        [TestMethod]
        public void NoTrimmingAndNoLineLimit_CountsAllLinesEvenInAShortBox()
        {
            var m = Measure(Sentence, new SizeF(150, 20), new StringFormat { Trimming = StringTrimming.None });
            Assert.AreEqual(Sentence.Length, m.Chars);
            Assert.AreEqual(5, m.Lines);
            Assert.AreEqual(20f, m.Size.Height, 0.01f);
        }

        [TestMethod]
        public void DefaultFormat_TrimsByCharacterLikeSystemDrawing()
        {
            Assert.AreEqual(StringTrimming.Character, new StringFormat().Trimming);
            Assert.AreEqual(StringTrimming.Character, new StringFormat(StringFormatFlags.NoWrap).Trimming);
            Assert.AreEqual(StringTrimming.None, StringFormat.GenericTypographic.Trimming);
            var m = Measure(Sentence, new SizeF(150, 20), new StringFormat());
            Assert.IsTrue(m.Lines < 5);
            Assert.IsTrue(m.Chars < Sentence.Length);
        }

        [TestMethod]
        public void NoWrapLineWithCharacterTrimming_FitsWhatIsInsideTheWidth()
        {
            var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.Character };
            var m = Measure(Sentence, new SizeF(100, 40), format);
            Assert.AreEqual(12, m.Chars);
            Assert.AreEqual(1, m.Lines);
        }

        [TestMethod]
        public void NoWrapLineWithoutTrimming_CountsTheWholeLine()
        {
            var m = Measure(Sentence, new SizeF(100, 40), new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.None });
            Assert.AreEqual(Sentence.Length, m.Chars);
            Assert.AreEqual(1, m.Lines);
        }

        [TestMethod]
        public void TextTheFontLacks_IsMeasuredWithTheFallbackFont()
        {
            if (FontFallbackChain.Shared.Resolve(0xD55C, FontStyle.Regular) == null)
                Assert.Inconclusive("No installed font has Hangul.");

            // three Hangul syllables are about an em wide each in the font that draws them (GDI+: 54.76 px including the padding, for Arial at 16 px)
            var m = Measure("\uD55C\uAD6D\uC5B4", new SizeF(1000, 1000), null);
            Assert.IsTrue(m.Size.Width > 48f && m.Size.Width < 62f, $"width {m.Size.Width}");
        }
    }
}
