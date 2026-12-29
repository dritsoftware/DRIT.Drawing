using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Implements <see cref="PenAlignment.Inset"/>: the stroke of a closed figure lies entirely inside the figure.
    /// </summary>
    /// <remarks>
    /// An inset pen of width <c>w</c> covers the band between the outline and the outline moved inwards by <c>w</c>.
    /// That band is the stroke of the outline moved inwards by <c>w/2</c> with a centred pen, so the path is offset
    /// once and then stroked like any other. The offset uses mitred vertices (a square corner stays square), curves are
    /// flattened first, and open figures are left alone: GDI+ draws them centred, whatever the alignment.
    /// </remarks>
    internal static class InsetStroke
    {
        private const float CurveFlatness = 0.1f;
        private const float MinimumMiterDivisor = 0.1f;

        /// <summary>Whether the pen alignment needs the path to be moved before stroking.</summary>
        public static bool Applies(Pens.Pen pen) => pen.Alignment == PenAlignment.Inset;

        /// <summary>Returns a path whose centred stroke with the same pen covers the inset stroke of <paramref name="path"/>.</summary>
        public static GraphicsPath Offset(GraphicsPath path, float penWidth)
        {
            float half = Math.Max(penWidth, 0f) * 0.5f;
            var result = new GraphicsPath(path.FillMode);
            using (GraphicsPath flat = path.Clone())
            {
                flat.FlattenExact(null, CurveFlatness);
                PointF[] points = flat.PathPoints;
                byte[] types = flat.PathTypes;

                int start = 0;
                while (start < points.Length)
                {
                    int end = start + 1;
                    while (end < points.Length && (types[end] & 0x07) != (byte)PathPointType.Start) end++;
                    bool closed = (types[end - 1] & (byte)PathPointType.CloseSubpath) != 0;

                    var figure = new List<PointF>(end - start);
                    for (int i = start; i < end; i++) figure.Add(points[i]);

                    if (closed)
                    {
                        List<PointF> moved = OffsetClosed(figure, half);
                        if (moved.Count >= 3)
                        {
                            result.StartFigure();
                            result.AddPolygon(moved.ToArray());
                        }
                    }
                    else if (figure.Count > 1)
                    {
                        result.StartFigure();
                        result.AddLines(figure.ToArray());
                    }
                    start = end;
                }
            }
            return result;
        }

        private static List<PointF> OffsetClosed(List<PointF> figure, float half)
        {
            // Drop repeated points: a zero length edge has no direction.
            var pts = new List<PointF>(figure.Count);
            foreach (PointF p in figure)
                if (pts.Count == 0 || p != pts[pts.Count - 1]) pts.Add(p);
            while (pts.Count > 1 && pts[0] == pts[pts.Count - 1]) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3 || half <= 0f) return pts;

            double area = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                PointF a = pts[i], b = pts[(i + 1) % pts.Count];
                area += (double)a.X * b.Y - (double)b.X * a.Y;
            }
            if (area == 0) return pts;
            float side = area > 0 ? 1f : -1f;

            int n = pts.Count;
            var result = new List<PointF>(n);
            for (int i = 0; i < n; i++)
            {
                PointF prev = pts[(i + n - 1) % n], cur = pts[i], next = pts[(i + 1) % n];
                (float n0x, float n0y) = Normal(prev, cur, side);
                (float n1x, float n1y) = Normal(cur, next, side);
                float divisor = 1f + n0x * n1x + n0y * n1y;
                if (divisor < MinimumMiterDivisor)
                {
                    // A very sharp corner: a mitre would shoot far out, so use the two edge offsets instead.
                    result.Add(new PointF(cur.X + n0x * half, cur.Y + n0y * half));
                    result.Add(new PointF(cur.X + n1x * half, cur.Y + n1y * half));
                }
                else
                {
                    float k = half / divisor;
                    result.Add(new PointF(cur.X + (n0x + n1x) * k, cur.Y + (n0y + n1y) * k));
                }
            }
            return result;
        }

        private static (float, float) Normal(PointF from, PointF to, float side)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len == 0) return (0f, 0f);
            return ((float)(-dy / len * side), (float)(dx / len * side));
        }
    }
}
