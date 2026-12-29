using System;
using System.Collections.Generic;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering;

namespace DRIT.Drawing.Drawing2D
{
    public sealed partial class GraphicsPath
    {
        /// <summary>
        /// Gets whether the path has a curve (a Bézier segment, which is also what arcs, ellipses and rounded rectangles are made of). Unlike WPF's
        /// <c>Geometry.MayHaveCurves</c>, which may say yes when there is none, the answer is exact. It is the same as <see cref="GraphicsPathIterator.HasCurve"/>.
        /// </summary>
        public bool HasCurves
        {
            get
            {
                for (int i = 0; i < _types.Count; i++)
                    if ((_types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Bezier)
                        return true;
                return false;
            }
        }

        // a tolerance in the units of the path: a relative one is a fraction of the larger side of the bounds
        private float ResolveTolerance(float tolerance, ToleranceType type)
        {
            if (type == ToleranceType.Absolute) return tolerance;
            if (type != ToleranceType.Relative) throw new ArgumentOutOfRangeException(nameof(type));
            if (_points.Count == 0) return ExactFlatness;
            RectangleF bounds = GetTightBounds();
            float size = Math.Max(bounds.Width, bounds.Height);
            return size > 0f ? tolerance * size : ExactFlatness;
        }

        private static void CheckFlatness(float flatness)
        {
            if (!(flatness > 0f)) throw new ArgumentOutOfRangeException(nameof(flatness), "The flatness or tolerance must be greater than 0.");
        }

        // ── outline ────────────────────────────────────────────────────────────

        /// <summary>
        /// Gets a new path that is the outline of the area this path fills, with the fill mode applied: figures that overlap are merged, a figure inside another
        /// one is a hole or disappears (as the fill mode says), a figure that crosses itself is cut where it crosses, and the area that is filled twice has
        /// no outline of its own. The result is to be filled with <see cref="FillMode.Alternate"/>; its figures do not cross each other. The path is not changed.
        /// A figure that touches no other figure is kept as it is, curves included; where figures meet, the pieces are polylines (curves flattened to
        /// within 0.01 units). WPF: <c>Geometry.GetOutlinedPathGeometry</c>.
        /// </summary>
        /// <returns>A new, closed-figure path; empty when the path fills nothing.</returns>
        /// <remarks>An open figure is closed, as filling does, and a figure without area (a line) has no outline and is left out. WPF keeps the curves
        /// where figures meet too (it cuts the Bézier curve); the polylines here cover the same area. Figures that run along each other are merged.</remarks>
        public GraphicsPath GetOutlinedPath() => GetOutlinedPath(ExactFlatness);

        /// <summary>Gets the outline of the filled area, see <see cref="GetOutlinedPath()"/>.</summary>
        /// <param name="flatness">How far a polyline that stands for a curve may be from it, in units of the path; where figures meet curves are flattened to this.</param>
        /// <returns>A new path with the outline.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="flatness"/> is not greater than 0.</exception>
        public GraphicsPath GetOutlinedPath(float flatness)
        {
            CheckFlatness(flatness);
            var figures = new List<int>();
            List<PointF[]> rings = FlatRings(flatness, figures);
            if (rings.Count == 0) return new GraphicsPath(FillMode.Alternate);
            var overlay = new PathOverlay(rings, _fillMode == FillMode.Winding, null, false);
            return BuildResult(overlay, overlay.Outline(0), this, figures, rings.Count, null, null);
        }

        /// <summary>Gets the outline of the filled area, see <see cref="GetOutlinedPath()"/>.</summary>
        /// <param name="tolerance">How far a polyline that stands for a curve may be from it (WPF's tolerance).</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction of the size of the path.</param>
        /// <returns>A new path with the outline.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="tolerance"/> is not greater than 0.</exception>
        public GraphicsPath GetOutlinedPath(float tolerance, ToleranceType type)
        {
            CheckFlatness(tolerance);
            return GetOutlinedPath(ResolveTolerance(tolerance, type));
        }

        // ── combining ──────────────────────────────────────────────────────────

        /// <summary>
        /// Combines the areas of two paths exactly and gives the outline of the result as a new path (WPF: <c>Geometry.Combine</c>, which this replaces where the
        /// pixel mask of <see cref="Region"/> is not what is wanted). The fill mode of each path applies, an open figure is closed, and the result is to be filled
        /// with <see cref="FillMode.Alternate"/>. A figure that meets no figure of the other path keeps its curves; where figures meet, the pieces are polylines
        /// (curves flattened to within 0.01 units).
        /// </summary>
        /// <param name="a">The first path.</param>
        /// <param name="b">The second path.</param>
        /// <param name="mode"><see cref="CombineMode.Union"/>: what either covers. <see cref="CombineMode.Intersect"/>: what both cover. <see cref="CombineMode.Xor"/>: what only one covers.
        /// <see cref="CombineMode.Exclude"/>: what <paramref name="a"/> covers and <paramref name="b"/> does not. <see cref="CombineMode.Complement"/>: what <paramref name="b"/> covers and
        /// <paramref name="a"/> does not. <see cref="CombineMode.Replace"/>: the outline of <paramref name="b"/>.</param>
        /// <returns>A new path; empty when the result covers nothing. Neither argument is changed.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a value of <see cref="CombineMode"/>.</exception>
        /// <exception cref="InvalidOperationException">The figures cross each other so often that the result would have more than four million pieces.</exception>
        public static GraphicsPath Combine(GraphicsPath a, GraphicsPath b, CombineMode mode) => Combine(a, b, mode, ExactFlatness);

        /// <summary>Combines the areas of two paths, see <see cref="Combine(GraphicsPath, GraphicsPath, CombineMode)"/>.</summary>
        /// <param name="a">The first path.</param>
        /// <param name="b">The second path.</param>
        /// <param name="mode">How the areas are combined.</param>
        /// <param name="flatness">How far a polyline that stands for a curve may be from it, in units of the paths.</param>
        /// <returns>A new path with the outline of the result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a value of <see cref="CombineMode"/>, or <paramref name="flatness"/> is not greater than 0.</exception>
        public static GraphicsPath Combine(GraphicsPath a, GraphicsPath b, CombineMode mode, float flatness)
            => Combine(a, b, mode, flatness, flatness);

        /// <summary>Combines the areas of two paths, see <see cref="Combine(GraphicsPath, GraphicsPath, CombineMode)"/>.</summary>
        /// <param name="a">The first path.</param>
        /// <param name="b">The second path.</param>
        /// <param name="mode">How the areas are combined.</param>
        /// <param name="tolerance">How far a polyline that stands for a curve may be from it (WPF's tolerance); a relative tolerance is a fraction of the size of each path.</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction of the size of a path.</param>
        /// <returns>A new path with the outline of the result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not a value of <see cref="CombineMode"/>, or <paramref name="tolerance"/> is not greater than 0.</exception>
        public static GraphicsPath Combine(GraphicsPath a, GraphicsPath b, CombineMode mode, float tolerance, ToleranceType type)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            CheckFlatness(tolerance);
            return Combine(a, b, mode, a.ResolveTolerance(tolerance, type), b.ResolveTolerance(tolerance, type));
        }

        private static GraphicsPath Combine(GraphicsPath a, GraphicsPath b, CombineMode mode, float flatnessA, float flatnessB)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            CheckFlatness(flatnessA);
            CheckFlatness(flatnessB);
            Func<bool, bool, bool> rule;
            switch (mode)
            {
                case CombineMode.Union: rule = (x, y) => x || y; break;
                case CombineMode.Intersect: rule = (x, y) => x && y; break;
                case CombineMode.Xor: rule = (x, y) => x != y; break;
                case CombineMode.Exclude: rule = (x, y) => x && !y; break;
                case CombineMode.Complement: rule = (x, y) => y && !x; break;
                case CombineMode.Replace: rule = (x, y) => y; break;
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }

            var figuresA = new List<int>();
            var figuresB = new List<int>();
            List<PointF[]> ringsA = a.FlatRings(flatnessA, figuresA);
            List<PointF[]> ringsB = b.FlatRings(flatnessB, figuresB);
            if (ringsA.Count == 0 && ringsB.Count == 0) return new GraphicsPath(FillMode.Alternate);
            var overlay = new PathOverlay(ringsA, a._fillMode == FillMode.Winding, ringsB, b._fillMode == FillMode.Winding);
            return BuildResult(overlay, overlay.Outline(rule), a, figuresA, ringsA.Count, b, figuresB);
        }

        // the path for boundaries: a boundary that is a whole figure of a source path nothing cuts is copied with its curves, the others are polylines
        private static GraphicsPath BuildResult(PathOverlay overlay, List<PathOverlay.Boundary> boundaries, GraphicsPath a, List<int> figuresA, int ringsA, GraphicsPath? b, List<int>? figuresB)
        {
            var result = new GraphicsPath(FillMode.Alternate);
            List<int> startsA = a.FigureStarts();
            List<int>? startsB = b?.FigureStarts();
            foreach (PathOverlay.Boundary boundary in boundaries)
            {
                GraphicsPath? source = null;
                int first = 0, end = 0;
                if (boundary.Whole >= 0)
                {
                    bool inA = boundary.Whole < ringsA;
                    GraphicsPath? owner = inA ? a : b;
                    int figure = inA ? figuresA[boundary.Whole] : figuresB![boundary.Whole - ringsA];
                    List<int>? starts = inA ? startsA : startsB;
                    if (owner != null && starts != null && figure < starts.Count)
                    {
                        source = owner;
                        first = starts[figure];
                        end = figure + 1 < starts.Count ? starts[figure + 1] : owner._points.Count;
                    }
                }

                if (source != null)
                {
                    for (int i = first; i < end; i++)
                    {
                        result._points.Add(source._points[i]);
                        result._types.Add((byte)(source._types[i] & ~(byte)PathPointType.CloseSubpath));
                    }

                    result._types[result._types.Count - 1] |= (byte)PathPointType.CloseSubpath;
                    continue;
                }

                for (int i = 0; i < boundary.Nodes.Count; i++)
                {
                    result._points.Add(new PointF((float)overlay.X(boundary.Nodes[i]), (float)overlay.Y(boundary.Nodes[i])));
                    result._types.Add((byte)(i == 0 ? PathPointType.Start : PathPointType.Line));
                }

                result._types[result._types.Count - 1] |= (byte)PathPointType.CloseSubpath;
            }

            result._newFigure = true;
            return result;
        }

        private List<int> FigureStarts()
        {
            var starts = new List<int>();
            for (int i = 0; i < _points.Count; i++)
                if ((_types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start || i == 0)
                    starts.Add(i);
            return starts;
        }

        // ── how two shapes lie to each other ───────────────────────────────────

        /// <summary>
        /// Says how the area this path fills lies to the area another path fills, as WPF's <c>Geometry.FillContainsWithDetail</c> does. The interiors are
        /// compared, each with the fill mode of its path (an open figure is closed): areas that only touch along an edge or at a corner are <see cref="IntersectionDetail.Empty"/>,
        /// and two paths that fill the same area are <see cref="IntersectionDetail.Intersects"/>. A figure without area (a line) counts by where it lies.
        /// </summary>
        /// <param name="other">The path to compare with.</param>
        /// <returns><see cref="IntersectionDetail.Empty"/> when the areas share no area, <see cref="IntersectionDetail.FullyContains"/> when this path's area holds all of the other's,
        /// <see cref="IntersectionDetail.FullyInside"/> when it lies completely inside the other's, else <see cref="IntersectionDetail.Intersects"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
        /// <remarks>
        /// WPF's answer for shapes that share exact edges is not always the same for the same shapes: a rectangle that lies against a side of another can be
        /// <c>Empty</c> or <c>Intersects</c> depending on which corner its figure starts at. Here such shapes are <c>Empty</c> (outside) or contained (inside), and
        /// shapes that fill the same area are <c>Intersects</c>, as in WPF.
        /// </remarks>
        public IntersectionDetail FillContainsWithDetail(GraphicsPath other) => FillContainsWithDetail(other, ExactFlatness);

        /// <summary>Says how the area this path fills lies to the area another path fills, see <see cref="FillContainsWithDetail(GraphicsPath)"/>.</summary>
        /// <param name="other">The path to compare with.</param>
        /// <param name="flatness">How far a polyline that stands for a curve may be from it, in units of the path.</param>
        /// <returns>How the two areas lie to each other.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
        public IntersectionDetail FillContainsWithDetail(GraphicsPath other, float flatness)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            CheckFlatness(flatness);
            return Compare(FlatRings(flatness, null), _fillMode == FillMode.Winding, other.FlatRings(flatness, null), other._fillMode == FillMode.Winding);
        }

        /// <summary>Says how the area this path fills lies to the area another path fills, see <see cref="FillContainsWithDetail(GraphicsPath)"/>.</summary>
        /// <param name="other">The path to compare with.</param>
        /// <param name="tolerance">How far a polyline that stands for a curve may be from it (WPF's tolerance); a relative tolerance is a fraction of the size of each path.</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction of the size of a path.</param>
        /// <returns>How the two areas lie to each other.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
        public IntersectionDetail FillContainsWithDetail(GraphicsPath other, float tolerance, ToleranceType type)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            CheckFlatness(tolerance);
            return Compare(FlatRings(ResolveTolerance(tolerance, type), null), _fillMode == FillMode.Winding,
                other.FlatRings(other.ResolveTolerance(tolerance, type), null), other._fillMode == FillMode.Winding);
        }

        /// <summary>
        /// Says how the stroke of this path drawn with a pen lies to the area another path fills, as WPF's <c>Geometry.StrokeContainsWithDetail</c> does. The stroke
        /// has the width of the pen, with its caps, joins and dashes. See <see cref="FillContainsWithDetail(GraphicsPath)"/> for what the answers mean.
        /// </summary>
        /// <param name="pen">The pen that strokes this path.</param>
        /// <param name="other">The path whose area is compared with the stroke.</param>
        /// <returns>How the stroke lies to the area of <paramref name="other"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> or <paramref name="other"/> is null.</exception>
        public IntersectionDetail StrokeContainsWithDetail(Pen pen, GraphicsPath other) => StrokeContainsWithDetail(pen, other, ExactFlatness);

        /// <summary>Says how the stroke of this path lies to the area of another path, see <see cref="StrokeContainsWithDetail(Pen, GraphicsPath)"/>.</summary>
        /// <param name="pen">The pen that strokes this path.</param>
        /// <param name="other">The path whose area is compared with the stroke.</param>
        /// <param name="flatness">How far a polyline that stands for a curve may be from it, in units of the path.</param>
        /// <returns>How the stroke lies to the area of <paramref name="other"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> or <paramref name="other"/> is null.</exception>
        public IntersectionDetail StrokeContainsWithDetail(Pen pen, GraphicsPath other, float flatness)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (other == null) throw new ArgumentNullException(nameof(other));
            CheckFlatness(flatness);
            return StrokeCompare(pen, other, flatness, flatness);
        }

        /// <summary>Says how the stroke of this path lies to the area of another path, see <see cref="StrokeContainsWithDetail(Pen, GraphicsPath)"/>.</summary>
        /// <param name="pen">The pen that strokes this path.</param>
        /// <param name="other">The path whose area is compared with the stroke.</param>
        /// <param name="tolerance">How far a polyline that stands for a curve may be from it (WPF's tolerance); a relative tolerance is a fraction of the size of each path (of this path, not of the stroke).</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction of the size of a path.</param>
        /// <returns>How the stroke lies to the area of <paramref name="other"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> or <paramref name="other"/> is null.</exception>
        public IntersectionDetail StrokeContainsWithDetail(Pen pen, GraphicsPath other, float tolerance, ToleranceType type)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (other == null) throw new ArgumentNullException(nameof(other));
            CheckFlatness(tolerance);
            return StrokeCompare(pen, other, ResolveTolerance(tolerance, type), other.ResolveTolerance(tolerance, type));
        }

        private IntersectionDetail StrokeCompare(Pen pen, GraphicsPath other, float flatness, float flatnessOther)
        {
            if (_points.Count == 0) return IntersectionDetail.Empty;
            using (GraphicsPath stroke = ExactOutline(pen))
                return Compare(stroke.FlatRings(flatness, null), true, other.FlatRings(flatnessOther, null), other._fillMode == FillMode.Winding);
        }

        private static IntersectionDetail Compare(List<PointF[]> a, bool windingA, List<PointF[]> b, bool windingB)
        {
            if (a.Count == 0 || b.Count == 0) return IntersectionDetail.Empty;
            return new PathOverlay(a, windingA, b, windingB).Classify();
        }

        // the figures as closed polygons (curves flattened); figureOf gets, for each polygon, the index of the figure of this path it comes from
        private List<PointF[]> FlatRings(float flatness, List<int>? figureOf)
        {
            var rings = new List<PointF[]>();
            if (_points.Count == 0) return rings;

            using (GraphicsPath flat = Clone())
            {
                flat.FlattenExact(null, flatness);
                var current = new List<PointF>();
                int figure = -1;
                for (int i = 0; i <= flat._points.Count; i++)
                {
                    bool end = i == flat._points.Count || (flat._types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start;
                    if (end && i > 0)
                    {
                        if (current.Count > 1 && current[0] == current[current.Count - 1]) current.RemoveAt(current.Count - 1);
                        if (current.Count > 1)
                        {
                            rings.Add(current.ToArray());
                            figureOf?.Add(figure);
                        }

                        current.Clear();
                    }

                    if (i == flat._points.Count) break;
                    if ((flat._types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start || figure < 0) figure++;
                    if (current.Count == 0 || current[current.Count - 1] != flat._points[i])
                        current.Add(flat._points[i]);
                }
            }

            return rings;
        }
    }
}
