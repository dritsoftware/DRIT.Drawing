using System;
using System.Linq;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DrawingPen = DRIT.Drawing.Pens.Pen;
using DrawingSolidBrush = DRIT.Drawing.Brushes.SolidBrush;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Hit testing, region bounds and the clip of <see cref="Graphics"/> follow GDI+: a region covers whole pixels (a rectangle covers the pixel when its top
    /// left corner is inside the rectangle with the edges rounded to 1/16), a point hits the pixel it is rounded to, the bounds of a combination are
    /// pixel bounds and the clip is kept in world coordinates. Expected values were recorded from System.Drawing.Common 8.0 on a 96 dpi, 100 x 100 bitmap.
    /// </summary>
    [TestClass]
    public class RegionAndClipCompatibilityTests
    {
        private static Graphics Create(out Bitmap bmp)
        {
            bmp = new Bitmap(100, 100);
            bmp.SetResolution(96, 96);
            return Graphics.FromImage(bmp);
        }

        private static void AreEqual(RectangleF expected, RectangleF actual)
        {
            Assert.AreEqual(expected.X, actual.X, 0.01f, "X of " + actual);
            Assert.AreEqual(expected.Y, actual.Y, 0.01f, "Y of " + actual);
            Assert.AreEqual(expected.Width, actual.Width, 0.01f, "Width of " + actual);
            Assert.AreEqual(expected.Height, actual.Height, 0.01f, "Height of " + actual);
        }

        // the visible pixels along a row, one character per sample ('#' visible)
        private static string Row(Region r, float y, float x0, float x1, float step)
        {
            var sb = new System.Text.StringBuilder();
            for (float x = x0; x <= x1 + 1e-4f; x += step) sb.Append(r.IsVisible(x, y) ? '#' : '.');
            return sb.ToString();
        }

        // ── points ──────────────────────────────────────────────────────────

        [TestMethod]
        public void RegionPoint_HitsThePixelItIsRoundedTo()
        {
            // a rectangle (10.3, 10.3, 3, 3) covers the pixels 11..13; a point is rounded to the nearest pixel
            var r = new Region(new RectangleF(10.3f, 10.3f, 3, 3));
            Assert.AreEqual("..######....", Row(r, 12, 9.5f, 15f, 0.5f));
            Assert.IsFalse(r.IsVisible(12f, 10f));
            Assert.IsTrue(r.IsVisible(12f, 10.5f));
            Assert.IsTrue(r.IsVisible(12f, 13f));
            Assert.IsFalse(r.IsVisible(12f, 13.5f));
        }

        [TestMethod]
        public void RegionPoint_OfAnIntegerRectangle()
        {
            var r = new Region(new RectangleF(10, 10, 3, 3));
            Assert.AreEqual(".######....", Row(r, 11, 9f, 14f, 0.5f));
        }

        [TestMethod]
        public void RegionPoint_OfAPath_UsesThePixelRule()
        {
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(new RectangleF(10.3f, 10.3f, 3, 3));
                var r = new Region(path);
                Assert.AreEqual("..######...", Row(r, 12, 9.5f, 14.5f, 0.5f));
            }
        }

        [TestMethod]
        public void RegionPoint_OfAThinRectangle_StillHitsAPixel()
        {
            // 10 .. 10.4 covers the pixel 10 although it is narrower than a pixel
            var thin = new Region(new RectangleF(10, 10, 0.4f, 50));
            Assert.IsTrue(thin.IsVisible(10.1f, 20f));
            Assert.IsTrue(thin.IsVisible(new RectangleF(5, 20, 10, 1)));
        }

        // ── bounds and emptiness ────────────────────────────────────────────

        [TestMethod]
        public void RegionBounds_OfInfiniteAndEmptyRegions()
        {
            AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), new Region().GetBounds());
            var e = new Region();
            e.MakeEmpty();
            AreEqual(RectangleF.Empty, e.GetBounds());
            Assert.IsTrue(e.IsEmpty());
        }

        [TestMethod]
        public void RegionBounds_OfASingleShapeAreExact_OfACombinationWholePixels()
        {
            AreEqual(new RectangleF(1.5f, 2.5f, 5, 6), new Region(new RectangleF(1.5f, 2.5f, 5, 6)).GetBounds());

            var u = new Region(new RectangleF(1.5f, 2.5f, 5, 6));
            u.Union(new RectangleF(1.5f, 2.5f, 5, 6));
            AreEqual(new RectangleF(2, 3, 5, 6), u.GetBounds());

            using (var path = new GraphicsPath())
            {
                path.AddEllipse(10.2f, 10.2f, 20.5f, 20.5f);
                AreEqual(new RectangleF(10.2f, 10.2f, 20.5f, 20.5f), new Region(path).GetBounds());
            }
        }

        [TestMethod]
        public void RegionBounds_OfExcludeComplementIntersectAndXor_AreTight()
        {
            var ring = new Region(new RectangleF(0, 0, 100, 100));
            ring.Exclude(new RectangleF(25, 25, 50, 50));
            AreEqual(new RectangleF(0, 0, 100, 100), ring.GetBounds());
            Assert.IsFalse(ring.IsEmpty(), "a ring is not empty although the centre of its bounds is outside it");

            var top = new Region(new RectangleF(0, 0, 50, 50));
            top.Exclude(new RectangleF(0, 0, 50, 25));
            AreEqual(new RectangleF(0, 25, 50, 25), top.GetBounds());

            var complement = new Region(new RectangleF(0, 0, 50, 50));
            complement.Complement(new RectangleF(25, 25, 50, 50));
            AreEqual(new RectangleF(25, 25, 50, 50), complement.GetBounds());

            var disjoint = new Region(new RectangleF(0, 0, 50, 50));
            disjoint.Intersect(new RectangleF(60, 60, 5, 5));
            AreEqual(RectangleF.Empty, disjoint.GetBounds());
            Assert.IsTrue(disjoint.IsEmpty());

            var same = new Region(new RectangleF(0, 0, 50, 50));
            same.Xor(new RectangleF(0, 0, 50, 50));
            AreEqual(RectangleF.Empty, same.GetBounds());
            Assert.IsTrue(same.IsEmpty());

            var all = new Region(new RectangleF(0, 0, 50, 50));
            all.Exclude(new RectangleF(-5, -5, 100, 100));
            Assert.IsTrue(all.IsEmpty());

            var xorRing = new Region(new RectangleF(0, 0, 50, 50));
            xorRing.Xor(new RectangleF(10, 10, 30, 30));
            AreEqual(new RectangleF(0, 0, 50, 50), xorRing.GetBounds());
            Assert.IsFalse(xorRing.IsEmpty());
        }

        [TestMethod]
        public void RegionBounds_OfUnionOfTwoRectangles_IsNotEmptyWhenTheCentreIsOutside()
        {
            var u = new Region(new RectangleF(0, 0, 10, 10));
            u.Union(new RectangleF(40, 40, 10, 10));
            AreEqual(new RectangleF(0, 0, 50, 50), u.GetBounds());
            Assert.IsFalse(u.IsEmpty());
        }

        [TestMethod]
        public void RegionBounds_WithAnInfiniteOperand()
        {
            var cut = new Region();
            cut.Exclude(new RectangleF(0, 0, 10, 10));
            AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), cut.GetBounds());
            Assert.IsFalse(cut.IsInfinite());

            var inside = new Region();
            inside.Intersect(new RectangleF(5, 5, 10, 10));
            AreEqual(new RectangleF(5, 5, 10, 10), inside.GetBounds());

            var everything = new Region(new RectangleF(5, 5, 10, 10));
            everything.Union(new Region());
            Assert.IsTrue(everything.IsInfinite());
            AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), everything.GetBounds());
        }

        [TestMethod]
        public void RegionEmpty_ARectangleWithoutAPixel()
        {
            Assert.IsTrue(new Region(new RectangleF(5, 5, 0, 10)).IsEmpty());
            Assert.IsTrue(new Region(new RectangleF(5, 5, 0.01f, 10)).IsEmpty());
            Assert.IsTrue(new Region(new RectangleF(5.2f, 5, 0.1f, 10)).IsEmpty(), "both edges round up to the pixel 6");

            var u = new Region(new RectangleF(5.2f, 5, 0.1f, 10));
            u.Union(new RectangleF(50, 50, 1, 1));
            Assert.IsFalse(u.IsEmpty());
            AreEqual(new RectangleF(50, 50, 1, 1), u.GetBounds());
        }

        [TestMethod]
        public void RegionRectangles_WithANegativeSize_AreNormalizedByACombination()
        {
            var neg = new Region(new RectangleF(20, 20, -10, -10));
            Assert.IsTrue(neg.IsEmpty());
            Assert.IsFalse(neg.IsVisible(15f, 15f));

            var intersect = new Region(new RectangleF(0, 0, 50, 50));
            intersect.Intersect(new RectangleF(30, 30, -20, -20));
            AreEqual(new RectangleF(10, 10, 20, 20), intersect.GetBounds());
            Assert.IsTrue(intersect.IsVisible(20f, 20f));
            Assert.IsFalse(intersect.IsVisible(40f, 40f));

            var union = new Region(new RectangleF(0, 0, 5, 5));
            union.Union(new RectangleF(30, 30, -10, -10));
            AreEqual(new RectangleF(0, 0, 30, 30), union.GetBounds());
            Assert.IsTrue(union.IsVisible(25f, 25f));
        }

        // ── rectangle tests ─────────────────────────────────────────────────

        [TestMethod]
        public void RegionRectangleVisibility()
        {
            var r = new Region(new RectangleF(10, 10, 10, 10));
            Assert.IsFalse(r.IsVisible(new RectangleF(0, 0, 10, 10)), "touching is not overlapping");
            Assert.IsTrue(r.IsVisible(new RectangleF(10, 10, 10, 10)));
            Assert.IsTrue(r.IsVisible(new RectangleF(9.99f, 9.99f, 10, 10)), "9.99 rounds to 10");
            Assert.IsFalse(r.IsVisible(new RectangleF(14, 14, 0, 0)));
            Assert.IsFalse(r.IsVisible(new RectangleF(14, 14, -5, -5)), "a negative size is empty for a region");
            Assert.IsFalse(r.IsVisible(new RectangleF(50, 50, 10, 10)));
            Assert.IsFalse(r.IsVisible(new RectangleF(0.1f, 0.1f, 0.2f, 0.2f)));
        }

        [TestMethod]
        public void RegionRectangleVisibility_InARing()
        {
            var ring = new Region(new RectangleF(0, 0, 100, 100));
            ring.Exclude(new RectangleF(25, 25, 50, 50));
            Assert.IsFalse(ring.IsVisible(new RectangleF(40, 40, 10, 10)));
            Assert.IsTrue(ring.IsVisible(new RectangleF(10, 10, 1, 1)));
            Assert.IsFalse(ring.IsVisible(new RectangleF(30, 30, 5, 5)));
        }

        [TestMethod]
        public void RegionVisibility_IgnoresTheGraphicsTransform()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.TranslateTransform(5, 0);
                var r = new Region(new RectangleF(10, 10, 10, 10));
                Assert.IsFalse(r.IsVisible(7f, 15f, g));
                Assert.IsTrue(r.IsVisible(14f, 15f, g));
                AreEqual(new RectangleF(10, 10, 10, 10), r.GetBounds(g));
            }
        }

        // ── scans ───────────────────────────────────────────────────────────

        [TestMethod]
        public void RegionScans_AreWholePixelRectangles()
        {
            var one = new Region(new RectangleF(1.5f, 2.5f, 5, 6));
            var scans = one.GetRegionScans(new Matrix());
            Assert.AreEqual(1, scans.Length);
            AreEqual(new RectangleF(2, 3, 5, 6), scans[0]);

            var two = new Region(new RectangleF(1.5f, 2.5f, 5, 6));
            two.Union(new RectangleF(20, 20, 3, 3));
            var s2 = two.GetRegionScans(new Matrix());
            Assert.AreEqual(2, s2.Length);
            AreEqual(new RectangleF(2, 3, 5, 6), s2[0]);
            AreEqual(new RectangleF(20, 20, 3, 3), s2[1]);
        }

        [TestMethod]
        public void RegionScans_OfAnEllipse_AreOneRectanglePerRow()
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(0, 0, 8, 6);
                var scans = new Region(path).GetRegionScans(new Matrix());
                AreEqual(new RectangleF(2, 1, 5, 1), scans[0]);
                AreEqual(new RectangleF(1, 2, 7, 1), scans[1]);
                AreEqual(new RectangleF(0, 3, 8, 1), scans[2]);
                AreEqual(new RectangleF(1, 4, 7, 1), scans[3]);
                AreEqual(new RectangleF(2, 5, 5, 1), scans[4]);
            }
        }

        [TestMethod]
        public void RegionScans_OfTheInfiniteRegion_IgnoreTheMatrix()
        {
            using (var m = new Matrix(1, 0, 0, 1, 5, 6))
            {
                var scans = new Region().GetRegionScans(m);
                Assert.AreEqual(1, scans.Length);
                AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), scans[0]);
            }
        }

        [TestMethod]
        public void RegionTransform_OfARectangleUnderARotation_IsAPolygon()
        {
            var r = new Region(new RectangleF(0, 0, 20, 10));
            using (var m = new Matrix())
            {
                m.Rotate(45);
                r.Transform(m);
            }

            // the corner (20, 0) is at about (14.1, 14.1) and (0, 10) at (-7.1, 7.1): a box would cover (0, 14) as well
            Assert.IsTrue(r.IsVisible(10f, 12f));
            Assert.IsFalse(r.IsVisible(-5f, 1f));
            Assert.IsFalse(r.IsVisible(20f, 2f));
        }

        // ── Graphics ────────────────────────────────────────────────────────

        [TestMethod]
        public void GraphicsClip_OfANewGraphics_IsInfinite_AndTheVisibleBoundsAreTheSurface()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), g.ClipBounds);
                AreEqual(new RectangleF(0, 0, 100, 100), g.VisibleClipBounds);
                Assert.IsFalse(g.IsClipEmpty);
                Assert.IsFalse(g.IsVisibleClipEmpty);
                Assert.IsTrue(g.Clip.IsInfinite(g));
            }
        }

        [TestMethod]
        public void GraphicsClip_RectangleEdgesAreRoundedToPixels_AndKeptInWorldCoordinates()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(10.3f, 10.3f, 20, 20));
                AreEqual(new RectangleF(11, 11, 20, 20), g.ClipBounds);
                AreEqual(new RectangleF(11, 11, 20, 20), g.VisibleClipBounds);

                g.TranslateTransform(5, 5);
                AreEqual(new RectangleF(6, 6, 20, 20), g.ClipBounds);

                g.ScaleTransform(2, 2);
                AreEqual(new RectangleF(3, 3, 10, 10), g.ClipBounds);

                g.ResetTransform();
                g.ResetClip();
                AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), g.ClipBounds);
            }
        }

        [TestMethod]
        public void GraphicsVisibleClipBounds_UnderATransform_AreTheSurfaceInWorldCoordinates()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.TranslateTransform(7, 3);
                g.ScaleTransform(2, 3);
                var v = g.VisibleClipBounds;
                AreEqual(new RectangleF(-3.5f, -1f, 50f, 33.333f), v);
            }
        }

        [TestMethod]
        public void GraphicsSetClip_UnderATransform_IsMappedThroughIt()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.TranslateTransform(5, 5);
                g.SetClip(new RectangleF(0, 0, 10, 10));
                g.ResetTransform();
                AreEqual(new RectangleF(5, 5, 10, 10), g.ClipBounds);
                g.ResetClip();

                g.TranslateTransform(5, 5);
                g.SetClip(new Region(new RectangleF(0, 0, 10, 10)), CombineMode.Replace);
                g.ResetTransform();
                AreEqual(new RectangleF(5, 5, 10, 10), g.ClipBounds);
                g.ResetClip();

                g.TranslateTransform(5, 5);
                using (var ellipse = new GraphicsPath())
                {
                    ellipse.AddEllipse(0, 0, 10, 10);
                    g.SetClip(ellipse);
                }

                g.ResetTransform();
                AreEqual(new RectangleF(5, 6, 10, 9), g.ClipBounds);
            }
        }

        [TestMethod]
        public void GraphicsClip_ReadBack_IsInWorldCoordinates()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(10, 10, 20, 20));
                g.TranslateTransform(5, 5);
                AreEqual(new RectangleF(5, 5, 20, 20), g.Clip.GetBounds(g));

                g.ResetTransform();
                g.ResetClip();
                g.TranslateTransform(5, 5);
                Assert.IsTrue(g.Clip.IsInfinite(g));
            }
        }

        [TestMethod]
        public void GraphicsSetClip_WithANegativeSize_IsTheNormalizedRectangle()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(20, 20, -10, -10));
                AreEqual(new RectangleF(10, 10, 10, 10), g.ClipBounds);
                Assert.IsFalse(g.IsClipEmpty);
            }
        }

        [TestMethod]
        public void GraphicsTranslateClip_MovesTheClipByTheOffsetInWorldCoordinates()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(10, 10, 20, 20));
                g.TranslateTransform(2, 0);
                g.ScaleTransform(2, 2);
                g.TranslateClip(3, 1);
                AreEqual(new RectangleF(7, 6, 10, 10), g.ClipBounds);
            }
        }

        [TestMethod]
        public void GraphicsClip_IntersectAndExclude()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.IntersectClip(new RectangleF(10, 10, 20, 20));
                g.IntersectClip(new RectangleF(40, 40, 5, 5));
                AreEqual(RectangleF.Empty, g.ClipBounds);
                Assert.IsTrue(g.IsClipEmpty);

                g.ResetClip();
                using (var top = new Region(new RectangleF(0, 0, 100, 50)))
                    g.ExcludeClip(top);
                AreEqual(new RectangleF(-4194304, -4194304, 8388608, 8388608), g.ClipBounds);
                AreEqual(new RectangleF(0, 50, 100, 50), g.VisibleClipBounds);
            }
        }

        [TestMethod]
        public void GraphicsIsVisible_Point_RoundsToThePixel_AndStaysInsideTheSurface()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                Assert.IsTrue(g.IsVisible(5f, 5f));
                Assert.IsFalse(g.IsVisible(99.6f, 50f));
                Assert.IsFalse(g.IsVisible(100f, 50f));
                Assert.IsTrue(g.IsVisible(-0.4f, 5f));
                Assert.IsFalse(g.IsVisible(-0.6f, 5f));
                Assert.IsTrue(g.IsVisible(new RectangleF(95, 95, 10, 10)));
                Assert.IsFalse(g.IsVisible(new RectangleF(100, 100, 10, 10)));
            }
        }

        [TestMethod]
        public void GraphicsIsVisible_WithAClip_AndATransform()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(10, 10, 20, 20));
                Assert.IsTrue(g.IsVisible(10f, 10f));
                Assert.IsTrue(g.IsVisible(29.4f, 29.4f));
                Assert.IsFalse(g.IsVisible(29.6f, 15f));
                Assert.IsTrue(g.IsVisible(9.6f, 15f));
                Assert.IsFalse(g.IsVisible(9.4f, 15f));
                Assert.IsFalse(g.IsVisible(new RectangleF(30, 10, 5, 5)));
                Assert.IsFalse(g.IsVisible(new RectangleF(29.9f, 10, 5, 5)), "29.9 rounds to 30, outside the clip");

                g.TranslateTransform(10, 0);
                Assert.IsTrue(g.IsVisible(5f, 15f));
                Assert.IsFalse(g.IsVisible(19.6f, 15f));
                Assert.IsFalse(g.IsVisible(20.4f, 15f));
            }
        }

        [TestMethod]
        public void GraphicsIsVisible_Rectangle_UnderATransform_NormalizesANegativeSize()
        {
            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.SetClip(new RectangleF(10, 10, 20, 20));
                g.TranslateTransform(10, 0);
                Assert.IsTrue(g.IsVisible(new RectangleF(0, 10, 5, 5)));
                Assert.IsTrue(g.IsVisible(new RectangleF(-5, 10, 15, 5)));
                Assert.IsTrue(g.IsVisible(new RectangleF(5, 10, -5, 5)));
                Assert.IsFalse(g.IsVisible(new RectangleF(5, 10, 5, -5)));

                g.ResetTransform();
                g.ResetClip();
                g.ScaleTransform(-1, 1);
                Assert.IsTrue(g.IsVisible(new RectangleF(-5, 10, 5, 5)));
                Assert.IsFalse(g.IsVisible(new RectangleF(5, 10, 5, 5)));
            }
        }

        [TestMethod]
        public void GraphicsClip_OfAFractionalRectangle_DrawsTheCoveredPixels()
        {
            // IntersectClip(1.5, 2.5, 5, 6) covers x 2..6 and y 3..8 (30 pixels): the pixels whose top left corner is inside
            using (var bmp = new Bitmap(10, 12))
            using (var g = Graphics.FromImage(bmp))
            using (var brush = new DrawingSolidBrush(Color.Red))
            {
                g.IntersectClip(new RectangleF(1.5f, 2.5f, 5, 6));
                g.FillRectangle(brush, 0, 0, 10, 12);

                int count = 0;
                for (int y = 0; y < 12; y++)
                    for (int x = 0; x < 10; x++)
                    {
                        bool painted = bmp.GetPixel(x, y).A != 0;
                        if (painted) count++;
                        Assert.AreEqual(x >= 2 && x <= 6 && y >= 3 && y <= 8, painted, "pixel " + x + "," + y);
                    }

                Assert.AreEqual(30, count);
            }
        }

        [TestMethod]
        public void GraphicsClip_UnderATransform_ClipsWhereTheTransformPutsIt()
        {
            using (var bmp = new Bitmap(12, 12))
            using (var g = Graphics.FromImage(bmp))
            using (var brush = new DrawingSolidBrush(Color.Red))
            {
                g.TranslateTransform(2, 1);
                g.SetClip(new RectangleF(3, 3, 4, 4));
                g.ResetTransform();
                g.FillRectangle(brush, 0, 0, 12, 12);

                // the clip rectangle is mapped through the transform: x 5..8, y 4..7
                for (int y = 0; y < 12; y++)
                    for (int x = 0; x < 12; x++)
                        Assert.AreEqual(x >= 5 && x <= 8 && y >= 4 && y <= 7, bmp.GetPixel(x, y).A != 0, "pixel " + x + "," + y);
            }
        }

        // ── paths ───────────────────────────────────────────────────────────

        [TestMethod]
        public void PathBounds_WithAMatrix_AreTheBoxOfTheTransformedBounds()
        {
            using (var path = new GraphicsPath())
            using (var m = new Matrix())
            {
                path.AddRectangle(new RectangleF(10, 10, 20, 10));
                AreEqual(new RectangleF(10, 10, 20, 10), path.GetBounds());
                m.Rotate(30);
                AreEqual(new RectangleF(-1.34f, 13.66f, 22.321f, 18.66f), path.GetBounds(m));
            }

            using (var ellipse = new GraphicsPath())
            using (var m = new Matrix(1.5f, 0.5f, -0.5f, 1.5f, 0, 0))
            {
                ellipse.AddEllipse(0, 0, 8, 6);
                AreEqual(new RectangleF(-3, 0, 15, 13), ellipse.GetBounds(m));
            }
        }

        [TestMethod]
        public void PathBounds_WithAPen_GrowByTheWorstCaseOfThePen()
        {
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(new RectangleF(10, 10, 20, 10));

                // the width times half the miter limit (default 10), at least 1.42 wide
                using (var pen = new DrawingPen(Color.Black, 4)) AreEqual(new RectangleF(-10, -10, 60, 50), path.GetBounds(null, pen));
                using (var pen = new DrawingPen(Color.Black, 1)) AreEqual(new RectangleF(2.9f, 2.9f, 34.2f, 24.2f), path.GetBounds(null, pen));
                using (var pen = new DrawingPen(Color.Black, 0)) AreEqual(new RectangleF(2.9f, 2.9f, 34.2f, 24.2f), path.GetBounds(null, pen));

                // a matrix scales the pen; a thin pen under a matrix grows by its width only
                using (var pen = new DrawingPen(Color.Black, 4))
                using (var m = new Matrix())
                {
                    m.Scale(2, 2);
                    AreEqual(new RectangleF(-20, -20, 120, 100), path.GetBounds(m, pen));
                }

                using (var pen = new DrawingPen(Color.Black, 1))
                using (var identity = new Matrix())
                {
                    AreEqual(new RectangleF(8.58f, 8.58f, 22.84f, 12.84f), path.GetBounds(identity, pen));
                }

                // bevel and round joins do not reach out
                using (var pen = new DrawingPen(Color.Black, 4) { LineJoin = LineJoin.Round }) AreEqual(new RectangleF(6, 6, 28, 18), path.GetBounds(null, pen));
                using (var pen = new DrawingPen(Color.Black, 4) { LineJoin = LineJoin.Bevel }) AreEqual(new RectangleF(6, 6, 28, 18), path.GetBounds(null, pen));
            }
        }

        [TestMethod]
        public void PathIsVisible_RoundsThePointToThePixel()
        {
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(new RectangleF(10, 10, 20, 10));
                Assert.IsTrue(path.IsVisible(10f, 10f));
                Assert.IsFalse(path.IsVisible(29.6f, 15f));
                Assert.IsFalse(path.IsVisible(30f, 15f));
                Assert.IsTrue(path.IsVisible(9.6f, 15f));
                Assert.IsFalse(path.IsVisible(9.4f, 15f));
                Assert.IsTrue(path.IsVisible(new Point(10, 10)));
                Assert.IsTrue(path.IsVisible(10, 10, null));
            }
        }

        [TestMethod]
        public void RegionCombinations_WithNegativeCoordinates_KeepTheirPixelBounds()
        {
            using (var complement = new Region(new RectangleF(1, 2, 5, 6)))
            using (var xor = new Region(new RectangleF(1, 2, 5, 6)))
            {
                complement.Complement(new RectangleF(-1, -1, 4, 4));
                xor.Xor(new RectangleF(-1, -1, 4, 4));
                Assert.AreEqual(new RectangleF(-1, -1, 4, 4), complement.GetBounds());
                Assert.AreEqual(new RectangleF(-1, -1, 7, 9), xor.GetBounds());
                // the row with y = -1 is a scan of its own
                Assert.AreEqual(-1f, complement.GetRegionScans(new Matrix())[0].Y);
            }
        }

        [TestMethod]
        public void RegionScans_OfATransformedRectangle_StartLeftOfTheOrigin()
        {
            using (var region = new Region(new RectangleF(1, 2, 5, 6)))
            using (var matrix = new Matrix(1.5f, 0.5f, -0.5f, 1.5f, 0, 0))
            {
                var scans = region.GetRegionScans(matrix);
                Assert.AreEqual(9, scans.Length);
                Assert.AreEqual(new RectangleF(-1, 8, 9, 1), scans[3]);
                Assert.AreEqual(new RectangleF(-2, 11, 9, 1), scans[5]);
            }
        }

        [TestMethod]
        public void RegionCombinedWithTheInfiniteRegion_KeepsTheExactBoundsOfTheOtherOperand()
        {
            using (var intersected = new Region())
            using (var viaRegion = new Region(new RectangleF(1.5f, 2.5f, 5, 6)))
            using (var ellipse = new GraphicsPath())
            using (var byPath = new Region())
            {
                intersected.Intersect(new RectangleF(1.5f, 2.5f, 5, 6));
                viaRegion.Intersect(new Region());
                ellipse.AddEllipse(0, 0, 8, 6);
                byPath.Intersect(ellipse);
                Assert.AreEqual(new RectangleF(1.5f, 2.5f, 5, 6), intersected.GetBounds());
                Assert.AreEqual(new RectangleF(1.5f, 2.5f, 5, 6), viaRegion.GetBounds());
                Assert.AreEqual(new RectangleF(0, 0, 8, 6), byPath.GetBounds());
            }
        }

        [TestMethod]
        public void ExcludingTheInfiniteRegion_LeavesNothing()
        {
            foreach (var combine in new Action<Region>[] { r => r.Exclude(new Region()), r => r.Xor(new Region()), r => r.Complement(new Region()) })
            {
                using (var region = new Region())
                {
                    combine(region);
                    Assert.IsTrue(region.IsEmpty(null!));
                    Assert.AreEqual(RectangleF.Empty, region.GetBounds());
                }
            }

            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.ExcludeClip(new Region());
                Assert.IsTrue(g.IsClipEmpty);
                Assert.AreEqual(RectangleF.Empty, g.ClipBounds);
            }
        }

        [TestMethod]
        public void IntersectingTheInfiniteRegionWithARectangleWithoutArea_GivesTheEmptyRegion()
        {
            foreach (var rect in new[] { new RectangleF(3, 3, 0, 0), new RectangleF(3, 3, 0, 5), new RectangleF(3, 3, 5, 0) })
            {
                using (var region = new Region())
                {
                    region.Intersect(rect);
                    Assert.IsTrue(region.IsEmpty(null!));
                    Assert.AreEqual(RectangleF.Empty, region.GetBounds());
                }

                // a rectangle that is not combined keeps its position, and so does one that meets the infinite region from the other side
                using (var leaf = new Region(rect))
                {
                    Assert.AreEqual(rect, leaf.GetBounds());
                    leaf.Intersect(new Region());
                    Assert.AreEqual(rect, leaf.GetBounds());
                }
            }

            using (var g = Create(out var bmp))
            using (bmp)
            {
                g.IntersectClip(new RectangleF(3, 3, 0, 0));
                Assert.IsTrue(g.IsClipEmpty);
                Assert.AreEqual(RectangleF.Empty, g.Clip.GetBounds(g));
            }
        }

        [TestMethod]
        public void IsVisible_OfARectangleWithNegativeSize_DependsOnTheTransformOfTheGraphics()
        {
            var negative = new RectangleF(2, 3, -4, 5);
            using (var plain = Create(out var bmp1))
            using (bmp1)
            using (var moved = Create(out var bmp2))
            using (bmp2)
            using (var rotated = Create(out var bmp3))
            using (bmp3)
            using (var region = new Region())
            {
                moved.TranslateTransform(5, 6);
                rotated.RotateTransform(30);
                // nothing moves the rectangle, or it is rotated: it has no area
                Assert.IsFalse(plain.IsVisible(negative));
                Assert.IsFalse(rotated.IsVisible(negative));
                Assert.IsFalse(region.IsVisible(negative, plain));
                Assert.IsFalse(region.IsVisible(negative));
                // moved or scaled only: the rectangle with its corner at the other end
                Assert.IsTrue(moved.IsVisible(negative));
                Assert.IsTrue(region.IsVisible(negative, moved));
            }
        }

        [TestMethod]
        public void PathIsOutlineVisible_IsInsideTheWidenedPath()
        {
            using (var path = new GraphicsPath())
            using (var pen = new DrawingPen(Color.Black, 4))
            {
                path.AddRectangle(new RectangleF(10, 10, 20, 10));
                Assert.IsTrue(path.IsOutlineVisible(10f, 15f, pen));
                Assert.IsTrue(path.IsOutlineVisible(8.1f, 15f, pen));
                Assert.IsTrue(path.IsOutlineVisible(7.9f, 15f, pen));
                Assert.IsFalse(path.IsOutlineVisible(15f, 15f, pen));
                Assert.IsFalse(path.IsOutlineVisible(12.1f, 15f, pen));
                Assert.IsFalse(path.IsOutlineVisible(11.9f, 15f, pen));
                Assert.IsTrue(path.IsOutlineVisible(new Point(10, 15), pen));
                Assert.ThrowsException<ArgumentNullException>(() => path.IsOutlineVisible(10f, 15f, null!));
            }
        }
    }
}
