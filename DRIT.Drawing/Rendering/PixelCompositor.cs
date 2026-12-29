using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    internal static class PixelCompositor
    {
        public static void BlendPixel(Bitmap target, int x, int y, Color src, CompositingMode mode)
        {
            if ((uint)x >= (uint)target.Width || (uint)y >= (uint)target.Height)
                return;

            ClipMask? clip = target.ActiveClip;
            if (clip != null && !clip.Contains(x, y))
                return;

            if (mode == CompositingMode.SourceCopy)
            {
                target.SetPixel(x, y, src);
                return;
            }

            // the common target, blended in place (the same arithmetic as SourceOver, without a Color for the old pixel and the new one)
            if (target._format == PixelFormat.Format32bppArgb && !target.BlendInLinearLight)
            {
                BlendArgbInPlace(target._pixels, y * target._stride + x * 4, src);
                return;
            }

            Color dst = target.GetPixel(x, y);
            Color outColor = target.BlendInLinearLight ? SourceOverLinear(src, dst) : SourceOver(src, dst);
            target.SetPixel(x, y, outColor);
        }

        /// <summary>Blends <paramref name="src"/> over the 32-bit BGRA pixel at byte offset <paramref name="at"/>, as source-over.</summary>
        internal static void BlendArgbInPlace(byte[] bytes, int at, Color src)
        {
            if (src.A == 255)
            {
                bytes[at] = src.B; bytes[at + 1] = src.G; bytes[at + 2] = src.R; bytes[at + 3] = 255;
                return;
            }

            float sa = src.A / 255f;
            float da = bytes[at + 3] / 255f;
            float outA = sa + da * (1f - sa);
            if (outA <= 0f)
            {
                bytes[at] = bytes[at + 1] = bytes[at + 2] = bytes[at + 3] = 0;
                return;
            }

            float inverse = 1f - sa;
            bytes[at]     = ClampToByte((src.B * sa + bytes[at]     * da * inverse) / outA);
            bytes[at + 1] = ClampToByte((src.G * sa + bytes[at + 1] * da * inverse) / outA);
            bytes[at + 2] = ClampToByte((src.R * sa + bytes[at + 2] * da * inverse) / outA);
            bytes[at + 3] = ClampToByte(outA * 255f);
        }

        public static Color SourceOver(Color src, Color dst)
        {
            float sa = src.A / 255f;
            float da = dst.A / 255f;

            float outA = sa + da * (1f - sa);
            if (outA <= 0f)
                return Color.FromArgb(0, 0, 0, 0);

            float outR = (src.R * sa + dst.R * da * (1f - sa)) / outA;
            float outG = (src.G * sa + dst.G * da * (1f - sa)) / outA;
            float outB = (src.B * sa + dst.B * da * (1f - sa)) / outA;

            return Color.FromArgb(
                ClampToByte(outA * 255f),
                ClampToByte(outR),
                ClampToByte(outG),
                ClampToByte(outB));
        }

        private static readonly float[] Linear = BuildLinearTable();
        private const int EncodeSteps = 8192;
        private static readonly byte[] Encoded = BuildEncodeTable();

        private static float[] BuildLinearTable()
        {
            var table = new float[256];
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                table[i] = (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
            }

            return table;
        }

        private static byte[] BuildEncodeTable()
        {
            var table = new byte[EncodeSteps + 1];
            for (int i = 0; i <= EncodeSteps; i++)
            {
                double v = (double)i / EncodeSteps;
                double s = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
                table[i] = (byte)Math.Round(Math.Min(1.0, s) * 255.0);
            }

            return table;
        }

        /// <summary>
        /// The same blend as <see cref="SourceOver"/> with the colours mixed as light: the sRGB values are decoded to linear light, weighted by alpha and encoded again.
        /// This is what GDI+ does at <see cref="CompositingQuality.HighQuality"/> and <see cref="CompositingQuality.GammaCorrected"/>: 50 % black over white gives 187, not 127.
        /// </summary>
        public static Color SourceOverLinear(Color src, Color dst)
        {
            float sa = src.A / 255f;
            float da = dst.A / 255f;

            float outA = sa + da * (1f - sa);
            if (outA <= 0f)
                return Color.FromArgb(0, 0, 0, 0);

            float ws = sa / outA, wd = da * (1f - sa) / outA;
            return Color.FromArgb(
                ClampToByte(outA * 255f),
                Encode(Linear[src.R] * ws + Linear[dst.R] * wd),
                Encode(Linear[src.G] * ws + Linear[dst.G] * wd),
                Encode(Linear[src.B] * ws + Linear[dst.B] * wd));
        }

        private static byte Encode(float linear)
        {
            if (linear <= 0f) return 0;
            if (linear >= 1f) return 255;
            return Encoded[(int)(linear * EncodeSteps + 0.5f)];
        }

        private static byte ClampToByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)Math.Round(v);
        }
    }
}
