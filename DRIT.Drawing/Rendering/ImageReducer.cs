using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Draws an image smaller than it is. The high-quality interpolation modes of GDI+ do not look at four or sixteen points of
    /// the source when the picture shrinks: they average everything that the destination pixel stands for, with a triangle
    /// (bilinear) or a cubic with a = -1 (bicubic) stretched to the reduction factor and integrated over the source pixels, in
    /// premultiplied colours. Sampling a few points instead shows noise (a one-pixel checkerboard drawn at half size comes out
    /// as one flat grey in GDI+ and as a single colour when only points are read). The two directions are independent: a
    /// direction that is not reduced keeps the ordinary four- or sixteen-point sampling.
    /// <para>
    /// The plain bilinear modes (<c>Bilinear</c>, <c>Default</c>, <c>Low</c>) average too, but only when the part of the image that is drawn
    /// is at least <see cref="BoxFromSize"/> pixels in one direction (GDI+ reads four points below that size and takes the area average above it;
    /// measured on noise pictures up to 5000 pixels wide, ratios from 1.25 to 200). They use the plain average of the covered source pixels, a box.
    /// </para>
    /// </summary>
    internal static class ImageReducer
    {
        /// <summary>Whether a draw at these scale factors is a reduction that the mode averages (source size over destination size above 1 in a direction).</summary>
        public static bool Applies(InterpolationMode mode, float scaleX, float scaleY, RectangleF srcRect, ImageAttributes? attrs)
        {
            if (!IsHighQuality(mode) && !(IsBox(mode) && (srcRect.Width >= BoxFromSize || srcRect.Height >= BoxFromSize)))
                return false;
            // the high-quality modes filter an enlargement too (their kernels are wider than the bilinear and Catmull-Rom ones), but a
            // draw at the size of the source is a copy; the other modes keep their points where the picture does not shrink
            if (IsHighQuality(mode))
                return scaleX != 1f || scaleY != 1f;
            return scaleX > 1f || scaleY > 1f;
        }

        /// <summary>
        /// For a picture that is drawn into a parallelogram (turned or skewed) and is not drawn at its own size: the part of the
        /// source that is drawn, scaled (averaged down or filtered up) to the length that the sides of the parallelogram have on the device.
        /// Only the high-quality modes do this (the plain bilinear modes read points through a turn in GDI+, whatever the size). Returns
        /// null when the draw is at the size of the source; <paramref name="srcRect"/> is then left alone, otherwise it is the rectangle
        /// to read from the returned bitmap.
        /// </summary>
        public static Bitmap? TryReduceForTransform(Bitmap src, PointF[] destPoints, ref RectangleF srcRect, ref InterpolationMode mode, ImageAttributes? attrs, bool pixelCentres = false)
        {
            if (!IsHighQuality(mode)) return null;
            float lengthU = Distance(destPoints[0], destPoints[1]), lengthV = Distance(destPoints[0], destPoints[2]);
            if (lengthU <= 0f || lengthV <= 0f) return null;
            float scaleX = srcRect.Width / lengthU, scaleY = srcRect.Height / lengthV;
            // a draw at the size of the source is only turned; one at another size is scaled first, then turned (GDI+ does the same:
            // the result of a turned draw is the scaled picture, read with plain points)
            if (Math.Abs(scaleX - 1f) < 1e-4f && Math.Abs(scaleY - 1f) < 1e-4f)
            {
                mode = mode == InterpolationMode.HighQualityBilinear ? InterpolationMode.Bilinear : InterpolationMode.Bicubic;
                return null;
            }

            float width = lengthU, height = lengthV;
            int w = Math.Max(1, (int)Math.Ceiling(width)), h = Math.Max(1, (int)Math.Ceiling(height));
            if ((long)w * h > 64L * 1024 * 1024) return null;
            var target = new Bitmap(w, h);
            // with PixelOffsetMode.Half the scaled picture of a turned draw reads half a source pixel earlier than the axis-aligned
            // draw does (measured against GDI+ at several sizes and angles)
            var read = pixelCentres ? new RectangleF(srcRect.X - 0.5f, srcRect.Y - 0.5f, srcRect.Width, srcRect.Height) : srcRect;
            Render(target, src, new RectangleF(0, 0, width, height), read, 0, 0, w - 1, h - 1, mode, CompositingMode.SourceCopy, attrs, applyColours: false);
            // what is left is turning the scaled picture, which reads plain points
            mode = mode == InterpolationMode.HighQualityBilinear ? InterpolationMode.Bilinear : InterpolationMode.Bicubic;
            srcRect = new RectangleF(0, 0, width, height);
            return target;
        }

        private static float Distance(PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>The size, in source pixels, from which the bilinear modes without "high quality" average a reduction (GDI+ switches between 419 and 420).</summary>
        internal const int BoxFromSize = 420;

        /// <summary>Whether a reduction in this mode is the plain average of the covered cells (the bilinear modes from <see cref="BoxFromSize"/> source pixels on).</summary>
        public static bool AveragesCells(InterpolationMode mode, RectangleF srcRect)
            => IsBox(mode) && (srcRect.Width >= BoxFromSize || srcRect.Height >= BoxFromSize);

        private static bool IsHighQuality(InterpolationMode mode)
            => mode == InterpolationMode.HighQualityBilinear || mode == InterpolationMode.HighQualityBicubic || mode == InterpolationMode.High;

        private static bool IsBox(InterpolationMode mode)
            => mode == InterpolationMode.Bilinear || mode == InterpolationMode.Default || mode == InterpolationMode.Low;

        /// <summary>The source pixels one destination coordinate reads and their weights, which add up to 1.</summary>
        private readonly struct Taps
        {
            public readonly int First;
            public readonly float[] Weights;
            /// <summary>The source index of each weight when the taps wrap around the picture; null when they are consecutive from <see cref="First"/>.</summary>
            public readonly int[]? Indices;
            public Taps(int first, float[] weights, int[]? indices = null) { First = first; Weights = weights; Indices = indices; }
            public int IndexAt(int k) => Indices != null ? Indices[k] : First + k;
        }

        public static void Render(
            Bitmap dst, Bitmap src, RectangleF destRect, RectangleF srcRect,
            int x0, int y0, int x1, int y1,
            InterpolationMode mode, CompositingMode compositingMode, ImageAttributes? attrs, bool applyColours = true)
        {
            if (x1 < x0 || y1 < y0) return;
            bool box = IsBox(mode);
            bool cubic = !box && mode != InterpolationMode.HighQualityBilinear;
            var enlarge = box ? Enlarge.Bilinear : mode == InterpolationMode.HighQualityBilinear ? Enlarge.HighQualityBilinear : Enlarge.HighQualityBicubic;
            float scaleX = srcRect.Width / destRect.Width;
            float scaleY = srcRect.Height / destRect.Height;
            int sw = src.Width, sh = src.Height;

            // with a tile wrap mode the taps that fall outside the picture read the other side of it (a flip mode reads it mirrored);
            // otherwise they are left out and the rest is scaled to a total of 1, as GDI+ does
            bool tiled = attrs != null && attrs.HasWrapMode && attrs.WrapModeValue != WrapMode.Clamp;
            bool flipX = tiled && (attrs!.WrapModeValue == WrapMode.TileFlipX || attrs.WrapModeValue == WrapMode.TileFlipXY);
            bool flipY = tiled && (attrs!.WrapModeValue == WrapMode.TileFlipY || attrs.WrapModeValue == WrapMode.TileFlipXY);

            int count = x1 - x0 + 1;
            var columns = new Taps[count];
            for (int i = 0; i < count; i++)
                columns[i] = BuildTaps(sw, srcRect.X + (x0 + i - destRect.X) * (double)scaleX, scaleX, cubic, box, tiled, flipX, enlarge);

            var pixels = Read(src);
            var cache = new Dictionary<int, float[]>();
            int keepRows = (int)Math.Ceiling(2.0 * Math.Max(scaleY, 1f)) + 3;
            for (int dy = y0; dy <= y1; dy++)
            {
                var rows = BuildTaps(sh, srcRect.Y + (dy - destRect.Y) * (double)scaleY, scaleY, cubic, box, tiled, flipY, enlarge);
                // rows above the first one this line reads are not needed again: the lines of the destination only go down
                // (the first rows of a tiled picture are read again by the last lines, so they stay)
                if (cache.Count > 0)
                {
                    List<int>? stale = null;
                    foreach (var key in cache.Keys) if (key < rows.First && !(tiled && key < keepRows)) (stale ??= new List<int>()).Add(key);
                    if (stale != null) foreach (var key in stale) cache.Remove(key);
                }

                var sum = new float[count * 4];
                for (int k = 0; k < rows.Weights.Length; k++)
                {
                    float wy = rows.Weights[k];
                    if (wy == 0f) continue;
                    int iy = rows.IndexAt(k);
                    if (!cache.TryGetValue(iy, out var line))
                    {
                        line = AcrossRow(pixels, sw, iy, columns);
                        cache[iy] = line;
                    }
                    for (int j = 0; j < sum.Length; j++) sum[j] += wy * line[j];
                }

                for (int i = 0; i < count; i++)
                {
                    float alpha = sum[i * 4];
                    Color sc;
                    if (alpha < 0.5f)
                    {
                        sc = Color.FromArgb(0, 0, 0, 0);
                    }
                    else
                    {
                        float scale = 255f / alpha;
                        sc = Color.FromArgb(ToByte(alpha), ToByte(sum[i * 4 + 1] * scale), ToByte(sum[i * 4 + 2] * scale), ToByte(sum[i * 4 + 3] * scale));
                    }
                    if (attrs != null && applyColours) sc = attrs.ApplyToColor(sc);
                    PixelCompositor.BlendPixel(dst, x0 + i, dy, sc, compositingMode);
                }
            }
        }

        /// <summary>The bitmap as straight-alpha BGRA, row after row.</summary>
        private static byte[] Read(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            var bytes = new byte[checked(w * h * 4)];
            var data = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * w * 4, w * 4);
            }
            finally
            {
                src.UnlockBits(data);
            }
            return bytes;
        }

        /// <summary>One source row averaged along the row for every destination column: alpha, then the premultiplied red, green and blue.</summary>
        private static float[] AcrossRow(byte[] pixels, int width, int row, Taps[] columns)
        {
            var line = new float[columns.Length * 4];
            int rowStart = row * width * 4;
            for (int i = 0; i < columns.Length; i++)
            {
                var taps = columns[i];
                float a = 0, r = 0, g = 0, b = 0;
                for (int k = 0; k < taps.Weights.Length; k++)
                {
                    float w = taps.Weights[k];
                    int at = rowStart + taps.IndexAt(k) * 4;
                    float alpha = pixels[at + 3];
                    float weighted = w * alpha;
                    a += weighted;
                    if (alpha == 255f)
                    {
                        r += w * pixels[at + 2];
                        g += w * pixels[at + 1];
                        b += w * pixels[at];
                    }
                    else
                    {
                        float premultiplied = weighted / 255f;
                        r += premultiplied * pixels[at + 2];
                        g += premultiplied * pixels[at + 1];
                        b += premultiplied * pixels[at];
                    }
                }
                // colours are stored times alpha / 255 so that alpha 255 keeps them as they are
                line[i * 4] = a;
                line[i * 4 + 1] = r;
                line[i * 4 + 2] = g;
                line[i * 4 + 3] = b;
            }
            return line;
        }

        private static byte ToByte(float v)
            => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)Math.Round(v);

        /// <summary>
        /// The source indexes inside the picture and the weights for the point
        /// <paramref name="u"/> of a source of <paramref name="size"/> pixels. A direction that is reduced (scale above 1) uses the
        /// kernel stretched by the scale and integrated over each source pixel; one that is not uses the usual point-sampled four
        /// or sixteen taps.
        /// </summary>
        private enum Enlarge { Bilinear, HighQualityBilinear, HighQualityBicubic }

        private static Taps BuildTaps(int size, double u, double scale, bool cubic, bool box = false, bool tiled = false, bool flip = false, Enlarge enlarge = Enlarge.Bilinear)
        {
            double[] raw;
            int first;
            if (scale > 1.0 && box)
            {
                // the plain average of the source pixels [u, u + scale), the cells at their fractional coverage
                first = (int)Math.Floor(u);
                int last = (int)Math.Ceiling(u + scale) - 1;
                raw = new double[last - first + 1];
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = Math.Min(first + i + 1, u + scale) - Math.Max(first + i, u);
            }
            else if (scale > 1.0)
            {
                double support = (cubic ? 2.0 : 1.0) * scale;
                first = (int)Math.Floor(u - support - 0.5);
                int last = (int)Math.Ceiling(u + support + 0.5);
                raw = new double[last - first + 1];
                for (int i = 0; i < raw.Length; i++)
                {
                    double lo = (first + i - 0.5 - u) / scale, hi = (first + i + 0.5 - u) / scale;
                    raw[i] = cubic ? Integral(hi) - Integral(lo) : TentIntegral(hi) - TentIntegral(lo);
                }
            }
            else if (enlarge != Enlarge.Bilinear)
            {
                // the filter of GDI+ for a high-quality enlargement (see HighQualityKernels); the weights are scaled to a total of 1 below
                double support = enlarge == Enlarge.HighQualityBilinear ? HighQualityKernels.BilinearSupport : HighQualityKernels.BicubicSupport;
                first = (int)Math.Ceiling(u - support);
                int last = (int)Math.Floor(u + support);
                raw = new double[Math.Max(1, last - first + 1)];
                for (int i = 0; i < raw.Length; i++)
                    raw[i] = enlarge == Enlarge.HighQualityBilinear ? HighQualityKernels.Bilinear(first + i - u) : HighQualityKernels.Bicubic(first + i - u);
            }
            else
            {
                first = (int)Math.Floor(u);
                double f = u - Math.Floor(u);
                raw = new[] { 1.0 - f, f };
            }

            if (tiled)
            {
                // every tap counts; one outside the picture reads the pixel that the tiling puts there
                double sum = 0;
                for (int i = 0; i < raw.Length; i++) sum += raw[i];
                var tiledWeights = new float[raw.Length];
                var indices = new int[raw.Length];
                for (int i = 0; i < raw.Length; i++)
                {
                    tiledWeights[i] = (float)(raw[i] / sum);
                    indices[i] = WrapIndex(first + i, size, flip);
                }
                return new Taps(first, tiledWeights, indices);
            }

            // what lies outside the picture is left out and the rest is scaled to a total of 1 (GDI+ does the same at the edges)
            int from = Math.Max(first, 0), to = Math.Min(first + raw.Length - 1, size - 1);
            if (to < from)
            {
                int edge = first < 0 ? 0 : size - 1;
                return new Taps(edge, new[] { 1f });
            }

            double total = 0;
            for (int i = from; i <= to; i++) total += raw[i - first];
            var weights = new float[to - from + 1];
            for (int i = 0; i < weights.Length; i++) weights[i] = (float)(raw[from + i - first] / total);
            return new Taps(from, weights);
        }

        /// <summary>The pixel that a tiling of the picture has at <paramref name="v"/>; every other tile is mirrored when <paramref name="flip"/> is set.</summary>
        private static int WrapIndex(int v, int size, bool flip)
        {
            int tile = (int)Math.Floor(v / (double)size);
            int local = v - tile * size;
            if (flip && (tile & 1) != 0) local = size - 1 - local;
            return local;
        }

        // ── Kernels ──────────────────────────────────────────────────────────

        /// <summary>The integral of the triangle 1 - |t| from 0 to t.</summary>
        private static double TentIntegral(double t)
        {
            double a = Math.Abs(t);
            double v = a >= 1.0 ? 0.5 : a - a * a / 2.0;
            return t < 0 ? -v : v;
        }

        private const double CubicA = -1.0;

        /// <summary>The integral from 0 to t of the cubic kernel with a = -1, whose total weight is 1.</summary>
        private static double Integral(double t)
        {
            double a = Math.Abs(t);
            double v;
            double inner = (CubicA + 2) / 4.0 - (CubicA + 3) / 3.0 + 1.0;
            if (a <= 1.0)
                v = (CubicA + 2) * a * a * a * a / 4.0 - (CubicA + 3) * a * a * a / 3.0 + a;
            else
            {
                double u = Math.Min(a, 2.0);
                v = inner + Outer(u) - Outer(1.0);
            }
            return t < 0 ? -v : v;
        }

        private static double Outer(double u)
            => CubicA * u * u * u * u / 4.0 - 5 * CubicA * u * u * u / 3.0 + 4 * CubicA * u * u - 4 * CubicA * u;
    }
}
