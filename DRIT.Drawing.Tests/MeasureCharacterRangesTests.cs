using System;
using System.Linq;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;
using DrawingFont = DRIT.Drawing.Text.Font;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Graphics.MeasureCharacterRanges. The shape of the result (one rectangle per line, validation, empty cases) follows
    /// System.Drawing 8.0; the pixel edges follow this library's own text layout.
    /// </summary>
    [TestClass]
    public class MeasureCharacterRangesTests
    {
        private static StringFormat Format(params CharacterRange[] ranges)
        {
            var sf = new StringFormat();
            sf.SetMeasurableCharacterRanges(ranges);
            return sf;
        }

        private static Graphics Create(out Bitmap bmp)
        {
            bmp = new Bitmap(400, 300);
            bmp.SetResolution(96, 96);
            return Graphics.FromImage(bmp);
        }

        private static RectangleF Bounds(Region region, Graphics g) => region.GetBounds(g);

        [TestMethod]
        public void Ranges_OnOneLine_FollowEachOtherLeftToRight()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var regions = g.MeasureCharacterRanges("Hello World, this is a test", font, new RectangleF(10, 20, 600, 200),
                    Format(new CharacterRange(0, 5), new CharacterRange(5, 1), new CharacterRange(6, 5)));
                Assert.AreEqual(3, regions.Length);
                var hello = Bounds(regions[0], g);
                var space = Bounds(regions[1], g);
                var world = Bounds(regions[2], g);
                Assert.AreEqual(hello.Right, space.Left, 0.01f, "the ranges touch");
                Assert.AreEqual(space.Right, world.Left, 0.01f);
                Assert.AreEqual(hello.Top, world.Top, 0.01f);
                Assert.AreEqual(hello.Height, world.Height, 0.01f);
                Assert.AreEqual(20f, hello.Top, 1.0f, "the first line starts at the top of the layout rectangle");
                Assert.IsTrue(hello.Height >= font.GetHeight(g) - 1f);
            }
        }

        [TestMethod]
        public void Range_WidthEqualsTheMeasuredWidthOfTheSameText()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var regions = g.MeasureCharacterRanges("Hello World", font, new RectangleF(0, 0, 600, 100), Format(new CharacterRange(0, 5)));
                // the typographic format measures the glyph advances without the side padding of the default format
                var measured = g.MeasureString("Hello", font, new SizeF(600, 100), StringFormat.GenericTypographic).Width;
                // the bounds of a region that has been combined are whole pixels, which can add up to a pixel on each side
                Assert.AreEqual(measured, Bounds(regions[0], g).Width, 1.0f);
            }
        }

        [TestMethod]
        public void Range_AcrossAWrap_HasOneRectanglePerLine()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var regions = g.MeasureCharacterRanges("Hello World, this is a test", font, new RectangleF(10, 20, 120, 200),
                    Format(new CharacterRange(0, 27)));
                var bounds = Bounds(regions[0], g);
                float lineHeight = font.GetHeight(g);
                Assert.IsTrue(bounds.Height >= 2f * lineHeight - 1f, "the text wraps in 120 pixels");
                Assert.IsTrue(bounds.Left >= 10f - 0.01f && bounds.Right <= 130f + 0.5f, "inside the layout width");
                Assert.IsTrue(regions[0].IsVisible(new PointF(bounds.Left + 2f, bounds.Top + lineHeight / 2f)), "first line");
                Assert.IsTrue(regions[0].IsVisible(new PointF(bounds.Left + 2f, bounds.Top + lineHeight * 1.5f)), "second line");
                Assert.IsFalse(regions[0].IsVisible(new PointF(bounds.Right - 1f, bounds.Bottom - 1f)) && bounds.Height > 3f * lineHeight, "the last line is shorter than the box");
            }
        }

        [TestMethod]
        public void Range_AfterANewline_IsOnTheNextLine()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var regions = g.MeasureCharacterRanges("ab\ncd", font, new RectangleF(0, 0, 300, 100),
                    Format(new CharacterRange(0, 2), new CharacterRange(3, 2)));
                var first = Bounds(regions[0], g);
                var second = Bounds(regions[1], g);
                Assert.AreEqual(first.Left, second.Left, 0.01f);
                Assert.AreEqual(first.Bottom, second.Top, 1.0f);
            }
        }

        [TestMethod]
        public void CenterAlignment_MovesTheRectangles()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var near = Format(new CharacterRange(0, 5));
                var center = Format(new CharacterRange(0, 5));
                center.Alignment = StringAlignment.Center;
                var rect = new RectangleF(0, 0, 300, 100);
                var left = Bounds(g.MeasureCharacterRanges("Hello", font, rect, near)[0], g);
                var middle = Bounds(g.MeasureCharacterRanges("Hello", font, rect, center)[0], g);
                Assert.IsTrue(middle.Left > left.Left + 50f);
                Assert.AreEqual(150f, middle.Left + middle.Width / 2f, 1.0f);
            }
        }

        [TestMethod]
        public void EmptyCases_MatchSystemDrawing()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f))
            {
                var rect = new RectangleF(0, 0, 200, 50);
                Assert.AreEqual(0, g.MeasureCharacterRanges("", font, rect, Format(new CharacterRange(0, 1))).Length);
                Assert.AreEqual(0, g.MeasureCharacterRanges(null!, font, rect, Format(new CharacterRange(0, 1))).Length);
                Assert.AreEqual(0, g.MeasureCharacterRanges("Hello", font, rect, Format()).Length, "no ranges, no regions");

                var zero = g.MeasureCharacterRanges("Hello World", font, rect, Format(new CharacterRange(0, 0), new CharacterRange(11, 0), new CharacterRange(12, 0)));
                Assert.AreEqual(3, zero.Length);
                foreach (var region in zero) Assert.IsTrue(region.IsEmpty(g), "a zero length range is empty");
            }
        }

        [TestMethod]
        public void InvalidRanges_AreRejected()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f))
            {
                var rect = new RectangleF(0, 0, 200, 50);
                foreach (var range in new[] { new CharacterRange(-1, 3), new CharacterRange(0, 50), new CharacterRange(5, 7), new CharacterRange(11, 1), new CharacterRange(100, 2) })
                {
                    var sf = Format(range);
                    Assert.ThrowsException<ArgumentException>(() => g.MeasureCharacterRanges("Hello World", font, rect, sf), range.First + "," + range.Length);
                }
                Assert.AreEqual(1, g.MeasureCharacterRanges("Hello World", font, rect, Format(new CharacterRange(5, 6))).Length, "the range may end exactly at the end of the text");
                try { g.MeasureCharacterRanges("Hello", font, rect, null!); Assert.Fail("a null format must be rejected"); }
                catch (ArgumentException) { }
            }
        }

        [TestMethod]
        public void OverlappingRanges_AreMeasuredIndependently()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            using (var font = new DrawingFont("Arial", 12f))
            {
                var regions = g.MeasureCharacterRanges("Hello World", font, new RectangleF(0, 0, 300, 50),
                    Format(new CharacterRange(0, 3), new CharacterRange(1, 4)));
                var a = Bounds(regions[0], g);
                var b = Bounds(regions[1], g);
                Assert.IsTrue(b.Left > a.Left && b.Left < a.Right, "the second range starts inside the first");
                Assert.IsTrue(b.Right > a.Right);
            }
        }

        [TestMethod]
        public void MoreThanThirtyTwoRanges_CannotBeSet()
        {
            var many = Enumerable.Range(0, 33).Select(i => new CharacterRange(i, 1)).ToArray();
            Assert.ThrowsException<OverflowException>(() => new StringFormat().SetMeasurableCharacterRanges(many));
            new StringFormat().SetMeasurableCharacterRanges(many.Take(32).ToArray());
        }

        [TestMethod]
        public void Region_UnionOfAnEmptyRegionAndARectangle_HasThatRectangleAsBounds()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                var region = new Region();
                region.MakeEmpty();
                region.Union(new RectangleF(5, 6, 7, 8));
                Assert.AreEqual(new RectangleF(5, 6, 7, 8), region.GetBounds(g));
            }
        }
    }
}
