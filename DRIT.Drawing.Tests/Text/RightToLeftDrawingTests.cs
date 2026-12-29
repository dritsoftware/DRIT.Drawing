using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    [TestClass]
    public class RightToLeftDrawingTests
    {
        private static List<TextLine> Lines(string text, StringFormatFlags flags)
        {
            using var family = FontFamily.GenericSansSerif;
            using var font = new Drawing.Text.Font(family, 16f, FontStyle.Regular, GraphicsUnit.Pixel);
            var sf = new StringFormat(flags);
            var runs = RunSegmenter.Segment(text, font, null, sf, null, gdiPlusParagraphDirection: true);
            return TextLayoutEngine.Layout(runs, new RectangleF(0, 0, 400, 100), sf, 96f, 96f);
        }

        [TestMethod]
        public void RightToLeftParagraph_PutsTheClosingPunctuationAtTheLeft()
        {
            var lines = Lines("Right to left flag, 123.", StringFormatFlags.DirectionRightToLeft);
            Assert.AreEqual(".", lines[0].Runs[0].Text);
        }

        [TestMethod]
        public void LeftToRightParagraph_KeepsTheClosingPunctuationAtTheRight()
        {
            var lines = Lines("Left to right, 123.", 0);
            var runs = lines[0].Runs;
            Assert.IsTrue(runs[runs.Count - 1].Text.EndsWith("."));
        }

        [TestMethod]
        public void HebrewAfterLatinText_DoesNotMakeTheStringRightToLeft()
        {
            // GDI+ lays a string out left to right unless DirectionRightToLeft is set
            var lines = Lines("abc \u05D0\u05D1\u05D2 def", 0);
            Assert.AreEqual("abc ", lines[0].Runs[0].Text);
        }

        [TestMethod]
        public void StringStartingWithHebrew_StillLaysOutLeftToRight()
        {
            var lines = Lines("\u05D0\u05D1\u05D2 abc", 0);
            Assert.AreEqual("\u05D0\u05D1\u05D2 ", lines[0].Runs[0].Text.TrimEnd() + " ");
        }

        [TestMethod]
        public void RightToLeftText_IsDrawnBackToFrontWithMarksBehindTheirLetters()
        {
            Assert.AreEqual("cba", TextLayoutEngine.VisualOrder("abc", true));
            Assert.AreEqual("abc", TextLayoutEngine.VisualOrder("abc", false));
            // a letter followed by a combining mark stays a unit: "b" + U+0301 moves as one
            Assert.AreEqual("c" + "b\u0301" + "a", TextLayoutEngine.VisualOrder("ab\u0301c", true));
        }

        [TestMethod]
        public void RightToLeftParagraph_ResolvesTrailingPunctuationToTheParagraphDirection()
        {
            DRIT.Drawing.Text.Bidi.BidiAlgorithm.GetLevels("ab, 12.", DRIT.Drawing.Text.Bidi.BidiParagraphDirection.RTL, out int[] levels);
            Assert.AreEqual(1, levels[6], "the full stop at the end of the paragraph");
            Assert.AreEqual(2, levels[0], "Latin text inside a right-to-left paragraph");
        }

        [TestMethod]
        public void ArabicText_IsMeasuredInItsJoinedForms()
        {
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            using var font = new Drawing.Text.Font("Arial", 20f, FontStyle.Regular, GraphicsUnit.Pixel);
            if (!FontFamily.Families.Any(f => f.Name == "Arial"))
                Assert.Inconclusive("Arial is not installed.");

            // GDI+ measures this word at 89.34 px (Arial, 20 px); the unjoined letters measure 122 px
            float joined = g.MeasureString("\u0645\u0631\u062D\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645", font).Width;
            Assert.AreEqual(89.34f, joined, 0.2f);
        }
    }
}
