using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.ImageTools;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// A picture drawn smaller. The high-quality modes average what a destination pixel stands for (a triangle or a cubic
    /// stretched to the reduction, integrated over the source pixels, in premultiplied colours), as GDI+ does; the other modes
    /// read a few points, as GDI+ does too. The expected values come from a plain implementation of the same maths inside this
    /// file and from GDI+ output recorded for the same pictures.
    /// </summary>
    [TestClass]
    public class DrawImageReductionTests
    {
        private static Bitmap Checkerboard(int size)
        {
            var bitmap = new Bitmap(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    bitmap.SetPixel(x, y, ((x + y) & 1) == 0 ? Color.White : Color.Black);
            return bitmap;
        }

        private static Bitmap Noise(int width, int height, bool alpha, uint seed = 11)
        {
            var bitmap = new Bitmap(width, height);
            uint state = seed;
            int Next() { state = state * 1664525u + 1013904223u; return (int)(state >> 24); }
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int r = Next(), g = Next(), b = Next();
                    bitmap.SetPixel(x, y, Color.FromArgb(alpha ? Next() : 255, r, g, b));
                }
            return bitmap;
        }

        private static Bitmap Drawn(Bitmap source, int width, int height, InterpolationMode mode, CompositingMode compositing = CompositingMode.SourceCopy)
        {
            var target = new Bitmap(width, height);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = compositing;
                g.InterpolationMode = mode;
                g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
            return target;
        }

        // ── The averaging kernels, written out in the plainest way ───────────

        private static double Tent(double t) { t = Math.Abs(t); return t < 1 ? 1 - t : 0; }

        private static double Keys(double t)
        {
            const double a = -1.0;
            t = Math.Abs(t);
            if (t <= 1) return (a + 2) * t * t * t - (a + 3) * t * t + 1;
            if (t < 2) return a * t * t * t - 5 * a * t * t + 8 * a * t - 4 * a;
            return 0;
        }

        /// <summary>Weights over the source pixels for destination pixel <paramref name="d"/>, the kernel integrated over each pixel with many sub-samples; pixels outside are left out.</summary>
        private static double[] Weights(int sourceSize, int destSize, int d, Func<double, double> kernel, double support)
        {
            double scale = (double)sourceSize / destSize, u = d * scale;
            var weights = new double[sourceSize];
            double total = 0;
            for (int i = 0; i < sourceSize; i++)
            {
                if (Math.Abs(i - u) > support * scale + 1) continue;
                double sum = 0;
                const int steps = 64;
                for (int k = 0; k < steps; k++)
                    sum += kernel((i - 0.5 + (k + 0.5) / steps - u) / scale) / scale;
                weights[i] = sum / steps;
                total += weights[i];
            }
            for (int i = 0; i < sourceSize; i++) weights[i] /= total;
            return weights;
        }

        /// <summary>The reduced picture by the definition: premultiplied colours, the two directions one after the other.</summary>
        private static double[,,] Reference(Bitmap source, int width, int height, Func<double, double> kernel, double support)
        {
            int sw = source.Width, sh = source.Height;
            var wx = new double[width][];
            for (int x = 0; x < width; x++) wx[x] = Weights(sw, width, x, kernel, support);
            var wy = new double[height][];
            for (int y = 0; y < height; y++) wy[y] = Weights(sh, height, y, kernel, support);

            var premultiplied = new double[sh, sw, 4];
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < sw; x++)
                {
                    var c = source.GetPixel(x, y);
                    premultiplied[y, x, 0] = c.A;
                    premultiplied[y, x, 1] = c.R * c.A / 255.0;
                    premultiplied[y, x, 2] = c.G * c.A / 255.0;
                    premultiplied[y, x, 3] = c.B * c.A / 255.0;
                }

            var across = new double[sh, width, 4];
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < width; x++)
                    for (int k = 0; k < sw; k++)
                    {
                        double w = wx[x][k];
                        if (w == 0) continue;
                        for (int c = 0; c < 4; c++) across[y, x, c] += w * premultiplied[y, k, c];
                    }

            var result = new double[height, width, 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var sum = new double[4];
                    for (int k = 0; k < sh; k++)
                    {
                        double w = wy[y][k];
                        if (w == 0) continue;
                        for (int c = 0; c < 4; c++) sum[c] += w * across[k, x, c];
                    }
                    double alpha = sum[0];
                    result[y, x, 0] = alpha;
                    for (int c = 1; c < 4; c++) result[y, x, c] = alpha > 0 ? sum[c] * 255.0 / alpha : 0;
                }
            return result;
        }

        private static void AssertClose(double[,,] expected, Bitmap actual, int margin, double tolerance, string what)
        {
            int height = actual.Height, width = actual.Width;
            double worst = 0;
            string where = "";
            for (int y = margin; y < height - margin; y++)
                for (int x = margin; x < width - margin; x++)
                {
                    var c = actual.GetPixel(x, y);
                    double[] got = { c.A, c.R, c.G, c.B };
                    for (int k = 0; k < 4; k++)
                    {
                        // a colour channel means nothing where nothing shows
                        if (k > 0 && expected[y, x, 0] < 8) continue;
                        double e = Math.Min(255, Math.Max(0, expected[y, x, k]));
                        double d = Math.Abs(e - got[k]);
                        if (d > worst) { worst = d; where = $"{x},{y} channel {k}: {got[k]} against {e:F1}"; }
                    }
                }
            Assert.IsTrue(worst <= tolerance, $"{what}: the largest difference is {worst:F1} at {where}");
        }

        // ── The plain bilinear modes: points below 420 source pixels, the area average from there on (as GDI+ does) ──

        /// <summary>Weights of the cells covered by destination pixel <paramref name="d"/>: the overlap of each cell with [d*scale, (d+1)*scale).</summary>
        private static double[] BoxWeights(int sourceSize, int destSize, int d)
        {
            double scale = (double)sourceSize / destSize, lo = d * scale, hi = (d + 1) * scale;
            var weights = new double[sourceSize];
            double total = 0;
            for (int i = 0; i < sourceSize; i++)
            {
                weights[i] = Math.Max(0, Math.Min(i + 1, hi) - Math.Max(i, lo));
                total += weights[i];
            }
            for (int i = 0; i < sourceSize; i++) weights[i] /= total;
            return weights;
        }

        private static double[,,] BoxReference(Bitmap source, int width, int height)
        {
            int sw = source.Width, sh = source.Height;
            var result = new double[height, width, 4];
            var wx = new double[width][];
            for (int x = 0; x < width; x++) wx[x] = BoxWeights(sw, width, x);
            var wy = new double[height][];
            for (int y = 0; y < height; y++) wy[y] = BoxWeights(sh, height, y);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var sum = new double[4];
                    for (int j = 0; j < sh; j++)
                    {
                        if (wy[y][j] == 0) continue;
                        for (int i = 0; i < sw; i++)
                        {
                            double w = wy[y][j] * wx[x][i];
                            if (w == 0) continue;
                            var c = source.GetPixel(i, j);
                            sum[0] += w * c.A;
                            sum[1] += w * c.R * c.A / 255.0;
                            sum[2] += w * c.G * c.A / 255.0;
                            sum[3] += w * c.B * c.A / 255.0;
                        }
                    }
                    result[y, x, 0] = sum[0];
                    for (int c = 1; c < 4; c++) result[y, x, c] = sum[0] > 0 ? sum[c] * 255.0 / sum[0] : 0;
                }
            return result;
        }

        [TestMethod]
        public void ABilinearReductionOfALargePicture_IsTheAreaAverage_ForWholeAndFractionalFactors()
        {
            using var even = Noise(840, 600, alpha: false);
            using (var half = Drawn(even, 420, 300, InterpolationMode.Bilinear))
                AssertClose(BoxReference(even, 420, 300), half, 0, 1.5, "840x600 to half size");

            using var odd = Noise(500, 430, alpha: false, seed: 5);
            using (var small = Drawn(odd, 167, 143, InterpolationMode.Bilinear))
                AssertClose(BoxReference(odd, 167, 143), small, 0, 1.5, "500x430 to a third");
        }

        [TestMethod]
        public void ABilinearReductionOfALargePictureWithAlpha_AveragesTheColoursByTheirAlpha()
        {
            using var source = Noise(600, 440, alpha: true, seed: 3);
            using var small = Drawn(source, 200, 147, InterpolationMode.Bilinear);
            AssertClose(BoxReference(source, 200, 147), small, 0, 2.0, "600x440 with alpha to a third");
        }

        [DataTestMethod]
        [DataRow(InterpolationMode.Default)]
        [DataRow(InterpolationMode.Low)]
        public void TheDefaultAndLowModes_AverageALargeReduction_LikeBilinear(InterpolationMode mode)
        {
            using var source = Noise(840, 600, alpha: false, seed: 9);
            using var reduced = Drawn(source, 280, 200, mode);
            AssertClose(BoxReference(source, 280, 200), reduced, 0, 1.5, mode.ToString());
        }

        [TestMethod]
        public void TheSizeOfTheSourceRectangle_DecidesBetweenFourPointsAndTheAverage()
        {
            using var below = Checkerboard(418);
            using var small = Drawn(below, 209, 209, InterpolationMode.Bilinear);
            Assert.AreEqual(255, small.GetPixel(100, 100).R, "418 source pixels are read at points");

            using var from = Checkerboard(420);
            using var half = Drawn(from, 210, 210, InterpolationMode.Bilinear);
            Assert.AreEqual(127.5, half.GetPixel(100, 100).R, 1.5, "420 source pixels are averaged");
        }

        [TestMethod]
        public void TheAverageIsDecidedByTheDrawnPartOfTheSource_NotByTheSizeOfTheBitmap()
        {
            using var source = Checkerboard(840);
            using var target = new Bitmap(100, 100);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(source, new Rectangle(0, 0, 100, 100), 0, 0, 200, 200, GraphicsUnit.Pixel);
            }
            Assert.AreEqual(255, target.GetPixel(50, 50).R, "a 200x200 part of a large bitmap is read at points");
        }

        [TestMethod]
        public void ABilinearReductionOfALargePicture_AveragesOnlyTheDirectionThatShrinks()
        {
            using var stripes = new Bitmap(840, 100);
            for (int y = 0; y < 100; y++)
                for (int x = 0; x < 840; x++)
                    stripes.SetPixel(x, y, (y & 1) == 0 ? Color.White : Color.Black);
            using var narrower = Drawn(stripes, 420, 100, InterpolationMode.Bilinear);
            Assert.AreEqual(255, narrower.GetPixel(200, 50).R);
            Assert.AreEqual(0, narrower.GetPixel(200, 51).R);
        }

        [TestMethod]
        public void TheModesThatGdiPlusTreatsAsOthers_SampleLikeThem()
        {
            using var small = Noise(100, 75, alpha: false, seed: 21);

            // Default and Low are bilinear, High is the high-quality bicubic, in a reduction and in an enlargement
            foreach (var (w, h) in new[] { (33, 25), (250, 190) })
            {
                using var bilinear = Drawn(small, w, h, InterpolationMode.Bilinear);
                foreach (var mode in new[] { InterpolationMode.Default, InterpolationMode.Low })
                {
                    using var other = Drawn(small, w, h, mode);
                    AssertSame(bilinear, other, $"{mode} at {w}x{h}");
                }

                using var cubic = Drawn(small, w, h, InterpolationMode.HighQualityBicubic);
                using var high = Drawn(small, w, h, InterpolationMode.High);
                AssertSame(cubic, high, $"High at {w}x{h}");
            }
        }

        private static void AssertSame(Bitmap expected, Bitmap actual, string what)
        {
            for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++)
                    Assert.AreEqual(expected.GetPixel(x, y), actual.GetPixel(x, y), $"{what} at {x},{y}");
        }

        // ── Reductions that average ──────────────────────────────────────────

        [TestMethod]
        public void ANewGraphics_InterpolatesBilinearly_LikeSystemDrawing()
        {
            using var target = new Bitmap(10, 10);
            using var g = Graphics.FromImage(target);

            Assert.AreEqual(InterpolationMode.Bilinear, g.InterpolationMode);
        }

        [TestMethod]
        public void APictureEnlargedWithoutSettingAMode_IsSmoothed()
        {
            using var source = new Bitmap(2, 1);
            source.SetPixel(0, 0, Color.Black);
            source.SetPixel(1, 0, Color.White);
            using var target = new Bitmap(8, 1);
            using (var g = Graphics.FromImage(target))
                g.DrawImage(source, new Rectangle(0, 0, 8, 1), 0, 0, 2, 1, GraphicsUnit.Pixel);

            int middle = target.GetPixel(2, 0).R;
            Assert.IsTrue(middle > 10 && middle < 245, "a grey between the two pixels, not a hard step: " + middle);
        }

        [TestMethod]
        public void ACheckerboardDrawnAtHalfSize_IsMidGrey_InTheHighQualityModes()
        {
            using var source = Checkerboard(64);
            foreach (var mode in new[] { InterpolationMode.HighQualityBilinear, InterpolationMode.HighQualityBicubic, InterpolationMode.High })
            {
                using var small = Drawn(source, 32, 32, mode);
                for (int y = 2; y < 30; y++)
                    for (int x = 2; x < 30; x++)
                    {
                        int value = small.GetPixel(x, y).R;
                        if (Math.Abs(value - 127.5) > 2) Assert.Fail($"{mode}: pixel {x},{y} is {value}, not mid grey");
                    }
            }
        }

        [TestMethod]
        public void TheHighQualityBilinearMode_AveragesWhatThePixelStandsFor_WithTheMathsOfATriangle()
        {
            using var source = Noise(120, 90, alpha: false);
            using var small = Drawn(source, 40, 30, InterpolationMode.HighQualityBilinear);

            AssertClose(Reference(source, 40, 30, Tent, 1), small, 0, 1.0, "triangle, 3 to 1");
        }

        [TestMethod]
        public void TheHighQualityBicubicMode_AveragesWhatThePixelStandsFor_WithTheMathsOfACubic()
        {
            using var source = Noise(120, 90, alpha: false);
            using var small = Drawn(source, 40, 30, InterpolationMode.HighQualityBicubic);

            // the edges of the picture are left out of the comparison: there the cubic has fewer pixels to work with
            AssertClose(Reference(source, 40, 30, Keys, 2), small, 4, 1.0, "cubic, 3 to 1");
        }

        [TestMethod]
        public void AReductionByAFactorThatIsNotAWholeNumber_IsAveragedToo()
        {
            using var source = Noise(100, 70, alpha: false);
            using var small = Drawn(source, 37, 23, InterpolationMode.HighQualityBilinear);

            AssertClose(Reference(source, 37, 23, Tent, 1), small, 0, 1.0, "triangle, 2.7 and 3.0 to 1");
        }

        [TestMethod]
        public void AReductionOfPicturesWithAlpha_AveragesTheColoursByTheirAlpha()
        {
            using var source = Noise(80, 60, alpha: true);
            using var small = Drawn(source, 20, 15, InterpolationMode.HighQualityBilinear);

            AssertClose(Reference(source, 20, 15, Tent, 1), small, 0, 1.5, "premultiplied triangle, 4 to 1");
        }

        [TestMethod]
        public void WhiteAndClearPixels_AverageToWhiteHalfCovered_NotToGrey()
        {
            using var source = new Bitmap(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    source.SetPixel(x, y, ((x + y) & 1) == 0 ? Color.White : Color.FromArgb(0, 0, 0, 0));

            using var small = Drawn(source, 32, 32, InterpolationMode.HighQualityBilinear);

            var c = small.GetPixel(16, 16);
            Assert.AreEqual(127.5, c.A, 2.0, "half covered");
            Assert.IsTrue(c.R >= 253 && c.G >= 253 && c.B >= 253, $"the colour stays white, it is {c.R},{c.G},{c.B}");
        }

        [TestMethod]
        public void OnlyTheDirectionThatShrinks_IsAveraged()
        {
            using var source = new Bitmap(64, 8);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 64; x++)
                    source.SetPixel(x, y, (x & 1) == 0 ? Color.White : Color.Black);

            // 64 wide to 32 (averaged), 8 high to 16 (an enlargement, which keeps the usual four points)
            using var changed = Drawn(source, 32, 16, InterpolationMode.HighQualityBilinear);

            Assert.AreEqual(127.5, changed.GetPixel(10, 8).R, 2.0);
            Assert.AreEqual(changed.GetPixel(10, 8).R, changed.GetPixel(10, 3).R, 2.0, "the rows of the stripes are all alike");
        }

        [TestMethod]
        public void AnEnlargementInTheBilinearMode_ReadsFourPoints()
        {
            using var source = Noise(20, 20, alpha: false);
            using var big = Drawn(source, 50, 40, InterpolationMode.Bilinear);

            // the point at (dx * 0.4, dy * 0.5) read by the four-point rule
            double u = 7 * 0.4, v = 5 * 0.5;
            int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
            double fx = u - x0, fy = v - y0;
            double Mix(Func<Color, int> channel) =>
                channel(source.GetPixel(x0, y0)) * (1 - fx) * (1 - fy) + channel(source.GetPixel(x0 + 1, y0)) * fx * (1 - fy)
                + channel(source.GetPixel(x0, y0 + 1)) * (1 - fx) * fy + channel(source.GetPixel(x0 + 1, y0 + 1)) * fx * fy;

            Assert.AreEqual(Mix(c => c.R), big.GetPixel(7, 5).R, 1.0);
            Assert.AreEqual(Mix(c => c.B), big.GetPixel(7, 5).B, 1.0);
        }

        // ── Enlargements in the high-quality modes (values recorded from GDI+ 8.0) ──

        private static Bitmap WhiteColumnOnBlack(int size, int column)
        {
            var bitmap = new Bitmap(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    bitmap.SetPixel(x, y, x == column ? Color.White : Color.Black);
            return bitmap;
        }

        private static Bitmap TwoGreys(int size, int from)
        {
            var bitmap = new Bitmap(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    bitmap.SetPixel(x, y, x < from ? Color.FromArgb(255, 50, 50, 50) : Color.FromArgb(255, 200, 200, 200));
            return bitmap;
        }

        [TestMethod]
        public void TheHighQualityBilinearMode_EnlargesWithAQuadraticBSpline()
        {
            using var source = WhiteColumnOnBlack(32, 16);
            using var big = Drawn(source, 256, 256, InterpolationMode.HighQualityBilinear);

            // the weights of the spline at 0, 0.5, 1 and 1.5 source pixels from the white column: 3/4, 1/2, 1/8 and 0
            Assert.AreEqual(191, big.GetPixel(128, 100).R, 1.5);
            Assert.AreEqual(128, big.GetPixel(132, 100).R, 1.5);
            Assert.AreEqual(32, big.GetPixel(136, 100).R, 1.5);
            Assert.AreEqual(0, big.GetPixel(140, 100).R, 1.5);
            Assert.AreEqual(187, big.GetPixel(129, 100).R, 1.5);
        }

        [TestMethod]
        public void TheHighQualityBicubicMode_EnlargesAnEdgeLikeGdiPlus()
        {
            using var source = TwoGreys(32, 16);
            using var big = Drawn(source, 256, 256, InterpolationMode.HighQualityBicubic);

            // the step from 50 to 200 at x = 128: undershoot, overshoot and the slope between, as GDI+ draws it
            var expected = new (int x, int grey)[] { (116, 38), (120, 60), (124, 124), (128, 189), (132, 212), (136, 204), (140, 200), (110, 49) };
            foreach (var (x, grey) in expected)
                Assert.AreEqual(grey, big.GetPixel(x, 100).R, 3.0, $"x = {x}");
        }

        [TestMethod]
        public void AFlatPictureStaysFlat_WhenItIsEnlargedInTheHighQualityModes()
        {
            using var source = new Bitmap(10, 10);
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 10; x++)
                    source.SetPixel(x, y, Color.FromArgb(255, 90, 160, 220));
            foreach (var mode in new[] { InterpolationMode.HighQualityBilinear, InterpolationMode.HighQualityBicubic, InterpolationMode.High })
            {
                using var big = Drawn(source, 37, 29, mode);
                foreach (var (x, y) in new[] { (0, 0), (36, 28), (18, 14), (3, 25) })
                {
                    var c = big.GetPixel(x, y);
                    Assert.AreEqual(255, c.A, $"{mode}");
                    Assert.AreEqual(90, c.R, 1.0, $"{mode}");
                    Assert.AreEqual(160, c.G, 1.0, $"{mode}");
                    Assert.AreEqual(220, c.B, 1.0, $"{mode}");
                }
            }
        }

        [TestMethod]
        public void ADrawAtTheSizeOfTheSource_IsACopy_InTheHighQualityModes()
        {
            using var source = Noise(30, 20, alpha: false, seed: 77);
            foreach (var mode in new[] { InterpolationMode.HighQualityBilinear, InterpolationMode.HighQualityBicubic, InterpolationMode.High })
            {
                using var copy = Drawn(source, 30, 20, mode);
                AssertSame(source, copy, mode.ToString());
            }
        }

        [TestMethod]
        public void ATurnedEnlargement_IsTheEnlargedPictureTurned_InTheHighQualityModes()
        {
            using var source = Noise(40, 30, alpha: false, seed: 4);
            using var straight = Drawn(source, 100, 75, InterpolationMode.HighQualityBilinear);
            using var turned = DrawnTurned(source, 160, 90f, 100, 75, InterpolationMode.HighQualityBilinear);

            // a quarter turn clockwise about the middle (80, 80): compare the interiors of the straight and the turned picture
            double sum = 0; int n = 0;
            for (int y = 8; y < 67; y++)
                for (int x = 8; x < 92; x++)
                {
                    // the straight picture is 100 wide and 75 high around the middle; its pixel (x, y) lands at (tx, ty)
                    int tx = 80 + (int)Math.Floor(37.5 - y), ty = 80 - 50 + x;
                    if (tx < 0 || ty < 0 || tx >= 160 || ty >= 160) continue;
                    sum += Math.Abs(straight.GetPixel(x, y).R - turned.GetPixel(tx, ty).R); n++;
                }
            Assert.IsTrue(n > 3000);
            Assert.IsTrue(sum / n < 6.0, $"the mean difference is {sum / n:F1}");
        }

        [TestMethod]
        public void ATurnedDrawAtTheSizeOfTheSource_ReadsPlainPoints_InTheHighQualityModes()
        {
            using var source = Noise(100, 75, alpha: false, seed: 8);
            using var high = DrawnTurned(source, 160, 90f, 100, 75, InterpolationMode.HighQualityBilinear);
            using var plain = DrawnTurned(source, 160, 90f, 100, 75, InterpolationMode.Bilinear);
            AssertSame(plain, high, "a quarter turn at the size of the source");
        }

        // ── PixelOffsetMode.Half: a pixel is at the middle of its square ──────

        private static Bitmap DrawnWithOffset(Bitmap source, int width, int height, InterpolationMode mode, PixelOffsetMode offset)
        {
            var target = new Bitmap(width, height);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = mode;
                g.PixelOffsetMode = offset;
                g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
            return target;
        }

        [TestMethod]
        public void ABilinearEnlargement_IsReadAtTheMiddleOfThePixels_WithTheHalfPixelOffsetMode()
        {
            using var source = WhiteColumnOnBlack(32, 16);

            // None: the white column is at x = 16 and the destination pixel 64 reads it whole
            using var corners = DrawnWithOffset(source, 128, 128, InterpolationMode.Bilinear, PixelOffsetMode.None);
            Assert.AreEqual(255, corners.GetPixel(64, 50).R);
            Assert.AreEqual(191, corners.GetPixel(63, 50).R, 1.5);

            // Half: the white column is the square 16 to 17, which is the destination pixels 64 to 67; the weights fall on both sides
            // of its middle, at 66, so the pixels 65 and 66 read 7/8 of it and 64 and 67 read 5/8
            using var middles = DrawnWithOffset(source, 128, 128, InterpolationMode.Bilinear, PixelOffsetMode.Half);
            Assert.AreEqual(223, middles.GetPixel(65, 50).R, 1.5);
            Assert.AreEqual(223, middles.GetPixel(66, 50).R, 1.5);
            Assert.AreEqual(159, middles.GetPixel(64, 50).R, 1.5);
            Assert.AreEqual(159, middles.GetPixel(67, 50).R, 1.5);
        }

        [TestMethod]
        public void TheNearestPixel_IsTheSquareThatHoldsThePosition_WithTheHalfPixelOffsetMode()
        {
            using var source = WhiteColumnOnBlack(16, 8);
            foreach (var offset in new[] { PixelOffsetMode.Half, PixelOffsetMode.HighQuality })
            {
                using var big = DrawnWithOffset(source, 64, 64, InterpolationMode.NearestNeighbor, offset);
                Assert.AreEqual(0, big.GetPixel(31, 10).R, $"{offset}");
                Assert.AreEqual(255, big.GetPixel(32, 10).R, $"{offset}");
                Assert.AreEqual(255, big.GetPixel(35, 10).R, $"{offset}");
                Assert.AreEqual(0, big.GetPixel(36, 10).R, $"{offset}");
            }
        }

        [DataTestMethod]
        [DataRow(PixelOffsetMode.Default)]
        [DataRow(PixelOffsetMode.None)]
        [DataRow(PixelOffsetMode.HighSpeed)]
        public void TheOtherPixelOffsetModes_ReadThePixelsAtTheirCoordinates(PixelOffsetMode offset)
        {
            using var source = WhiteColumnOnBlack(32, 16);
            using var big = DrawnWithOffset(source, 128, 128, InterpolationMode.Bilinear, offset);
            Assert.AreEqual(255, big.GetPixel(64, 50).R);
        }

        [TestMethod]
        public void TheHalfPixelOffsetMode_MovesAReductionByHalfAPixelsWorth()
        {
            // 4 to 1 in the high-quality mode: the destination pixel 0 reads about the source pixels 0 to 3 in either mode, and the mode
            // moves the window of the second pixel by 1.5 source pixels
            using var source = new Bitmap(64, 4);
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 64; x++)
                    source.SetPixel(x, y, Color.FromArgb(255, x * 4, x * 4, x * 4));
            using var none = DrawnWithOffset(source, 16, 1, InterpolationMode.HighQualityBilinear, PixelOffsetMode.None);
            using var half = DrawnWithOffset(source, 16, 1, InterpolationMode.HighQualityBilinear, PixelOffsetMode.Half);
            Assert.IsTrue(half.GetPixel(8, 0).R > none.GetPixel(8, 0).R + 4, $"{half.GetPixel(8, 0).R} against {none.GetPixel(8, 0).R}");
        }

        [TestMethod]
        public void ATurnedDrawWithTheHalfPixelOffsetMode_KeepsTheShapeOfTheDraw()
        {
            using var source = Noise(60, 45, alpha: false, seed: 12);
            using var none = new Bitmap(160, 160);
            using var half = new Bitmap(160, 160);
            foreach (var (target, offset) in new[] { (none, PixelOffsetMode.None), (half, PixelOffsetMode.Half) })
                using (var g = Graphics.FromImage(target))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = offset;
                    g.TranslateTransform(80, 80);
                    g.RotateTransform(30);
                    g.DrawImage(source, new Rectangle(-30, -22, 60, 45), 0, 0, 60, 45, GraphicsUnit.Pixel);
                }
            int covered = 0;
            for (int y = 0; y < 160; y++)
                for (int x = 0; x < 160; x++)
                    if (half.GetPixel(x, y).A != 0 && none.GetPixel(x, y).A != 0) covered++;
            Assert.IsTrue(covered > 2300, $"{covered}");
        }

        [TestMethod]
        public void TheSameWorksThroughResize_AndThePlainBilinearModeKeepsItsPoints()
        {
            using var source = Checkerboard(64);

            using var resized = ImageOps.Resize(source, 32, 32);
            Assert.AreEqual(127.5, resized.GetPixel(16, 16).R, 2.0, "the default of Resize is high-quality bicubic");

            // GDI+ reads four points in the plain modes, which at this size means one colour for the whole picture
            foreach (var mode in new[] { InterpolationMode.NearestNeighbor, InterpolationMode.Bilinear, InterpolationMode.Bicubic })
            {
                using var small = Drawn(source, 32, 32, mode);
                Assert.AreEqual(255, small.GetPixel(16, 16).R, $"{mode}");
            }
        }

        [TestMethod]
        public void ADrawnReductionThatFillsOnlyPartOfTheTarget_IsClippedAndBlended()
        {
            using var source = Checkerboard(64);
            using var target = new Bitmap(50, 50);
            using (var g = Graphics.FromImage(target))
            {
                g.Clear(Color.Red);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(source, new Rectangle(10, 10, 32, 32), 0, 0, 64, 64, GraphicsUnit.Pixel);
            }

            Assert.AreEqual(Color.Red.ToArgb(), target.GetPixel(5, 5).ToArgb(), "outside the rectangle");
            Assert.AreEqual(127.5, target.GetPixel(26, 26).R, 2.0);
            Assert.AreEqual(127.5, target.GetPixel(26, 26).G, 2.0);
        }

        private static Bitmap DrawnWithWrap(Bitmap source, int width, int height, InterpolationMode mode, WrapMode? wrap)
        {
            var target = new Bitmap(width, height);
            using var attributes = new ImageAttributes();
            if (wrap != null) attributes.SetWrapMode(wrap.Value);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = mode;
                g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            }
            return target;
        }

        [DataTestMethod]
        [DataRow(WrapMode.Tile)]
        [DataRow(WrapMode.TileFlipX)]
        [DataRow(WrapMode.TileFlipXY)]
        [DataRow(WrapMode.Clamp)]
        public void AReductionWithAWrapMode_IsAveragedAsWithout(WrapMode wrap)
        {
            using var source = Checkerboard(64);
            foreach (var mode in new[] { InterpolationMode.HighQualityBilinear, InterpolationMode.HighQualityBicubic })
            {
                using var target = DrawnWithWrap(source, 32, 32, mode, wrap);
                Assert.AreEqual(127.5, target.GetPixel(16, 16).R, 2.0, $"{mode} with {wrap}");
            }
        }

        [TestMethod]
        public void TheEdgesOfAReduction_ReadTheOtherSideOfThePicture_WithATileWrapMode()
        {
            // black on the left half, white on the right half
            using var source = new Bitmap(64, 8);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 64; x++)
                    source.SetPixel(x, y, x < 32 ? Color.Black : Color.White);

            using var plain = DrawnWithWrap(source, 16, 2, InterpolationMode.HighQualityBilinear, null);
            using var clamped = DrawnWithWrap(source, 16, 2, InterpolationMode.HighQualityBilinear, WrapMode.Clamp);
            using var tiled = DrawnWithWrap(source, 16, 2, InterpolationMode.HighQualityBilinear, WrapMode.Tile);
            using var mirrored = DrawnWithWrap(source, 16, 2, InterpolationMode.HighQualityBilinear, WrapMode.TileFlipX);

            Assert.AreEqual(0, plain.GetPixel(0, 0).R, 2, "the first column sees only its own side");
            Assert.AreEqual(plain.GetPixel(0, 0).R, clamped.GetPixel(0, 0).R, "Clamp is the same as no wrap mode");
            Assert.IsTrue(tiled.GetPixel(0, 0).R > 20, "the tile before the picture ends with white");
            Assert.AreEqual(0, mirrored.GetPixel(0, 0).R, 2, "the mirrored tile before the picture starts with black");
            Assert.AreEqual(plain.GetPixel(8, 1).R, tiled.GetPixel(8, 1).R, "away from the edges nothing changes");
        }

        private static Bitmap DrawnTurned(Bitmap source, int size, float angle, int destWidth, int destHeight, InterpolationMode mode)
        {
            var target = new Bitmap(size, size);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = mode;
                g.TranslateTransform(size / 2f, size / 2f);
                g.RotateTransform(angle);
                g.DrawImage(source, new Rectangle(-destWidth / 2, -destHeight / 2, destWidth, destHeight), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
            return target;
        }

        [DataTestMethod]
        [DataRow(InterpolationMode.HighQualityBilinear, 30f)]
        [DataRow(InterpolationMode.HighQualityBicubic, 30f)]
        [DataRow(InterpolationMode.HighQualityBilinear, 45f)]
        [DataRow(InterpolationMode.HighQualityBicubic, 90f)]
        [DataRow(InterpolationMode.High, 180f)]
        public void ATurnedReduction_IsAveraged_InTheHighQualityModes(InterpolationMode mode, float angle)
        {
            using var source = Checkerboard(256);
            using var target = DrawnTurned(source, 160, angle, 100, 100, mode);

            // the middle of the picture is the grey of the average, not a mix of black and white points
            for (int y = 70; y <= 90; y += 4)
                for (int x = 70; x <= 90; x += 4)
                    Assert.AreEqual(127.5, target.GetPixel(x, y).R, 6.0, $"{mode} at {angle} degrees, pixel {x},{y}");
        }

        [TestMethod]
        public void ATurnedReduction_OfTheBilinearMode_StillReadsPoints()
        {
            using var source = Checkerboard(256);
            using var target = DrawnTurned(source, 160, 30f, 100, 100, InterpolationMode.Bilinear);

            // four points of a one-pixel checkerboard vary from pixel to pixel; an average would be flat
            double sum = 0, sumSquares = 0;
            int n = 0;
            for (int y = 60; y < 100; y++)
                for (int x = 60; x < 100; x++)
                {
                    int r = target.GetPixel(x, y).R;
                    sum += r; sumSquares += (double)r * r; n++;
                }
            double deviation = Math.Sqrt(sumSquares / n - (sum / n) * (sum / n));
            Assert.IsTrue(deviation > 40, $"the deviation of the pixels is {deviation:F1}");
        }

        [TestMethod]
        public void ASkewedReduction_IsAveragedInTheHighQualityModes()
        {
            using var source = Checkerboard(256);
            using var target = new Bitmap(160, 160);
            using (var g = Graphics.FromImage(target))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.MultiplyTransform(new Matrix(0.3f, 0.1f, 0.12f, 0.35f, 20, 10));
                g.DrawImage(source, new Rectangle(0, 0, 256, 256), 0, 0, 256, 256, GraphicsUnit.Pixel);
            }
            Assert.AreEqual(127.5, target.GetPixel(60, 60).R, 6.0);
        }

        [TestMethod]
        public void ATurnedReductionWithAlpha_KeepsTheColourOfTheOpaquePixels()
        {
            using var source = new Bitmap(128, 128);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    source.SetPixel(x, y, x < 64 ? Color.FromArgb(255, 200, 40, 40) : Color.FromArgb(0, 0, 0, 255));
            using var target = DrawnTurned(source, 160, 30f, 64, 64, InterpolationMode.HighQualityBilinear);
            var inside = target.GetPixel(70, 80);
            Assert.AreEqual(255, inside.A, 2);
            Assert.AreEqual(200, inside.R, 3);
            Assert.AreEqual(40, inside.G, 3);
        }

        [TestMethod]
        public void ALargeReduction_FinishesInReasonableTime()
        {
            using var source = Noise(1500, 1000, alpha: false);
            var clock = System.Diagnostics.Stopwatch.StartNew();

            using var small = Drawn(source, 150, 100, InterpolationMode.HighQualityBicubic);

            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(30), "took " + clock.Elapsed);
        }
    }
}
