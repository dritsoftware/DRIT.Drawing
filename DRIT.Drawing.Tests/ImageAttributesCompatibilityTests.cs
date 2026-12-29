using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// Colour adjustment categories, adjustment order, thresholds, wrap modes and argument checks of
    /// <see cref="ImageAttributes"/>. Expected values were recorded from System.Drawing.Common 8.0 on Windows.
    /// </summary>
    [TestClass]
    public class ImageAttributesCompatibilityTests
    {
        private static ColorMatrix SwapRedBlue() => new ColorMatrix(new[]
        {
            new float[] { 0, 0, 1, 0, 0 }, new float[] { 0, 1, 0, 0, 0 }, new float[] { 1, 0, 0, 0, 0 },
            new float[] { 0, 0, 0, 1, 0 }, new float[] { 0, 0, 0, 0, 1 },
        });

        private static ColorMatrix HalveAlphaAndBrighten() => new ColorMatrix(new[]
        {
            new float[] { 1, 0, 0, 0, 0 }, new float[] { 0, 1, 0, 0, 0 }, new float[] { 0, 0, 1, 0, 0 },
            new float[] { 0, 0, 0, 0.5f, 0 }, new float[] { 0.2f, 0.1f, -0.1f, 0, 1 },
        });

        private static ColorMap[] Map(Color a, Color newA, Color b, Color newB)
            => new[] { new ColorMap { OldColor = a, NewColor = newA }, new ColorMap { OldColor = b, NewColor = newB } };

        /// <summary>Draws one pixel through the attributes with source-copy compositing.</summary>
        private static Color Draw(ImageAttributes attrs, int a, int r, int g, int b)
        {
            using (var src = new Bitmap(1, 1))
            using (var dst = new Bitmap(1, 1))
            using (var gfx = Graphics.FromImage(dst))
            {
                src.SetPixel(0, 0, Color.FromArgb(a, r, g, b));
                gfx.CompositingMode = CompositingMode.SourceCopy;
                gfx.DrawImage(src, new Rectangle(0, 0, 1, 1), 0, 0, 1, 1, GraphicsUnit.Pixel, attrs);
                return dst.GetPixel(0, 0);
            }
        }

        private static void AssertColor(int a, int r, int g, int b, Color actual, string? message = null)
        {
            Assert.AreEqual(Color.FromArgb(a, r, g, b).ToArgb(), actual.ToArgb(),
                (message ?? "colour") + ": expected " + Color.FromArgb(a, r, g, b) + " but was " + actual);
        }

        private static void ThrowsArgument(Action action)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            Assert.Fail("An ArgumentException (or a subclass) was expected.");
        }

        // ── Colour matrix ────────────────────────────────────────────────────

        [TestMethod]
        public void ColorMatrix_SwapsChannels_AndSkipGraysLeavesGraysAlone()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50));
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(HalveAlphaAndBrighten(), ColorMatrixFlag.SkipGrays);
                AssertColor(255, 128, 128, 128, Draw(a, 255, 128, 128, 128), "gray is skipped, alpha included");
                Assert.AreEqual(128, Draw(a, 255, 160, 160, 161).A, "a pixel that is not exactly gray is adjusted");
            }
        }

        [TestMethod]
        public void ColorMatrices_AltGraysUsesTheGrayMatrixOnlyForGrays()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrices(SwapRedBlue(), HalveAlphaAndBrighten(), ColorMatrixFlag.AltGrays);
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50));
                // System.Drawing stores half-transparent results premultiplied, which costs it a step or two in G and B.
                var gray = Draw(a, 255, 128, 128, 128);
                Assert.AreEqual(128, gray.A, "gray pixel goes through the gray matrix");
                Assert.AreEqual(179, gray.R);
                Assert.AreEqual(153.5, gray.G, 1.0);
                Assert.AreEqual(101.5, gray.B, 1.5);
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrices(SwapRedBlue(), HalveAlphaAndBrighten(), ColorMatrixFlag.Default);
                AssertColor(255, 128, 128, 128, Draw(a, 255, 128, 128, 128), "the gray matrix is ignored without AltGrays");
            }
        }

        [TestMethod]
        public void ColorMatrix_RoundsToNearest_NotDown()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(new ColorMatrix(new[]
                {
                    new float[] { .3333f, 0, 0, 0, 0 }, new float[] { 0, .7f, 0, 0, 0 }, new float[] { 0, 0, 1.3f, 0, 0 },
                    new float[] { 0, 0, 0, 1, 0 }, new float[] { 0, 0, 0, 0, 1 },
                }));
                // 255 * 0.7f is 178.4999..., which System.Drawing rounds to 178.
                AssertColor(255, 0, 178, 0, Draw(a, 255, 0, 255, 0));
            }
        }

        [TestMethod]
        public void ColorMatrix_SecondCallReplacesTheFirst()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetColorMatrix(HalveAlphaAndBrighten());
                Assert.AreEqual(128, Draw(a, 255, 200, 100, 50).A);
            }
        }

        // ── Gamma, threshold, colour key, remap ──────────────────────────────

        [TestMethod]
        public void Gamma_RaisesEveryChannelToTheGammaPower()
        {
            using (var a = new ImageAttributes())
            {
                a.SetGamma(2.2f);
                AssertColor(255, 149, 33, 7, Draw(a, 255, 200, 100, 50));
            }
            using (var a = new ImageAttributes())
            {
                a.SetGamma(0.5f);
                AssertColor(255, 226, 160, 113, Draw(a, 255, 200, 100, 50));
            }
        }

        [TestMethod]
        public void Gamma_ZeroOrNegativeIsRejected_AndNothingChanges()
        {
            using (var a = new ImageAttributes())
            {
                ThrowsArgument(() => a.SetGamma(0f));
                ThrowsArgument(() => a.SetGamma(-1f));
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
            }
        }

        [DataTestMethod]
        [DataRow(0.5f, 128)]
        [DataRow(0.3f, 77)]
        [DataRow(0.2f, 51)]
        [DataRow(0.123f, 32)]
        [DataRow(0.75f, 192)]
        public void Threshold_PassesChannelsFromTheCutOffUp(float threshold, int firstPassing)
        {
            using (var a = new ImageAttributes())
            {
                a.SetThreshold(threshold);
                AssertColor(255, 0, 0, 0, Draw(a, 255, firstPassing - 1, firstPassing - 1, firstPassing - 1));
                AssertColor(255, 255, 255, 255, Draw(a, 255, firstPassing, firstPassing, firstPassing));
            }
        }

        [TestMethod]
        public void Threshold_ValuesOutsideZeroToOneWrapAroundLikeAByte()
        {
            using (var a = new ImageAttributes())
            {
                a.SetThreshold(1.5f); // 382.5 wraps to 126.5
                AssertColor(255, 0, 255, 0, Draw(a, 255, 126, 127, 0));
            }
            using (var a = new ImageAttributes())
            {
                a.SetThreshold(2f); // 510 wraps to 254
                AssertColor(255, 0, 0, 0, Draw(a, 255, 250, 250, 250));
                AssertColor(255, 255, 255, 255, Draw(a, 255, 255, 255, 255));
            }
        }

        [TestMethod]
        public void ColorKey_MakesPixelsTransparent_IgnoringAlpha()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorKey(Color.FromArgb(0, 50, 50, 50), Color.FromArgb(0, 210, 110, 60));
                Assert.AreEqual(0, Draw(a, 255, 200, 100, 50).A, "inside the range");
                AssertColor(255, 128, 128, 128, Draw(a, 255, 128, 128, 128), "green above the range");
                AssertColor(255, 64, 64, 64, Draw(a, 255, 64, 64, 64), "blue above the range");
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorKey(Color.FromArgb(100, 0, 0, 0), Color.FromArgb(220, 255, 255, 255));
                Assert.AreEqual(0, Draw(a, 255, 12, 34, 56).A, "an opaque pixel is keyed although its alpha is outside 100..220");
            }
        }

        [TestMethod]
        public void RemapTable_MatchesTheWholeArgbValue()
        {
            using (var a = new ImageAttributes())
            {
                a.SetRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.FromArgb(255, 1, 2, 3),
                                    Color.FromArgb(255, 128, 128, 128), Color.FromArgb(128, 9, 8, 7)));
                AssertColor(255, 1, 2, 3, Draw(a, 255, 200, 100, 50));
                AssertColor(128, 9, 8, 7, Draw(a, 255, 128, 128, 128));
                AssertColor(128, 200, 100, 50, Draw(a, 128, 200, 100, 50), "a different alpha does not match");
            }
        }

        // ── Order of the adjustments ─────────────────────────────────────────

        [TestMethod]
        public void Order_RemapRunsBeforeMatrix()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.FromArgb(255, 1, 2, 3),
                                    Color.FromArgb(255, 50, 100, 200), Color.FromArgb(128, 9, 8, 7)));
                AssertColor(255, 3, 2, 1, Draw(a, 255, 200, 100, 50));
            }
        }

        [TestMethod]
        public void Order_ColorKeyRunsBeforeMatrix_AndAfterRemap()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetColorKey(Color.FromArgb(0, 0, 0, 190), Color.FromArgb(0, 80, 255, 255));
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50), "the key is tested on the original colour");
            }
            using (var a = new ImageAttributes())
            {
                a.SetRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.FromArgb(255, 1, 2, 3),
                                    Color.FromArgb(255, 128, 128, 128), Color.FromArgb(255, 128, 128, 128)));
                a.SetColorKey(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 20, 20, 20));
                Assert.AreEqual(0, Draw(a, 255, 200, 100, 50).A, "the key is tested on the remapped colour");
            }
        }

        [TestMethod]
        public void Order_GammaRunsBeforeThreshold_AndAfterRemap()
        {
            using (var a = new ImageAttributes())
            {
                a.SetGamma(2.2f);
                a.SetThreshold(0.5f);
                AssertColor(255, 0, 0, 0, Draw(a, 255, 128, 128, 128), "128 becomes 56 before the threshold sees it");
                AssertColor(255, 255, 0, 0, Draw(a, 255, 200, 100, 50));
            }
            using (var a = new ImageAttributes())
            {
                a.SetRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.FromArgb(255, 1, 2, 3),
                                    Color.FromArgb(255, 128, 128, 128), Color.FromArgb(255, 128, 128, 128)));
                a.SetGamma(2.2f);
                AssertColor(255, 0, 0, 0, Draw(a, 255, 200, 100, 50));
            }
        }

        // ── Categories ───────────────────────────────────────────────────────

        [TestMethod]
        public void Category_BitmapSettingsReplaceTheDefaultOnes()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetGamma(2.2f, ColorAdjustType.Bitmap);
                AssertColor(255, 149, 33, 7, Draw(a, 255, 200, 100, 50), "the default matrix is not combined with the bitmap gamma");
            }
        }

        [TestMethod]
        public void Category_PenBrushAndTextSettingsDoNotAffectImages()
        {
            foreach (var type in new[] { ColorAdjustType.Pen, ColorAdjustType.Brush, ColorAdjustType.Text })
            {
                using (var a = new ImageAttributes())
                {
                    a.SetColorMatrix(SwapRedBlue(), ColorMatrixFlag.Default, type);
                    AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50), type.ToString());
                }
            }
            using (var a = new ImageAttributes())
            {
                a.SetBrushRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.FromArgb(255, 1, 2, 3),
                                         Color.FromArgb(255, 128, 128, 128), Color.FromArgb(255, 1, 1, 1)));
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
            }
        }

        [TestMethod]
        public void Category_OnceSetItStaysInChargeEvenAfterClearing()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetGamma(2.2f, ColorAdjustType.Bitmap);
                a.ClearGamma(ColorAdjustType.Bitmap);
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50), "the bitmap category is empty but still replaces the default");
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.ClearGamma(ColorAdjustType.Bitmap);
                a.ClearColorMatrix(ColorAdjustType.Bitmap);
                a.ClearNoOp(ColorAdjustType.Bitmap);
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50), "clearing something never set does not activate the category");
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetNoOp(ColorAdjustType.Bitmap);
                a.ClearNoOp(ColorAdjustType.Bitmap);
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
            }
        }

        [TestMethod]
        public void NoOp_DisablesTheCategoryUntilCleared()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetNoOp();
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
                a.ClearNoOp();
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50));
            }
            using (var a = new ImageAttributes())
            {
                a.SetNoOp();
                a.SetColorMatrix(SwapRedBlue());
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50), "setting a matrix does not turn the no-op off");
            }
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                a.SetNoOp(ColorAdjustType.Bitmap);
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50), "a bitmap no-op beats a default matrix");
            }
            using (var a = new ImageAttributes())
            {
                a.SetNoOp(ColorAdjustType.Default);
                a.SetColorMatrix(SwapRedBlue(), ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                AssertColor(255, 50, 100, 200, Draw(a, 255, 200, 100, 50), "a bitmap matrix beats a default no-op");
            }
        }

        [TestMethod]
        public void Clear_RestoresThePlainImage()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue()); a.ClearColorMatrix();
                a.SetGamma(2.2f); a.ClearGamma();
                a.SetThreshold(0.5f); a.ClearThreshold();
                a.SetColorKey(Color.Black, Color.White); a.ClearColorKey();
                a.SetRemapTable(Map(Color.FromArgb(255, 200, 100, 50), Color.Red, Color.Blue, Color.Green)); a.ClearRemapTable();
                a.SetOutputChannel(ColorChannelFlag.ColorChannelK); a.ClearOutputChannel();
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
            }
        }

        // ── Argument checks ──────────────────────────────────────────────────

        [TestMethod]
        public void Arguments_AreValidatedLikeSystemDrawing()
        {
            using (var a = new ImageAttributes())
            {
                ThrowsArgument(() => a.SetColorMatrix(null!));
                ThrowsArgument(() => a.SetColorMatrices(SwapRedBlue(), null, ColorMatrixFlag.AltGrays));
                a.SetColorMatrices(SwapRedBlue(), null, ColorMatrixFlag.SkipGrays);
                a.SetColorMatrices(SwapRedBlue(), null, ColorMatrixFlag.Default);
                ThrowsArgument(() => a.SetColorMatrix(SwapRedBlue(), (ColorMatrixFlag)7));
                ThrowsArgument(() => a.SetColorMatrix(SwapRedBlue(), ColorMatrixFlag.Default, ColorAdjustType.Any));
                ThrowsArgument(() => a.SetColorMatrix(SwapRedBlue(), ColorMatrixFlag.Default, ColorAdjustType.Count));
                ThrowsArgument(() => a.ClearColorMatrix(ColorAdjustType.Any));
                ThrowsArgument(() => a.SetGamma(2f, ColorAdjustType.Any));
                ThrowsArgument(() => a.SetThreshold(0.5f, ColorAdjustType.Any));
                ThrowsArgument(() => a.SetColorKey(Color.Black, Color.White, ColorAdjustType.Any));
                ThrowsArgument(() => a.SetNoOp(ColorAdjustType.Any));
                ThrowsArgument(() => a.SetRemapTable(new ColorMap[0]));
                ThrowsArgument(() => a.SetRemapTable(null!));
                ThrowsArgument(() => a.SetOutputChannel(ColorChannelFlag.ColorChannelLast));
                ThrowsArgument(() => a.SetOutputChannel((ColorChannelFlag)5));
                Assert.ThrowsException<ArgumentNullException>(() => a.SetOutputChannelColorProfile(null!));
                Assert.ThrowsException<FileNotFoundException>(() => a.SetOutputChannelColorProfile("missing-profile.icm"));
            }
        }

        [TestMethod]
        public void OutputChannel_IsStoredButDoesNotChangePixels()
        {
            using (var a = new ImageAttributes())
            {
                a.SetOutputChannel(ColorChannelFlag.ColorChannelC);
                a.SetOutputChannel(ColorChannelFlag.ColorChannelK, ColorAdjustType.Pen);
                AssertColor(255, 200, 100, 50, Draw(a, 255, 200, 100, 50));
            }
        }

        [TestMethod]
        public void Clone_CopiesEverythingAndIsIndependent()
        {
            var original = new ImageAttributes();
            original.SetColorMatrix(SwapRedBlue());
            original.SetGamma(2f, ColorAdjustType.Bitmap);
            var copy = original.Clone();
            original.ClearGamma(ColorAdjustType.Bitmap);
            original.SetGamma(0.5f, ColorAdjustType.Bitmap);
            AssertColor(255, 157, 39, 10, Draw(copy, 255, 200, 100, 50), "the copy keeps gamma 2");
            AssertColor(255, 226, 160, 113, Draw(original, 255, 200, 100, 50));
            original.Dispose();
            ThrowsArgument(() => original.SetGamma(2f));
            AssertColor(255, 157, 39, 10, Draw(copy, 255, 200, 100, 50), "disposing the original leaves the copy usable");
            copy.Dispose();
        }

        // ── Palette ──────────────────────────────────────────────────────────

        [TestMethod]
        public void GetAdjustedPalette_AppliesTheBitmapOrDefaultSettingsInPlace()
        {
            using (var a = new ImageAttributes())
            {
                a.SetColorMatrix(SwapRedBlue());
                var palette = new ColorPalette(0, new[]
                {
                    Color.FromArgb(255, 200, 100, 50), Color.FromArgb(128, 10, 20, 30), Color.FromArgb(255, 128, 128, 128),
                });
                a.GetAdjustedPalette(palette, ColorAdjustType.Bitmap);
                Assert.AreEqual(Color.FromArgb(255, 50, 100, 200).ToArgb(), palette.Entries[0].ToArgb());
                Assert.AreEqual(Color.FromArgb(128, 30, 20, 10).ToArgb(), palette.Entries[1].ToArgb());
                Assert.AreEqual(Color.FromArgb(255, 128, 128, 128).ToArgb(), palette.Entries[2].ToArgb());

                ThrowsArgument(() => a.GetAdjustedPalette(palette, ColorAdjustType.Default));
                ThrowsArgument(() => a.GetAdjustedPalette(palette, ColorAdjustType.Any));
                Assert.ThrowsException<ArgumentNullException>(() => a.GetAdjustedPalette(null!, ColorAdjustType.Bitmap));
            }
        }

        // ── Wrap mode ────────────────────────────────────────────────────────

        private static string DrawBeyondTheEdge(WrapMode mode)
        {
            using (var src = new Bitmap(2, 1))
            using (var dst = new Bitmap(6, 1))
            using (var g = Graphics.FromImage(dst))
            using (var a = new ImageAttributes())
            {
                src.SetPixel(0, 0, Color.FromArgb(255, 255, 0, 0));
                src.SetPixel(1, 0, Color.FromArgb(255, 0, 0, 255));
                a.SetWrapMode(mode, Color.FromArgb(255, 0, 255, 0));
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.Clear(Color.FromArgb(255, 128, 128, 128));
                // Source columns -2 to 3 of a two pixel wide image.
                g.DrawImage(src, new Rectangle(0, 0, 6, 1), -2, 0, 6, 1, GraphicsUnit.Pixel, a);
                var s = "";
                for (int x = 0; x < 6; x++)
                {
                    var c = dst.GetPixel(x, 0);
                    s += c.R == 255 ? "R" : c.B == 255 ? "B" : c.G == 255 ? "G" : "?";
                }
                return s;
            }
        }

        [TestMethod]
        public void WrapMode_TilesFlipsOrClampsSourceColumnsOutsideTheImage()
        {
            Assert.AreEqual("RBRBRB", DrawBeyondTheEdge(WrapMode.Tile));
            Assert.AreEqual("BRRBBR", DrawBeyondTheEdge(WrapMode.TileFlipX));
            Assert.AreEqual("RBRBRB", DrawBeyondTheEdge(WrapMode.TileFlipY), "flipping only vertically does not change a one-row image");
            Assert.AreEqual("GGRBGG", DrawBeyondTheEdge(WrapMode.Clamp));
        }
    }
}
