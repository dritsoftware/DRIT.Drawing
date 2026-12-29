using System;
using System.Collections.Generic;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// The overlay of one or two sets of closed polygons (the flattened figures of paths, each set with its own fill rule): every edge is cut where it
    /// meets another edge, coinciding pieces are merged, and for every piece it is known which of the sets covers the area on its left and on its right.
    /// That is enough to cut the outline out of a path whose figures overlap (<see cref="Outline"/>) and to say how two shapes lie to each other (<see cref="Classify"/>).
    /// </summary>
    internal sealed class PathOverlay
    {
        /// <summary>A piece of an edge between two nodes, with what the sets say about its two sides.</summary>
        internal sealed class Piece
        {
            public int N1, N2;                  // the end nodes, N1 < N2; "left" and "right" are for the direction N1 to N2
            public readonly int[] Net = new int[2];       // for each set: edges in the direction N1 to N2 minus edges the other way
            public readonly bool[] Raw = new bool[2];     // for each set: at least one edge lies here (also when they cancel out)
            public readonly bool[] Left = new bool[2];    // for each set: the area on the left is covered
            public readonly bool[] Right = new bool[2];
            public int Owner = -1;              // the ring that is the only one with an edge here and did not have the edge cut, else -2
        }

        private sealed class Edge
        {
            public double X0, Y0, X1, Y1;
            public int N0, N1, Set, Ring;
            public List<KeyValuePair<double, int>>? Cuts;
        }

        private readonly List<double> _nx = new List<double>(), _ny = new List<double>();
        private readonly Dictionary<long, List<int>> _grid = new Dictionary<long, List<int>>();
        private readonly List<Edge> _edges = new List<Edge>();
        private readonly Dictionary<long, int> _pieceIndex = new Dictionary<long, int>();
        private readonly bool[] _winding = new bool[2];
        private readonly List<int> _ringSet = new List<int>();
        private double _eps, _cell;
        private const int MaxPieces = 4000000;

        public readonly List<Piece> Pieces = new List<Piece>();
        /// <summary>For each ring: the number of pieces its edges were cut into.</summary>
        public readonly List<int> RingPieces = new List<int>();

        public PathOverlay(IReadOnlyList<PointF[]> setA, bool windingA, IReadOnlyList<PointF[]>? setB, bool windingB)
        {
            _winding[0] = windingA;
            _winding[1] = windingB;

            double max = 1;
            foreach (var set in new[] { setA, setB })
                if (set != null)
                    foreach (PointF[] ring in set)
                        foreach (PointF p in ring)
                            max = Math.Max(max, Math.Max(Math.Abs((double)p.X), Math.Abs((double)p.Y)));
            _eps = 1e-7 * max;
            _cell = _eps * 4;

            AddRings(setA, 0);
            if (setB != null)
                AddRings(setB, 1);
            Cut();
            BuildPieces();
            ComputeSides();
        }

        // ── building ─────────────────────────────────────────────────────────

        private void AddRings(IReadOnlyList<PointF[]> rings, int set)
        {
            foreach (PointF[] ring in rings)
            {
                int id = _ringSet.Count;
                _ringSet.Add(set);
                RingPieces.Add(0);
                int n = ring.Length;
                if (n < 2) continue;
                for (int i = 0; i < n; i++)
                {
                    PointF p = ring[i], q = ring[(i + 1) % n];
                    int n0 = Node(p.X, p.Y), n1 = Node(q.X, q.Y);
                    if (n0 == n1) continue;
                    _edges.Add(new Edge { X0 = _nx[n0], Y0 = _ny[n0], X1 = _nx[n1], Y1 = _ny[n1], N0 = n0, N1 = n1, Set = set, Ring = id });
                }
            }
        }

        private static long Key(long cx, long cy) => cx * 73856093L ^ cy * 19349663L;

        private int Node(double x, double y)
        {
            long cx = (long)Math.Floor(x / _cell), cy = (long)Math.Floor(y / _cell);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (_grid.TryGetValue(Key(cx + dx, cy + dy), out List<int>? list))
                        foreach (int id in list)
                            if (Math.Abs(_nx[id] - x) <= _eps && Math.Abs(_ny[id] - y) <= _eps)
                                return id;

            int created = _nx.Count;
            _nx.Add(x);
            _ny.Add(y);
            long key = Key(cx, cy);
            if (!_grid.TryGetValue(key, out List<int>? cell))
                _grid[key] = cell = new List<int>();
            cell.Add(created);
            return created;
        }

        // finds where edges meet and records the nodes there on both edges
        private void Cut()
        {
            int count = _edges.Count;
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            Array.Sort(order, (a, b) => Math.Min(_edges[a].X0, _edges[a].X1).CompareTo(Math.Min(_edges[b].X0, _edges[b].X1)));

            var active = new List<int>();
            foreach (int i in order)
            {
                Edge e = _edges[i];
                double minX = Math.Min(e.X0, e.X1) - _eps, minY = Math.Min(e.Y0, e.Y1) - _eps, maxY = Math.Max(e.Y0, e.Y1) + _eps;
                active.RemoveAll(j => Math.Max(_edges[j].X0, _edges[j].X1) < minX);
                foreach (int j in active)
                {
                    Edge f = _edges[j];
                    if (Math.Max(f.Y0, f.Y1) < minY || Math.Min(f.Y0, f.Y1) > maxY) continue;
                    Meet(e, f);
                }

                active.Add(i);
            }
        }

        private static void AddCut(Edge e, double t, int node)
        {
            if (e.Cuts == null) e.Cuts = new List<KeyValuePair<double, int>>();
            e.Cuts.Add(new KeyValuePair<double, int>(t < 0 ? 0 : t > 1 ? 1 : t, node));
        }

        private void Meet(Edge e, Edge f)
        {
            double rx = e.X1 - e.X0, ry = e.Y1 - e.Y0, sx = f.X1 - f.X0, sy = f.Y1 - f.Y0;
            double lenR = Math.Sqrt(rx * rx + ry * ry), lenS = Math.Sqrt(sx * sx + sy * sy);
            double qpx = f.X0 - e.X0, qpy = f.Y0 - e.Y0;
            double rxs = rx * sy - ry * sx;

            if (Math.Abs(rxs) > 1e-10 * lenR * lenS)
            {
                double t = (qpx * sy - qpy * sx) / rxs, u = (qpx * ry - qpy * rx) / rxs;
                double tolT = _eps / lenR, tolU = _eps / lenS;
                if (t < -tolT || t > 1 + tolT || u < -tolU || u > 1 + tolU) return;
                double tc = t < 0 ? 0 : t > 1 ? 1 : t;
                int node = Node(e.X0 + tc * rx, e.Y0 + tc * ry);
                AddCut(e, t, node);
                AddCut(f, u, node);
                return;
            }

            // parallel: they only matter when they lie on one line and overlap
            double d0 = Math.Abs(qpx * ry - qpy * rx) / lenR;
            double d1 = Math.Abs((f.X1 - e.X0) * ry - (f.Y1 - e.Y0) * rx) / lenR;
            if (d0 > _eps || d1 > _eps) return;

            foreach (int node in new[] { f.N0, f.N1 })
            {
                double t = ((_nx[node] - e.X0) * rx + (_ny[node] - e.Y0) * ry) / (lenR * lenR);
                if (t >= -_eps / lenR && t <= 1 + _eps / lenR) AddCut(e, t, node);
            }

            foreach (int node in new[] { e.N0, e.N1 })
            {
                double u = ((_nx[node] - f.X0) * sx + (_ny[node] - f.Y0) * sy) / (lenS * lenS);
                if (u >= -_eps / lenS && u <= 1 + _eps / lenS) AddCut(f, u, node);
            }
        }

        // the pieces between the nodes of every edge; pieces on the same two nodes are one piece
        private void BuildPieces()
        {
            foreach (Edge e in _edges)
            {
                var chain = new List<KeyValuePair<double, int>> { new KeyValuePair<double, int>(0, e.N0) };
                if (e.Cuts != null)
                {
                    e.Cuts.Sort((a, b) => a.Key.CompareTo(b.Key));
                    chain.AddRange(e.Cuts);
                }

                chain.Add(new KeyValuePair<double, int>(1, e.N1));

                var nodes = new List<int>();
                foreach (var item in chain)
                    if (nodes.Count == 0 || nodes[nodes.Count - 1] != item.Value)
                        nodes.Add(item.Value);

                bool whole = nodes.Count == 2;
                for (int i = 0; i + 1 < nodes.Count; i++)
                {
                    int a = nodes[i], b = nodes[i + 1];
                    int lo = Math.Min(a, b), hi = Math.Max(a, b);
                    long key = ((long)lo << 32) | (uint)hi;
                    if (!_pieceIndex.TryGetValue(key, out int index))
                    {
                        index = Pieces.Count;
                        _pieceIndex[key] = index;
                        Pieces.Add(new Piece { N1 = lo, N2 = hi, Owner = whole ? e.Ring : -2 });
                    }
                    else if (Pieces[index].Owner != e.Ring || !whole)
                    {
                        Pieces[index].Owner = -2;
                    }

                    if (Pieces.Count > MaxPieces)
                        throw new InvalidOperationException("The figures cross each other too often to be combined (more than " + MaxPieces + " pieces).");
                    Piece piece = Pieces[index];
                    piece.Net[e.Set] += a < b ? 1 : -1;
                    piece.Raw[e.Set] = true;
                    RingPieces[e.Ring]++;
                }
            }
        }

        // ── which side is covered ────────────────────────────────────────────

        private void ComputeSides()
        {
            int count = Pieces.Count;
            if (count == 0) return;

            // the pieces that a horizontal ray can meet, by the rows they span
            double minY = double.MaxValue, maxY = double.MinValue;
            foreach (Piece p in Pieces)
            {
                minY = Math.Min(minY, Math.Min(_ny[p.N1], _ny[p.N2]));
                maxY = Math.Max(maxY, Math.Max(_ny[p.N1], _ny[p.N2]));
            }

            int rows = Math.Max(1, Math.Min(4096, (int)Math.Sqrt(count) * 2));
            double rowHeight = (maxY - minY) / rows;
            var buckets = new List<int>?[rows];
            if (rowHeight > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    Piece p = Pieces[i];
                    double y0 = Math.Min(_ny[p.N1], _ny[p.N2]), y1 = Math.Max(_ny[p.N1], _ny[p.N2]);
                    if (y0 == y1) continue;
                    int r0 = Row(y0, minY, rowHeight, rows), r1 = Row(y1, minY, rowHeight, rows);
                    for (int r = r0; r <= r1; r++)
                        (buckets[r] ??= new List<int>()).Add(i);
                }
            }

            for (int k = 0; k < count; k++)
            {
                Piece piece = Pieces[k];
                double x1 = _nx[piece.N1], y1 = _ny[piece.N1], x2 = _nx[piece.N2], y2 = _ny[piece.N2];
                double mx = (x1 + x2) / 2, my = (y1 + y2) / 2;
                double dx = x2 - x1, dy = y2 - y1;

                int w0 = 0, w1 = 0;
                if (rowHeight > 0)
                {
                    List<int>? list = buckets[Row(my, minY, rowHeight, rows)];
                    if (list != null)
                    {
                        foreach (int j in list)
                        {
                            if (j == k) continue;
                            Piece q = Pieces[j];
                            double ax = _nx[q.N1], ay = _ny[q.N1], bx = _nx[q.N2], by = _ny[q.N2];
                            if ((ay <= my) == (by <= my)) continue;
                            double ix = ax + (my - ay) * (bx - ax) / (by - ay);
                            if (ix <= mx) continue;
                            int up = by > ay ? 1 : -1;
                            w0 += up * q.Net[0];
                            w1 += up * q.Net[1];
                        }
                    }
                }

                // the covered side that the ray from the middle looks along: the side towards +x, or above a horizontal piece
                bool referenceIsLeft = dy != 0 ? dy < 0 : dx > 0;
                for (int set = 0; set < 2; set++)
                {
                    int reference = set == 0 ? w0 : w1;
                    int net = piece.Net[set];
                    int left = referenceIsLeft ? reference : reference + net;
                    int right = referenceIsLeft ? reference - net : reference;
                    piece.Left[set] = Inside(left, set);
                    piece.Right[set] = Inside(right, set);
                }
            }
        }

        private static int Row(double y, double minY, double height, int rows)
        {
            int r = (int)((y - minY) / height);
            return r < 0 ? 0 : r >= rows ? rows - 1 : r;
        }

        private bool Inside(int winding, int set) => _winding[set] ? winding != 0 : (winding & 1) != 0;

        public double X(int node) => _nx[node];

        public double Y(int node) => _ny[node];

        // ── the outline ──────────────────────────────────────────────────────

        /// <summary>One closed boundary of the area of a set.</summary>
        internal sealed class Boundary
        {
            public readonly List<int> Nodes = new List<int>();
            /// <summary>The ring this boundary is the whole of, with no edge cut or shared, or -1.</summary>
            public int Whole = -1;
        }

        /// <summary>
        /// The boundaries of the area covered by a set: every piece with the area on one side only, chained to closed boundaries that do not cross each other
        /// (they may touch at a node). Together the boundaries cover the area by the even-odd rule.
        /// </summary>
        public List<Boundary> Outline(int set) => Outline((a, b) => set == 0 ? a : b);

        /// <summary>
        /// The boundaries of the area where a rule on the two sets holds (<c>(a, b) => a || b</c> is the union), found and chained as for <see cref="Outline(int)"/>.
        /// </summary>
        /// <param name="rule">Whether a place is in the result, given whether the first and the second set cover it.</param>
        public List<Boundary> Outline(Func<bool, bool, bool> rule)
        {
            var kept = new List<int>();
            var leftSide = new List<bool>();
            for (int i = 0; i < Pieces.Count; i++)
            {
                bool left = rule(Pieces[i].Left[0], Pieces[i].Left[1]), right = rule(Pieces[i].Right[0], Pieces[i].Right[1]);
                if (left == right) continue;
                kept.Add(i);
                leftSide.Add(left);
            }

            // directed so that the area is on the left
            var outgoing = new Dictionary<int, List<int>>();
            var from = new int[kept.Count];
            var to = new int[kept.Count];
            for (int e = 0; e < kept.Count; e++)
            {
                Piece p = Pieces[kept[e]];
                bool forward = leftSide[e];
                from[e] = forward ? p.N1 : p.N2;
                to[e] = forward ? p.N2 : p.N1;
                if (!outgoing.TryGetValue(from[e], out List<int>? list))
                    outgoing[from[e]] = list = new List<int>();
                list.Add(e);
            }

            var used = new bool[kept.Count];
            var result = new List<Boundary>();
            for (int start = 0; start < kept.Count; start++)
            {
                if (used[start]) continue;
                var boundary = new Boundary();
                var owners = new HashSet<int>();
                int edge = start;
                bool closed = false;
                for (int guard = 0; guard <= kept.Count; guard++)
                {
                    used[edge] = true;
                    boundary.Nodes.Add(from[edge]);
                    owners.Add(Pieces[kept[edge]].Owner);

                    // the choice does not depend on what was used: the choices make up disjoint cycles, and a cycle is closed when it returns to its first piece
                    int next = Next(outgoing, from[edge], to[edge], to);
                    if (next < 0 || (used[next] && next != start))
                        break;
                    if (next == start)
                    {
                        closed = true;
                        break;
                    }

                    edge = next;
                }

                if (!closed || boundary.Nodes.Count < 3) continue;
                if (owners.Count == 1)
                {
                    foreach (int owner in owners)
                        if (owner >= 0 && RingPieces[owner] == boundary.Nodes.Count)
                            boundary.Whole = owner;
                }

                result.Add(boundary);
            }

            return result;
        }

        // the unused piece to continue with at a node: the first one met when turning clockwise from the way back, which keeps the boundaries apart
        private int Next(Dictionary<int, List<int>> outgoing, int previous, int at, int[] to)
        {
            if (!outgoing.TryGetValue(at, out List<int>? list)) return -1;
            double back = Math.Atan2(_ny[previous] - _ny[at], _nx[previous] - _nx[at]);
            int best = -1;
            double bestTurn = double.MaxValue;
            foreach (int candidate in list)
            {
                double angle = Math.Atan2(_ny[to[candidate]] - _ny[at], _nx[to[candidate]] - _nx[at]);
                double turn = back - angle;
                while (turn <= 0) turn += 2 * Math.PI;
                while (turn > 2 * Math.PI) turn -= 2 * Math.PI;
                if (turn < bestTurn)
                {
                    bestTurn = turn;
                    best = candidate;
                }
            }

            return best;
        }

        // ── how two sets lie to each other ───────────────────────────────────

        /// <summary>
        /// How the area of the first set lies to the area of the second, by their interiors: sharing only an edge or a corner is no overlap.
        /// </summary>
        public IntersectionDetail Classify()
        {
            bool inA = false, inB = false, both = false, onlyA = false, onlyB = false;
            foreach (Piece p in Pieces)
            {
                for (int side = 0; side < 2; side++)
                {
                    bool a = side == 0 ? p.Left[0] : p.Right[0], b = side == 0 ? p.Left[1] : p.Right[1];
                    inA |= a;
                    inB |= b;
                    both |= a && b;
                    onlyA |= a && !b;
                    onlyB |= b && !a;
                }
            }

            if (inA && inB)
            {
                if (!both) return IntersectionDetail.Empty;
                if (!onlyA && !onlyB) return IntersectionDetail.Intersects;   // the same area, which WPF also calls an intersection
                if (!onlyB) return IntersectionDetail.FullyContains;
                if (!onlyA) return IntersectionDetail.FullyInside;
                return IntersectionDetail.Intersects;
            }

            if (!inA && !inB) return IntersectionDetail.Empty;

            // one of the two covers no area (a line, or figures that cancel out): its edges are weighed against the area of the other
            int line = inA ? 1 : 0, area = 1 - line;
            bool inside = false, outside = false, onEdge = false;
            foreach (Piece p in Pieces)
            {
                if (!p.Raw[line]) continue;
                bool l = p.Left[area], r = p.Right[area];
                if (l && r) inside = true;
                else if (!l && !r) outside = true;
                else onEdge = true;
            }

            if (onEdge || (inside && outside)) return IntersectionDetail.Intersects;
            if (!inside) return IntersectionDetail.Empty;
            // the line lies inside the area: the first set is inside the second when the line is the first
            return line == 0 ? IntersectionDetail.FullyInside : IntersectionDetail.FullyContains;
        }
    }
}
