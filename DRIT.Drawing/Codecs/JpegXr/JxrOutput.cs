using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>
    /// Output formatting of ITU-T T.832 9.10: chroma upsampling, conversion to the output colour format, bias, scaling,
    /// clipping and windowing, followed by the reduction of every sample to eight bits.
    /// </summary>
    internal static class JxrOutput
    {
        private static readonly int[][] UpsampleFilter =
        {
            new[] { 4, 4, 0, 8 }, new[] { 5, 3, 1, 7 }, new[] { 6, 2, 2, 6 }, new[] { 7, 1, 3, 5 }, new[] { 8, 0, 4, 4 }, new[] { 8, 0, 0, 8 },
        };

        /// <summary>Converts the samples to 8-bit BGRA pixels of the visible image (width * height * 4 bytes).</summary>
        /// <param name="h">The image header.</param>
        /// <param name="color">The reconstructed colour plane.</param>
        /// <param name="colorHeader">The plane header that belongs to <paramref name="color"/>.</param>
        /// <param name="alpha">The reconstructed alpha plane (one channel), or null.</param>
        /// <param name="alphaHeader">The plane header that belongs to <paramref name="alpha"/>.</param>
        /// <param name="alphaDepth">The bit depth code of the alpha plane (unused without alpha).</param>
        /// <param name="allocate">Gives the buffer for the pixels (four bytes each, width * height of them), or null for a new one.</param>
        /// <param name="native">When not null, receives the samples of a CMYK image before the conversion to RGB (four bytes per pixel, test aid).</param>
        public static byte[] ToBgra(JxrImageHeader h, JxrSamples color, JxrPlaneHeader colorHeader, JxrSamples? alpha, JxrPlaneHeader? alphaHeader, int alphaDepth, byte[]? native = null, Func<int, int, byte[]?>? allocate = null)
        {
            int width = h.Width, height = h.Height;
            int extW = h.MbWidth * 16, extH = h.MbHeight * 16;
            int cf = colorHeader.ColorFormat;
            int outFmt = h.OutputColorFormat;
            int depth = h.OutputBitDepth;
            int channels = color.Channels;

            // 1. bring every channel to the size of the first one
            var ch = new int[channels][];
            for (int c = 0; c < channels; c++)
            {
                int[] data = color.Data[c];
                int w = color.Width[c], hh = color.Height[c];
                if (c > 0 && (cf == JxrColorFormat.Yuv420 || cf == JxrColorFormat.Yuv422))
                {
                    if (cf == JxrColorFormat.Yuv420)
                    {
                        data = Upsample(data, w, hh, false, colorHeader.ChromaCenteringY);
                        hh *= 2;
                    }
                    data = Upsample(data, w, hh, true, colorHeader.ChromaCenteringX);
                    w *= 2;
                }
                ch[c] = data;
            }
            int stride = extW;
            if (color.Width[0] != extW || color.Height[0] != extH)
                throw new InvalidDataException("The JPEG XR plane does not match the image size.");
            int count = checked(extW * extH);

            // 2. colour format conversion
            int[][] comp;
            switch (outFmt)
            {
                case JxrColorFormat.YOnly:
                    comp = new[] { ch[0] };
                    break;
                case JxrColorFormat.Rgb:
                case JxrColorFormat.Rgbe:
                case JxrColorFormat.Yuv444:
                case JxrColorFormat.Yuv422:
                case JxrColorFormat.Yuv420:
                    if (cf == JxrColorFormat.YOnly)
                        comp = new[] { ch[0], ch[0], ch[0] };
                    else if (channels >= 3)
                    {
                        // t = -U; G = Y - floor(t / 2); R = t + G - ceil(V / 2); B = V + R
                        // in place: the three planes are the biggest thing in memory, and Y, U and V of a pixel are not needed once its R, G and B are known
                        int[] yy = ch[0], uu = ch[1], vv = ch[2];
                        for (int i = 0; i < count; i++)
                        {
                            int t = -uu[i];
                            int gg = yy[i] - (t >> 1);
                            int rr = t + gg - ((vv[i] + 1) >> 1);
                            int bb = vv[i] + rr;
                            yy[i] = rr; uu[i] = gg; vv[i] = bb;
                        }
                        comp = new[] { yy, uu, vv };
                    }
                    else throw new InvalidDataException("The JPEG XR colour format needs three channels.");
                    break;
                case JxrColorFormat.Cmyk:
                    if (channels < 4) throw new InvalidDataException("The JPEG XR colour format needs four channels.");
                    if (cf == JxrColorFormat.Cmyk)
                    {
                        int[] yy = ch[0], uu = ch[1], vv = ch[2], kk = ch[3];
                        for (int i = 0; i < count; i++)
                        {
                            int kv = kk[i] + (yy[i] >> 1);
                            int mv = kv - yy[i] - (uu[i] >> 1);
                            int cv = uu[i] + mv + (vv[i] >> 1);
                            yy[i] = cv; uu[i] = mv; vv[i] = cv - vv[i]; kk[i] = kv;
                        }
                        comp = new[] { yy, uu, vv, kk };
                    }
                    else comp = new[] { ch[0], ch[1], ch[2], ch[3] };
                    break;
                default:
                    if (outFmt == 5) // CMYKDIRECT
                    {
                        comp = new[] { ch[1], ch[2], ch[3], ch[0] };
                        break;
                    }
                    comp = ch;
                    break;
            }

            // 3. bias, scaling, clipping and reduction to eight bits
            var plan = new SamplePlan(h, colorHeader, outFmt, depth);
            int visibleW = width, visibleH = height;
            // the caller may own the buffer the pixels end up in (a bitmap), which saves a copy of the whole image
            int bytes = checked(visibleW * visibleH * 4);
            var bgra = allocate?.Invoke(visibleW, visibleH);
            if (bgra == null || bgra.Length != bytes) bgra = new byte[bytes];
            int nc = comp.Length;
            bool cmyk = outFmt == JxrColorFormat.Cmyk;
            var v = new int[Math.Max(nc, 4)];
            int[]? alphaPlane = alpha?.Data[0];
            if (alphaPlane != null && (alpha!.Width[0] != extW || alpha.Height[0] != extH))
                throw new InvalidDataException("The JPEG XR alpha plane does not match the image size.");
            SamplePlan? alphaPlan = alphaHeader == null ? null : new SamplePlan(h, alphaHeader, JxrColorFormat.YOnly, alphaDepth);

            for (int y = 0; y < visibleH; y++)
            {
                int srcRow = (y + h.MarginTop) * stride + h.MarginLeft;
                int dst = y * visibleW * 4;
                for (int x = 0; x < visibleW; x++, dst += 4)
                {
                    int idx = srcRow + x;
                    if (plan.Packed)
                    {
                        int r, g, b;
                        plan.Unpack(comp[0][idx], comp.Length > 1 ? comp[1][idx] : 0, comp.Length > 2 ? comp[2][idx] : 0, out r, out g, out b);
                        bgra[dst] = (byte)b; bgra[dst + 1] = (byte)g; bgra[dst + 2] = (byte)r; bgra[dst + 3] = 255;
                        continue;
                    }
                    for (int c = 0; c < nc; c++) v[c] = plan.ToByte(comp[c][idx], cmyk ? (c == 3 ? 2 : 1) : 0);
                    if (native != null) for (int c = 0; c < nc; c++) native[(y * visibleW + x) * nc + c] = (byte)v[c];
                    byte a = 255;
                    if (alphaPlane != null) a = (byte)alphaPlan!.ToByte(alphaPlane[idx], 0);
                    if (cmyk)
                    {
                        // v holds C, M, Y, K with 255 = full ink
                        int k = 255 - v[3];
                        bgra[dst] = (byte)((255 - v[2]) * k / 255);
                        bgra[dst + 1] = (byte)((255 - v[1]) * k / 255);
                        bgra[dst + 2] = (byte)((255 - v[0]) * k / 255);
                    }
                    else if (nc >= 3 && outFmt != JxrColorFormat.YOnly)
                    {
                        bgra[dst] = (byte)v[2]; bgra[dst + 1] = (byte)v[1]; bgra[dst + 2] = (byte)v[0];
                    }
                    else
                    {
                        bgra[dst] = bgra[dst + 1] = bgra[dst + 2] = (byte)v[0];
                    }
                    bgra[dst + 3] = a;
                }
            }
            return bgra;
        }

        private static int[] Upsample(int[] src, int w, int h, bool horizontal, int centering)
        {
            if (centering < 0 || centering > 5) centering = 0;
            int[] f = UpsampleFilter[centering];
            if (horizontal)
            {
                var dst = new int[checked(w * 2 * h)];
                for (int y = 0; y < h; y++)
                {
                    int s = y * w, d = y * w * 2;
                    for (int k = 0; k < w; k++)
                    {
                        dst[d + 2 * k] = (f[2] * src[s + Math.Max(0, k - 1)] + f[3] * src[s + k] + 4) >> 3;
                        dst[d + 2 * k + 1] = (f[0] * src[s + k] + f[1] * src[s + Math.Min(w - 1, k + 1)] + 4) >> 3;
                    }
                }
                return dst;
            }
            else
            {
                var dst = new int[checked(w * h * 2)];
                for (int x = 0; x < w; x++)
                    for (int k = 0; k < h; k++)
                    {
                        dst[(2 * k) * w + x] = (f[2] * src[Math.Max(0, k - 1) * w + x] + f[3] * src[k * w + x] + 4) >> 3;
                        dst[(2 * k + 1) * w + x] = (f[0] * src[k * w + x] + f[1] * src[Math.Min(h - 1, k + 1) * w + x] + 4) >> 3;
                    }
                return dst;
            }
        }

        /// <summary>Bias, scaling, post scaling and clipping of one output channel, reduced to eight bits.</summary>
        private sealed class SamplePlan
        {
            private readonly int _depth, _bias, _scale, _round, _shift, _lenMantissa, _expBias, _baseBias;
            private readonly bool _swap;
            public readonly bool Packed;

            public SamplePlan(JxrImageHeader h, JxrPlaneHeader ph, int outFmt, int depth)
            {
                _depth = depth;
                _shift = ph.LenMantissaOrShift;
                _lenMantissa = ph.LenMantissaOrShift;
                _expBias = ph.ExpBias;
                _swap = !h.RedBlueNotSwapped;
                int scale = ph.Scaled ? 3 : 0;
                int bias;
                switch (depth)
                {
                    case JxrBitDepth.Bd5: bias = 1 << 4; break;
                    case JxrBitDepth.Bd565: bias = 1 << 5; break;
                    case JxrBitDepth.Bd8: bias = 1 << 7; break;
                    case JxrBitDepth.Bd10: bias = 1 << 9; break;
                    case JxrBitDepth.Bd16: bias = 1 << 15; break;
                    default: bias = 0; break;
                }
                if (depth == JxrBitDepth.Bd16 || depth == JxrBitDepth.Bd16S || depth == JxrBitDepth.Bd32S)
                    bias >>= _shift & 31;
                _baseBias = bias;
                _bias = bias << scale;
                _scale = scale;
                switch (depth)
                {
                    case JxrBitDepth.Bd1White:
                    case JxrBitDepth.Bd1Black:
                    case JxrBitDepth.Bd16:
                        _round = scale == 0 ? 0 : 4;
                        break;
                    default:
                        _round = scale == 0 ? 0 : 3;
                        break;
                }
                Packed = depth == JxrBitDepth.Bd5 || depth == JxrBitDepth.Bd565 || depth == JxrBitDepth.Bd10;
                if (depth == JxrBitDepth.Bd32)
                    throw new NotSupportedException("JPEG XR images with unsigned 32-bit samples are not supported.");
            }

            private int Scale(int v, int extra) => (v + _bias + _round) >> (_scale + extra);

            // CMYK: the cyan, magenta and yellow samples carry half of the bias, the black samples subtract it
            private int ScaleCmyk(int v, bool black) => (v + (((_baseBias >> 1) << _scale) * (black ? -1 : 1)) + _round) >> _scale;

            public void Unpack(int a, int b, int c, out int r, out int g, out int bl)
            {
                int ra, ga, ba;
                switch (_depth)
                {
                    case JxrBitDepth.Bd565:
                        ra = Clip(Scale(a, 1), 31); ga = Clip(Scale(b, 0), 63); ba = Clip(Scale(c, 1), 31);
                        r = (ra * 255 + 15) / 31; g = (ga * 255 + 31) / 63; bl = (ba * 255 + 15) / 31;
                        break;
                    case JxrBitDepth.Bd5:
                        ra = Clip(Scale(a, 0), 31); ga = Clip(Scale(b, 0), 31); ba = Clip(Scale(c, 0), 31);
                        r = (ra * 255 + 15) / 31; g = (ga * 255 + 15) / 31; bl = (ba * 255 + 15) / 31;
                        break;
                    default:
                        ra = Clip(Scale(a, 0), 1023); ga = Clip(Scale(b, 0), 1023); ba = Clip(Scale(c, 0), 1023);
                        r = ra >> 2; g = ga >> 2; bl = ba >> 2;
                        break;
                }
                // the red and blue channels of the packed formats are stored swapped unless the stream says otherwise
                if (_swap) { int t = r; r = bl; bl = t; }
            }

            private static int Clip(int v, int max) => v < 0 ? 0 : v > max ? max : v;

            public int ToByte(int sample, int cmyk)
            {
                if (cmyk != 0 && _depth == JxrBitDepth.Bd8)
                    return Clip(ScaleCmyk(sample, cmyk == 2), 255);
                switch (_depth)
                {
                    case JxrBitDepth.Bd8:
                        return Clip(Scale(sample, 0), 255);
                    case JxrBitDepth.Bd16:
                    {
                        long v = ((long)Scale(sample, 0)) << (_shift & 31);
                        if (v < 0) v = 0; else if (v > 65535) v = 65535;
                        return (int)((v * 255 + 32767) / 65535);
                    }
                    case JxrBitDepth.Bd16S:
                    {
                        long v = ((long)Scale(sample, 0)) << (_shift & 31);   // s2.13 fixed point: 8192 is 1.0
                        return FloatToByte(v / 8192.0);
                    }
                    case JxrBitDepth.Bd32S:
                    {
                        long v = ((long)Scale(sample, 0)) << (_shift & 31);   // s7.24 fixed point
                        return FloatToByte(v / 16777216.0);
                    }
                    case JxrBitDepth.Bd16F:
                        return FloatToByte(HalfToSingle(Scale(sample, 0)));
                    case JxrBitDepth.Bd32F:
                        return FloatToByte(IntToFloat(Scale(sample, 0)));
                    case JxrBitDepth.Bd1White:
                    case JxrBitDepth.Bd1Black:
                    {
                        int v = Clip(Scale(sample, 0), 1);
                        if (_depth == JxrBitDepth.Bd1Black) v = 1 - v;
                        return v * 255;
                    }
                    default:
                        throw new NotSupportedException("The JPEG XR output bit depth is not supported.");
                }
            }

            private static float HalfToSingle(int sample)
            {
                int s = sample < 0 ? 1 : 0;
                int em = Math.Min(Math.Abs(sample), 32767);
                int bits = (s << 15) | em;
                int exp = (bits >> 10) & 31, man = bits & 1023;
                double val;
                if (exp == 0) val = man * Math.Pow(2, -24);
                else if (exp == 31) val = man == 0 ? double.PositiveInfinity : double.NaN;
                else val = (1 + man / 1024.0) * Math.Pow(2, exp - 15);
                return (float)(s == 1 ? -val : val);
            }

            private float IntToFloat(int sample)
            {
                int s = sample < 0 ? 1 : 0;
                long x = Math.Abs((long)sample);
                int lm = _lenMantissa & 31;
                long e = x >> lm;
                long m = (x & ((1L << lm) - 1)) | (1L << lm);
                if (e == 0) { m ^= 1L << lm; e = 1; }
                e = e - _expBias + 127;
                while (m < (1L << lm) && e > 1 && m > 0) { e -= 1; m <<= 1; }
                if (m < (1L << lm)) e = 0; else m ^= 1L << lm;
                m <<= 23 - lm;
                int bits = (int)(((long)s << 31) | (e << 23) | m);
                return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            }

            private static int FloatToByte(double v)
            {
                if (double.IsNaN(v) || v <= 0) return 0;
                if (v >= 1) return 255;
                double s = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
                return (int)(s * 255 + 0.5);
            }
        }
    }
}
