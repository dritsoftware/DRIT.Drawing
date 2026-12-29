using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Draws thin pens without antialiasing the way GDI+ does: as one-pixel lines instead of filled stroke polygons.
    /// </summary>
    /// <remarks>
    /// <para>
    /// System.Drawing draws a pen whose device width is at most 1.5 pixels (measured: 1.5 is thin, 1.51 is not) as a
    /// one-pixel line. Its caps, joins and compound pattern play no role, both end pixels are painted, and a pixel
    /// where two segments meet is painted once. Filling the stroke polygon instead gives a diagonal a two-pixel
    /// staircase and leaves out the far end pixel.
    /// </para>
    /// <para>
    /// Whole-number end points use a column-wise rounding rule (the longer axis steps one pixel at a time, the other
    /// axis is rounded to the nearest pixel, an exact tie goes to the end with the smaller long-axis value). It
    /// reproduces System.Drawing.Common 8.0 pixel for pixel on 800 random lines (11,760 pixels). Horizontal and vertical
    /// lines at whole or half positions are exact as well. All other lines use a half-open diamond test fitted to 1,500
    /// random lines (pixel centers at whole numbers): a pixel is painted when the segment passes through the open
    /// diamond |dx| + |dy| &lt; 0.5 around its center, and on the diamond's border only the right and the bottom corner
    /// count. The segment is moved by 1/64 pixel towards smaller coordinates first, a fitted constant that stands in
    /// for the fixed-point arithmetic of GDI+, which was not derived. For fractional end points this agrees on about
    /// 92 to 96 % of the pixels; the rest are single pixels where a diagonal steps one pixel earlier or later.
    /// </para>
    /// <para>
    /// Dashed, inset and anchored or custom-capped pens keep the polygon stroke: their thin form was not measured.
    /// </para>
    /// </remarks>
    internal static class ThinLineRasterizer
    {
        /// <summary>The widest pen, in device pixels, that GDI+ draws as a one-pixel line.</summary>
        internal const float MaxThinWidth = 1.5f;

        private const double Shift = 1.0 / 64.0;
        private const double Eps = 1e-9;

        /// <summary>Whether <paramref name="pen"/> is drawn as one-pixel lines at <paramref name="scale"/> device pixels per unit.</summary>
        public static bool Applies(Pens.Pen pen, float scale)
        {
            if (!(pen.Width * scale <= MaxThinWidth))
                return false;
            if (pen.DashStyle != DashStyle.Solid || (pen.Alignment != PenAlignment.Center && pen.Alignment != PenAlignment.Inset))
                return false;
            if (pen.CustomStartCap != null || pen.CustomEndCap != null)
                return false;
            return !IsAnchor(pen.StartCap) && !IsAnchor(pen.EndCap);
        }

        private static bool IsAnchor(LineCap cap) => (int)cap >= (int)LineCap.SquareAnchor;

        public static void Draw(
            Bitmap target,
            GraphicsPath path,
            Pens.Pen pen,
            Matrix? transform,
            Rectangle? clip,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            GraphicsPath device = path.Clone();
            if (transform != null)
                device.Transform(transform);
            device.FlattenExact(null, 0.25f);

            Rectangle bounds = new Rectangle(0, 0, target.Width, target.Height);
            if (clip.HasValue)
                bounds = Rectangle.Intersect(bounds, clip.Value);
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            var pixels = new List<(int X, int Y)>();
            var seen = new HashSet<long>();
            CollectPixels(device.PathPoints, device.PathTypes, bounds, pixels, seen);
            if (pixels.Count == 0)
                return;

            Brush brush = Rasterizer.BrushInDeviceSpace(pen.Brush, transform);
            try
            {
                foreach (var (x, y) in pixels)
                {
                    Color src = BrushSampler.Sample(brush, x + 0.5f, y + 0.5f, interpolationMode);
                    PixelCompositor.BlendPixel(target, x, y, src, compositingMode);
                }
            }
            finally
            {
                if (!ReferenceEquals(brush, pen.Brush))
                    brush.Dispose();
            }
        }

        private static void CollectPixels(PointF[] points, byte[] types, Rectangle bounds, List<(int X, int Y)> pixels, HashSet<long> seen)
        {
            int start = -1;
            for (int i = 0; i < points.Length; i++)
            {
                byte raw = (byte)(types[i] & (byte)PathPointType.PathTypeMask);
                if (raw == (byte)PathPointType.Start)
                {
                    start = i;
                    continue;
                }

                if (start < 0)
                    continue;

                Segment(points[i - 1], points[i], bounds, pixels, seen);
                if ((types[i] & (byte)PathPointType.CloseSubpath) != 0 && i != start)
                    Segment(points[i], points[start], bounds, pixels, seen);
            }
        }

        private static void Segment(PointF a, PointF b, Rectangle bounds, List<(int X, int Y)> pixels, HashSet<long> seen)
        {
            if (!IsFinite(a) || !IsFinite(b))
                return;

            long wx0, wy0, wx1, wy1;
            if (TryAxisAligned(a, b, out wx0, out wy0, out wx1, out wy1))
            {
                WholePixelLine(wx0, wy0, wx1, wy1, bounds, pixels, seen);
                return;
            }

            if (TryWholePixels(a, b, out wx0, out wy0, out wx1, out wy1))
            {
                WholePixelLine(wx0, wy0, wx1, wy1, bounds, pixels, seen);
                return;
            }

            double x0 = a.X - Shift, y0 = a.Y - Shift, x1 = b.X - Shift, y1 = b.Y - Shift;
            if (x0 == x1 && y0 == y1)
                return; // a zero-length line paints nothing

            double dx = x1 - x0, dy = y1 - y0;
            bool xMajor = Math.Abs(dx) >= Math.Abs(dy);

            // Only the part of the segment over the clip needs testing: the major axis is limited to the clip, and the
            // pixels around the line on the other axis are derived from where the line is at each step.
            double lo = xMajor ? Math.Min(x0, x1) : Math.Min(y0, y1);
            double hi = xMajor ? Math.Max(x0, x1) : Math.Max(y0, y1);
            double clipLo = (xMajor ? bounds.X : bounds.Y) - 1;
            double clipHi = (xMajor ? bounds.Right : bounds.Bottom);
            int first = (int)Math.Max(Math.Floor(lo) - 1, clipLo);
            int last = (int)Math.Min(Math.Ceiling(hi) + 1, clipHi);

            for (int step = first; step <= last; step++)
            {
                double t = xMajor ? (step - x0) / dx : (step - y0) / dy;
                t = Math.Min(1.0, Math.Max(0.0, t));
                double cross = xMajor ? y0 + t * dy : x0 + t * dx;
                if (double.IsNaN(cross))
                    continue;

                int crossFirst = (int)Math.Floor(cross) - 1;
                for (int c = crossFirst; c <= crossFirst + 3; c++)
                {
                    int px = xMajor ? step : c;
                    int py = xMajor ? c : step;
                    if (px < bounds.X || px >= bounds.Right || py < bounds.Y || py >= bounds.Bottom)
                        continue;

                    long key = ((long)px << 32) | (uint)py;
                    if (seen.Contains(key))
                        continue;

                    if (Lit(x0, y0, x1, y1, px, py))
                    {
                        seen.Add(key);
                        pixels.Add((px, py));
                    }
                }
            }
        }

        /// <summary>
        /// A horizontal or vertical line between whole positions on the long axis, lying on a whole or half position
        /// of the other axis (a half position is the common "pixel centre" mistake): it covers the pixels from the
        /// first to the last position, in the pixel row or column that the position falls in.
        /// </summary>
        private static bool TryAxisAligned(PointF a, PointF b, out long x0, out long y0, out long x1, out long y1)
        {
            x0 = y0 = x1 = y1 = 0;
            const float Limit = 1e9f;
            if (Math.Abs(a.X) > Limit || Math.Abs(a.Y) > Limit || Math.Abs(b.X) > Limit || Math.Abs(b.Y) > Limit)
                return false;

            if (a.Y == b.Y && IsWhole(a.X) && IsWhole(b.X) && IsWholeOrHalf(a.Y))
            {
                x0 = (long)Math.Round(a.X); x1 = (long)Math.Round(b.X);
                y0 = y1 = (long)Math.Floor(a.Y);
                return true;
            }

            if (a.X == b.X && IsWhole(a.Y) && IsWhole(b.Y) && IsWholeOrHalf(a.X))
            {
                y0 = (long)Math.Round(a.Y); y1 = (long)Math.Round(b.Y);
                x0 = x1 = (long)Math.Floor(a.X);
                return true;
            }

            return false;
        }

        private static bool IsWhole(float v) => v == (float)Math.Floor(v);

        private static bool IsWholeOrHalf(float v) => IsWhole(v * 2f);

        private static bool TryWholePixels(PointF a, PointF b, out long x0, out long y0, out long x1, out long y1)
        {
            x0 = y0 = x1 = y1 = 0;
            const float Limit = 1e9f;
            if (Math.Abs(a.X) > Limit || Math.Abs(a.Y) > Limit || Math.Abs(b.X) > Limit || Math.Abs(b.Y) > Limit)
                return false;

            x0 = (long)Math.Round(a.X); y0 = (long)Math.Round(a.Y);
            x1 = (long)Math.Round(b.X); y1 = (long)Math.Round(b.Y);
            return Math.Abs(a.X - x0) < 1e-5 && Math.Abs(a.Y - y0) < 1e-5 && Math.Abs(b.X - x1) < 1e-5 && Math.Abs(b.Y - y1) < 1e-5;
        }

        /// <summary>
        /// A line between whole pixel positions. Every step of the longer axis paints one pixel, the other axis is
        /// rounded to the nearest pixel, and an exact tie goes to the end of the line with the smaller longer-axis
        /// value (so a line gives the same pixels in either direction). Identical to System.Drawing for 800 random
        /// lines (11,760 pixels) of a 40 x 40 bitmap.
        /// </summary>
        private static void WholePixelLine(long x0, long y0, long x1, long y1, Rectangle bounds, List<(int X, int Y)> pixels, HashSet<long> seen)
        {
            if (x0 == x1 && y0 == y1)
                return;

            long dx = x1 - x0, dy = y1 - y0;
            if (Math.Abs(dx) >= Math.Abs(dy))
            {
                if (dx < 0) { Swap(ref x0, ref x1); Swap(ref y0, ref y1); dx = -dx; dy = -dy; }
                long from = Math.Max(0, bounds.X - x0), to = Math.Min(dx, bounds.Right - 1 - x0);
                for (long i = from; i <= to; i++)
                    Add(x0 + i, y0 + RoundedStep(dy, i, dx), bounds, pixels, seen);
            }
            else
            {
                if (dy < 0) { Swap(ref x0, ref x1); Swap(ref y0, ref y1); dx = -dx; dy = -dy; }
                long from = Math.Max(0, bounds.Y - y0), to = Math.Min(dy, bounds.Bottom - 1 - y0);
                for (long i = from; i <= to; i++)
                    Add(x0 + RoundedStep(dx, i, dy), y0 + i, bounds, pixels, seen);
            }
        }

        /// <summary>round(delta * i / length) for length &gt; 0, a tie rounding towards the start of the line.</summary>
        private static long RoundedStep(long delta, long i, long length)
        {
            long twice = 2 * length;
            long t = 2 * delta * i + length;
            long q = FloorDiv(t, twice);
            if (t - q * twice == 0 && delta > 0)
                q--;
            return q;
        }

        private static long FloorDiv(long a, long b)
        {
            long q = a / b;
            return (a % b != 0 && ((a < 0) != (b < 0))) ? q - 1 : q;
        }

        private static void Swap(ref long a, ref long b) { long t = a; a = b; b = t; }

        private static void Add(long x, long y, Rectangle bounds, List<(int X, int Y)> pixels, HashSet<long> seen)
        {
            if (x < bounds.X || x >= bounds.Right || y < bounds.Y || y >= bounds.Bottom)
                return;

            long key = (x << 32) | (uint)y;
            if (seen.Add(key))
                pixels.Add(((int)x, (int)y));
        }

        private static bool IsFinite(PointF p) => !float.IsNaN(p.X) && !float.IsInfinity(p.X) && !float.IsNaN(p.Y) && !float.IsInfinity(p.Y);

        /// <summary>
        /// The segment passes through the half-open diamond around the pixel center (cx, cy): the open diamond
        /// |dx| + |dy| &lt; 0.5 plus the border points of <see cref="IsIncludedBorderPoint"/>.
        /// </summary>
        private static bool Lit(double x0, double y0, double x1, double y1, int cx, int cy)
        {
            double dx = x1 - x0, dy = y1 - y0;

            // The L1 distance to the center is piecewise linear along the segment, so its minimum is at an end or where
            // the segment crosses the column or the row of the center.
            double[] ts = new double[4];
            int n = 0;
            ts[n++] = 0.0;
            ts[n++] = 1.0;
            if (dx != 0.0) { double t = (cx - x0) / dx; if (t > 0.0 && t < 1.0) ts[n++] = t; }
            if (dy != 0.0) { double t = (cy - y0) / dy; if (t > 0.0 && t < 1.0) ts[n++] = t; }

            // Sort the few breakpoints.
            for (int i = 1; i < n; i++)
                for (int j = i; j > 0 && ts[j - 1] > ts[j]; j--)
                {
                    double tmp = ts[j]; ts[j] = ts[j - 1]; ts[j - 1] = tmp;
                }

            double best = double.MaxValue;
            bool corner = false;
            for (int i = 0; i < 2 * n - 1; i++)
            {
                // Even indexes are the breakpoints, odd ones the middle of the piece between two breakpoints (a segment
                // that runs along a diamond edge touches the border over the whole piece).
                double t = (i & 1) == 0 ? ts[i / 2] : (ts[i / 2] + ts[i / 2 + 1]) * 0.5;
                double ux = x0 + t * dx - cx, uy = y0 + t * dy - cy;
                double d = Math.Abs(ux) + Math.Abs(uy);
                if (d < best - Eps)
                {
                    best = d;
                    corner = IsIncludedBorderPoint(ux, uy, (i & 1) == 1);
                }
                else if (d <= best + Eps && IsIncludedBorderPoint(ux, uy, (i & 1) == 1))
                {
                    corner = true;
                }
            }

            if (best < 0.5 - Eps)
                return true;

            return best <= 0.5 + Eps && corner;
        }

        /// <summary>
        /// Whether a border point of the diamond belongs to it. The right and the bottom corner do. A point inside an
        /// upper edge does too, which only matters for a segment that runs along that edge (a 45 degree line); a point
        /// where the segment merely ends on a diagonal edge, and the points of the lower edges, do not.
        /// </summary>
        private static bool IsIncludedBorderPoint(double ux, double uy, bool insideEdge)
        {
            if (Math.Abs(uy) <= Eps && ux > 0.0) return true;
            if (Math.Abs(ux) <= Eps && uy > 0.0) return true;
            return insideEdge && uy < -Eps && Math.Abs(ux) > Eps;
        }
    }
}
