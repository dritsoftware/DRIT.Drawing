using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// The pixels of a bitmap that a clipping region lets through, for a region that is not a plain rectangle. A rectangle is handled by the bounds that every
    /// drawing call already receives; a path, a union or an exclusion needs to be decided pixel by pixel, and <see cref="PixelCompositor"/> asks the mask of the
    /// bitmap for every pixel it writes. A pixel is inside when its centre is inside the region (the edge of a clip is not anti-aliased).
    /// </summary>
    internal sealed class ClipMask
    {
        private readonly Rectangle _area;
        private readonly bool[] _inside;

        private ClipMask(Rectangle area, bool[] inside)
        {
            _area = area;
            _inside = inside;
        }

        /// <summary>True when the region is a rectangle (or everything, or nothing): the clip bounds describe it fully and no mask is needed.</summary>
        internal static bool IsPlain(RegionNode node)
        {
            switch (node)
            {
                case LeafRectNode _:
                case InfiniteRegionNode _:
                case EmptyRegionNode _:
                    return true;
                case OpRegionNode op:
                    return op.Op == SetOp.Intersect && IsPlain(op.Left) && IsPlain(op.Right);
                default:
                    return false;
            }
        }

        /// <summary>Builds the mask of <paramref name="root"/> over a bitmap of <paramref name="width"/> by <paramref name="height"/> pixels.</summary>
        internal static ClipMask Build(RegionNode root, int width, int height)
        {
            PixelBox bounds = root.PixelBounds();
            int left = bounds.Unbounded ? 0 : (int)Math.Max(0, Math.Min(width, bounds.X0));
            int top = bounds.Unbounded ? 0 : (int)Math.Max(0, Math.Min(height, bounds.Y0));
            int right = bounds.Unbounded ? width : (int)Math.Max(0, Math.Min(width, bounds.X1));
            int bottom = bounds.Unbounded ? height : (int)Math.Max(0, Math.Min(height, bounds.Y1));
            if (right <= left || bottom <= top)
                return new ClipMask(Rectangle.Empty, Array.Empty<bool>());

            var area = new Rectangle(left, top, right - left, bottom - top);
            return new ClipMask(area, Evaluate(root, area));
        }

        /// <summary>True when the pixel (<paramref name="x"/>, <paramref name="y"/>) is inside the region.</summary>
        internal bool Contains(int x, int y)
        {
            int dx = x - _area.X;
            int dy = y - _area.Y;
            if ((uint)dx >= (uint)_area.Width || (uint)dy >= (uint)_area.Height)
                return false;

            return _inside[dy * _area.Width + dx];
        }

        private static bool[] Evaluate(RegionNode node, Rectangle area)
        {
            var result = new bool[area.Width * area.Height];
            switch (node)
            {
                case EmptyRegionNode _:
                    break;

                case InfiniteRegionNode _:
                    for (int i = 0; i < result.Length; i++)
                        result[i] = true;
                    break;

                case LeafRectNode rect:
                    FillRect(result, area, rect.Rect);
                    break;

                case LeafPathNode leaf:
                    FillPath(result, area, leaf.Path);
                    break;

                case OpRegionNode op:
                {
                    bool[] l = Evaluate(op.Left, area);
                    bool[] r = Evaluate(op.Right, area);
                    for (int i = 0; i < result.Length; i++)
                    {
                        switch (op.Op)
                        {
                            case SetOp.Union: result[i] = l[i] | r[i]; break;
                            case SetOp.Intersect: result[i] = l[i] & r[i]; break;
                            case SetOp.Exclude: result[i] = l[i] & !r[i]; break;
                            case SetOp.Complement: result[i] = !l[i] & r[i]; break;
                            case SetOp.Xor: result[i] = l[i] ^ r[i]; break;
                        }
                    }

                    break;
                }
            }

            return result;
        }

        // the pixels of the rectangle by the rule of GDI+ (the edges rounded to 1/16, a pixel is in when its top left corner is in)
        private static void FillRect(bool[] inside, Rectangle area, RectangleF rect)
        {
            var pixels = new LeafRectNode(rect).PixelBounds();
            if (pixels.IsEmpty) return;
            int x0 = Clamp((int)Math.Max(int.MinValue, pixels.X0), area.Left, area.Right);
            int x1 = Clamp((int)Math.Min(int.MaxValue, pixels.X1), area.Left, area.Right);
            int y0 = Clamp((int)Math.Max(int.MinValue, pixels.Y0), area.Top, area.Bottom);
            int y1 = Clamp((int)Math.Min(int.MaxValue, pixels.Y1), area.Top, area.Bottom);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    inside[(y - area.Y) * area.Width + (x - area.X)] = true;
        }

        // the path is scan-converted without anti-aliasing into a scratch bitmap of the area, which is much cheaper than testing every pixel against the path
        private static void FillPath(bool[] inside, Rectangle area, GraphicsPath path)
        {
            if (path.PointCount == 0)
                return;

            using (var scratch = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb))
            using (var shift = new Matrix(1f, 0f, 0f, 1f, -area.X, -area.Y))
            using (var brush = new SolidBrush(Color.FromArgb(255, 0, 0, 0)))
            {
                Rasterizer.FillPath(scratch, path, brush, shift, path.FillMode, null, SmoothingMode.None, CompositingMode.SourceOver, InterpolationMode.NearestNeighbor);
                for (int y = 0; y < area.Height; y++)
                    for (int x = 0; x < area.Width; x++)
                        if (scratch.GetPixel(x, y).A != 0)
                            inside[y * area.Width + x] = true;
            }
        }

        private static int Clamp(int value, int minimum, int maximum) => value < minimum ? minimum : value > maximum ? maximum : value;
    }

    /// <summary>The mask of one clip (shared by the states that were saved with that clip), and the device matrix it was built for.</summary>
    internal sealed class ClipMaskCache
    {
        internal bool Built;
        internal ClipMask? Mask;
        internal object? Device;
    }
}
