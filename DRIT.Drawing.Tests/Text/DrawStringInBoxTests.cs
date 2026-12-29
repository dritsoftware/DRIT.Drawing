using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>DrawString with a layout rectangle: padding, clipping, NoClip, trimming and LineLimit.</summary>
    [TestClass]
    public class DrawStringInBoxTests
    {
        private const string Sentence = "The quick brown fox jumps over the lazy dog and keeps running through the long grass";
        private const string Path = @"C:\Users\someone\Documents\Reports\2026\annual-summary-final.docx";

        private static (int Left, int Top, int Right, int Bottom) Draw(string text, RectangleF box, StringFormat? format, float emSize = 16f)
        {
            using var bmp = new Bitmap(300, 200);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            using var family = FontFamily.GenericSansSerif;
            using var font = new Drawing.Text.Font(family, emSize, FontStyle.Regular, GraphicsUnit.Pixel);
            g.DrawString(text, font, DRIT.Drawing.Brushes.Brushes.Black, box, format);

            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R < 200)
                    {
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
                }
            return (left, top, right, bottom);
        }

        private static StringFormat Format(StringFormatFlags flags, StringTrimming trimming = StringTrimming.None)
        {
            var sf = new StringFormat(flags);
            sf.Trimming = trimming;
            return sf;
        }

        [TestMethod]
        public void DefaultFormat_KeepsASixthOfAnEmClearAtTheLeftEdge()
        {
            var ink = Draw("Hello", new RectangleF(50, 20, 200, 40), null);
            Assert.IsTrue(ink.Left >= 50 + 16f / 6f - 1.5f, $"ink starts at {ink.Left}");
        }

        [TestMethod]
        public void TypographicFormat_StartsAtTheLeftEdge()
        {
            var ink = Draw("Hello", new RectangleF(50, 20, 200, 40), StringFormat.GenericTypographic);
            Assert.IsTrue(ink.Left <= 50 + 3, $"ink starts at {ink.Left}");
        }

        [TestMethod]
        public void SingleLineWiderThanTheRectangle_IsClippedAtTheRectangle()
        {
            var ink = Draw(Path, new RectangleF(20, 20, 100, 30), Format(StringFormatFlags.NoWrap));
            Assert.IsTrue(ink.Right <= 120, $"ink reaches {ink.Right}");
        }

        [TestMethod]
        public void NoClipFlag_LetsTextRunPastTheRectangle()
        {
            var ink = Draw(Path, new RectangleF(20, 20, 100, 30), Format(StringFormatFlags.NoWrap | StringFormatFlags.NoClip));
            Assert.IsTrue(ink.Right > 140, $"ink reaches {ink.Right}");
        }

        [TestMethod]
        public void WrappedTextTallerThanTheRectangle_IsClippedAtTheBottom()
        {
            var ink = Draw(Sentence, new RectangleF(20, 20, 150, 40), Format(0));
            Assert.IsTrue(ink.Bottom <= 60, $"ink reaches {ink.Bottom}");
        }

        [TestMethod]
        public void LineLimit_DrawsOnlyWholeLines()
        {
            // pitch is about 18 px: a 50 px box holds two whole lines and 14 px of a third
            var limited = Draw(Sentence, new RectangleF(20, 20, 150, 50), Format(StringFormatFlags.LineLimit));
            var clipped = Draw(Sentence, new RectangleF(20, 20, 150, 50), Format(0));
            Assert.IsTrue(limited.Bottom < clipped.Bottom, $"limited {limited.Bottom}, clipped {clipped.Bottom}");
            Assert.IsTrue(limited.Bottom <= 20 + 2 * 19, $"limited reaches {limited.Bottom}");
        }

        [TestMethod]
        [DataRow(StringTrimming.Character)]
        [DataRow(StringTrimming.Word)]
        [DataRow(StringTrimming.EllipsisCharacter)]
        [DataRow(StringTrimming.EllipsisWord)]
        [DataRow(StringTrimming.EllipsisPath)]
        public void TrimmedSingleLine_StaysInsideTheRectangle(StringTrimming trimming)
        {
            var ink = Draw(Path, new RectangleF(20, 20, 150, 30), Format(StringFormatFlags.NoWrap | StringFormatFlags.NoClip, trimming));
            Assert.IsTrue(ink.Right <= 170, $"{trimming}: ink reaches {ink.Right}");
            Assert.IsTrue(ink.Right >= 120, $"{trimming}: ink only reaches {ink.Right}");
        }

        [TestMethod]
        public void TrimmingNone_WithNoClip_DrawsTheWholeLine()
        {
            var ink = Draw(Path, new RectangleF(20, 20, 150, 30), Format(StringFormatFlags.NoWrap | StringFormatFlags.NoClip));
            Assert.IsTrue(ink.Right > 200, $"ink reaches {ink.Right}");
        }

        [TestMethod]
        public void WrappedTextWithTrimming_DropsLinesThatDoNotFit()
        {
            var trimmed = Draw(Sentence, new RectangleF(20, 20, 150, 40), Format(StringFormatFlags.NoClip, StringTrimming.EllipsisWord));
            var untrimmed = Draw(Sentence, new RectangleF(20, 20, 150, 40), Format(StringFormatFlags.NoClip));
            Assert.IsTrue(trimmed.Bottom < untrimmed.Bottom, $"trimmed {trimmed.Bottom}, untrimmed {untrimmed.Bottom}");
            Assert.IsTrue(trimmed.Bottom <= 20 + 40, $"trimmed reaches {trimmed.Bottom}");
        }

        [TestMethod]
        public void Ellipsis_IsAddedOnlyWhenTextIsCut()
        {
            var shortText = Draw("Short", new RectangleF(20, 20, 150, 30), Format(StringFormatFlags.NoWrap, StringTrimming.EllipsisCharacter));
            var plain = Draw("Short", new RectangleF(20, 20, 150, 30), Format(StringFormatFlags.NoWrap));
            Assert.AreEqual(plain, shortText);
        }

        [TestMethod]
        public void CenteredTextInsideATallBox_IsVerticallyCentred()
        {
            var sf = Format(0);
            sf.LineAlignment = StringAlignment.Center;
            var ink = Draw("Hello", new RectangleF(20, 20, 200, 100), sf);
            int middle = (ink.Top + ink.Bottom) / 2;
            Assert.IsTrue(Math.Abs(middle - 70) <= 4, $"ink middle at {middle}");
        }

        [TestMethod]
        public void PathText_TakesTheEmSizeInWorldUnits()
        {
            using var family = FontFamily.GenericSansSerif;
            using var path = new DRIT.Drawing.Drawing2D.GraphicsPath();
            path.AddString("H", family, (int)FontStyle.Regular, 100f, new PointF(0, 0), StringFormat.GenericTypographic);

            // a capital letter is about 0.7 em tall, so 100 world units give about 70, not the 93 of a 100 point font at 96 dpi
            RectangleF bounds = path.GetBounds();
            Assert.IsTrue(bounds.Height > 60f && bounds.Height < 80f, $"height {bounds.Height}");
        }

        private static byte[] Pixels(float x, float y, TextRenderingHint hint)
        {
            using var bmp = new Bitmap(120, 30);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.White);
            g.TextRenderingHint = hint;
            using var family = FontFamily.GenericSansSerif;
            using var font = new Drawing.Text.Font(family, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            g.DrawString("IlIlHnHn", font, DRIT.Drawing.Brushes.Brushes.Black, new PointF(x, y), StringFormat.GenericTypographic);
            var bytes = new byte[bmp.Width * bmp.Height];
            for (int j = 0; j < bmp.Height; j++)
                for (int i = 0; i < bmp.Width; i++)
                    bytes[j * bmp.Width + i] = bmp.GetPixel(i, j).R;
            return bytes;
        }

        [TestMethod]
        [DataRow(TextRenderingHint.AntiAliasGridFit)]
        [DataRow(TextRenderingHint.SingleBitPerPixelGridFit)]
        public void GridFitHints_GiveTheSamePixelsForPositionsInTheSamePixel(TextRenderingHint hint)
        {
            CollectionAssert.AreEqual(Pixels(10.0f, 5.0f, hint), Pixels(10.2f, 5.3f, hint));
        }

        [TestMethod]
        public void AntiAliasHint_FollowsTheFractionalPosition()
        {
            CollectionAssert.AreNotEqual(Pixels(10.0f, 5.0f, TextRenderingHint.AntiAlias), Pixels(10.5f, 5.5f, TextRenderingHint.AntiAlias));
        }
    }
}
