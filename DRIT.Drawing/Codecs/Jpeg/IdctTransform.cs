using System;

namespace DRIT.Drawing.Codecs.Jpeg
{
    internal static class IdctTransform
    {
        // Fixed-point constants of the Loeffler-Ligtenberg-Moschytz IDCT (13 fractional bits), as used by
        // libjpeg's default "islow" implementation, so results match libjpeg to within rounding.
        private const int ConstBits = 13;
        private const int Pass1Bits = 2;
        private const int Fix_0_298631336 = 2446;
        private const int Fix_0_390180644 = 3196;
        private const int Fix_0_541196100 = 4433;
        private const int Fix_0_765366865 = 6270;
        private const int Fix_0_899976223 = 7373;
        private const int Fix_1_175875602 = 9633;
        private const int Fix_1_501321110 = 12299;
        private const int Fix_1_847759065 = 15137;
        private const int Fix_1_961570560 = 16069;
        private const int Fix_2_053119869 = 16819;
        private const int Fix_2_562915447 = 20995;
        private const int Fix_3_072711026 = 25172;

        [ThreadStatic]
        private static int[]? _workspace;

        /// <summary>
        /// Inverse DCT of one 8x8 block of dequantised coefficients (natural row-major order) into level-shifted,
        /// clamped 8-bit samples. Integer arithmetic only: the result is identical on every platform even for
        /// corrupt coefficients (overflow wraps, then the sample is clamped).
        /// </summary>
        public static void TransformBlock(int[] coeffs, byte[] destination)
        {
            if (coeffs == null) throw new ArgumentNullException(nameof(coeffs));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (coeffs.Length < 64) throw new ArgumentException("IDCT requires 64 coefficients.", nameof(coeffs));
            if (destination.Length < 64) throw new ArgumentException("IDCT destination must contain at least 64 bytes.", nameof(destination));

            unchecked
            {
                int[] ws = _workspace ??= new int[64];

                // Pass 1: columns of the input into the workspace.
                for (int col = 0; col < 8; col++)
                {
                    if (coeffs[col + 8] == 0 && coeffs[col + 16] == 0 && coeffs[col + 24] == 0 && coeffs[col + 32] == 0
                        && coeffs[col + 40] == 0 && coeffs[col + 48] == 0 && coeffs[col + 56] == 0)
                    {
                        int dc = coeffs[col] << Pass1Bits;
                        ws[col] = dc; ws[col + 8] = dc; ws[col + 16] = dc; ws[col + 24] = dc;
                        ws[col + 32] = dc; ws[col + 40] = dc; ws[col + 48] = dc; ws[col + 56] = dc;
                        continue;
                    }

                    int z2 = coeffs[col + 16];
                    int z3 = coeffs[col + 48];
                    int z1 = (z2 + z3) * Fix_0_541196100;
                    int tmp2 = z1 + z3 * -Fix_1_847759065;
                    int tmp3 = z1 + z2 * Fix_0_765366865;

                    z2 = coeffs[col];
                    z3 = coeffs[col + 32];
                    int tmp0 = (z2 + z3) << ConstBits;
                    int tmp1 = (z2 - z3) << ConstBits;

                    int tmp10 = tmp0 + tmp3;
                    int tmp13 = tmp0 - tmp3;
                    int tmp11 = tmp1 + tmp2;
                    int tmp12 = tmp1 - tmp2;

                    tmp0 = coeffs[col + 56];
                    tmp1 = coeffs[col + 40];
                    tmp2 = coeffs[col + 24];
                    tmp3 = coeffs[col + 8];

                    z1 = tmp0 + tmp3;
                    z2 = tmp1 + tmp2;
                    z3 = tmp0 + tmp2;
                    int z4 = tmp1 + tmp3;
                    int z5 = (z3 + z4) * Fix_1_175875602;

                    tmp0 *= Fix_0_298631336;
                    tmp1 *= Fix_2_053119869;
                    tmp2 *= Fix_3_072711026;
                    tmp3 *= Fix_1_501321110;
                    z1 *= -Fix_0_899976223;
                    z2 *= -Fix_2_562915447;
                    z3 *= -Fix_1_961570560;
                    z4 *= -Fix_0_390180644;

                    z3 += z5;
                    z4 += z5;

                    tmp0 += z1 + z3;
                    tmp1 += z2 + z4;
                    tmp2 += z2 + z3;
                    tmp3 += z1 + z4;

                    const int shift = ConstBits - Pass1Bits;
                    const int round = 1 << (shift - 1);
                    ws[col]      = (tmp10 + tmp3 + round) >> shift;
                    ws[col + 56] = (tmp10 - tmp3 + round) >> shift;
                    ws[col + 8]  = (tmp11 + tmp2 + round) >> shift;
                    ws[col + 48] = (tmp11 - tmp2 + round) >> shift;
                    ws[col + 16] = (tmp12 + tmp1 + round) >> shift;
                    ws[col + 40] = (tmp12 - tmp1 + round) >> shift;
                    ws[col + 24] = (tmp13 + tmp0 + round) >> shift;
                    ws[col + 32] = (tmp13 - tmp0 + round) >> shift;
                }

                // Pass 2: rows of the workspace into samples.
                for (int row = 0; row < 8; row++)
                {
                    int o = row * 8;
                    if (ws[o + 1] == 0 && ws[o + 2] == 0 && ws[o + 3] == 0 && ws[o + 4] == 0
                        && ws[o + 5] == 0 && ws[o + 6] == 0 && ws[o + 7] == 0)
                    {
                        byte dc = Clamp(((ws[o] + (1 << (Pass1Bits + 2))) >> (Pass1Bits + 3)) + 128);
                        for (int i = 0; i < 8; i++) destination[o + i] = dc;
                        continue;
                    }

                    int z2 = ws[o + 2];
                    int z3 = ws[o + 6];
                    int z1 = (z2 + z3) * Fix_0_541196100;
                    int tmp2 = z1 + z3 * -Fix_1_847759065;
                    int tmp3 = z1 + z2 * Fix_0_765366865;

                    int tmp0 = (ws[o] + ws[o + 4]) << ConstBits;
                    int tmp1 = (ws[o] - ws[o + 4]) << ConstBits;

                    int tmp10 = tmp0 + tmp3;
                    int tmp13 = tmp0 - tmp3;
                    int tmp11 = tmp1 + tmp2;
                    int tmp12 = tmp1 - tmp2;

                    tmp0 = ws[o + 7];
                    tmp1 = ws[o + 5];
                    tmp2 = ws[o + 3];
                    tmp3 = ws[o + 1];

                    z1 = tmp0 + tmp3;
                    z2 = tmp1 + tmp2;
                    z3 = tmp0 + tmp2;
                    int z4 = tmp1 + tmp3;
                    int z5 = (z3 + z4) * Fix_1_175875602;

                    tmp0 *= Fix_0_298631336;
                    tmp1 *= Fix_2_053119869;
                    tmp2 *= Fix_3_072711026;
                    tmp3 *= Fix_1_501321110;
                    z1 *= -Fix_0_899976223;
                    z2 *= -Fix_2_562915447;
                    z3 *= -Fix_1_961570560;
                    z4 *= -Fix_0_390180644;

                    z3 += z5;
                    z4 += z5;

                    tmp0 += z1 + z3;
                    tmp1 += z2 + z4;
                    tmp2 += z2 + z3;
                    tmp3 += z1 + z4;

                    const int shift = ConstBits + Pass1Bits + 3;
                    const int round = 1 << (shift - 1);
                    destination[o]     = Clamp(((tmp10 + tmp3 + round) >> shift) + 128);
                    destination[o + 7] = Clamp(((tmp10 - tmp3 + round) >> shift) + 128);
                    destination[o + 1] = Clamp(((tmp11 + tmp2 + round) >> shift) + 128);
                    destination[o + 6] = Clamp(((tmp11 - tmp2 + round) >> shift) + 128);
                    destination[o + 2] = Clamp(((tmp12 + tmp1 + round) >> shift) + 128);
                    destination[o + 5] = Clamp(((tmp12 - tmp1 + round) >> shift) + 128);
                    destination[o + 3] = Clamp(((tmp13 + tmp0 + round) >> shift) + 128);
                    destination[o + 4] = Clamp(((tmp13 - tmp0 + round) >> shift) + 128);
                }
            }
        }

        [ThreadStatic]
        private static double[]? _reducedTemp;

        /// <summary>
        /// The picture of an 8x8 block at 1/2, 1/4 or 1/8 of the size (n = 4, 2 or 1 samples a side), computed without the full block: every output sample is the
        /// mean of the 8/n by 8/n samples it stands for, which is exactly the area average of the full-size decode. The mean of a basis function over a group of
        /// samples is tabulated once per n (<c>ReducedBoxTable</c>); all 8 coefficients of a row and column take part, so a steep ramp inside a block comes out
        /// straight (using only the lowest n coefficients would make it zigzag).
        /// </summary>
        public static void TransformReducedBlock(int[] coeffs, int n, byte[] destination)
        {
            if (n == 8) { TransformBlock(coeffs, destination); return; }
            if (n == 1)
            {
                destination[0] = Clamp(DivRound(coeffs[0], 8) + 128);
                return;
            }

            double[] temp = _reducedTemp ??= new double[64];
            if (n == 4)
                ReducedFour(coeffs, temp, destination);
            else
                ReducedTwo(coeffs, temp, destination);
        }

        // The mean of two neighbouring samples of the 8-point inverse DCT is a 4-point inverse DCT of folded coefficients, and the mean of
        // four is a two-point one, because the cosine of the mean of a group factors: mean over x = 2k, 2k+1 of cos((2x+1)u pi/16) is
        // cos((2k+1) u pi/8) * cos(u pi/16). So the matrix product of the table (ReducedBoxTable) is done as butterflies, which is the same
        // sum with about a third of the multiplications and no table walk. Frequency 4 never reaches a half-size sample and the even
        // frequencies above 0 never reach a quarter-size one (UsesCoefficient), so they are not read.
        private static readonly double[] FoldWeight = BuildFoldWeights();
        private static readonly double CosPi8 = Math.Cos(Math.PI / 8), CosThreePi8 = Math.Cos(3 * Math.PI / 8), CosPi4 = Math.Cos(Math.PI / 4);

        private static double[] BuildFoldWeights()
        {
            var w = new double[8];
            for (int u = 0; u < 8; u++)
                w[u] = 0.5 * (u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0) * Math.Cos(u * Math.PI / 16.0);
            return w;
        }

        /// <summary>One dimension of a half-size block: the four samples from the eight coefficients, with the weights of the frequencies applied.</summary>
        private static void FourPoint(double f0, double f1, double f2, double f3, double f5, double f6, double f7,
            out double s0, out double s1, out double s2, out double s3)
        {
            double[] w = FoldWeight;
            double g0 = w[0] * f0;
            double g1 = w[1] * f1 - w[7] * f7;
            double g2 = w[2] * f2 - w[6] * f6;
            double g3 = w[3] * f3 - w[5] * f5;
            double even0 = g0 + g2 * CosPi4, even1 = g0 - g2 * CosPi4;
            double odd0 = g1 * CosPi8 + g3 * CosThreePi8, odd1 = g1 * CosThreePi8 - g3 * CosPi8;
            s0 = even0 + odd0;
            s3 = even0 - odd0;
            s1 = even1 + odd1;
            s2 = even1 - odd1;
        }

        private static void ReducedFour(int[] c, double[] temp, byte[] destination)
        {
            // rows of the coefficients: temp[v][k], k = the four samples across, still a coefficient (weighted) down
            for (int v = 0; v < 8; v++)
            {
                int at = v * 8;
                FourPoint(c[at], c[at + 1], c[at + 2], c[at + 3], c[at + 5], c[at + 6], c[at + 7],
                    out temp[v * 4], out temp[v * 4 + 1], out temp[v * 4 + 2], out temp[v * 4 + 3]);
            }
            for (int k = 0; k < 4; k++)
            {
                FourPoint(temp[k], temp[4 + k], temp[8 + k], temp[12 + k], temp[20 + k], temp[24 + k], temp[28 + k],
                    out double s0, out double s1, out double s2, out double s3);
                destination[k] = Clamp((int)Math.Round(s0) + 128);
                destination[4 + k] = Clamp((int)Math.Round(s1) + 128);
                destination[8 + k] = Clamp((int)Math.Round(s2) + 128);
                destination[12 + k] = Clamp((int)Math.Round(s3) + 128);
            }
        }

        private static void ReducedTwo(int[] c, double[] temp, byte[] destination)
        {
            // box[1][u] = (-1)^u box[0][u], and the even frequencies above 0 have a mean of zero: one sample is E + O, the other E - O
            double[] box = ReducedBoxTable[2];
            double b0 = box[0], b1 = box[1], b3 = box[3], b5 = box[5], b7 = box[7];
            for (int v = 0; v < 8; v++)
            {
                int at = v * 8;
                double even = b0 * c[at];
                double odd = b1 * c[at + 1] + b3 * c[at + 3] + b5 * c[at + 5] + b7 * c[at + 7];
                temp[v * 2] = even + odd;
                temp[v * 2 + 1] = even - odd;
            }
            for (int k = 0; k < 2; k++)
            {
                double even = b0 * temp[k];
                double odd = b1 * temp[2 + k] + b3 * temp[6 + k] + b5 * temp[10 + k] + b7 * temp[14 + k];
                destination[k] = Clamp((int)Math.Round(even + odd) + 128);
                destination[2 + k] = Clamp((int)Math.Round(even - odd) + 128);
            }
        }

        /// <summary>
        /// Whether horizontal (or vertical) frequency <paramref name="frequency"/> contributes to the samples of a block reduced to
        /// <paramref name="n"/> a side. The mean of a basis function over a group of samples is zero for some frequencies (for n = 2 the
        /// even ones above 0, for n = 4 frequency 4), so the coefficients that combine only such frequencies never reach the output and a
        /// decode need not keep them.
        /// </summary>
        public static bool UsesCoefficient(int n, int frequency)
        {
            if (n >= 8)
                return true;
            if (n == 1)
                return frequency == 0;

            double[] box = ReducedBoxTable[n];
            for (int k = 0; k < n; k++)
            {
                if (Math.Abs(box[k * 8 + frequency]) > 1e-9)
                    return true;
            }
            return false;
        }

        private static int DivRound(int value, int divisor)
            => value >= 0 ? (value + divisor / 2) / divisor : -((-value + divisor / 2) / divisor);

        private static readonly double[][] ReducedBoxTable = { Array.Empty<double>(), Array.Empty<double>(), BuildReducedBox(2), Array.Empty<double>(), BuildReducedBox(4) };

        // box[k * 8 + u]: the mean, over the 8/n samples of group k, of the one-dimensional basis function u of the 8-point inverse DCT (scaled by 1/2, so that
        // the two dimensions together carry the usual 1/4).
        private static double[] BuildReducedBox(int n)
        {
            int group = 8 / n;
            var table = new double[n * 8];
            for (int k = 0; k < n; k++)
                for (int u = 0; u < 8; u++)
                {
                    double sum = 0;
                    for (int x = k * group; x < (k + 1) * group; x++)
                        sum += Math.Cos((2 * x + 1) * u * Math.PI / 16.0);
                    double weight = 0.5 * (u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0) * sum / group;
                    // Where the mean is zero by symmetry the sum above is a rounding residue (about 1e-17). Making it exactly zero keeps a
                    // coefficient that is not kept from nudging a sample that lies on a rounding tie, so a decode that drops such
                    // coefficients gives the same samples as one that keeps them.
                    table[k * 8 + u] = Math.Abs(weight) < 1e-12 ? 0.0 : weight;
                }
            return table;
        }

        private static byte Clamp(int value) => value < 0 ? (byte)0 : value > 255 ? (byte)255 : (byte)value;

        // ── Reference implementation (tests only) ────────────────────────────────

        private static readonly double InvSqrt2 = 1.0 / Math.Sqrt(2.0);
        private static readonly double[,] Cosine = BuildCosineTable();

        /// <summary>
        /// Direct floating-point evaluation of the IDCT definition, used by tests as the accuracy reference for
        /// <see cref="TransformBlock"/>. Far too slow for decoding.
        /// </summary>
        internal static void ReferenceTransformBlock(int[] coeffs, byte[] destination)
        {
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    double sum = 0.0;
                    for (int v = 0; v < 8; v++)
                    {
                        double cv = v == 0 ? InvSqrt2 : 1.0;
                        for (int u = 0; u < 8; u++)
                        {
                            double cu = u == 0 ? InvSqrt2 : 1.0;
                            sum += cu * cv * coeffs[v * 8 + u] * Cosine[x, u] * Cosine[y, v];
                        }
                    }

                    double sample = Math.Round(0.25 * sum + 128.0);
                    destination[y * 8 + x] = sample <= 0 ? (byte)0 : sample >= 255 ? (byte)255 : (byte)sample;
                }
            }
        }

        private static double[,] BuildCosineTable()
        {
            var table = new double[8, 8];
            for (int x = 0; x < 8; x++)
            {
                for (int u = 0; u < 8; u++)
                {
                    table[x, u] = Math.Cos(((2.0 * x + 1.0) * u * Math.PI) / 16.0);
                }
            }

            return table;
        }
    }
}
