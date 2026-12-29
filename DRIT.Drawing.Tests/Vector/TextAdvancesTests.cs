using System;
using System.IO;
using System.Linq;
using System.Text;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Metafile;
using DRIT.Drawing.Metafile.Emf.Records.DrawingRecordTypes;
using DRIT.Drawing.Text;
using DRIT.Drawing.Vector;
using DRIT.Drawing.Vector.Commands;
using DRIT.Drawing.Vector.Svg;
using DrawingFont = DRIT.Drawing.Text.Font;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>Text whose characters have advances of their own (the <c>dx</c> array of a text record), in every writer and in the player.</summary>
    [TestClass]
    public class TextAdvancesTests
    {
        private static readonly float[] Spread = { 30f, 30f, 30f, 30f, 30f };

        private static DrawingFont Font(float size = 20f, string family = "Arial") => new DrawingFont(family, size, FontStyle.Regular, GraphicsUnit.Pixel);

        private static byte[] Saved(SvgImage image, ImageFormat format)
        {
            using var stream = new MemoryStream();
            image.Save(stream, format);
            return stream.ToArray();
        }

        private static SvgImage Page(Action<Graphics> draw, int width = 300, int height = 60)
        {
            var image = new SvgImage(width, height, 96f, 96f);
            using (var graphics = image.CreateGraphics())
            {
                draw(graphics);
            }

            return image;
        }

        private static void WordSpread(Graphics g, string text = "Hello", float x = 10, float y = 10)
        {
            using var font = Font();
            using var brush = new SolidBrush(Color.Black);
            g.DrawString(text, font, brush, new RectangleF(x, y, 280, 30), StringFormat.GenericTypographic, text == "Hello" ? Spread : Enumerable.Repeat(30f, text.Length).ToArray());
        }

        private static int[] InkColumns(Bitmap bitmap)
        {
            var columns = new System.Collections.Generic.List<int>();
            for (int x = 0; x < bitmap.Width; x++)
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    if (bitmap.GetPixel(x, y).R < 128) { columns.Add(x); break; }
                }
            }

            return columns.ToArray();
        }

        [TestMethod]
        public void Graphics_DrawString_PlacesEveryCharacterAfterItsAdvance()
        {
            using var bitmap = new Bitmap(300, 60);
            using (var g = Graphics.FromImage(bitmap))
            using (var font = Font())
            using (var brush = new SolidBrush(Color.Black))
            {
                g.Clear(Color.White);
                g.DrawString("III", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, new[] { 100f, 50f, 20f });
            }

            var columns = InkColumns(bitmap);

            // three strokes of "I": at 10, 110 and 160, each a few pixels wide, and nothing between them
            Assert.IsTrue(columns.Any(c => c >= 10 && c < 20), "the first I");
            Assert.IsTrue(columns.Any(c => c >= 110 && c < 120), "the second I, 100 after the first");
            Assert.IsTrue(columns.Any(c => c >= 160 && c < 170), "the third I, 50 after the second");
            Assert.IsFalse(columns.Any(c => c >= 30 && c < 105), "no ink between the first and the second");
            Assert.IsFalse(columns.Any(c => c >= 180), "nothing after the third");
        }

        [TestMethod]
        public void Graphics_DrawString_NeedsOneAdvanceForEveryCharacter()
        {
            using var bitmap = new Bitmap(100, 40);
            using var g = Graphics.FromImage(bitmap);
            using var font = Font();
            using var brush = new SolidBrush(Color.Black);

            Assert.ThrowsException<ArgumentException>(() => g.DrawString("abc", font, brush, new RectangleF(0, 0, 100, 40), null, new[] { 1f, 2f }));
        }

        [TestMethod]
        public void RecordedText_KeepsItsAdvances_InPixelsOfThePage()
        {
            var scene = new VectorScene { Width = 200, Height = 100 };
            using (var recording = new RecordingGraphics(scene, 200, 100))
            using (var font = Font())
            using (var brush = new SolidBrush(Color.Black))
            {
                recording.PageUnit = GraphicsUnit.Point;
                recording.DrawString("ab", font, brush, new RectangleF(0, 0, 100, 50), null, new[] { 12f, 6f });
            }

            var command = scene.Commands.OfType<DrawStringCommand>().Single();

            Assert.AreEqual(16f, command.Advances![0], 0.01f, "12 points are 16 pixels at 96 to the inch");
            Assert.AreEqual(8f, command.Advances![1], 0.01f);
        }

        [TestMethod]
        public void Emf_HoldsTheAdvances_AsTheDxOfOneTextRecord()
        {
            using var image = Page(g => WordSpread(g));

            var records = new MetafileReader().Read(Saved(image, ImageFormat.Emf)).EmfRecords.OfType<EMR_EXTTEXTOUTW>().ToList();

            var text = records.Single();
            Assert.AreEqual(5u, text.EmrText.Chars);
            var dx = Enumerable.Range(0, 5).Select(i => BitConverter.ToInt32(text.EmrText.OutputDx, i * 4)).ToArray();
            CollectionAssert.AreEqual(new[] { 30, 30, 30, 30, 30 }, dx);
        }

        [TestMethod]
        public void Emf_RoundsTheAdvancesWithoutDrift()
        {
            using var image = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("xxxx", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, new[] { 10.4f, 10.4f, 10.4f, 10.4f });
            });

            var text = new MetafileReader().Read(Saved(image, ImageFormat.Emf)).EmfRecords.OfType<EMR_EXTTEXTOUTW>().Single();
            var dx = Enumerable.Range(0, 4).Select(i => BitConverter.ToInt32(text.EmrText.OutputDx, i * 4)).ToArray();

            // positions 10.4, 20.8, 31.2, 41.6 rounded: 10, 21, 31, 42, so the advances are 10, 11, 10, 11 and the sum is 42, not 40
            CollectionAssert.AreEqual(new[] { 10, 11, 10, 11 }, dx);
        }

        [TestMethod]
        public void Wmf_WritesText_AsATextRecordWithItsAdvances()
        {
            using var image = Page(g => WordSpread(g));

            var wmf = Saved(image, ImageFormat.Wmf);
            var records = WmfPlayer.Records(wmf);

            Assert.IsTrue(records.Any(r => r.Function == 0x0A32), "META_EXTTEXTOUT");
            Assert.IsTrue(records.Any(r => r.Function == 0x02FB), "META_CREATEFONTINDIRECT");
            Assert.IsFalse(records.Any(r => r.Function == 0x0F43), "no bitmap for text");
            var text = records.Single(r => r.Function == 0x0A32);
            int p = text.Offset + 6;
            Assert.AreEqual(5, BitConverter.ToInt16(wmf, p + 4));
            Assert.AreEqual("Hello", Encoding.ASCII.GetString(wmf, p + 8, 5));
            int dxAt = p + 8 + 6;
            for (int i = 0; i < 5; i++) Assert.AreEqual(30, BitConverter.ToInt16(wmf, dxAt + i * 2));
        }

        [TestMethod]
        public void Wmf_NegativeAdvance_IsWrittenAsANegativeDx()
        {
            using var image = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("ab", font, brush, new RectangleF(100, 10, 180, 30), StringFormat.GenericTypographic, new[] { -10f, 20f });
            });

            var wmf = Saved(image, ImageFormat.Wmf);
            var text = WmfPlayer.Records(wmf).Single(r => r.Function == 0x0A32);
            int dxAt = text.Offset + 6 + 8 + 2;
            Assert.AreEqual(-10, BitConverter.ToInt16(wmf, dxAt), "the second character is 10 to the left of the first");
            Assert.AreEqual(20, BitConverter.ToInt16(wmf, dxAt + 2));
        }

        [TestMethod]
        public void Wmf_TextThatTheLayoutRectangleCutsOff_IsAPictureWithTheClip()
        {
            using var clipped = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.None };
                g.DrawString("A long line of text that does not fit in the box", font, brush, new RectangleF(10, 10, 60, 30), format);
            });
            var clippedRecords = WmfPlayer.Records(Saved(clipped, ImageFormat.Wmf));
            Assert.IsFalse(clippedRecords.Any(r => r.Function == 0x0A32), "a text record has no clip to the layout rectangle");
            Assert.IsTrue(clippedRecords.Any(r => r.Function == 0x0F43), "the text is a bitmap");

            using var unclipped = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                var format = new StringFormat { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip, Trimming = StringTrimming.None };
                g.DrawString("A long line of text that does not fit in the box", font, brush, new RectangleF(10, 10, 60, 30), format);
            });
            Assert.IsTrue(WmfPlayer.Records(Saved(unclipped, ImageFormat.Wmf)).Any(r => r.Function == 0x0A32), "NoClip: the text is not cut off, so it is text");
        }

        [TestMethod]
        public void Wmf_Text_IsWhereTheDirectDrawingPutsIt()
        {
            using var image = Page(g =>
            {
                g.Clear(Color.White);
                WordSpread(g, "Hello", 10, 12);
            });
            using var direct = new Bitmap(300, 60);
            using (var g = Graphics.FromImage(direct))
            {
                g.Clear(Color.White);
                WordSpread(g, "Hello", 10, 12);
            }

            using var played = WmfPlayer.Render(Saved(image, ImageFormat.Wmf), 300, 60);

            // the same columns of ink, to within a pixel or two (the player draws every character by itself)
            var expected = InkColumns(direct);
            var actual = InkColumns(played);
            Assert.AreEqual(expected.First(), actual.First(), 2);
            Assert.AreEqual(expected.Last(), actual.Last(), 3);
        }

        [TestMethod]
        public void Wmf_RotatedText_IsStillAPicture()
        {
            using var image = Page(g =>
            {
                g.Clear(Color.White);
                g.RotateTransform(20f);
                WordSpread(g, "Hello", 40, 10);
            });

            var records = WmfPlayer.Records(Saved(image, ImageFormat.Wmf));

            Assert.IsFalse(records.Any(r => r.Function == 0x0A32), "a text record cannot be turned");
            Assert.IsTrue(records.Any(r => r.Function == 0x0F43), "the text is a bitmap");
        }

        [TestMethod]
        public void Wmf_TextOfOtherThanOneByteCharacters_IsStillAPicture()
        {
            using var image = Page(g =>
            {
                g.Clear(Color.White);
                WordSpread(g, "H\u0151llo");
            });

            var records = WmfPlayer.Records(Saved(image, ImageFormat.Wmf));

            Assert.IsFalse(records.Any(r => r.Function == 0x0A32));
            Assert.IsTrue(records.Any(r => r.Function == 0x0F43));
        }

        [TestMethod]
        public void Wmf_TextWithoutAdvances_IsPlacedByTheLayoutOfTheLibrary()
        {
            using var image = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("Hello world", font, brush, new RectangleF(10, 10, 280, 30));
            });

            var wmf = Saved(image, ImageFormat.Wmf);
            var text = WmfPlayer.Records(wmf).Where(r => r.Function == 0x0A32).ToList();

            Assert.AreEqual(1, text.Count);
            int p = text[0].Offset + 6;
            Assert.AreEqual(11, BitConverter.ToInt16(wmf, p + 4));
            Assert.IsTrue(BitConverter.ToInt16(wmf, p + 2) is >= 9 and <= 11, "the line starts at the left of the rectangle");
        }

        [TestMethod]
        public void Svg_WritesTheXOfEveryCharacter_InTextMode()
        {
            using var image = Page(g => WordSpread(g));
            using var stream = new MemoryStream();
            image.Save(stream, new SvgEncoderParameters { TextMode = SvgTextMode.Text });
            var svg = Encoding.UTF8.GetString(stream.ToArray());

            StringAssert.Contains(svg, "x=\"10 40 70 100 130\"");
            StringAssert.Contains(svg, ">Hello<");
        }

        [TestMethod]
        public void Svg_ACharacterAboveU10000_HasOnePositionAndBothAdvances()
        {
            // "😀A": the emoji is two UTF-16 units whose advances add up to the width of the emoji (12 + 8)
            const string text = "\U0001F600A";
            using var image = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                g.DrawString(text, font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, new[] { 12f, 8f, 10f });
            });
            using var stream = new MemoryStream();
            image.Save(stream, new SvgEncoderParameters { TextMode = SvgTextMode.Text });
            var svg = Encoding.UTF8.GetString(stream.ToArray());

            StringAssert.Contains(svg, "x=\"10 30\"");
        }

        [TestMethod]
        public void Svg_PositionsOfACharacterAboveU10000_AreReadAsAdvancesOfTheUtf16Units()
        {
            const string text = "\U0001F600A";
            var scene = SvgReader.ReadString(
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"50\">" +
                "<text font-family=\"Arial\" font-size=\"20\"><tspan x=\"100 120\" y=\"30\">" + text + "</tspan></text></svg>");
            var command = scene!.Commands.OfType<DrawStringCommand>().Single();

            Assert.AreEqual(text, command.Text);
            Assert.IsNotNull(command.Advances, "the positions are kept");
            Assert.AreEqual(3, command.Advances!.Count, "one advance for each UTF-16 unit");
            Assert.AreEqual(20f, command.Advances[0], 0.01f, "the whole advance of the emoji");
            Assert.AreEqual(0f, command.Advances[1], 0.01f);
        }

        [TestMethod]
        public void Graphics_DrawString_DrawsACharacterAboveU10000_OnceAndMovesPastBothAdvances()
        {
            using var bitmap = new Bitmap(120, 40);
            using (var g = Graphics.FromImage(bitmap))
            using (var font = Font())
            using (var brush = new SolidBrush(Color.Black))
            {
                g.Clear(Color.White);
                g.DrawString("\U0001F600I", font, brush, new RectangleF(0, 5, 100, 30), StringFormat.GenericTypographic, new[] { 30f, 20f, 10f });
            }

            // the I stands 50 pixels after the start, where both advances of the emoji put it
            var columns = InkColumns(bitmap);
            Assert.IsTrue(columns.Any(c => c >= 50 && c < 60), "the I after both advances");
            Assert.IsFalse(columns.Any(c => c >= 36 && c < 50), "nothing is drawn for the low surrogate after the first advance");
        }

        [TestMethod]
        public void Svg_TextMode_PutsTheBaselineAtTheY_WithNoBaselineShift()
        {
            using var image = Page(g =>
            {
                using var font = Font();
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("Hello", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic);
            });
            using var stream = new MemoryStream();
            image.Save(stream, new SvgEncoderParameters { TextMode = SvgTextMode.Text });
            var svg = Encoding.UTF8.GetString(stream.ToArray());

            Assert.IsFalse(svg.Contains("dominant-baseline"), "y is the baseline, which is what SVG means by it unless told otherwise");
            Assert.IsFalse(svg.Contains("text-anchor"), "a run is placed by its start");
        }

        [TestMethod]
        public void Svg_PathMode_DrawsTheCharactersWhereTheAdvancesPutThem()
        {
            using var image = Page(g =>
            {
                g.Clear(Color.White);
                WordSpread(g, "III");
            });
            using var rendered = image.RenderToBitmap();

            var columns = InkColumns(rendered);

            Assert.IsTrue(columns.Any(c => c >= 10 && c < 20));
            Assert.IsTrue(columns.Any(c => c >= 40 && c < 50), "the second character is 30 after the first");
            Assert.IsTrue(columns.Any(c => c >= 70 && c < 80));
        }

        [TestMethod]
        public void Player_KeepsTheAdvancesOfARecordThatSpacesTheLettersApart()
        {
            using var image = Page(g => WordSpread(g));
            var emf = Saved(image, ImageFormat.Emf);

            var scene = MetafilePlayer.Play(emf).Scene;
            var strings = scene.Commands.OfType<DrawStringCommand>().ToList();

            Assert.AreEqual(1, strings.Count, "one string, not one for every letter");
            Assert.AreEqual("Hello", strings[0].Text);
            Assert.IsNotNull(strings[0].Advances);
            Assert.AreEqual(30f, strings[0].Advances![0], 0.6f);
        }

        [TestMethod]
        public void Player_DropsTheAdvances_WhenTheFontDoesTheSame()
        {
            // the advances that the font itself gives, rounded to whole pixels as a device does
            using var font = Font(20f);
            var natural = GlyphRun.FromText("Hello", font, 20f, new PointF(0, 0)).AdvanceWidths;
            var rounded = natural.Select(a => (float)Math.Round(a)).ToArray();
            using var image = Page(g =>
            {
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("Hello", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, rounded);
            });

            var scene = MetafilePlayer.Play(Saved(image, ImageFormat.Emf)).Scene;
            var command = scene.Commands.OfType<DrawStringCommand>().Single();

            Assert.IsNull(command.Advances, "the line follows the font, so it is a plain string; the font gives " + string.Join(",", natural) + " and the record " + (command.Advances == null ? "" : string.Join(",", command.Advances)));
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(60)]
        [DataRow(300)]
        [DataRow(2400)]
        public void Player_DropsTheAdvancesThatTheFontDoes_AtEveryScaleOfTheOutput(int width)
        {
            using var font = Font(20f);
            var natural = GlyphRun.FromText("Hello", font, 20f, new PointF(0, 0)).AdvanceWidths;
            var rounded = natural.Select(a => (float)Math.Round(a)).ToArray();
            using var image = Page(g =>
            {
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("Hello", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, rounded);
            });

            var scene = MetafilePlayer.Play(Saved(image, ImageFormat.Emf), new MetafilePlaybackOptions { TargetWidth = width }).Scene;

            Assert.IsNull(scene.Commands.OfType<DrawStringCommand>().Single().Advances);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(60)]
        [DataRow(300)]
        [DataRow(2400)]
        public void Player_KeepsTheAdvancesThatTheFontDoesNot_AtEveryScaleOfTheOutput(int width)
        {
            // a record that is 6 % wider than the font: more than the rounding of a device, however large or small the picture is drawn
            using var font = Font(20f);
            var natural = GlyphRun.FromText("Hello World", font, 20f, new PointF(0, 0)).AdvanceWidths;
            var wider = natural.Select(a => (float)Math.Round(a * 1.06)).ToArray();
            using var image = Page(g =>
            {
                using var brush = new SolidBrush(Color.Black);
                g.DrawString("Hello World", font, brush, new RectangleF(10, 10, 280, 30), StringFormat.GenericTypographic, wider);
            });

            var scene = MetafilePlayer.Play(Saved(image, ImageFormat.Emf), new MetafilePlaybackOptions { TargetWidth = width }).Scene;

            Assert.IsNotNull(scene.Commands.OfType<DrawStringCommand>().Single().Advances);
        }
    }
}
