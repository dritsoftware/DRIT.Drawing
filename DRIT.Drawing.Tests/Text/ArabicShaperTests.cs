using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    [TestClass]
    public class ArabicShaperTests
    {
        private static string Shape(string text) => ArabicShaper.Shape(text, 0, text.Length, _ => true);

        [TestMethod]
        public void WordWithDualJoiningLetters_UsesInitialMedialAndFinalForms()
        {
            // beh teh yeh: initial, medial, final
            Assert.AreEqual("\uFE91\uFE98\uFEF2", Shape("\u0628\u062A\u064A"));
        }

        [TestMethod]
        public void SingleLetter_UsesTheIsolatedForm()
        {
            Assert.AreEqual("\uFE8F", Shape("\u0628"));
        }

        [TestMethod]
        public void RightJoiningLetter_DoesNotJoinTheLetterAfterIt()
        {
            // alef joins to the beh before it but not to the one after: final alef, then an isolated beh
            Assert.AreEqual("\uFE91\uFE8E\uFE8F", Shape("\u0628\u0627\u0628"));
        }

        [TestMethod]
        public void LamFollowedByAlef_BecomesALigatureAndKeepsTheLength()
        {
            string shaped = Shape("\u0644\u0627");
            Assert.AreEqual(2, shaped.Length);
            Assert.AreEqual('\uFEFB', shaped[0]);
            Assert.AreEqual('\u200B', shaped[1]);
        }

        [TestMethod]
        public void LamAlefAfterAJoiningLetter_UsesTheFinalLigature()
        {
            string shaped = Shape("\u0628\u0644\u0627");
            Assert.AreEqual('\uFEFC', shaped[1]);
        }

        [TestMethod]
        public void MarksBetweenLetters_DoNotBreakTheJoin()
        {
            // beh, fatha, beh: the first is initial, the second final, the mark stays
            Assert.AreEqual("\uFE91\u064E\uFE90", Shape("\u0628\u064E\u0628"));
        }

        [TestMethod]
        public void LettersWithoutAGlyphForTheJoinedForm_KeepTheirBasicCharacter()
        {
            Assert.AreEqual("\u0628\u062A", ArabicShaper.Shape("\u0628\u062A", 0, 2, _ => false));
        }

        [TestMethod]
        public void NonArabicText_IsReturnedUnchanged()
        {
            Assert.AreEqual("Hello \u05E9\u05DC\u05D5\u05DD", Shape("Hello \u05E9\u05DC\u05D5\u05DD"));
        }

        [TestMethod]
        public void RunInTheMiddleOfAWord_JoinsToTheLettersAroundIt()
        {
            string text = "\u0628\u062A\u064A";
            // shape only the teh: it joins both sides
            Assert.AreEqual("\uFE98", ArabicShaper.Shape(text, 1, 1, _ => true));
        }

        [TestMethod]
        public void ZeroWidthCharacters_TakeNoRoom()
        {
            Assert.IsTrue(TextLayoutEngine.IsZeroWidth('\u200B'));
            Assert.IsTrue(TextLayoutEngine.IsZeroWidth('\u200D'));
            Assert.IsFalse(TextLayoutEngine.IsZeroWidth(' '));
            Assert.AreEqual(0f, TextLayoutEngine.GetCharAdvance('\u200B', 0f, null, 1f, 10f, 0f, System.Array.Empty<float>(), 16f));
        }
    }
}
