using DRIT.Drawing.Geometry;
using System;
using System.IO;

namespace DRIT.Drawing.Drawing2D
{
    // -------------------------------------------------------------------------
    // Set operation codes (mirrors CombineMode for internal use)
    // -------------------------------------------------------------------------
    internal enum SetOp : byte
    {
        Union       = 0,
        Intersect   = 1,
        Exclude     = 2,
        Complement  = 3,
        Xor         = 4,
    }

    // -------------------------------------------------------------------------
    // Node type tags used in binary serialization
    // -------------------------------------------------------------------------
    internal enum NodeTag : byte
    {
        Empty     = 0,
        Infinite  = 1,
        Rect      = 2,
        Path      = 3,
        Op        = 4,
    }

    // -------------------------------------------------------------------------
    // Abstract base
    // -------------------------------------------------------------------------
    /// <summary>A region would be built from more nested operations than the library evaluates (the tree is walked by recursion, so a hostile file could exhaust the stack).</summary>
    internal sealed class RegionTooComplexException : InvalidOperationException
    {
        internal RegionTooComplexException() : base("The region is built from too many nested operations.") { }
    }

    internal abstract class RegionNode
    {
        // how deep a tree of operations may be: the walks over it (bounds, pixels, copies) recurse, and a clip that a file builds one record at a time is as deep as it has records
        internal const int MaxDepth = 256;

        internal virtual int Depth => 1;

        internal abstract RectangleF  GetBounds();
        internal abstract RegionNode  DeepClone();
        internal abstract void        Translate(float dx, float dy);
        internal abstract void        ApplyTransform(Matrix matrix);

        // the node that stands for this one after the transform (a rectangle under a rotation is a polygon, so it can be another node)
        internal virtual RegionNode   TransformNode(Matrix matrix) { ApplyTransform(matrix); return this; }
        internal abstract void        WriteTo(BinaryWriter w);

        // The pixel rules of GDI+: a shape covers the pixel (x, y) when the point (x, y), the top left corner of the pixel, is inside the shape, with the
        // vertices of the shape rounded to 1/16 and the spans half open ([left, right), [top, bottom)). For a rectangle that is
        // ceil(round16(left)) <= x < ceil(round16(right)).
        internal abstract bool        CoversPixel(int x, int y);

        // The pixels that can be covered (a conservative box that is exact for rectangles).
        internal abstract PixelBox    PixelBounds();

        // The rounding to 1/16 of the fixed point coordinates of GDI+.
        internal static double Round16(double v) => Math.Round(v * 16.0, MidpointRounding.AwayFromZero) / 16.0;

        // the first whole pixel at or after an edge, kept inside the range of an int
        internal static long CeilPx(double v)
        {
            if (double.IsNaN(v)) return 0;
            double c = Math.Ceiling(v);
            return c > 2000000000.0 ? 2000000000L : c < -2000000000.0 ? -2000000000L : (long)c;
        }
    }

    // A box of whole pixels; Unbounded stands for the infinite region.
    internal readonly struct PixelBox
    {
        internal readonly bool Unbounded;
        internal readonly long X0, Y0, X1, Y1;   // [X0, X1) x [Y0, Y1)

        internal PixelBox(long x0, long y0, long x1, long y1) { Unbounded = false; X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; }
        private PixelBox(bool unbounded) { Unbounded = unbounded; X0 = Y0 = X1 = Y1 = 0; }

        internal static readonly PixelBox Infinite = new PixelBox(true);
        internal static readonly PixelBox None = new PixelBox(false);

        internal bool IsEmpty => !Unbounded && (X1 <= X0 || Y1 <= Y0);
        internal long Width => X1 - X0;
        internal long Height => Y1 - Y0;

        internal static PixelBox Union(PixelBox a, PixelBox b)
        {
            if (a.Unbounded || b.Unbounded) return Infinite;
            if (a.IsEmpty) return b;
            if (b.IsEmpty) return a;
            return new PixelBox(Math.Min(a.X0, b.X0), Math.Min(a.Y0, b.Y0), Math.Max(a.X1, b.X1), Math.Max(a.Y1, b.Y1));
        }

        internal static PixelBox Intersect(PixelBox a, PixelBox b)
        {
            if (a.Unbounded) return b;
            if (b.Unbounded) return a;
            if (a.IsEmpty || b.IsEmpty) return None;
            var r = new PixelBox(Math.Max(a.X0, b.X0), Math.Max(a.Y0, b.Y0), Math.Min(a.X1, b.X1), Math.Min(a.Y1, b.Y1));
            return r.IsEmpty ? None : r;
        }
    }

    // -------------------------------------------------------------------------
    // Empty node – no pixels
    // -------------------------------------------------------------------------
    internal sealed class EmptyRegionNode : RegionNode
    {
        internal static readonly EmptyRegionNode Instance = new EmptyRegionNode();

        internal override RectangleF GetBounds()                      => RectangleF.Empty;
        internal override RegionNode DeepClone()                      => Instance;
        internal override void       Translate(float dx, float dy)    { }
        internal override void       ApplyTransform(Matrix matrix)    { }
        internal override void       WriteTo(BinaryWriter w)          => w.Write((byte)NodeTag.Empty);
        internal override bool       CoversPixel(int x, int y)        => false;
        internal override PixelBox   PixelBounds()                    => PixelBox.None;
    }

    // -------------------------------------------------------------------------
    // Infinite node – all pixels
    // -------------------------------------------------------------------------
    internal sealed class InfiniteRegionNode : RegionNode
    {
        internal static readonly InfiniteRegionNode Instance = new InfiniteRegionNode();

        // GDI+ stores the infinite region as the largest rectangle of its 23 bit fixed point coordinates
        internal static readonly RectangleF InfiniteBounds =
            new RectangleF(-4194304f, -4194304f, 8388608f, 8388608f);

        internal override RectangleF GetBounds()                      => InfiniteBounds;
        internal override RegionNode DeepClone()                      => Instance;
        internal override void       Translate(float dx, float dy)    { }
        internal override void       ApplyTransform(Matrix matrix)    { }
        internal override void       WriteTo(BinaryWriter w)          => w.Write((byte)NodeTag.Infinite);
        internal override bool       CoversPixel(int x, int y)        => true;
        internal override PixelBox   PixelBounds()                    => PixelBox.Infinite;
    }

    // -------------------------------------------------------------------------
    // Rectangle leaf
    // -------------------------------------------------------------------------
    internal sealed class LeafRectNode : RegionNode
    {
        internal RectangleF Rect;

        internal LeafRectNode(RectangleF rect) { Rect = rect; }

        internal override RectangleF GetBounds()
            => Rect;

        internal override RegionNode DeepClone()
            => new LeafRectNode(Rect);

        internal override void Translate(float dx, float dy)
            => Rect = new RectangleF(Rect.X + dx, Rect.Y + dy, Rect.Width, Rect.Height);

        // the whole pixels of the rectangle by the rule of GDI+; false for a rectangle that covers none
        internal bool TryGetPixels(out long x0, out long y0, out long x1, out long y1)
        {
            x0 = y0 = x1 = y1 = 0;
            if (!(Rect.Width > 0f) || !(Rect.Height > 0f)) return false;
            x0 = CeilPx(Round16(Rect.X));
            y0 = CeilPx(Round16(Rect.Y));
            x1 = CeilPx(Round16(Rect.Right));
            y1 = CeilPx(Round16(Rect.Bottom));
            return x1 > x0 && y1 > y0;
        }

        internal override bool CoversPixel(int x, int y)
            => TryGetPixels(out long x0, out long y0, out long x1, out long y1) && x >= x0 && x < x1 && y >= y0 && y < y1;

        internal override PixelBox PixelBounds()
            => TryGetPixels(out long x0, out long y0, out long x1, out long y1) ? new PixelBox(x0, y0, x1, y1) : PixelBox.None;

        // a rectangle stays a rectangle under a transform that keeps its sides axis aligned; otherwise it becomes a polygon
        internal override RegionNode TransformNode(Matrix matrix)
        {
            float[] e = matrix.Elements;
            bool axisAligned = (e[1] == 0f && e[2] == 0f) || (e[0] == 0f && e[3] == 0f);
            if (axisAligned)
            {
                ApplyTransform(matrix);
                return this;
            }

            var pts = new PointF[]
            {
                new PointF(Rect.X, Rect.Y),
                new PointF(Rect.Right, Rect.Y),
                new PointF(Rect.Right, Rect.Bottom),
                new PointF(Rect.X, Rect.Bottom),
            };
            matrix.TransformPoints(pts);
            var path = new GraphicsPath();
            path.AddPolygon(pts);
            return new LeafPathNode(path);
        }

        internal override void ApplyTransform(Matrix matrix)
        {
            // Transform the four corners, then compute the axis-aligned bounding box.
            var pts = new PointF[]
            {
                new PointF(Rect.X, Rect.Y),
                new PointF(Rect.Right, Rect.Y),
                new PointF(Rect.Right, Rect.Bottom),
                new PointF(Rect.X, Rect.Bottom),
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
            Rect = new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }

        internal override void WriteTo(BinaryWriter w)
        {
            w.Write((byte)NodeTag.Rect);
            w.Write(Rect.X);
            w.Write(Rect.Y);
            w.Write(Rect.Width);
            w.Write(Rect.Height);
        }
    }

    // -------------------------------------------------------------------------
    // Path leaf
    // -------------------------------------------------------------------------
    internal sealed class LeafPathNode : RegionNode
    {
        internal GraphicsPath Path;

        internal LeafPathNode(GraphicsPath path) { Path = path; }

        internal override RectangleF GetBounds()
            => Path.GetBounds();

        internal override RegionNode DeepClone()
            => new LeafPathNode(Path.Clone());

        internal override void Translate(float dx, float dy)
        {
            using (var m = new Matrix(1, 0, 0, 1, dx, dy))
                Path.Transform(m);
            _flat = null;
        }

        internal override void ApplyTransform(Matrix matrix)
        {
            Path.Transform(matrix);
            _flat = null;
        }

        // the flattened outline with the vertices at 1/16, as the pixel tests need it
        private double[]? _flat;       // x, y pairs
        private int[]? _starts;        // the index of the first point of every figure, then the point count
        private bool _windingFill;

        private void EnsureFlat()
        {
            if (_flat != null) return;
            using (var f = Path.Clone())
            {
                f.Flatten();
                var pts = f.PathPoints;
                var types = f.PathTypes;
                var xy = new double[pts.Length * 2];
                var starts = new System.Collections.Generic.List<int>();
                for (int i = 0; i < pts.Length; i++)
                {
                    xy[2 * i] = Round16(pts[i].X);
                    xy[2 * i + 1] = Round16(pts[i].Y);
                    if ((types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start) starts.Add(i);
                }
                starts.Add(pts.Length);
                _starts = starts.ToArray();
                _windingFill = f.FillMode == FillMode.Winding;
                _flat = xy;
            }
        }

        internal override bool CoversPixel(int px, int py)
        {
            EnsureFlat();
            var xy = _flat!;
            var starts = _starts!;
            int winding = 0, crossings = 0;
            for (int s = 0; s + 1 < starts.Length; s++)
            {
                int first = starts[s], last = starts[s + 1] - 1;
                if (last <= first) continue;
                for (int i = first; i <= last; i++)
                {
                    int j = i == last ? first : i + 1;
                    double ay = xy[2 * i + 1], by = xy[2 * j + 1];
                    if ((ay <= py) == (by <= py)) continue;
                    double ix = xy[2 * i] + (py - ay) * (xy[2 * j] - xy[2 * i]) / (by - ay);
                    if (ix > px) continue;
                    crossings++;
                    winding += by > ay ? 1 : -1;
                }
            }
            return _windingFill ? winding != 0 : (crossings & 1) != 0;
        }

        internal override PixelBox PixelBounds()
        {
            EnsureFlat();
            var xy = _flat!;
            if (xy.Length < 4) return PixelBox.None;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < xy.Length; i += 2)
            {
                if (xy[i] < minX) minX = xy[i];
                if (xy[i] > maxX) maxX = xy[i];
                if (xy[i + 1] < minY) minY = xy[i + 1];
                if (xy[i + 1] > maxY) maxY = xy[i + 1];
            }
            if (double.IsNaN(minX) || double.IsNaN(minY)) return PixelBox.None;
            var b = new PixelBox(CeilPx(minX), CeilPx(minY), CeilPx(maxX), CeilPx(maxY));
            return b.IsEmpty ? PixelBox.None : b;
        }

        internal override void WriteTo(BinaryWriter w)
        {
            w.Write((byte)NodeTag.Path);
            var pts   = Path.PathPoints;
            var types = Path.PathTypes;
            int n = pts.Length;
            w.Write(n);
            for (int i = 0; i < n; i++) { w.Write(pts[i].X); w.Write(pts[i].Y); }
            for (int i = 0; i < n; i++) w.Write(types[i]);
        }
    }

    // -------------------------------------------------------------------------
    // CSG operation node
    // -------------------------------------------------------------------------
    internal sealed class OpRegionNode : RegionNode
    {
        internal RegionNode Left, Right;
        internal SetOp      Op;
        private readonly int _depth;

        internal OpRegionNode(RegionNode left, RegionNode right, SetOp op)
        {
            _depth = 1 + Math.Max(left.Depth, right.Depth);
            if (_depth > MaxDepth) throw new RegionTooComplexException();
            Left  = left;
            Right = right;
            Op    = op;
        }

        internal override int Depth => _depth;

        internal override RectangleF GetBounds()
        {
            var lb = Left.GetBounds();
            var rb = Right.GetBounds();
            switch (Op)
            {
                case SetOp.Intersect:
                    // Conservative: use intersection of bounds.
                    return RectangleF.Intersect(lb, rb);
                case SetOp.Exclude:
                    return lb;
                case SetOp.Complement:
                    return rb;
                default: // Union, Xor
                    // An empty side adds nothing; uniting its (0,0,0,0) bounds would stretch the result to the origin.
                    if (lb.Width <= 0f || lb.Height <= 0f) return rb;
                    if (rb.Width <= 0f || rb.Height <= 0f) return lb;
                    return RectangleF.Union(lb, rb);
            }
        }

        internal override bool CoversPixel(int x, int y)
        {
            switch (Op)
            {
                case SetOp.Union:       return Left.CoversPixel(x, y) || Right.CoversPixel(x, y);
                case SetOp.Intersect:   return Left.CoversPixel(x, y) && Right.CoversPixel(x, y);
                case SetOp.Exclude:     return Left.CoversPixel(x, y) && !Right.CoversPixel(x, y);
                case SetOp.Complement:  return !Left.CoversPixel(x, y) && Right.CoversPixel(x, y);
                case SetOp.Xor:         return Left.CoversPixel(x, y) ^ Right.CoversPixel(x, y);
                default:                return false;
            }
        }

        internal override PixelBox PixelBounds()
        {
            switch (Op)
            {
                case SetOp.Intersect:  return PixelBox.Intersect(Left.PixelBounds(), Right.PixelBounds());
                case SetOp.Exclude:    return Left.PixelBounds();
                case SetOp.Complement: return Right.PixelBounds();
                default:               return PixelBox.Union(Left.PixelBounds(), Right.PixelBounds());
            }
        }

        internal override RegionNode TransformNode(Matrix matrix)
        {
            Left = Left.TransformNode(matrix);
            Right = Right.TransformNode(matrix);
            return this;
        }

        internal override RegionNode DeepClone()
            => new OpRegionNode(Left.DeepClone(), Right.DeepClone(), Op);

        internal override void Translate(float dx, float dy)
        {
            Left.Translate(dx, dy);
            Right.Translate(dx, dy);
        }

        internal override void ApplyTransform(Matrix matrix)
        {
            Left.ApplyTransform(matrix);
            Right.ApplyTransform(matrix);
        }

        internal override void WriteTo(BinaryWriter w)
        {
            w.Write((byte)NodeTag.Op);
            w.Write((byte)Op);
            Left.WriteTo(w);
            Right.WriteTo(w);
        }
    }

    // -------------------------------------------------------------------------
    // Factory / deserializer
    // -------------------------------------------------------------------------
    internal static class RegionNodeSerializer
    {
        internal static RegionNode Read(BinaryReader r) => Read(r, 0);

        private static RegionNode Read(BinaryReader r, int depth)
        {
            if (depth > RegionNode.MaxDepth) throw new RegionTooComplexException();
            var tag = (NodeTag)r.ReadByte();
            switch (tag)
            {
                case NodeTag.Empty:
                    return EmptyRegionNode.Instance;

                case NodeTag.Infinite:
                    return InfiniteRegionNode.Instance;

                case NodeTag.Rect:
                {
                    float x = r.ReadSingle(), y = r.ReadSingle(),
                          w = r.ReadSingle(), h = r.ReadSingle();
                    return new LeafRectNode(new RectangleF(x, y, w, h));
                }

                case NodeTag.Path:
                {
                    int n = r.ReadInt32();
                    var pts   = new PointF[n];
                    var types = new byte[n];
                    for (int i = 0; i < n; i++)
                    {
                        pts[i] = new PointF(r.ReadSingle(), r.ReadSingle());
                    }
                    for (int i = 0; i < n; i++) types[i] = r.ReadByte();
                    return new LeafPathNode(new GraphicsPath(pts, types));
                }

                case NodeTag.Op:
                {
                    var op    = (SetOp)r.ReadByte();
                    var left  = Read(r, depth + 1);
                    var right = Read(r, depth + 1);
                    return new OpRegionNode(left, right, op);
                }

                default:
                    throw new InvalidOperationException($"Unknown region node tag {tag}.");
            }
        }
    }
}
