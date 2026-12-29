using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Samples a source Bitmap at fractional pixel coordinates using NearestNeighbour,
    /// Bilinear (4-tap), or Bicubic (Catmull-Rom 16-tap) interpolation, all in premultiplied colours.
    /// </summary>
    internal static class ImageInterpolator
    {
        public static Color Sample(Bitmap src, float x, float y, InterpolationMode mode)
            => Sample(src, x, y, mode, null);

        /// <summary>
        /// Samples with an explicit wrap mode when <paramref name="wrap"/> has one set; otherwise samples
        /// outside the bitmap repeat the nearest edge pixel.
        /// </summary>
        public static Color Sample(Bitmap src, float x, float y, InterpolationMode mode, ImageAttributes? wrap)
        {
            if (wrap != null && !wrap.HasWrapMode) wrap = null;
            switch (mode)
            {
                case InterpolationMode.NearestNeighbor:
                    return SampleNearest(src, x, y, wrap);
                case InterpolationMode.Bicubic:
                    return SampleBicubic(src, x, y, wrap);
                case InterpolationMode.HighQualityBilinear:
                    return SampleKernel(src, x, y, wrap, HighQualityKernels.Bilinear, HighQualityKernels.BilinearSupport);
                case InterpolationMode.HighQualityBicubic:
                case InterpolationMode.High:
                    return SampleKernel(src, x, y, wrap, HighQualityKernels.Bicubic, HighQualityKernels.BicubicSupport);
                default: // Default, Low, Bilinear and HighQualityBilinear: GDI+ treats Default and Low as bilinear
                    return SampleBilinear(src, x, y, wrap);
            }
        }

        /// <summary>The pixel at a position inside the bitmap; the 32-bit formats are read straight from the buffer.</summary>
        private static bool IsDirect(Bitmap src) => src._format == PixelFormat.Format32bppArgb || src._format == PixelFormat.Format32bppRgb;

        private static Color Pixel(Bitmap src, int x, int y)
        {
            if (IsDirect(src))
            {
                byte[] bytes = src._pixels;
                int at = y * src._stride + (x << 2);
                return Color.FromBytes(bytes[at + 3], bytes[at + 2], bytes[at + 1], bytes[at]);
            }
            return src.GetPixel(x, y);
        }

        private static Color Fetch(Bitmap src, int ix, int iy, ImageAttributes? wrap)
        {
            if (wrap == null)
                return Pixel(src, ClampInt(ix, 0, src.Width - 1), ClampInt(iy, 0, src.Height - 1));

            int w = src.Width, h = src.Height;
            switch (wrap.WrapModeValue)
            {
                case WrapMode.Tile:
                case WrapMode.TileFlipX:
                case WrapMode.TileFlipY:
                case WrapMode.TileFlipXY:
                {
                    var mode = wrap.WrapModeValue;
                    ix = Wrap(ix, w, mode == WrapMode.TileFlipX || mode == WrapMode.TileFlipXY);
                    iy = Wrap(iy, h, mode == WrapMode.TileFlipY || mode == WrapMode.TileFlipXY);
                    return Pixel(src, ix, iy);
                }
                default: // Clamp: the area outside the image has the clamp colour
                    if (ix < 0 || iy < 0 || ix >= w || iy >= h) return wrap.ClampColor;
                    return Pixel(src, ix, iy);
            }
        }

        private static int Wrap(int v, int size, bool flip)
        {
            int tile = (int)Math.Floor(v / (double)size);
            int local = v - tile * size;
            if (flip && (tile & 1) != 0) local = size - 1 - local;
            return local;
        }

        // ── Nearest-neighbour ────────────────────────────────────────────────

        private static Color SampleNearest(Bitmap src, float x, float y, ImageAttributes? wrap)
            => Fetch(src, (int)Math.Floor(x), (int)Math.Floor(y), wrap);

        // ── Bilinear (4-tap) ─────────────────────────────────────────────────

        private static Color SampleBilinear(Bitmap src, float x, float y, ImageAttributes? wrap)
        {
            float fx = (float)Math.Floor(x), fy = (float)Math.Floor(y);
            int x0 = (int)fx;
            int y0 = (int)fy;
            int x1 = x0 + 1;
            int y1 = y0 + 1;

            float u = x - fx;
            float v = y - fy;

            float fu = 1f - u, fv = 1f - v;
            float w00 = fu * fv, w10 = u * fv, w01 = fu * v, w11 = u * v;

            Color p00, p10, p01, p11;
            if (IsDirect(src) && (uint)x0 < (uint)(src.Width - 1) && (uint)y0 < (uint)(src.Height - 1))
            {
                // all four pixels are inside the bitmap: no clamping, no wrap mode
                p00 = Pixel(src, x0, y0); p10 = Pixel(src, x1, y0);
                p01 = Pixel(src, x0, y1); p11 = Pixel(src, x1, y1);
            }
            else
            {
                p00 = Fetch(src, x0, y0, wrap);
                p10 = Fetch(src, x1, y0, wrap);
                p01 = Fetch(src, x0, y1, wrap);
                p11 = Fetch(src, x1, y1, wrap);
            }

            // the colours are weighted by their alpha, as GDI+ does (premultiplied): the colour of a transparent pixel must not leak into its neighbours
            float a00 = p00.A * w00, a10 = p10.A * w10, a01 = p01.A * w01, a11 = p11.A * w11;
            float a = a00 + a10 + a01 + a11;
            if (a < 0.5f) return default;
            float scale = 1f / a;
            return Color.FromBytes(
                ClampByte(a),
                ClampByte((p00.R * a00 + p10.R * a10 + p01.R * a01 + p11.R * a11) * scale),
                ClampByte((p00.G * a00 + p10.G * a10 + p01.G * a01 + p11.G * a11) * scale),
                ClampByte((p00.B * a00 + p10.B * a10 + p01.B * a01 + p11.B * a11) * scale));
        }

        // ── The high-quality modes: the filters of GDI+ (see HighQualityKernels), in premultiplied colours ──

        [ThreadStatic] private static double[]? _weightsX;
        [ThreadStatic] private static double[]? _weightsY;

        private static Color SampleKernel(Bitmap src, float x, float y, ImageAttributes? wrap, Func<double, double> kernel, double support)
        {
            int x0 = (int)Math.Ceiling(x - support), x1 = (int)Math.Floor(x + support);
            int y0 = (int)Math.Ceiling(y - support), y1 = (int)Math.Floor(y + support);
            if (x1 < x0 || y1 < y0) return SampleNearest(src, x, y, wrap);

            int nx = x1 - x0 + 1, ny = y1 - y0 + 1;
            double[] wx = _weightsX ??= new double[16], wy = _weightsY ??= new double[16];
            if (nx > wx.Length) wx = _weightsX = new double[nx];
            if (ny > wy.Length) wy = _weightsY = new double[ny];
            for (int i = 0; i < nx; i++) wx[i] = kernel(x0 + i - x);
            for (int j = 0; j < ny; j++) wy[j] = kernel(y0 + j - y);

            // taps outside the bitmap are left out and the rest is scaled to a total of 1 (GDI+ does the same at the edges)
            double a = 0, r = 0, g = 0, b = 0, total = 0;
            for (int j = 0; j < ny; j++)
            {
                int py = y0 + j;
                for (int i = 0; i < nx; i++)
                {
                    int px = x0 + i;
                    double w = wx[i] * wy[j];
                    if (w == 0) continue;
                    if (wrap == null && (px < 0 || py < 0 || px >= src.Width || py >= src.Height)) continue;
                    Color c = Fetch(src, px, py, wrap);
                    double wa = w * c.A / 255.0;
                    a += wa * 255.0;
                    r += wa * c.R;
                    g += wa * c.G;
                    b += wa * c.B;
                    total += w;
                }
            }
            if (total <= 0) return SampleNearest(src, x, y, wrap);
            a /= total;
            if (a < 0.5) return default;
            double scale = 255.0 / (a * total);
            return Color.FromBytes(ClampByte((float)a), ClampByte((float)(r * scale)), ClampByte((float)(g * scale)), ClampByte((float)(b * scale)));
        }

        // ── Bicubic — Catmull-Rom 16-tap ─────────────────────────────────────

        private static Color SampleBicubic(Bitmap src, float x, float y, ImageAttributes? wrap)
        {
            float fx = x - (float)Math.Floor(x);
            float fy = y - (float)Math.Floor(y);
            int   px = (int)Math.Floor(x);
            int   py = (int)Math.Floor(y);

            // premultiplied, like the other filters: the weights are applied to the colours times their alpha, and the sum is divided by the alpha
            float a = 0f, r = 0f, g = 0f, b = 0f;
            float wx0 = CatmullRom(-1 - fx), wx1 = CatmullRom(-fx), wx2 = CatmullRom(1 - fx), wx3 = CatmullRom(2 - fx);
            float wy0 = CatmullRom(-1 - fy), wy1 = CatmullRom(-fy), wy2 = CatmullRom(1 - fy), wy3 = CatmullRom(2 - fy);
            bool inside = px >= 1 && py >= 1 && px + 2 < src.Width && py + 2 < src.Height;
            if (inside && IsDirect(src))
            {
                // the sixteen pixels are inside the bitmap: read them from the buffer
                byte[] bytes = src._pixels;
                int rowAt = (py - 1) * src._stride + ((px - 1) << 2);
                for (int row = 0; row < 4; row++, rowAt += src._stride)
                {
                    float wy = row < 2 ? (row == 0 ? wy0 : wy1) : (row == 2 ? wy2 : wy3);
                    for (int col = 0; col < 4; col++)
                    {
                        int at = rowAt + (col << 2);
                        float wa = bytes[at + 3] * ((col < 2 ? (col == 0 ? wx0 : wx1) : (col == 2 ? wx2 : wx3)) * wy);
                        a += wa;
                        r += bytes[at + 2] * wa;
                        g += bytes[at + 1] * wa;
                        b += bytes[at] * wa;
                    }
                }
            }
            else
            for (int row = -1; row <= 2; row++)
            {
                float wy = row < 1 ? (row < 0 ? wy0 : wy1) : (row == 1 ? wy2 : wy3);
                for (int col = -1; col <= 2; col++)
                {
                    float wx = col < 1 ? (col < 0 ? wx0 : wx1) : (col == 1 ? wx2 : wx3);
                    float  w = wx * wy;
                    Color  c = Fetch(src, px + col, py + row, wrap);
                    float wa = c.A * w;
                    a += wa;
                    r += c.R * wa;
                    g += c.G * wa;
                    b += c.B * wa;
                }
            }

            if (a < 0.5f) return default;
            float scale = 1f / a;
            return Color.FromBytes(ClampByte(a), ClampByte(r * scale), ClampByte(g * scale), ClampByte(b * scale));
        }

        /// <summary>Catmull-Rom basis function (α = 0.5).</summary>
        private static float CatmullRom(float t)
        {
            float at = t < 0f ? -t : t;
            if (at < 1f) return  1.5f * at * at * at - 2.5f * at * at + 1f;
            if (at < 2f) return -0.5f * at * at * at + 2.5f * at * at - 4f * at + 2f;
            return 0f;
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private static int ClampInt(int v, int min, int max)
            => v < min ? min : v > max ? max : v;

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)Math.Round(v);
        }
    }
}
