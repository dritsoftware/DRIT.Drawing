using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Renders a source rectangle into a destination parallelogram defined by 3 corner
    /// points (top-left, top-right, bottom-left) using an inverse-affine per-pixel scan.
    /// </summary>
    internal static class ImageTransformer
    {
        /// <param name="dst">The destination bitmap.</param>
        /// <param name="src">The source bitmap.</param>
        /// <param name="destPoints">
        /// Three points that define the parallelogram:
        ///   [0] = top-left, [1] = top-right, [2] = bottom-left.
        /// </param>
        /// <param name="srcRect">The source rectangle to render.</param>
        /// <param name="clip">The clipping rectangle, or null for no clipping.</param>
        /// <param name="mode">The interpolation mode.</param>
        /// <param name="compositingMode">The compositing mode.</param>
        /// <param name="attrs">The image attributes, or null for default.</param>
        public static void RenderAffine(
            Bitmap dst, Bitmap src,
            PointF[] destPoints, RectangleF srcRect,
            Rectangle? clip, InterpolationMode mode, CompositingMode compositingMode,
            Drawing2D.ImageAttributes? attrs, bool pixelCentres = false)
        {
            if (destPoints == null || destPoints.Length < 3) return;
            if (srcRect.Width <= 0f || srcRect.Height <= 0f) return;

            // in the high-quality modes a picture that is turned and drawn at another size is first scaled to the size it has on the
            // device (averaged down or filtered up, see ImageReducer), then turned: reading a few points of a full-size picture shows noise
            Bitmap? reduced = ImageReducer.TryReduceForTransform(src, destPoints, ref srcRect, ref mode, attrs, pixelCentres);
            if (reduced != null)
            {
                try { RenderAffine(dst, reduced, destPoints, srcRect, clip, mode, compositingMode, attrs, pixelCentres); }
                finally { reduced.Dispose(); }
                return;
            }

            // Forward map: dest = p0 + u*(p1-p0) + v*(p2-p0)
            // Inverse   : solve for (u, v) given (dx, dy)
            PointF p0 = destPoints[0], p1 = destPoints[1], p2 = destPoints[2];
            float ax = p1.X - p0.X, bx = p2.X - p0.X;
            float ay = p1.Y - p0.Y, by = p2.Y - p0.Y;
            float det = ax * by - bx * ay;
            if (Math.Abs(det) < 1e-10f) return; // degenerate

            float invDet = 1f / det;

            // Implicit 4th point of the parallelogram
            float p3x = p1.X + (p2.X - p0.X);
            float p3y = p1.Y + (p2.Y - p0.Y);

            float minX = Min4(p0.X, p1.X, p2.X, p3x);
            float minY = Min4(p0.Y, p1.Y, p2.Y, p3y);
            float maxX = Max4(p0.X, p1.X, p2.X, p3x);
            float maxY = Max4(p0.Y, p1.Y, p2.Y, p3y);

            Rectangle c = clip ?? new Rectangle(0, 0, dst.Width, dst.Height);
            int x0 = Math.Max((int)Math.Floor(minX), c.X);
            int y0 = Math.Max((int)Math.Floor(minY), c.Y);
            int x1 = Math.Min((int)Math.Ceiling(maxX), c.Right  - 1);
            int y1 = Math.Min((int)Math.Ceiling(maxY), c.Bottom - 1);

            // a pixel is at its coordinate for GDI+, or at the middle of its square with PixelOffsetMode.Half (see ImageRenderer.Render);
            // (the nearest pixel is the one whose square holds the position, see ImageRenderer.Render)
            float at = pixelCentres ? 0.5f : 0f;
            float round = mode == InterpolationMode.NearestNeighbor && pixelCentres ? 0.5f : 0f;

            for (int dy = y0; dy <= y1; dy++)
            {
                float ey = dy + at - p0.Y;
                for (int dx = x0; dx <= x1; dx++)
                {
                    float ex = dx + at - p0.X;
                    float u = ( by * ex - bx * ey) * invDet;
                    float v = (-ay * ex + ax * ey) * invDet;
                    if (u < 0f || u > 1f || v < 0f || v > 1f) continue;

                    float sx = srcRect.X + u * srcRect.Width - at + round;
                    float sy = srcRect.Y + v * srcRect.Height - at + round;
                    Color sc = ImageInterpolator.Sample(src, sx, sy, mode, attrs);
                    if (attrs != null) sc = attrs.ApplyToColor(sc);
                    PixelCompositor.BlendPixel(dst, dx, dy, sc, compositingMode);
                }
            }
        }

        private static float Min4(float a, float b, float c, float d)
        {
            float m = a < b ? a : b;
            m = m < c ? m : c;
            return m < d ? m : d;
        }

        private static float Max4(float a, float b, float c, float d)
        {
            float m = a > b ? a : b;
            m = m > c ? m : c;
            return m > d ? m : d;
        }
    }
}
