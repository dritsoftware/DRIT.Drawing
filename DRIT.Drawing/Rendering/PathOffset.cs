using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// A path moved sideways by a distance: the centre lines of the parallel strokes of a compound pen. Every figure is flattened, its corners are mitred (a square corner stays square)
    /// and an open figure keeps both of its ends.
    /// </summary>
    internal static class PathOffset
    {
        private const float MinimumMiterDivisor = 0.1f;
        private const float RoundStep = 0.2f;

        /// <summary>
        /// Returns <paramref name="path"/> moved by <paramref name="distance"/> to the left of its direction (the left of a person who walks along the figure on a page whose y axis points down);
        /// a negative distance moves it to the right. The path must be flat.
        /// </summary>
        public static GraphicsPath Offset(GraphicsPath flatPath, float distance, LineJoin join = LineJoin.Miter, float miterLimit = 10f)
        {
            var result = new GraphicsPath(FillMode.Winding);
            PointF[] points = flatPath.PathPoints;
            byte[] types = flatPath.PathTypes;

            int start = 0;
            while (start < points.Length)
            {
                int end = start + 1;
                while (end < points.Length && (types[end] & 0x07) != (byte)PathPointType.Start) end++;
                bool closed = (types[end - 1] & (byte)PathPointType.CloseSubpath) != 0;

                var figure = new List<PointF>(end - start);
                for (int i = start; i < end; i++)
                    if (figure.Count == 0 || points[i] != figure[figure.Count - 1]) figure.Add(points[i]);
                if (closed && figure.Count > 1 && figure[0] == figure[figure.Count - 1]) figure.RemoveAt(figure.Count - 1);

                if (figure.Count >= 2)
                {
                    List<PointF> moved = Move(figure, distance, closed && figure.Count >= 3, join, miterLimit);
                    result.StartFigure();
                    if (closed && figure.Count >= 3) result.AddPolygonCore(moved.ToArray());
                    else result.AddLinesCore(moved.ToArray());
                }

                start = end;
            }

            return result;
        }

        private static List<PointF> Move(List<PointF> figure, float distance, bool closed, LineJoin join, float miterLimit)
        {
            int n = figure.Count;
            var result = new List<PointF>(n + 2);
            for (int i = 0; i < n; i++)
            {
                PointF cur = figure[i];
                bool hasPrev = closed || i > 0;
                bool hasNext = closed || i < n - 1;
                (float, float) a = hasPrev ? Left(figure[(i + n - 1) % n], cur) : default;
                (float, float) b = hasNext ? Left(cur, figure[(i + 1) % n]) : default;

                if (!hasPrev) { result.Add(new PointF(cur.X + b.Item1 * distance, cur.Y + b.Item2 * distance)); continue; }
                if (!hasNext) { result.Add(new PointF(cur.X + a.Item1 * distance, cur.Y + a.Item2 * distance)); continue; }

                float dot = a.Item1 * b.Item1 + a.Item2 * b.Item2;
                var p0 = new PointF(cur.X + a.Item1 * distance, cur.Y + a.Item2 * distance);
                var p1 = new PointF(cur.X + b.Item1 * distance, cur.Y + b.Item2 * distance);
                // the offset edges meet inside the turn and run apart outside it: on the outside the join of the pen decides how they are connected
                // the offset edges cross when the turn is towards the offset side and open a gap otherwise
                bool outer = Math.Abs(distance) > 1e-6f && ((p1.X - p0.X) * -a.Item2 + (p1.Y - p0.Y) * a.Item1) > 1e-6f;
                float divisor = 1f + dot;
                bool miter = join == LineJoin.Miter || join == LineJoin.MiterClipped;

                if (!outer && divisor >= MinimumMiterDivisor)
                {
                    float k = distance / divisor;
                    result.Add(new PointF(cur.X + (a.Item1 + b.Item1) * k, cur.Y + (a.Item2 + b.Item2) * k));
                }
                else if (outer && join == LineJoin.Round)
                {
                    float a0 = (float)Math.Atan2(a.Item2, a.Item1);
                    float delta = (float)Math.Atan2(a.Item1 * b.Item2 - a.Item2 * b.Item1, dot);
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / RoundStep));
                    for (int s = 0; s <= steps; s++)
                    {
                        float angle = a0 + delta * s / steps;
                        result.Add(new PointF(cur.X + (float)Math.Cos(angle) * distance, cur.Y + (float)Math.Sin(angle) * distance));
                    }
                }
                else if (outer && miter && divisor >= MinimumMiterDivisor && Math.Sqrt(2.0 / divisor) <= Math.Max(1f, miterLimit))
                {
                    // the tip of the mitre lies 1 / cos(turn / 2) offsets from the corner
                    float k = distance / divisor;
                    result.Add(new PointF(cur.X + (a.Item1 + b.Item1) * k, cur.Y + (a.Item2 + b.Item2) * k));
                }
                else
                {
                    result.Add(p0);
                    result.Add(p1);
                }
            }

            return result;
        }

        // the unit vector to the left of the direction from one point to the next (y down: left of (1, 0) is (0, -1))
        private static (float, float) Left(PointF from, PointF to)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            return length == 0 ? (0f, 0f) : ((float)(dy / length), (float)(-dx / length));
        }
    }
}
