using System;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// Signed and floating-point TIFF samples are shown as 8-bit levels, because a decoded page is always a 32-bit ARGB
    /// bitmap. The rule is a display conversion, not a data-preserving one:
    /// <list type="bullet">
    /// <item>unsigned integers keep their most significant 8 bits (smaller samples are stretched);</item>
    /// <item>signed integers are shown offset-binary: the sign bit is flipped, so the most negative value is black, zero is
    /// mid-grey and the largest value is white;</item>
    /// <item>floating-point samples (16, 32 and 64 bits) map 0.0 to black and 1.0 to white, clamped; NaN is black;</item>
    /// <item>when the page gives SMinSampleValue and SMaxSampleValue (tags 340 and 341) for a signed or floating-point sample, that
    /// range maps to black and white instead.</item>
    /// </list>
    /// </summary>
    internal static class TiffSamples
    {
        /// <summary>An IEEE 754 half-precision value as a double.</summary>
        public static double Half(uint bits)
        {
            ulong sign = (bits >> 15) & 1;
            int exponent = (int)((bits >> 10) & 0x1F);
            ulong mantissa = bits & 0x3FF;
            if (exponent == 31)
                return mantissa != 0 ? double.NaN : sign != 0 ? double.NegativeInfinity : double.PositiveInfinity;
            if (exponent == 0)
            {
                double subnormal = mantissa * (1.0 / 16777216.0);       // mantissa * 2^-24
                return sign != 0 ? -subnormal : subnormal;
            }
            return BitConverter.Int64BitsToDouble((long)((sign << 63) | ((ulong)(exponent - 15 + 1023) << 52) | (mantissa << 42)));
        }

        /// <summary>An IEEE 754 single-precision value as a double (exact).</summary>
        public static double Single(uint bits)
        {
            ulong sign = (bits >> 31) & 1;
            int exponent = (int)((bits >> 23) & 0xFF);
            ulong mantissa = bits & 0x7FFFFF;
            if (exponent == 255)
                return mantissa != 0 ? double.NaN : sign != 0 ? double.NegativeInfinity : double.PositiveInfinity;
            if (exponent == 0)
            {
                double subnormal = mantissa * (1.0 / 713623846352979940529142984724747568191373312.0);   // mantissa * 2^-149
                return sign != 0 ? -subnormal : subnormal;
            }
            return BitConverter.Int64BitsToDouble((long)((sign << 63) | ((ulong)(exponent - 127 + 1023) << 52) | (mantissa << 29)));
        }

        /// <summary>
        /// <paramref name="value"/> mapped from [<paramref name="min"/>, <paramref name="min"/> + <paramref name="span"/>] to 0-255,
        /// clamped and rounded half up; NaN is 0.
        /// </summary>
        public static int Level(double value, double min, double span)
        {
            double t = (value - min) / span;
            if (!(t > 0)) return 0;
            if (t >= 1) return 255;
            return (int)Math.Floor(t * 255.0 + 0.5);
        }
    }
}
