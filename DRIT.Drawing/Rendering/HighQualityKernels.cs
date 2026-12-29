using System;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// The filters that the high-quality modes of GDI+ put on a picture that is drawn larger than it is. Both were measured on
    /// pictures drawn with GDI+ (System.Drawing.Common 8.0): the response to a single bright pixel and to a step edge, at several
    /// enlargement factors, gives the same kernel in units of source pixels whatever the factor.
    /// <list type="bullet">
    /// <item><c>HighQualityBilinear</c>: the quadratic B-spline (a box convolved with a triangle), support 1.5 source pixels each way. Exact to the rounding of 8-bit values.</item>
    /// <item><c>HighQualityBicubic</c> and <c>High</c>: a cubic with a = -0.63 stretched by 1.147, so its first zero is at 1.15 source pixels and its support 2.3,
    /// the weights of one sample scaled to a total of 1. It fits the response of GDI+ to a step edge within about a quarter of a level.</item>
    /// </list>
    /// </summary>
    internal static class HighQualityKernels
    {
        /// <summary>The support of the bilinear filter on each side of the sample position, in source pixels.</summary>
        public const double BilinearSupport = 1.5;

        private const double CubicA = -0.63;
        private const double CubicStretch = 1.147;

        /// <summary>The support of the bicubic filter on each side of the sample position, in source pixels.</summary>
        public const double BicubicSupport = 2.0 * CubicStretch;

        /// <summary>The quadratic B-spline: 0.75 at 0, 0.5 at 0.5, 0.125 at 1, 0 from 1.5 on; its total weight is 1.</summary>
        public static double Bilinear(double t)
        {
            t = Math.Abs(t);
            if (t < 0.5) return 0.75 - t * t;
            if (t < 1.5) { double u = 1.5 - t; return 0.5 * u * u; }
            return 0.0;
        }

        public static double Bicubic(double t)
        {
            double x = Math.Abs(t) / CubicStretch;
            if (x <= 1.0) return (CubicA + 2) * x * x * x - (CubicA + 3) * x * x + 1;
            if (x < 2.0) return CubicA * x * x * x - 5 * CubicA * x * x + 8 * CubicA * x - 4 * CubicA;
            return 0.0;
        }
    }
}
