using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>Characters above U+FFFF (emoji, rare ideographs, musical symbols) are one glyph, not two.</summary>
    [TestClass]
    public class AstralCharacterTests
    {
        private const string Grinning = "\U0001F600";

        private static void RequireFontFor(uint codePoint)
        {
            if (FontFallbackChain.Shared.Resolve(codePoint, FontStyle.Regular) == null)
                Assert.Inconclusive($"No installed font has U+{codePoint:X}.");
        }

        private static Drawing.Text.Font MakeFont(float em)
            => new Drawing.Text.Font("Arial", em, FontStyle.Regular, GraphicsUnit.Pixel);

        private static float Width(string text, float em = 20f)
        {
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            using var font = MakeFont(em);
            return g.MeasureString(text, font, new SizeF(10000, 100), StringFormat.GenericTypographic).Width;
        }

        [TestMethod]
        public void SurrogatePair_IsMeasuredAsOneGlyph()
        {
            RequireFontFor(0x1F600);
            float one = Width(Grinning);
            float two = Width(Grinning + Grinning);
            Assert.AreEqual(2f * one, two, 0.05f);
            Assert.IsTrue(one > 5f && one < 30f, $"one emoji is {one} px wide at 20 px");
            Assert.AreEqual(Width("A") + one + Width("B"), Width("A" + Grinning + "B"), 0.05f);
        }

        [TestMethod]
        public void SurrogatePair_CountsAsTwoCharactersInTheFittedCount()
        {
            RequireFontFor(0x1F600);
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            using var font = MakeFont(20f);
            g.MeasureString("A" + Grinning + "B", font, new SizeF(1000, 100), new StringFormat(), out int chars, out int lines);
            Assert.AreEqual(4, chars);
            Assert.AreEqual(1, lines);
        }

        private static bool HasColorEmojiFont()
        {
            var family = FontFallbackChain.Shared.Resolve(0x1F600, FontStyle.Regular);
            return family != null && family.Name.IndexOf("Emoji", StringComparison.OrdinalIgnoreCase) >= 0
                && (family.GetFontFace(FontStyle.Regular) as Drawing.Font.Ttf.TtfFont)?.TtfTables.ColorTable != null;
        }

        private static Bitmap DrawGrinning(DRIT.Drawing.Brushes.Brush brush)
        {
            var bmp = new Bitmap(100, 80);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using var font = MakeFont(40f);
            g.DrawString(Grinning, font, brush, 10, 10, StringFormat.GenericTypographic);
            return bmp;
        }

        [TestMethod]
        public void EmojiOfAColourFont_AreDrawnInTheirOwnColours()
        {
            if (!HasColorEmojiFont())
                Assert.Inconclusive("No installed emoji font has colour layers.");
            using var bmp = DrawGrinning(DRIT.Drawing.Brushes.Brushes.Black);
            int coloured = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 80)
                        coloured++;
                }
            Assert.IsTrue(coloured > 300, $"{coloured} coloured pixels");
        }

        [TestMethod]
        public void ColourEmoji_FollowTheAlphaOfTheBrush()
        {
            if (!HasColorEmojiFont())
                Assert.Inconclusive("No installed emoji font has colour layers.");
            using var clear = new DRIT.Drawing.Brushes.SolidBrush(Color.FromArgb(0, 0, 0, 0));
            using var bmp = DrawGrinning(clear);
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    Assert.AreEqual(255, bmp.GetPixel(x, y).R, $"pixel {x},{y}");
        }

        [TestMethod]
        public void SurrogatePair_IsDrawnAsOneGlyph()
        {
            RequireFontFor(0x1F600);
            using var bmp = new Bitmap(120, 80);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using var font = MakeFont(40f);
            g.DrawString(Grinning, font, DRIT.Drawing.Brushes.Brushes.Black, 10, 10, StringFormat.GenericTypographic);

            int left = int.MaxValue, right = -1;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    { Color c = bmp.GetPixel(x, y); if (c.R < 200 || c.G < 200 || c.B < 200) { left = Math.Min(left, x); right = Math.Max(right, x); } }

            Assert.IsTrue(right > left, "nothing was drawn");
            // two notdef boxes would be about 1.4 em wide; the face of the emoji fills about one em
            Assert.IsTrue(right - left < 40f * 1.15f, $"ink is {right - left + 1} px wide");
        }

        [TestMethod]
        public void LineBreaks_NeverSplitASurrogatePair()
        {
            RequireFontFor(0x1F600);
            using var bmp = new Bitmap(10, 10);
            using var g = Graphics.FromImage(bmp);
            using var font = MakeFont(20f);
            string text = Grinning + Grinning + Grinning + Grinning + Grinning + Grinning;
            for (int width = 25; width < 130; width += 7)
            {
                g.MeasureString(text, font, new SizeF(width, 1000), new StringFormat(), out int chars, out int lines);
                Assert.AreEqual(0, chars % 2, $"width {width}: {chars} characters fit");
                Assert.AreEqual(text.Length, chars);
                Assert.IsTrue(lines >= 1);
            }
        }

        [TestMethod]
        public void VariationSelector_TakesNoRoomAndDrawsNothing()
        {
            RequireFontFor(0x2764);
            Assert.AreEqual(Width("\u2764"), Width("\u2764\uFE0F"), 0.01f);
        }

        [TestMethod]
        public void PathText_ContainsTheAstralGlyph()
        {
            RequireFontFor(0x1F600);
            using var plain = new Drawing.Drawing2D.GraphicsPath();
            plain.AddString("A", new FontFamily("Arial"), (int)FontStyle.Regular, 40f, new PointF(0, 0), StringFormat.GenericTypographic);
            using var withEmoji = new Drawing.Drawing2D.GraphicsPath();
            withEmoji.AddString("A" + Grinning, new FontFamily("Arial"), (int)FontStyle.Regular, 40f, new PointF(0, 0), StringFormat.GenericTypographic);
            Assert.IsTrue(withEmoji.GetBounds().Width > plain.GetBounds().Width + 20f);
        }

        [TestMethod]
        public void RightToLeftRun_KeepsASurrogatePairWhole()
        {
            RequireFontFor(0x1F600);
            using var bmp = new Bitmap(200, 80);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            using var font = MakeFont(30f);
            var rtl = new StringFormat(StringFormatFlags.DirectionRightToLeft);
            g.DrawString("\u05D0" + Grinning + "\u05D1", font, DRIT.Drawing.Brushes.Brushes.Black, new RectangleF(0, 0, 200, 80), rtl);
            bool ink = false;
            for (int y = 0; y < bmp.Height && !ink; y++)
                for (int x = 0; x < bmp.Width && !ink; x++)
                    ink = bmp.GetPixel(x, y).R < 128;
            Assert.IsTrue(ink);
            Assert.AreEqual(Width("\u05D0" + Grinning + "\u05D1"), Width("\u05D1" + Grinning + "\u05D0"), 0.05f);
        }
    }
}
