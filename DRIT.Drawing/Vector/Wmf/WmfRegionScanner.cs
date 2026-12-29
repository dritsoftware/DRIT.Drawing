using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Vector.Wmf
{
    /// <summary>
    /// Turns a region (a tree of rectangles, paths and set operations, in device space) into bands of horizontal spans. A path is scan converted exactly (the crossings of its
    /// flattened edges with the centre line of each row, with its fill rule); the set operations are applied to the spans of each row, so any region the library can build comes out.
    /// A WMF clip that is not a rectangle cannot be a region object (players take its coordinates as device pixels, ignoring the scale of the metafile), so the shapes under such a
    /// clip are intersected with it here and written as the polygons of the result.
    /// </summary>
    internal static class WmfRegionScanner
    {
        internal readonly struct Band
        {
            internal Band(int top, int bottom, int[] spans)
            {
                Top = top;
                Bottom = bottom;
                Spans = spans;
            }

            internal int Top { get; }

            internal int Bottom { get; }

            /// <summary>Left and right edges, in pairs: [left, right) for each span.</summary>
            internal int[] Spans { get; }
        }

        /// <summary>
        /// The bands of <paramref name="node"/> inside <paramref name="limit"/>, a row sampled at its middle. Neighbouring rows with the same spans are one band.
        /// </summary>
        internal static List<Band> Scan(RegionNode node, RectangleF limit)
        {
            var bands = new List<Band>();
            var bounds = RectangleF.Intersect(node.GetBounds(), limit);
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return bands;
            }

            int y0 = (int)Math.Floor(bounds.Top), y1 = (int)Math.Ceiling(bounds.Bottom);
            var evaluator = new Evaluator((int)Math.Floor(limit.Left), (int)Math.Ceiling(limit.Right));
            for (int top = y0; top < y1; top++)
            {
                int bottom = top + 1;
                var spans = evaluator.Spans(node, (top + bottom) / 2.0);
                if (spans.Count == 0)
                {
                    continue;
                }

                var array = spans.ToArray();
                if (bands.Count > 0 && bands[bands.Count - 1].Bottom == top && Same(bands[bands.Count - 1].Spans, array))
                {
                    var last = bands[bands.Count - 1];
                    bands[bands.Count - 1] = new Band(last.Top, bottom, last.Spans);
                }
                else
                {
                    bands.Add(new Band(top, bottom, array));
                }
            }

            return bands;
        }

        private static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }

            return true;
        }

        // Evaluates a tree row by row; rows must be asked for in increasing order (a path keeps its active edges between rows).
        private sealed class Evaluator
        {
            private readonly int _left;
            private readonly int _right;
            private readonly Dictionary<LeafPathNode, EdgeTable> _tables = new Dictionary<LeafPathNode, EdgeTable>();

            internal Evaluator(int left, int right)
            {
                _left = left;
                _right = right;
            }

            internal List<int> Spans(RegionNode node, double y)
            {
                var result = new List<int>();
                switch (node)
                {
                    case InfiniteRegionNode _:
                        result.Add(_left);
                        result.Add(_right);
                        break;
                    case LeafRectNode rect:
                        if (y >= rect.Rect.Top && y < rect.Rect.Bottom)
                        {
                            AddSpan(result, (int)Math.Round(rect.Rect.Left), (int)Math.Round(rect.Rect.Right));
                        }

                        break;
                    case LeafPathNode path:
                        if (!_tables.TryGetValue(path, out var table))
                        {
                            table = new EdgeTable(path.Path);
                            _tables[path] = table;
                        }

                        table.Spans(y, result, _left, _right);
                        break;
                    case OpRegionNode op:
                        return Combine(Spans(op.Left, y), Spans(op.Right, y), op.Op);
                }

                return result;
            }

            private static void AddSpan(List<int> spans, int left, int right)
            {
                if (right > left)
                {
                    spans.Add(left);
                    spans.Add(right);
                }
            }
        }

        // Boolean operation on two sorted lists of disjoint spans.
        private static List<int> Combine(List<int> a, List<int> b, SetOp op)
        {
            var xs = new SortedSet<int>();
            foreach (var x in a) xs.Add(x);
            foreach (var x in b) xs.Add(x);
            var result = new List<int>();
            int previous = 0;
            bool first = true;
            foreach (var x in xs)
            {
                if (!first)
                {
                    double middle = (previous + (double)x) / 2.0;
                    bool inA = Contains(a, middle), inB = Contains(b, middle);
                    bool keep;
                    switch (op)
                    {
                        case SetOp.Union: keep = inA | inB; break;
                        case SetOp.Intersect: keep = inA & inB; break;
                        case SetOp.Exclude: keep = inA & !inB; break;
                        case SetOp.Complement: keep = !inA & inB; break;
                        default: keep = inA ^ inB; break;
                    }

                    if (keep)
                    {
                        if (result.Count > 0 && result[result.Count - 1] == previous)
                        {
                            result[result.Count - 1] = x;
                        }
                        else
                        {
                            result.Add(previous);
                            result.Add(x);
                        }
                    }
                }

                previous = x;
                first = false;
            }

            return result;
        }

        private static bool Contains(List<int> spans, double x)
        {
            for (int i = 0; i + 1 < spans.Count; i += 2)
            {
                if (x >= spans[i] && x < spans[i + 1]) return true;
            }

            return false;
        }

        // The flattened edges of a path, each from its top to its bottom with the direction it had; a sweep over the rows keeps the ones that cross the current row.
        private sealed class EdgeTable
        {
            private struct Edge
            {
                internal double X0, Y0, X1, Y1;
                internal int Direction;
            }

            private readonly List<Edge> _edges = new List<Edge>();
            private readonly List<Edge> _active = new List<Edge>();
            private readonly bool _winding;
            private int _next;

            internal EdgeTable(GraphicsPath source)
            {
                _winding = source.FillMode == FillMode.Winding;
                using (var path = source.Clone())
                {
                    path.FlattenExact(null, 0.1f);
                    var points = path.PathPoints;
                    var types = path.PathTypes;
                    int start = 0;
                    for (int i = 0; i <= points.Length; i++)
                    {
                        bool boundary = i == points.Length || (types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start;
                        if (boundary && i > start)
                        {
                            AddFigure(points, start, i);
                        }

                        if (boundary)
                        {
                            start = i;
                        }
                    }
                }

                _edges.Sort((p, q) => p.Y0.CompareTo(q.Y0));
            }

            private void AddFigure(PointF[] points, int start, int end)
            {
                for (int i = start; i < end; i++)
                {
                    var a = points[i];
                    var b = points[i + 1 < end ? i + 1 : start]; // a figure is closed for filling
                    if (a.Y == b.Y)
                    {
                        continue;
                    }

                    _edges.Add(a.Y < b.Y
                        ? new Edge { X0 = a.X, Y0 = a.Y, X1 = b.X, Y1 = b.Y, Direction = 1 }
                        : new Edge { X0 = b.X, Y0 = b.Y, X1 = a.X, Y1 = a.Y, Direction = -1 });
                }
            }

            internal void Spans(double y, List<int> result, int left, int right)
            {
                while (_next < _edges.Count && _edges[_next].Y0 <= y)
                {
                    _active.Add(_edges[_next++]);
                }

                _active.RemoveAll(e => e.Y1 <= y);
                if (_active.Count == 0)
                {
                    return;
                }

                var crossings = new List<(double X, int Direction)>(_active.Count);
                foreach (var e in _active)
                {
                    crossings.Add((e.X0 + (y - e.Y0) * (e.X1 - e.X0) / (e.Y1 - e.Y0), e.Direction));
                }

                crossings.Sort((p, q) => p.X.CompareTo(q.X));
                int winding = 0;
                for (int i = 0; i < crossings.Count; i++)
                {
                    winding += _winding ? crossings[i].Direction : 1;
                    bool inside = _winding ? winding != 0 : (winding & 1) == 1;
                    if (!inside || i + 1 >= crossings.Count)
                    {
                        continue;
                    }

                    int l = Math.Max(left, (int)Math.Round(crossings[i].X)), r = Math.Min(right, (int)Math.Round(crossings[i + 1].X));
                    if (r <= l)
                    {
                        continue;
                    }

                    if (result.Count > 0 && result[result.Count - 1] == l)
                    {
                        result[result.Count - 1] = r;
                    }
                    else
                    {
                        result.Add(l);
                        result.Add(r);
                    }
                }
            }
        }
    }
}
