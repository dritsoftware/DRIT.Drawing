using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Ttf;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>Colour glyphs (paint graphs, layers, bitmaps) and emoji sequences, with a font made in code.</summary>
    [TestClass]
    public class ColorGlyphTests
    {
        private const string Gradient = "\U0001F600";   // the square with a gradient from red to blue
        private const string Picture = "\U0001F601";    // the bitmap glyph
        private const string Turned = "\U0001F602";     // the bar turned a quarter counter-clockwise
        private const string FlagParts = "\U0001F1E6\U0001F1E7";

        private static Bitmap Draw(SyntheticEmojiFont font, string text, Color brushColor, float em = 40f)
        {
            FontFamily family = SyntheticEmojiFont.Load(font.Build(), out var collection);
            using (collection)
            {
                var bitmap = new Bitmap(120, 80);
                using var g = Graphics.FromImage(bitmap);
                g.Clear(Color.White);
                using var drawn = new Drawing.Text.Font(family, em, FontStyle.Regular, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(brushColor);
                g.DrawString(text, drawn, brush, new PointF(10f, 10f), StringFormat.GenericTypographic);
                return bitmap;
            }
        }

        private static float Width(SyntheticEmojiFont font, string text, float em = 50f)
        {
            FontFamily family = SyntheticEmojiFont.Load(font.Build(), out var collection);
            using (collection)
            {
                using var bitmap = new Bitmap(10, 10);
                using var g = Graphics.FromImage(bitmap);
                using var drawn = new Drawing.Text.Font(family, em, FontStyle.Regular, GraphicsUnit.Pixel);
                return g.MeasureString(text, drawn, new SizeF(10000f, 200f), StringFormat.GenericTypographic).Width;
            }
        }

        // ── Paint graphs (COLR version 1) ────────────────────────────────────

        [TestMethod]
        public void PaintGraph_FillsTheGlyphWithItsLinearGradient()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { PaintGraph = true }, Gradient, Color.Black);

            // the square covers x 14 to 46 and y 10 to 42; the gradient runs from red on its left to blue on its right
            Color left = bitmap.GetPixel(16, 26), right = bitmap.GetPixel(44, 26), middle = bitmap.GetPixel(30, 26);
            Assert.IsTrue(left.R > 200 && left.B < 60, $"left {left}");
            Assert.IsTrue(right.B > 200 && right.R < 60, $"right {right}");
            Assert.IsTrue(middle.R > 90 && middle.R < 170 && middle.B > 90 && middle.B < 170, $"middle {middle}");
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(5, 26).ToArgb());
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(30, 5).ToArgb());
        }

        [TestMethod]
        public void PaintGraph_FollowsTheAlphaOfTheBrush()
        {
            using var opaque = Draw(new SyntheticEmojiFont { PaintGraph = true }, Gradient, Color.Black);
            using var half = Draw(new SyntheticEmojiFont { PaintGraph = true }, Gradient, Color.FromArgb(128, 0, 0, 0));

            Color solid = opaque.GetPixel(16, 26), faint = half.GetPixel(16, 26);
            // half of the red over white: the green and blue channels come up to about half
            Assert.IsTrue(faint.G > solid.G + 90, $"{solid} and {faint}");
            Assert.IsTrue(faint.R > 200, $"{faint}");
        }

        [TestMethod]
        public void PaintGraph_IsPreferredToTheLayersOfTheSameGlyph()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { PaintGraph = true, Layers = true }, Gradient, Color.Black);
            Color left = bitmap.GetPixel(16, 26);
            Assert.IsTrue(left.R > 200 && left.G < 60, $"left {left}");
        }

        // ── Layers (COLR version 0) ──────────────────────────────────────────

        [TestMethod]
        public void Layers_AreFilledWithThePaletteColour()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { Layers = true }, Gradient, Color.Black);
            Color pixel = bitmap.GetPixel(30, 26);
            Assert.IsTrue(pixel.G > 150 && pixel.R < 60 && pixel.B < 60, $"{pixel}");
        }

        // ── Bitmap glyphs ────────────────────────────────────────────────────

        [TestMethod]
        public void CbdtImage_IsDrawnScaledToTheSizeOfTheText()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { CbdtImage = true }, Picture, Color.Black);

            // 16 pixels at 20 pixels to the em become 32 at 40: x 14 to 46, y 10 to 42
            AssertOrange(bitmap.GetPixel(30, 26));
            AssertOrange(bitmap.GetPixel(16, 12));
            AssertOrange(bitmap.GetPixel(44, 40));
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(11, 26).ToArgb());
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(30, 46).ToArgb());
        }

        [TestMethod]
        public void SbixImage_IsDrawnScaledToTheSizeOfTheText()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { SbixImage = true }, Picture, Color.Black);

            AssertOrange(bitmap.GetPixel(30, 26));
            AssertOrange(bitmap.GetPixel(16, 12));
            AssertOrange(bitmap.GetPixel(44, 40));
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(11, 26).ToArgb());
            Assert.AreEqual(Color.White.ToArgb(), bitmap.GetPixel(30, 46).ToArgb());
        }

        [TestMethod]
        public void BitmapGlyph_FollowsTheAlphaOfTheBrush()
        {
            using var bitmap = Draw(new SyntheticEmojiFont { CbdtImage = true }, Picture, Color.FromArgb(128, 0, 0, 0));
            Color pixel = bitmap.GetPixel(30, 26);
            Assert.IsTrue(pixel.R > 240 && pixel.G > 170 && pixel.G < 220 && pixel.B > 100 && pixel.B < 160, $"{pixel}");
        }

        private static void AssertOrange(Color pixel)
            => Assert.IsTrue(pixel.R > 240 && pixel.G > 110 && pixel.G < 150 && pixel.B < 30, $"{pixel}");

        // ── Sequences ────────────────────────────────────────────────────────

        [TestMethod]
        public void FontLigature_MakesOneGlyphOfTheRegionalIndicators()
        {
            using var stream = new MemoryStream(new SyntheticEmojiFont { FlagLigature = true }.Build());
            var font = TtfFontReader.Read(stream);

            var sequences = EmojiSequences.For(FlagParts, font);

            Assert.IsNotNull(sequences);
            Assert.IsTrue(sequences!.TryGetHead(0, out int glyph, out int units));
            Assert.AreEqual(6, glyph);
            Assert.AreEqual(4, units);
            Assert.IsFalse(sequences.IsTail(0));
            Assert.IsTrue(sequences.IsTail(1) && sequences.IsTail(2) && sequences.IsTail(3));
        }

        [TestMethod]
        public void FontWithoutTheLigature_KeepsTheCodePointsApart()
        {
            using var stream = new MemoryStream(new SyntheticEmojiFont().Build());
            var font = TtfFontReader.Read(stream);

            Assert.IsNull(EmojiSequences.For(FlagParts, font));
        }

        [TestMethod]
        public void Flag_TakesTheAdvanceOfTheSingleGlyph()
        {
            float ligated = Width(new SyntheticEmojiFont { FlagLigature = true }, FlagParts);
            float apart = Width(new SyntheticEmojiFont(), FlagParts);

            Assert.AreEqual(50f, ligated, 0.5f);     // glyph 6 is one em wide
            Assert.AreEqual(60f, apart, 0.5f);       // glyphs 4 and 5 are 0.6 em each
            Assert.AreEqual(100f, Width(new SyntheticEmojiFont { FlagLigature = true }, FlagParts + FlagParts), 0.5f);
        }

        [TestMethod]
        public void TagCharacters_TakeNoRoom()
        {
            var font = new SyntheticEmojiFont();
            Assert.AreEqual(Width(font, "\U0001F1E6"), Width(font, "\U0001F1E6\U000E0067\U000E007F"), 0.01f);
        }

        [TestMethod]
        public void SequenceGrammar_FindsTheLengthOfEachKindOfSequence()
        {
            Assert.AreEqual(4, EmojiSequences.LengthAt(FlagParts, 0));
            Assert.AreEqual(3, EmojiSequences.LengthAt("1\uFE0F\u20E3", 0));
            Assert.AreEqual(5, EmojiSequences.LengthAt("\U0001F468\u200D\U0001F469", 0));
            Assert.AreEqual(4, EmojiSequences.LengthAt("\U0001F44D\U0001F3FD", 0));
            Assert.AreEqual(2, EmojiSequences.LengthAt("\u2764\uFE0F", 0));
            Assert.AreEqual(0, EmojiSequences.LengthAt("A", 0));
            Assert.AreEqual(0, EmojiSequences.LengthAt("\U0001F600", 0));
            Assert.AreEqual(0, EmojiSequences.LengthAt("\U0001F1E6", 0));
            Assert.AreEqual(0, EmojiSequences.LengthAt("a\u200Db", 0));
        }

        // ── Sequences the font arranges from several glyphs (Segoe UI Emoji) ─

        private static float InstalledEmojiWidth(string text)
        {
            if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf")))
                Assert.Inconclusive("Segoe UI Emoji is not installed.");
            using var bitmap = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bitmap);
            using var drawn = new Drawing.Text.Font("Segoe UI Emoji", 100f, FontStyle.Regular, GraphicsUnit.Pixel);
            return g.MeasureString(text, drawn, new SizeF(10000f, 400f), StringFormat.GenericTypographic).Width;
        }

        [TestMethod]
        public void Family_InAFontThatArrangesItsPeople_TakesTheWidthOfTheArrangement()
        {
            // the font replaces the family with four glyphs: two adults, 1405 and 1161 units wide, and two children placed under them
            float family = InstalledEmojiWidth("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466");
            Assert.AreEqual((1405f + 1161f) / 2048f * 100f, family, 0.6f);
            Assert.AreEqual(2 * family, InstalledEmojiWidth("\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466"), 1f);
        }

        [TestMethod]
        public void PeopleHoldingHands_AreOneUnitWithTheWidthOfThePair()
            => Assert.AreEqual(2812f / 2048f * 100f, InstalledEmojiWidth("\U0001F9D1\u200D\U0001F91D\u200D\U0001F9D1"), 0.6f);

        // ── Composite glyphs ─────────────────────────────────────────────────

        [TestMethod]
        public void CompositeGlyph_WithATwoByTwoTransform_IsTurnedTheRightWay()
        {
            FontFamily family = SyntheticEmojiFont.Load(new SyntheticEmojiFont().Build(), out var collection);
            using (collection)
            using (var path = new GraphicsPath())
            {
                path.AddString(Turned, family, (int)FontStyle.Regular, 100f, new PointF(200f, 100f), StringFormat.GenericTypographic);
                RectangleF bounds = path.GetBounds();

                // the bar is 400 units wide and 800 tall; a quarter turn counter-clockwise makes it 800 wide, to the left of the origin, and 400 tall
                Assert.AreEqual(120f, bounds.Left, 1f);
                Assert.AreEqual(200f, bounds.Right, 1f);
                Assert.AreEqual(40f, bounds.Height, 1f);
            }
        }
    }
}
