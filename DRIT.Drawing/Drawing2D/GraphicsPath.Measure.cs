using System;
using System.Collections.Generic;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    public sealed partial class GraphicsPath
    {
        /// <summary>The flatness used to measure: a curve is within this distance of the polyline that stands for it.</summary>
        private const float MeasureFlatness = 0.005f;

        /// <summary>
        /// Gets the length of the outline: the sum of the lengths of all figures, the closing line of a closed figure included, curves
        /// measured along the curve. The path is not changed. An empty path has length 0. (WPF has no member for this; it is what
        /// <c>GetPointAtFractionLength</c> is a fraction of.)
        /// </summary>
        /// <returns>The length in the units of the path.</returns>
        public float GetLength()
        {
            double total = 0;
            foreach (var figure in MeasuredFigures())
                total += figure.Length;
            return (float)total;
        }

        /// <summary>
        /// Gets the area that filling the path would cover, with the fill mode of the path (<see cref="FillMode.Alternate"/> counts a region
        /// that is inside an even number of outlines as a hole, <see cref="FillMode.Winding"/> fills it unless the outlines cancel out). An open
        /// figure is closed by a straight line, as filling does, and a region covered twice is counted once (WPF: <c>Geometry.GetArea</c>).
        /// The path is not changed.
        /// </summary>
        /// <returns>The area in square units of the path; 0 for an empty path.</returns>
        public float GetArea()
        {
            var edges = new List<AreaEdge>();
            foreach (var figure in MeasuredFigures())
            {
                var pts = figure.Points;
                for (int i = 0; i < pts.Count; i++)
                {
                    PointF a = pts[i], b = pts[(i + 1) % pts.Count];
                    if (a.Y == b.Y) continue; // a horizontal edge covers no height
                    edges.Add(a.Y < b.Y ? new AreaEdge(a.X, a.Y, b.X, b.Y, 1) : new AreaEdge(b.X, b.Y, a.X, a.Y, -1));
                }
            }
            if (edges.Count == 0) return 0f;

            var ys = new SortedSet<double>();
            foreach (var e in edges) { ys.Add(e.Y0); ys.Add(e.Y1); }
            var levels = new List<double>(ys);

            double area = 0;
            var active = new List<AreaEdge>();
            var cuts = new List<double>();
            var crossings = new List<(double X, int Direction)>();
            for (int s = 0; s + 1 < levels.Count; s++)
            {
                double y0 = levels[s], y1 = levels[s + 1];
                active.Clear();
                foreach (var e in edges)
                    if (e.Y0 <= y0 && e.Y1 >= y1) active.Add(e);
                if (active.Count < 2) continue;

                // inside a slab between two vertex heights the edges are straight; they can only swap places where they cross
                cuts.Clear();
                cuts.Add(y0);
                for (int i = 0; i < active.Count; i++)
                    for (int j = i + 1; j < active.Count; j++)
                    {
                        double y = active[i].CrossingWith(active[j]);
                        if (y > y0 && y < y1) cuts.Add(y);
                    }
                cuts.Add(y1);
                cuts.Sort();

                for (int c = 0; c + 1 < cuts.Count; c++)
                {
                    double h = cuts[c + 1] - cuts[c];
                    if (h <= 0) continue;
                    double ym = (cuts[c] + cuts[c + 1]) / 2;
                    crossings.Clear();
                    foreach (var e in active) crossings.Add((e.XAt(ym), e.Direction));
                    crossings.Sort((p, q) => p.X.CompareTo(q.X));

                    double width = 0;
                    int winding = 0;
                    for (int k = 0; k + 1 < crossings.Count; k++)
                    {
                        winding += crossings[k].Direction;
                        bool inside = _fillMode == FillMode.Winding ? winding != 0 : ((k + 1) & 1) == 1;
                        if (inside) width += crossings[k + 1].X - crossings[k].X;
                    }
                    area += width * h;
                }
            }
            return (float)area;
        }

        /// <summary>
        /// Gets the point at a distance along the outline and the direction of the outline there, the figures taken one after the other.
        /// A distance below 0 gives the start and one beyond <see cref="GetLength"/> the end. At a corner the direction is that of the segment
        /// that ends there (as in WPF), and at the very start that of the first segment.
        /// </summary>
        /// <param name="distance">The distance from the start of the path along its outline, in units of the path.</param>
        /// <param name="point">The point on the outline.</param>
        /// <param name="tangent">The unit vector in the direction of the outline.</param>
        /// <returns><c>false</c> when the path has no length (then <paramref name="point"/> is the first point, if there is one, and the tangent is zero).</returns>
        public bool GetPointAtLength(float distance, out PointF point, out PointF tangent)
        {
            point = _points.Count > 0 ? _points[0] : default;
            tangent = default;
            if (float.IsNaN(distance)) throw new ArgumentOutOfRangeException(nameof(distance));

            var figures = MeasuredFigures();
            double total = 0;
            foreach (var f in figures) total += f.Length;
            if (total <= 0) return false;

            double remaining = Math.Max(0, Math.Min(distance, total));
            MeasuredSegment last = default;
            foreach (var figure in figures)
            {
                var pts = figure.Points;
                int count = figure.Closed ? pts.Count : pts.Count - 1;
                for (int i = 0; i < count; i++)
                {
                    PointF a = pts[i], b = pts[(i + 1) % pts.Count];
                    double length = Math.Sqrt(((double)b.X - a.X) * ((double)b.X - a.X) + ((double)b.Y - a.Y) * ((double)b.Y - a.Y));
                    if (length <= 0) continue;
                    last = new MeasuredSegment(a, b, length);
                    if (remaining <= length)
                    {
                        Place(a, b, length, remaining, out point, out tangent);
                        return true;
                    }
                    remaining -= length;
                }
            }

            // the end of the last segment
            Place(last.A, last.B, last.Length, last.Length, out point, out tangent);
            return true;
        }

        /// <summary>
        /// Gets the point at a fraction of the length of the outline and the direction there (WPF: <c>PathGeometry.GetPointAtFractionLength</c>);
        /// see <see cref="GetPointAtLength"/>.
        /// </summary>
        /// <param name="fraction">0 for the start, 1 for the end; values outside are clamped.</param>
        /// <param name="point">The point on the outline.</param>
        /// <param name="tangent">The unit vector in the direction of the outline.</param>
        /// <returns><c>false</c> when the path has no length.</returns>
        public bool GetPointAtFractionLength(float fraction, out PointF point, out PointF tangent)
        {
            if (float.IsNaN(fraction)) throw new ArgumentOutOfRangeException(nameof(fraction));
            double clamped = Math.Max(0, Math.Min(1, (double)fraction));
            return GetPointAtLength((float)(clamped * GetLength()), out point, out tangent);
        }

        private static void Place(PointF a, PointF b, double length, double at, out PointF point, out PointF tangent)
        {
            double t = at / length;
            point = new PointF((float)(a.X + (b.X - a.X) * t), (float)(a.Y + (b.Y - a.Y) * t));
            tangent = new PointF((float)((b.X - a.X) / length), (float)((b.Y - a.Y) / length));
        }

        private readonly struct MeasuredSegment
        {
            public MeasuredSegment(PointF a, PointF b, double length) { A = a; B = b; Length = length; }
            public PointF A { get; }
            public PointF B { get; }
            public double Length { get; }
        }

        private sealed class MeasuredFigure
        {
            public List<PointF> Points = new List<PointF>();
            public bool Closed;
            public double Length;
        }

        /// <summary>The figures of the path as polylines (curves flattened finely), with their lengths; a copy is flattened, not the path.</summary>
        private List<MeasuredFigure> MeasuredFigures()
        {
            var result = new List<MeasuredFigure>();
            if (_points.Count == 0) return result;

            using (GraphicsPath flat = Clone())
            {
                flat.FlattenExact(null, MeasureFlatness);
                PointF[] pts = flat.PathPoints;
                byte[] types = flat.PathTypes;

                MeasuredFigure? current = null;
                for (int i = 0; i < pts.Length; i++)
                {
                    bool start = (types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start;
                    if (start || current == null)
                    {
                        Finish(current, result);
                        current = new MeasuredFigure();
                    }
                    current.Points.Add(pts[i]);
                    if ((types[i] & (byte)PathPointType.CloseSubpath) != 0)
                        current.Closed = true;
                }
                Finish(current, result);
            }
            return result;
        }

        private static void Finish(MeasuredFigure? figure, List<MeasuredFigure> into)
        {
            if (figure == null) return;
            // drop repeated points: they have no length and no direction
            var pts = new List<PointF>(figure.Points.Count);
            foreach (PointF p in figure.Points)
                if (pts.Count == 0 || pts[pts.Count - 1] != p) pts.Add(p);
            if (pts.Count > 1 && pts[0] == pts[pts.Count - 1] && figure.Closed) pts.RemoveAt(pts.Count - 1);
            figure.Points = pts;
            if (pts.Count == 0) return;

            double length = 0;
            int segments = figure.Closed ? pts.Count : pts.Count - 1;
            for (int i = 0; i < segments; i++)
            {
                PointF a = pts[i], b = pts[(i + 1) % pts.Count];
                length += Math.Sqrt(((double)b.X - a.X) * ((double)b.X - a.X) + ((double)b.Y - a.Y) * ((double)b.Y - a.Y));
            }
            figure.Length = length;
            into.Add(figure);
        }

        private readonly struct AreaEdge
        {
            public AreaEdge(double x0, double y0, double x1, double y1, int direction)
            {
                X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; Direction = direction;
            }

            public double X0 { get; }
            public double Y0 { get; }
            public double X1 { get; }
            public double Y1 { get; }
            public int Direction { get; }

            public double XAt(double y) => X0 + (X1 - X0) * (y - Y0) / (Y1 - Y0);

            /// <summary>The height at which two edges (as infinite lines) cross, NaN when they are parallel.</summary>
            public double CrossingWith(AreaEdge other)
            {
                // x(y) = X0 + sx * (y - Y0) for both; solve for y
                double sa = (X1 - X0) / (Y1 - Y0), sb = (other.X1 - other.X0) / (other.Y1 - other.Y0);
                double ds = sa - sb;
                if (ds == 0) return double.NaN;
                return (other.X0 - sb * other.Y0 - (X0 - sa * Y0)) / ds;
            }
        }
    }
}
