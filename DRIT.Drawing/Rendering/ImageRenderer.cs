using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Entry point for all DrawImage operations.
    /// Delegates to <see cref="ImageInterpolator"/> for sampling and
    /// <see cref="ImageTransformer"/> for affine warps.
    /// </summary>
    internal static class ImageRenderer
    {
        /// <summary>
        /// Scale-blit a portion of <paramref name="src"/> into <paramref name="destRect"/>
        /// on <paramref name="dst"/>, applying optional colour adjustments.
        /// </summary>
        public static void Render(
            Bitmap dst, Bitmap src,
            RectangleF destRect, RectangleF srcRect,
            Rectangle? clip, InterpolationMode mode, CompositingMode compositingMode,
            ImageAttributes? attrs, bool pixelCentres = false)
        {
            if (destRect.Width <= 0 || destRect.Height <= 0) return;
            if (srcRect.Width  <= 0 || srcRect.Height  <= 0) return;

            Rectangle c = clip ?? new Rectangle(0, 0, dst.Width, dst.Height);
            int x0 = Math.Max((int)Math.Floor(destRect.X),        c.X);
            int y0 = Math.Max((int)Math.Floor(destRect.Y),        c.Y);
            int x1 = Math.Min((int)Math.Ceiling(destRect.Right),  c.Right)  - 1;
            int y1 = Math.Min((int)Math.Ceiling(destRect.Bottom), c.Bottom) - 1;

            float scaleX = srcRect.Width  / destRect.Width;
            float scaleY = srcRect.Height / destRect.Height;
            RectangleF unshiftedSource = srcRect;

            // GDI+ puts a pixel at its coordinate (pixel i is at i), so that the first and the last pixel of a drawn picture sit on the
            // corners of the rectangle; with PixelOffsetMode.Half the pixels are at the middle of their square (i + 0.5), which for the
            // same destination pixel reads the source half a pixel further on, less half a destination pixel's worth of source
            // (the average of the plain bilinear modes covers the same cells either way)
            if (pixelCentres)
            {
                bool average = ImageReducer.AveragesCells(mode, srcRect);
                srcRect = new RectangleF(
                    srcRect.X + (average && scaleX > 1f ? 0f : 0.5f * (scaleX - 1f)),
                    srcRect.Y + (average && scaleY > 1f ? 0f : 0.5f * (scaleY - 1f)),
                    srcRect.Width, srcRect.Height);
            }

            // a picture drawn smaller is averaged, not sampled at a few points (see ImageReducer)
            if (ImageReducer.Applies(mode, scaleX, scaleY, srcRect, attrs))
            {
                ImageReducer.Render(dst, src, destRect, srcRect, x0, y0, x1, y1, mode, compositingMode, attrs);
                return;
            }

            // a high-quality draw at the size of the source is a copy: no filter, only the points
            if (scaleX == 1f && scaleY == 1f)
            {
                if (mode == InterpolationMode.HighQualityBilinear) mode = InterpolationMode.Bilinear;
                else if (mode == InterpolationMode.HighQualityBicubic || mode == InterpolationMode.High) mode = InterpolationMode.Bicubic;
            }

            // a copy at whole pixels (the size of the source, no attributes): every filter that interpolates between neighbours gives the source
            // pixel itself there, so the pixels are blended as they are
            if (scaleX == 1f && scaleY == 1f && attrs == null && compositingMode == CompositingMode.SourceOver
                && (mode == InterpolationMode.NearestNeighbor || mode == InterpolationMode.Bilinear || mode == InterpolationMode.Default || mode == InterpolationMode.Low)
                && TryCopyAtWholePixels(dst, src, destRect, srcRect, x0, y0, x1, y1))
                return;

            // With PixelOffsetMode.Half the nearest pixel is the one whose square holds the position, as GDI+ has it. Without it GDI+ takes
            // the closest coordinate, which rounds the position: every source pixel but the first is then shifted by half a pixel, and the
            // last half pixel is transparent. The library keeps the floor there: all source pixels of an enlargement have the same size.
            bool nearestOfCentres = mode == InterpolationMode.NearestNeighbor && pixelCentres;
            int[]? columnSource = null, rowSource = null;
            if (nearestOfCentres)
            {
                // GDI+ draws a destination pixel when its centre lies inside the rectangle (a picture 200 wide at x = 0.25 covers the columns 0 to 199,
                // at x = 0.75 the columns 1 to 200), and finds the source pixel of the centre with a step in 16.16 fixed point
                x0 = Math.Max((int)Math.Ceiling(destRect.X - 0.5), c.X);
                y0 = Math.Max((int)Math.Ceiling(destRect.Y - 0.5), c.Y);
                x1 = Math.Min((int)Math.Ceiling(destRect.Right - 0.5), c.Right) - 1;
                y1 = Math.Min((int)Math.Ceiling(destRect.Bottom - 0.5), c.Bottom) - 1;
                if (x1 < x0 || y1 < y0) return;
                columnSource = CentreSources(x0, x1, destRect.X, unshiftedSource.X, unshiftedSource.Width, destRect.Width);
                rowSource = CentreSources(y0, y1, destRect.Y, unshiftedSource.Y, unshiftedSource.Height, destRect.Height);
            }

            for (int dy = y0; dy <= y1; dy++)
            {
                float sy = nearestOfCentres ? rowSource![dy - y0] : srcRect.Y + (dy - destRect.Y) * scaleY;
                for (int dx = x0; dx <= x1; dx++)
                {
                    float sx = nearestOfCentres ? columnSource![dx - x0] : srcRect.X + (dx - destRect.X) * scaleX;
                    Color sc = ImageInterpolator.Sample(src, sx, sy, mode, attrs);
                    if (attrs != null) sc = attrs.ApplyToColor(sc);
                    PixelCompositor.BlendPixel(dst, dx, dy, sc, compositingMode);
                }
            }
        }

        // Blends the pixels of a source that sits on whole pixels onto a 32-bit target; false when the case is not that simple (the general loop then runs).
        private static bool TryCopyAtWholePixels(Bitmap dst, Bitmap src, RectangleF destRect, RectangleF srcRect, int x0, int y0, int x1, int y1)
        {
            if (dst._format != PixelFormat.Format32bppArgb || dst.BlendInLinearLight || dst.ActiveClip != null)
                return false;
            if (src._format != PixelFormat.Format32bppArgb && src._format != PixelFormat.Format32bppRgb)
                return false;
            if (destRect.X != Math.Floor(destRect.X) || destRect.Y != Math.Floor(destRect.Y) || srcRect.X != Math.Floor(srcRect.X) || srcRect.Y != Math.Floor(srcRect.Y))
                return false;
            if (srcRect.X < 0 || srcRect.Y < 0 || srcRect.Right > src.Width || srcRect.Bottom > src.Height)
                return false;
            if (x1 < x0 || y1 < y0)
                return true;

            int shiftX = (int)srcRect.X - (int)destRect.X, shiftY = (int)srcRect.Y - (int)destRect.Y;
            if (x0 + shiftX < 0 || x1 + shiftX >= src.Width || y0 + shiftY < 0 || y1 + shiftY >= src.Height)
                return false;
            byte[] from = src._pixels, to = dst._pixels;
            for (int dy = y0; dy <= y1; dy++)
            {
                int fromAt = (dy + shiftY) * src._stride + ((x0 + shiftX) << 2);
                int toAt = dy * dst._stride + (x0 << 2);
                for (int dx = x0; dx <= x1; dx++, fromAt += 4, toAt += 4)
                {
                    byte alpha = from[fromAt + 3];
                    if (alpha == 255)
                    {
                        to[toAt] = from[fromAt]; to[toAt + 1] = from[fromAt + 1]; to[toAt + 2] = from[fromAt + 2]; to[toAt + 3] = 255;
                    }
                    else
                        PixelCompositor.BlendArgbInPlace(to, toAt, Color.FromBytes(alpha, from[fromAt + 2], from[fromAt + 1], from[fromAt]));
                }
            }
            return true;
        }

        /// <summary>
        /// The source pixel (a whole number, as it may lie outside the picture when a wrap mode is set) that the centre of each destination pixel
        /// from <paramref name="first"/> to <paramref name="last"/> falls on: the position of the centre in the source, with the step of
        /// the source per destination pixel rounded to 1/65536, as GDI+ has it. Where a centre lies exactly on the border between two source pixels
        /// GDI+ takes either, depending on the sizes; the fixed-point step reproduces most of these.
        /// </summary>
        private static int[] CentreSources(int first, int last, float destStart, float sourceStart, float sourceSize, float destSize)
        {
            double step = Math.Round((double)sourceSize / destSize * 65536.0, MidpointRounding.ToEven) / 65536.0;
            var result = new int[last - first + 1];
            for (int i = 0; i < result.Length; i++)
                result[i] = (int)Math.Floor(sourceStart + ((first + i) + 0.5 - destStart) * step);
            return result;
        }

        /// <summary>
        /// Affine-warp blit into a parallelogram defined by 3 destination points.
        /// </summary>
        public static void RenderAffine(
            Bitmap dst, Bitmap src,
            PointF[] destPoints, RectangleF srcRect,
            Rectangle? clip, InterpolationMode mode, CompositingMode compositingMode,
            ImageAttributes? attrs, bool pixelCentres = false)
            => ImageTransformer.RenderAffine(dst, src, destPoints, srcRect, clip, mode, compositingMode, attrs, pixelCentres);
    }
}
