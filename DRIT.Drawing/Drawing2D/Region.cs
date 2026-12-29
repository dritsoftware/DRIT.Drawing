using DRIT.Drawing.Geometry;
using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Describes the interior of a graphics shape composed of rectangles, paths,
    /// and set operations (union, intersection, exclusion, complement, xor).
    /// </summary>
    /// <remarks>
    /// A <see cref="Region"/> can be used to clip drawing operations to a specific area.
    /// Regions support boolean operations like Union, Intersect, Exclude, Complement, and Xor.
    /// </remarks>
    public sealed class Region : IDisposable
    {
        // The root node of the CSG tree.
        private RegionNode _root;

        internal RegionNode Root => _root;

        // -----------------------------------------------------------------------
        // Constructors
        // -----------------------------------------------------------------------

        /// <summary>Creates an infinite region.</summary>
        public Region() { _root = InfiniteRegionNode.Instance; }

        /// <summary>Creates a region from a rectangle.</summary>
        public Region(RectangleF rect) { _root = new LeafRectNode(rect); }

        // a region over a tree that is not shared with any other region
        internal Region(RegionNode root) { _root = root; }

        /// <summary>Creates a region from a rectangle.</summary>
        public Region(Rectangle rect)
            : this(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height)) { }

        /// <summary>Creates a region that has the same interior as a path.</summary>
        public Region(GraphicsPath path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            _root = new LeafPathNode(path.Clone());
        }

        /// <summary>Initialises a Region from serialized data.</summary>
        public Region(RegionData rgnData)
        {
            if (rgnData == null) throw new ArgumentNullException(nameof(rgnData));
            using (var ms = new MemoryStream(rgnData.Data))
            using (var br = new BinaryReader(ms))
                _root = RegionNodeSerializer.Read(br);
        }

        // -----------------------------------------------------------------------
        // Set operations
        // -----------------------------------------------------------------------

        /// <summary>
        /// Updates this region to the union of itself and the specified region.
        /// </summary>
        /// <param name="region">The region to union with.</param>
        public void Union(Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            _root = new OpRegionNode(_root, region._root.DeepClone(), SetOp.Union);
            Changed();
        }

        /// <summary>
        /// Updates this region to the union of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to union with.</param>
        public void Union(RectangleF rect) => Union(new Region(Normalize(rect)));

        /// <summary>
        /// Updates this region to the union of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to union with.</param>
        public void Union(Rectangle  rect) => Union(new Region(Normalize(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))));

        /// <summary>
        /// Updates this region to the union of itself and the specified path.
        /// </summary>
        /// <param name="path">The path to union with.</param>
        public void Union(GraphicsPath path) => Union(new Region(path));

        /// <summary>
        /// Updates this region to the intersection of itself and the specified region.
        /// </summary>
        /// <param name="region">The region to intersect with.</param>
        public void Intersect(Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            // GDI+ keeps a region that is combined with the infinite region as it is: the other operand stays exact (its bounds are not measured in pixels)
            if (region._root is InfiniteRegionNode) return;
            // the infinite region cut with a rectangle that has no area is the empty region (bounds 0, 0, 0, 0), not a rectangle at its position
            if (_root is InfiniteRegionNode && region._root is LeafRectNode flat && (flat.Rect.Width <= 0 || flat.Rect.Height <= 0)) { _root = EmptyRegionNode.Instance; Changed(); return; }
            // a clip that a file narrows with one rectangle after the other stays one rectangle (and not a tree as deep as the file is long)
            if (region._root is LeafRectNode narrower)
            {
                if (_root is LeafRectNode current)
                {
                    _root = IntersectRects(current.Rect, narrower.Rect);
                    Changed();
                    return;
                }

                if (_root is OpRegionNode op && op.Op == SetOp.Intersect && op.Right is LeafRectNode rightRect)
                {
                    _root = new OpRegionNode(op.Left, IntersectRects(rightRect.Rect, narrower.Rect), SetOp.Intersect);
                    Changed();
                    return;
                }
            }

            _root = _root is InfiniteRegionNode ? region._root.DeepClone() : new OpRegionNode(_root, region._root.DeepClone(), SetOp.Intersect);
            Changed();
        }

        // the pixels of two rectangles that both have to cover them are those of the rectangle of the overlap (the rule of the pixels is monotonic in the edges)
        private static RegionNode IntersectRects(RectangleF a, RectangleF b)
        {
            float x0 = Math.Max(a.X, b.X), y0 = Math.Max(a.Y, b.Y), x1 = Math.Min(a.Right, b.Right), y1 = Math.Min(a.Bottom, b.Bottom);
            return x1 > x0 && y1 > y0 ? new LeafRectNode(new RectangleF(x0, y0, x1 - x0, y1 - y0)) : EmptyRegionNode.Instance;
        }

        /// <summary>
        /// Updates this region to the intersection of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to intersect with.</param>
        public void Intersect(RectangleF rect) => Intersect(new Region(Normalize(rect)));

        /// <summary>
        /// Updates this region to the intersection of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to intersect with.</param>
        public void Intersect(Rectangle  rect) => Intersect(new Region(Normalize(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))));

        /// <summary>
        /// Updates this region to the intersection of itself and the specified path.
        /// </summary>
        /// <param name="path">The path to intersect with.</param>
        public void Intersect(GraphicsPath path) => Intersect(new Region(path));

        /// <summary>
        /// Updates this region to the exclusion of the specified region.
        /// </summary>
        /// <param name="region">The region to exclude.</param>
        public void Exclude(Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            _root = region._root is InfiniteRegionNode ? new EmptyRegionNode() : new OpRegionNode(_root, region._root.DeepClone(), SetOp.Exclude);
            Changed();
        }

        /// <summary>
        /// Updates this region to the exclusion of the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to exclude.</param>
        public void Exclude(RectangleF rect) => Exclude(new Region(Normalize(rect)));

        /// <summary>
        /// Updates this region to the exclusion of the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to exclude.</param>
        public void Exclude(Rectangle  rect) => Exclude(new Region(Normalize(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))));

        /// <summary>
        /// Updates this region to the exclusion of the specified path.
        /// </summary>
        /// <param name="path">The path to exclude.</param>
        public void Exclude(GraphicsPath path) => Exclude(new Region(path));

        /// <summary>
        /// Updates this region to the complement of itself relative to the specified region.
        /// </summary>
        /// <param name="region">The region to use for the complement operation.</param>
        public void Complement(Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            _root = _root is InfiniteRegionNode ? new EmptyRegionNode() : new OpRegionNode(_root, region._root.DeepClone(), SetOp.Complement);
            Changed();
        }

        /// <summary>
        /// Updates this region to the complement of itself relative to the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to use for the complement operation.</param>
        public void Complement(RectangleF rect) => Complement(new Region(Normalize(rect)));

        /// <summary>
        /// Updates this region to the complement of itself relative to the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to use for the complement operation.</param>
        public void Complement(Rectangle  rect) => Complement(new Region(Normalize(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))));

        /// <summary>
        /// Updates this region to the complement of itself relative to the specified path.
        /// </summary>
        /// <param name="path">The path to use for the complement operation.</param>
        public void Complement(GraphicsPath path) => Complement(new Region(path));

        /// <summary>
        /// Updates this region to the exclusive OR of itself and the specified region.
        /// </summary>
        /// <param name="region">The region to XOR with.</param>
        public void Xor(Region region)
        {
            if (region == null) throw new ArgumentNullException(nameof(region));
            _root = _root is InfiniteRegionNode && region._root is InfiniteRegionNode ? new EmptyRegionNode() : new OpRegionNode(_root, region._root.DeepClone(), SetOp.Xor);
            Changed();
        }

        /// <summary>
        /// Updates this region to the exclusive OR of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to XOR with.</param>
        public void Xor(RectangleF rect) => Xor(new Region(Normalize(rect)));

        /// <summary>
        /// Updates this region to the exclusive OR of itself and the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to XOR with.</param>
        public void Xor(Rectangle  rect) => Xor(new Region(Normalize(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height))));

        /// <summary>
        /// Updates this region to the exclusive OR of itself and the specified path.
        /// </summary>
        /// <param name="path">The path to XOR with.</param>
        public void Xor(GraphicsPath path) => Xor(new Region(path));

        // -----------------------------------------------------------------------
        // State mutators
        // -----------------------------------------------------------------------

        /// <summary>Makes this region empty (contains no points).</summary>
        public void MakeEmpty() { _root = EmptyRegionNode.Instance; Changed(); }

        /// <summary>Makes this region infinite (contains all points).</summary>
        public void MakeInfinite() { _root = InfiniteRegionNode.Instance; Changed(); }

        // -----------------------------------------------------------------------
        // Transformation
        // -----------------------------------------------------------------------

        /// <summary>
        /// Translates this region by the specified offsets.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        public void Translate(float dx, float dy) { _root.Translate(dx, dy); Changed(); }

        /// <summary>
        /// Translates this region by the specified offsets.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        public void Translate(int   dx, int   dy) => Translate((float)dx, (float)dy);

        /// <summary>
        /// Transforms this region by the specified matrix.
        /// </summary>
        /// <param name="matrix">The transformation matrix.</param>
        public void Transform(Matrix matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            _root = _root.TransformNode(matrix);
            Changed();
        }

        // -----------------------------------------------------------------------
        // Visibility tests (the pixel rules of GDI+: see RegionNode.CoversPixel)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets a value indicating whether this region is empty: no pixel is inside it.
        /// </summary>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if the region is empty; otherwise, <c>false</c>.</returns>
        public bool IsEmpty(Graphics? g = null)  => Tight().IsEmpty;

        /// <summary>
        /// Gets a value indicating whether this region is infinite.
        /// </summary>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if the region is infinite; otherwise, <c>false</c>.</returns>
        public bool IsInfinite(Graphics? g = null) => CoversEverything(_root);

        /// <summary>
        /// Determines whether the specified point is visible within this region: the pixel that contains the point (the point is rounded to the nearest pixel)
        /// is inside the region.
        /// </summary>
        /// <param name="x">The X coordinate of the point.</param>
        /// <param name="y">The Y coordinate of the point.</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y) => PixelVisible(x, y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the point.</param>
        /// <param name="y">The Y coordinate of the point.</param>
        /// <param name="g">The graphics context (optional; the region is in its own coordinates).</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y, Graphics? g) => PixelVisible(x, y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(PointF pt) => PixelVisible(pt.X, pt.Y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(PointF pt, Graphics? g) => PixelVisible(pt.X, pt.Y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(Point  pt) => _root.CoversPixel(pt.X, pt.Y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(Point  pt, Graphics? g) => _root.CoversPixel(pt.X, pt.Y);

        /// <summary>
        /// Determines whether the specified point is visible within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the point.</param>
        /// <param name="y">The Y coordinate of the point.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(int x, int y, Graphics? g) => _root.CoversPixel(x, y);

        /// <summary>
        /// Returns true if any pixel of <paramref name="rect"/> lies within this region. A rectangle without area (zero or negative size) is never visible.
        /// </summary>
        public bool IsVisible(RectangleF rect, Graphics? g = null)
        {
            // GDI+ tests a rectangle with a negative size as the rectangle with its corner at the other end, but only when the graphics has a transform
            // (the transform itself is not applied); without one, and without a graphics, the rectangle has no area
            if ((rect.Width < 0f || rect.Height < 0f) && g != null && !g.HasNoWorldTransform)
                rect = Normalize(rect);
            var box = new LeafRectNode(rect).PixelBounds();
            return box.IsEmpty ? false : AnyPixelCovered(_root, box);
        }

        /// <summary>
        /// Returns true if any pixel of the rectangle lies within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <returns><c>true</c> if any part of the rectangle is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y, float width, float height) => IsVisible(new RectangleF(x, y, width, height));

        /// <summary>
        /// Returns true if any pixel of the rectangle lies within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if any part of the rectangle is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y, float width, float height, Graphics? g) => IsVisible(new RectangleF(x, y, width, height), g);

        /// <summary>
        /// Returns true if any pixel of the rectangle lies within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <returns><c>true</c> if any part of the rectangle is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(int x, int y, int width, int height) => IsVisible(new RectangleF(x, y, width, height));

        /// <summary>
        /// Returns true if any pixel of the rectangle lies within this region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if any part of the rectangle is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(int x, int y, int width, int height, Graphics? g) => IsVisible(new RectangleF(x, y, width, height), g);

        /// <summary>
        /// Returns true if any pixel of <paramref name="rect"/> lies within this region.
        /// </summary>
        /// <param name="rect">The rectangle to test.</param>
        /// <param name="g">The graphics context (optional).</param>
        /// <returns><c>true</c> if any part of the rectangle is visible; otherwise, <c>false</c>.</returns>
        public bool IsVisible(Rectangle rect, Graphics? g = null)
            => IsVisible(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), g);

        // -----------------------------------------------------------------------
        // Geometry
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets the bounding rectangle of this region. A rectangle or a path that has not been combined keeps its exact bounds; a combination is measured in
        /// whole pixels, as the rectangle that holds every pixel inside it (an empty region has the bounds (0, 0, 0, 0)).
        /// </summary>
        public RectangleF GetBounds(Graphics? g = null)
        {
            switch (_root)
            {
                case InfiniteRegionNode _: return InfiniteRegionNode.InfiniteBounds;
                case EmptyRegionNode _: return RectangleF.Empty;
                case LeafRectNode rect: return rect.Rect;
                case LeafPathNode path: return path.Path.GetBounds();
            }

            var t = Tight();
            if (t.Unbounded) return InfiniteRegionNode.InfiniteBounds;
            if (t.IsEmpty) return RectangleF.Empty;
            return new RectangleF(t.X0, t.Y0, t.Width, t.Height);
        }

        // the pixels the region covers, as a box (empty or unbounded for those regions); the box of a region that is too large to scan is conservative
        internal PixelBox GetPixelBox() => Tight();

        /// <summary>The bounds in whole pixels of the region (what a drawing call is limited to); the infinite region gives an unbounded box.</summary>
        internal Rectangle PixelRectangle(Rectangle limit)
        {
            var t = Tight();
            long x0 = t.Unbounded ? limit.Left : Math.Max(t.X0, limit.Left);
            long y0 = t.Unbounded ? limit.Top : Math.Max(t.Y0, limit.Top);
            long x1 = t.Unbounded ? limit.Right : Math.Min(t.X1, limit.Right);
            long y1 = t.Unbounded ? limit.Bottom : Math.Min(t.Y1, limit.Bottom);
            if (t.IsEmpty || x1 <= x0 || y1 <= y0) return Rectangle.Empty;
            return new Rectangle((int)x0, (int)y0, (int)(x1 - x0), (int)(y1 - y0));
        }

            internal GraphicsPath? GetSinglePath()
                => _root is LeafPathNode path ? path.Path.Clone() : null;

        // -----------------------------------------------------------------------
        // Clip steps
        // -----------------------------------------------------------------------

        /// <summary>
        /// Describes the region as shapes that are intersected with the plane or cut out of it, one after the other, so that a writer of vector formats can express a clip exactly
        /// (as nested clips) instead of by pixel scans. An infinite region has no steps. The steps commute: their order does not matter.
        /// </summary>
        /// <param name="steps">The steps, in the coordinates of the region. Each step has its own copy of the shape.</param>
        /// <returns>
        /// True when the region is built from rectangles and paths by intersection and exclusion only (the clips that metafiles make);
        /// false when a union, exclusive or, or complement of shapes is needed, and then <paramref name="steps"/> is empty (use <see cref="GetRegionScans"/>).
        /// </returns>
        /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
        public bool TryGetClipSteps(out IReadOnlyList<RegionClipStep> steps)
        {
            var list = new List<RegionClipStep>();
            if (CollectClipSteps(_root, list))
            {
                steps = list;
                return true;
            }

            foreach (var step in list) step.Shape.Dispose();
            steps = Array.Empty<RegionClipStep>();
            return false;
        }

        private static bool CollectClipSteps(RegionNode node, List<RegionClipStep> list)
        {
            switch (node)
            {
                case InfiniteRegionNode _:
                    return true;
                case EmptyRegionNode _:
                    list.Add(new RegionClipStep(RegionClipOperation.Intersect, new GraphicsPath()));
                    return true;
                case LeafRectNode rect:
                    // a rectangle without area covers nothing
                    list.Add(new RegionClipStep(RegionClipOperation.Intersect, HasArea(rect.Rect) ? RectanglePath(rect.Rect) : new GraphicsPath()));
                    return true;
                case LeafPathNode path:
                    list.Add(new RegionClipStep(RegionClipOperation.Intersect, path.Path.Clone()));
                    return true;
                case OpRegionNode op:
                    switch (op.Op)
                    {
                        case SetOp.Intersect:
                            return CollectClipSteps(op.Left, list) && CollectClipSteps(op.Right, list);
                        case SetOp.Exclude:
                            return CollectClipSteps(op.Left, list) && CollectExcluded(op.Right, list);
                        case SetOp.Complement:
                            return CollectClipSteps(op.Right, list) && CollectExcluded(op.Left, list);
                        default:
                            return false;
                    }
                default:
                    return false;
            }
        }

        // what is cut out has to be one shape (cutting out an intersection of shapes is not a sequence of steps)
        private static bool CollectExcluded(RegionNode node, List<RegionClipStep> list)
        {
            switch (node)
            {
                case EmptyRegionNode _:
                    return true;
                case InfiniteRegionNode _:
                    list.Add(new RegionClipStep(RegionClipOperation.Intersect, new GraphicsPath()));
                    return true;
                case LeafRectNode rect:
                    if (HasArea(rect.Rect)) list.Add(new RegionClipStep(RegionClipOperation.Exclude, RectanglePath(rect.Rect)));
                    return true;
                case LeafPathNode path:
                    list.Add(new RegionClipStep(RegionClipOperation.Exclude, path.Path.Clone()));
                    return true;
                default:
                    return false;
            }
        }

        private static bool HasArea(RectangleF rect) => rect.Width > 0f && rect.Height > 0f;

        private static GraphicsPath RectanglePath(RectangleF rect)
        {
            var path = new GraphicsPath();
            path.AddRectangle(rect);
            return path;
        }

        // -----------------------------------------------------------------------
        // Serialization
        // -----------------------------------------------------------------------

        /// <summary>
        /// Returns a <see cref="RegionData"/> object that represents the information
        /// stored in this <see cref="Region"/>.
        /// </summary>
        public RegionData GetRegionData()
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                _root.WriteTo(bw);
                bw.Flush();
                return new RegionData(ms.ToArray());
            }
        }

        // -----------------------------------------------------------------------
        // GetRegionScans
        // -----------------------------------------------------------------------

        /// <summary>
        /// Returns an array of RectangleF that approximate the region as a set of
        /// horizontal scan bands. The returned rectangles are transformed by
        /// <paramref name="matrix"/> (pass <c>new Matrix()</c> for identity).
        /// </summary>
        public RectangleF[] GetRegionScans(Matrix matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));

            // the infinite region is its own bounds, whatever the matrix
            if (_root is InfiniteRegionNode)
                return new[] { InfiniteRegionNode.InfiniteBounds };

            if (_root is EmptyRegionNode)
                return Array.Empty<RectangleF>();

            // the scans of the region after the transform
            RegionNode node = _root;
            if (!matrix.IsIdentity)
            {
                node = _root.DeepClone().TransformNode(matrix);
            }

            var box = TightOf(node);
            if (box.Unbounded) return new[] { InfiniteRegionNode.InfiniteBounds };
            if (box.IsEmpty) return Array.Empty<RectangleF>();
            if (box.Width * box.Height > MaxScanPixels) return ScanBoundsOnly(box);

            // The region is cut into bands of rows that have the same spans, as GDI+ does; every band gives its spans from left to right.
            var scans = new List<RectangleF>();
            List<long>? bandSpans = null;
            long bandTop = 0;
            for (long y = box.Y0; y <= box.Y1; y++)
            {
                List<long>? spans = y < box.Y1 ? RowSpans(node, box, y) : null;
                if (bandSpans != null && spans != null && SameSpans(bandSpans, spans))
                    continue;

                if (bandSpans != null)
                {
                    for (int i = 0; i < bandSpans.Count; i += 2)
                        scans.Add(new RectangleF(bandSpans[i], bandTop, bandSpans[i + 1] - bandSpans[i], y - bandTop));
                }

                bandSpans = spans != null && spans.Count > 0 ? spans : null;
                bandTop = y;
            }

            return scans.ToArray();
        }

        private const long MaxScanPixels = 16L * 1024 * 1024;

        private static RectangleF[] ScanBoundsOnly(PixelBox box)
            => new[] { new RectangleF(box.X0, box.Y0, box.Width, box.Height) };

        private static bool SameSpans(List<long> a, List<long> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        // the covered runs of a row as [start, end) pairs
        private static List<long> RowSpans(RegionNode node, PixelBox box, long y)
        {
            var spans = new List<long>();
            long start = long.MinValue;
            for (long x = box.X0; x < box.X1; x++)
            {
                bool inside = node.CoversPixel((int)x, (int)y);
                if (inside && start == long.MinValue) start = x;
                else if (!inside && start != long.MinValue) { spans.Add(start); spans.Add(x); start = long.MinValue; }
            }

            if (start != long.MinValue) { spans.Add(start); spans.Add(box.X1); }
            return spans;
        }


        // -----------------------------------------------------------------------
        // Clone / Equals
        // -----------------------------------------------------------------------

        /// <summary>
        /// Creates an exact copy of this <see cref="Region"/>.
        /// </summary>
        /// <returns>A new <see cref="Region"/> that is a copy of this instance.</returns>
        public Region Clone()
        {
            var c = new Region();
            c._root = _root.DeepClone();
            c._tightBox = _tightBox; // the same tree, so the same box of pixels, worked out once for the region and every clone of it (a graphics state restored thousands of times)
            return c;
        }

        /// <summary>
        /// Tests whether this region has the same interior as <paramref name="region"/>.
        /// Uses point-sampling since full rasterization requires Graphics (Batch 7).
        /// </summary>
        public bool Equals(Region region, Graphics? g = null)
        {
            if (region == null) return false;
            if (ReferenceEquals(this, region)) return true;

            // Fast structural shortcut for trivial nodes
            if (_root is EmptyRegionNode   && region._root is EmptyRegionNode)   return true;
            if (_root is InfiniteRegionNode && region._root is InfiniteRegionNode) return true;

            var a = Tight();
            var b = region.Tight();
            if (a.IsEmpty && b.IsEmpty) return true;
            if (a.Unbounded != b.Unbounded) return false;
            if (a.Unbounded) return SamePixels(_root, region._root, new PixelBox(-4096, -4096, 4096, 4096));
            if (a.IsEmpty != b.IsEmpty) return false;
            if (a.X0 != b.X0 || a.Y0 != b.Y0 || a.X1 != b.X1 || a.Y1 != b.Y1) return false;
            return SamePixels(_root, region._root, a);
        }

        private static bool SamePixels(RegionNode a, RegionNode b, PixelBox box)
        {
            long step = 1;
            if (box.Width * box.Height > MaxScanPixels)
                step = (long)Math.Ceiling(Math.Sqrt((double)(box.Width * box.Height) / MaxScanPixels));
            for (long y = box.Y0; y < box.Y1; y += step)
                for (long x = box.X0; x < box.X1; x += step)
                    if (a.CoversPixel((int)x, (int)y) != b.CoversPixel((int)x, (int)y))
                        return false;
            return true;
        }

        // -----------------------------------------------------------------------
        // IDisposable
        // -----------------------------------------------------------------------

        private bool _disposed;

        /// <summary>
        /// Releases all resources used by this <see cref="Region"/>.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // Walk the tree and dispose any path leaves
            DisposeNode(_root);
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        // some pixel is inside both regions
        internal bool Overlaps(Region other)
        {
            var reach = PixelBox.Intersect(Tight(), other.Tight());
            if (reach.IsEmpty) return false;
            if (reach.Unbounded) return true;

            long step = 1;
            if (reach.Width * reach.Height > MaxScanPixels)
                step = (long)Math.Ceiling(Math.Sqrt((double)(reach.Width * reach.Height) / MaxScanPixels));
            for (long y = reach.Y0; y < reach.Y1; y += step)
                for (long x = reach.X0; x < reach.X1; x += step)
                    if (_root.CoversPixel((int)x, (int)y) && other._root.CoversPixel((int)x, (int)y)) return true;
            return false;
        }

        // a rectangle with a negative size is the same rectangle with the corner at the other end (GDI+ does this in every combination)
        private static RectangleF Normalize(RectangleF r)
        {
            float x = r.Width < 0f ? r.X + r.Width : r.X;
            float y = r.Height < 0f ? r.Y + r.Height : r.Y;
            return new RectangleF(x, y, Math.Abs(r.Width), Math.Abs(r.Height));
        }

        // the cached pixel bounds are out of date
        private void Changed() { _tightBox = new TightBox(); }

        private sealed class TightBox
        {
            internal bool Valid;
            internal PixelBox Box;
        }

        private TightBox _tightBox = new TightBox();

        private PixelBox Tight()
        {
            var cache = _tightBox;
            if (!cache.Valid)
            {
                cache.Box = TightOf(_root);
                cache.Valid = true;
            }

            return cache.Box;
        }

        // the box of the pixels a tree covers: exact (a scan of the area the tree can reach) unless the area is too large
        private static PixelBox TightOf(RegionNode node)
        {
            var box = node.PixelBounds();
            if (box.Unbounded || box.IsEmpty || IsExact(node)) return box;
            if (box.Width * box.Height > MaxScanPixels) return box;

            long top = long.MinValue;
            for (long y = box.Y0; y < box.Y1 && top == long.MinValue; y++)
                for (long x = box.X0; x < box.X1; x++)
                    if (node.CoversPixel((int)x, (int)y)) { top = y; break; }
            if (top == long.MinValue) return PixelBox.None;

            long bottom = top;
            for (long y = box.Y1 - 1; y > top; y--)
            {
                bool any = false;
                for (long x = box.X0; x < box.X1 && !any; x++)
                    any = node.CoversPixel((int)x, (int)y);
                if (any) { bottom = y; break; }
            }

            long left = box.X1, right = box.X0 - 1;
            for (long y = top; y <= bottom; y++)
            {
                for (long x = box.X0; x < left; x++)
                    if (node.CoversPixel((int)x, (int)y)) { left = x; break; }
                for (long x = box.X1 - 1; x > right; x--)
                    if (node.CoversPixel((int)x, (int)y)) { right = x; break; }
            }

            return new PixelBox(left, top, right + 1, bottom + 1);
        }

        // true when the analytic pixel box of the node is also the box of the pixels it covers
        private static bool IsExact(RegionNode node)
        {
            switch (node)
            {
                case LeafRectNode _:
                case EmptyRegionNode _:
                case InfiniteRegionNode _:
                    return true;
                case OpRegionNode op:
                    return (op.Op == SetOp.Union || op.Op == SetOp.Intersect) && IsExact(op.Left) && IsExact(op.Right);
                default:
                    return false;
            }
        }

        private bool PixelVisible(float x, float y)
        {
            double px = Math.Floor((double)x + 0.5);
            double py = Math.Floor((double)y + 0.5);
            if (!(px >= int.MinValue && px <= int.MaxValue && py >= int.MinValue && py <= int.MaxValue)) return false;
            return _root.CoversPixel((int)px, (int)py);
        }

        // some pixel of the box is covered (the pixels of a very large box are sampled)
        private static bool AnyPixelCovered(RegionNode node, PixelBox query)
        {
            var reach = PixelBox.Intersect(query, node.PixelBounds());
            if (reach.IsEmpty) return false;
            if (node is InfiniteRegionNode) return true;

            long step = 1;
            if (reach.Width * reach.Height > MaxScanPixels)
                step = (long)Math.Ceiling(Math.Sqrt((double)(reach.Width * reach.Height) / MaxScanPixels));
            if (node is LeafRectNode) return true; // the reach of a rectangle is the rectangle

            for (long y = reach.Y0; y < reach.Y1; y += step)
                for (long x = reach.X0; x < reach.X1; x += step)
                    if (node.CoversPixel((int)x, (int)y)) return true;
            return false;
        }

        // the node covers every pixel (structural: the infinite region, or a combination that is bound to be it)
        private static bool CoversEverything(RegionNode node)
        {
            switch (node)
            {
                case InfiniteRegionNode _: return true;
                case OpRegionNode op:
                    switch (op.Op)
                    {
                        case SetOp.Union: return CoversEverything(op.Left) || CoversEverything(op.Right);
                        case SetOp.Intersect: return CoversEverything(op.Left) && CoversEverything(op.Right);
                        case SetOp.Exclude: return CoversEverything(op.Left) && CoversNothing(op.Right);
                        case SetOp.Complement: return CoversNothing(op.Left) && CoversEverything(op.Right);
                        case SetOp.Xor: return (CoversEverything(op.Left) && CoversNothing(op.Right)) || (CoversNothing(op.Left) && CoversEverything(op.Right));
                    }
                    return false;
                default: return false;
            }
        }

        private static bool CoversNothing(RegionNode node)
        {
            switch (node)
            {
                case EmptyRegionNode _: return true;
                case LeafRectNode _:
                case LeafPathNode _: return node.PixelBounds().IsEmpty;
                case OpRegionNode op:
                    switch (op.Op)
                    {
                        case SetOp.Union:
                        case SetOp.Xor: return CoversNothing(op.Left) && CoversNothing(op.Right);
                        case SetOp.Intersect: return CoversNothing(op.Left) || CoversNothing(op.Right);
                        case SetOp.Exclude: return CoversNothing(op.Left);
                        case SetOp.Complement: return CoversNothing(op.Right);
                    }
                    return false;
                default: return false;
            }
        }

        private static RectangleF ApplyMatrix(Matrix matrix, RectangleF r)
        {
            if (matrix.IsIdentity) return r;
            var pts = new PointF[]
            {
                new PointF(r.X, r.Y),
                new PointF(r.Right, r.Y),
                new PointF(r.Right, r.Bottom),
                new PointF(r.X, r.Bottom),
            };
            matrix.TransformPoints(pts);
            float minX = pts[0].X, maxX = pts[0].X;
            float minY = pts[0].Y, maxY = pts[0].Y;
            for (int i = 1; i < pts.Length; i++)
            {
                if (pts[i].X < minX) minX = pts[i].X;
                if (pts[i].X > maxX) maxX = pts[i].X;
                if (pts[i].Y < minY) minY = pts[i].Y;
                if (pts[i].Y > maxY) maxY = pts[i].Y;
            }
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        private static void DisposeNode(RegionNode node)
        {
            if (node is LeafPathNode p) { p.Path.Dispose(); return; }
            if (node is OpRegionNode op)
            {
                DisposeNode(op.Left);
                DisposeNode(op.Right);
            }
        }
    }
}
