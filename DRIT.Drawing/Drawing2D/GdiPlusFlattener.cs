using DRIT.Drawing.Geometry;
using System;
using System.Collections.Generic;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// The flattening of curves as GDI+ does it (<see cref="GraphicsPath.Flatten(Matrix, float)"/>). The rule was derived from the results of GDI+: the
    /// points of a path that has a curve are moved onto a grid of a quarter of the flatness (a point <c>x</c> goes to <c>ceil(x / grid - 1/32)</c> grid
    /// units; a negative flatness gives a negative grid, which rounds the other way), every curve is cut by forward differencing with a step that keeps
    /// the second differences below 24 grid units, and the points are returned as <c>units * grid</c> rounded towards minus infinity in single precision.
    /// A path without a curve is not changed. The model is exact for the results that were compared and within one grid unit for the others (very large curves,
    /// where GDI+ switches to a coarser criterion, and some ties after long runs of steps).
    /// </summary>
    internal static class GdiPlusFlattener
    {
        private const int DiffBits = 13;       // fractional bits of the differences
        private const int PosBits = 10;        // fractional bits of the position
        private const long Criterion = 24;     // grid units
        private const int MaxHalvings = 24;

        /// <summary>Flattens the points; returns false when the path has no curve (nothing to do).</summary>
        internal static bool TryFlatten(List<PointF> points, List<byte> types, float flatness, out List<PointF> newPoints, out List<byte> newTypes)
        {
            newPoints = points;
            newTypes = types;

            bool hasCurve = false;
            for (int i = 0; i < types.Count; i++)
                if ((types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Bezier) { hasCurve = true; break; }
            if (!hasCurve) return false;

            if (float.IsNaN(flatness) || float.IsInfinity(flatness)) flatness = 0.25f;

            var pts = new List<PointF>(points.Count * 2);
            var typ = new List<byte>(points.Count * 2);

            // flatness 0: GDI+ keeps only the end points of the curves
            if (flatness == 0f)
            {
                int j = 0;
                while (j < points.Count)
                {
                    byte raw = (byte)(types[j] & (byte)PathPointType.PathTypeMask);
                    if (raw == (byte)PathPointType.Bezier && j + 2 < points.Count && pts.Count > 0)
                    {
                        pts.Add(points[j + 2]);
                        typ.Add((byte)((byte)PathPointType.Line | (types[j + 2] & (byte)PathPointType.CloseSubpath)));
                        j += 3;
                    }
                    else
                    {
                        pts.Add(points[j]);
                        typ.Add(raw == (byte)PathPointType.Bezier ? (byte)((byte)PathPointType.Line | (types[j] & (byte)PathPointType.CloseSubpath)) : types[j]);
                        j++;
                    }
                }

                newPoints = pts;
                newTypes = typ;
                return true;
            }

            double u = (double)flatness / 4.0;   // the grid; the sign of the flatness is kept
            var grid = new long[points.Count * 2];
            for (int i = 0; i < points.Count; i++)
            {
                grid[2 * i] = Quantize(points[i].X, u);
                grid[2 * i + 1] = Quantize(points[i].Y, u);
            }

            int n = 0;
            long lastX = 0, lastY = 0;
            bool haveLast = false;
            while (n < points.Count)
            {
                byte raw = (byte)(types[n] & (byte)PathPointType.PathTypeMask);
                if (raw == (byte)PathPointType.Bezier && n + 2 < points.Count && haveLast)
                {
                    var seg = FlattenSegment(lastX, lastY, grid[2 * n], grid[2 * n + 1], grid[2 * n + 2], grid[2 * n + 3], grid[2 * n + 4], grid[2 * n + 5]);
                    for (int k = 0; k < seg.Count; k += 2)
                    {
                        pts.Add(new PointF(Snap(seg[k], u), Snap(seg[k + 1], u)));
                        typ.Add((byte)PathPointType.Line);
                    }

                    if ((types[n + 2] & (byte)PathPointType.CloseSubpath) != 0 && typ.Count > 0)
                        typ[typ.Count - 1] |= (byte)PathPointType.CloseSubpath;
                    lastX = grid[2 * n + 4];
                    lastY = grid[2 * n + 5];
                    n += 3;
                }
                else
                {
                    pts.Add(new PointF(Snap(grid[2 * n], u), Snap(grid[2 * n + 1], u)));
                    typ.Add(raw == (byte)PathPointType.Bezier ? (byte)((byte)PathPointType.Line | (types[n] & (byte)PathPointType.CloseSubpath)) : types[n]);
                    lastX = grid[2 * n];
                    lastY = grid[2 * n + 1];
                    haveLast = true;
                    n++;
                }
            }

            newPoints = pts;
            newTypes = typ;
            return true;
        }

        private static long Quantize(float x, double u)
        {
            double v = (double)x / u - 1.0 / 32.0;
            if (double.IsNaN(v)) return 0;
            double c = Math.Ceiling(v);
            const double Limit = 1e12;
            return c > Limit ? (long)Limit : c < -Limit ? (long)-Limit : (long)c;
        }

        // n * u in single precision, rounded towards minus infinity
        private static float Snap(long n, double u)
        {
            double exact = n * u;
            float f = (float)exact;
            if ((double)f > exact) f = NextDown(f);
            return f;
        }

        private static float NextDown(float f)
        {
            if (float.IsNaN(f) || float.IsNegativeInfinity(f)) return f;
            if (f == 0f) return -float.Epsilon;
            int bits = BitConverter.ToInt32(BitConverter.GetBytes(f), 0);
            bits += f > 0f ? -1 : 1;
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }

        // The points (x, y pairs, without the first point) of the curve through four grid points, by forward differencing with halving and doubling of the step.
        private static List<long> FlattenSegment(long x0, long y0, long x1, long y1, long x2, long y2, long x3, long y3)
        {
            var ax = new long[2][];
            ax[0] = Differences(x0, x1, x2, x3);
            ax[1] = Differences(y0, y1, y2, y3);
            long limit = Criterion << DiffBits;

            var result = new List<long>();
            int lg = 0;
            long idx = 0;
            while (true)
            {
                while (Criterion2(ax) > limit && lg < MaxHalvings)
                {
                    Halve(ax);
                    lg++;
                    idx *= 2;
                }

                for (int k = 0; k < 2; k++)
                {
                    var s = ax[k];
                    s[0] += s[1] >> (DiffBits - PosBits);
                    s[1] += s[2];
                    s[2] += s[3];
                }

                idx++;
                result.Add((ax[0][0] + (1L << (PosBits - 1))) >> PosBits);
                result.Add((ax[1][0] + (1L << (PosBits - 1))) >> PosBits);
                if (idx == (1L << lg)) break;

                while (lg > 0 && (idx & 1) == 0)
                {
                    var t = new[] { (long[])ax[0].Clone(), (long[])ax[1].Clone() };
                    Double(t);
                    if (Criterion2(t) <= limit)
                    {
                        ax = t;
                        lg--;
                        idx /= 2;
                    }
                    else break;
                }
            }

            return result;
        }

        private static long[] Differences(long p0, long p1, long p2, long p3)
        {
            long a = p3 - 3 * p2 + 3 * p1 - p0;
            long b = 3 * (p0 - 2 * p1 + p2);
            long c = 3 * (p1 - p0);
            return new[] { p0 << PosBits, (a + b + c) << DiffBits, (6 * a + 2 * b) << DiffBits, (6 * a) << DiffBits };
        }

        private static long Criterion2(long[][] ax)
        {
            long m = 0;
            foreach (var s in ax)
            {
                m = Math.Max(m, Math.Abs(s[2]));
                m = Math.Max(m, Math.Abs(s[2] - s[3]));
            }

            return m;
        }

        private static void Halve(long[][] ax)
        {
            foreach (var s in ax)
            {
                long d3 = s[3] >> 3;
                long d2 = (2 * s[2] - s[3]) >> 3;
                long d1 = (s[1] - d2) >> 1;
                s[1] = d1;
                s[2] = d2;
                s[3] = d3;
            }
        }

        private static void Double(long[][] ax)
        {
            foreach (var s in ax)
            {
                s[1] = 2 * s[1] + s[2];
                s[2] = 4 * (s[2] + s[3]);
                s[3] = 8 * s[3];
            }
        }
    }
}
