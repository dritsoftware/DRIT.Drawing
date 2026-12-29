using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering
{
    internal static class GradientEvaluator
    {
        public static Color SampleLinear(LinearGradientBrush brush, float x, float y)
        {
            PointF p = TransformToBrushSpace(new PointF(x, y), brush.Transform);
            PointF p0 = brush.Point1;
            PointF p1 = brush.Point2;

            float dx = p1.X - p0.X;
            float dy = p1.Y - p0.Y;
            float lenSq = dx * dx + dy * dy;
            float t = lenSq <= 1e-6f ? 0f : ((p.X - p0.X) * dx + (p.Y - p0.Y) * dy) / lenSq;

            t = ApplyWrap(t, brush.WrapMode);
            t = ApplyBlend(brush.Blend, t);

            ColorBlend cb = brush.InterpolationColors;
            return SampleColorBlend(cb, t, brush.GammaCorrection);
        }

        public static Color SamplePath(PathGradientBrush brush, float x, float y)
        {
            PointF p = TransformToBrushSpace(new PointF(x, y), brush.Transform);
            RectangleF rect = brush.Rectangle;
            PointF center = brush.CenterPoint;

            float rx = Math.Max(1e-6f, rect.Width * 0.5f);
            float ry = Math.Max(1e-6f, rect.Height * 0.5f);
            float nx = (p.X - center.X) / rx;
            float ny = (p.Y - center.Y) / ry;
            float t;
            PointF focus = brush.FocusScales;
            float fx = focus.X, fy = focus.Y;
            if ((fx != 0f || fy != 0f) && fx * fx + fy * fy < 0.998f)
            {
                // the focus is inside the ellipse: the colour at a point is its distance from the focus in units of the distance from the focus to the edge along the same ray
                float dx = nx - fx, dy = ny - fy;
                float a = dx * dx + dy * dy;
                if (a < 1e-12f)
                {
                    t = 0f;
                }
                else
                {
                    float b = 2f * (fx * dx + fy * dy);
                    float c = fx * fx + fy * fy - 1f;
                    float s = (-b + (float)Math.Sqrt(Math.Max(0f, b * b - 4f * a * c))) / (2f * a);
                    t = s > 1e-9f ? 1f / s : 0f;
                }
            }
            else
            {
                t = (float)Math.Sqrt(nx * nx + ny * ny);
            }

            t = brush.WrapMode == WrapMode.Clamp ? Math.Max(0f, Math.Min(1f, t)) : ApplyWrap(t, brush.WrapMode);
            t = ApplyBlend(brush.Blend, t);

            if (brush.InterpolationColors != null && brush.InterpolationColors.Colors.Length > 0)
                return SampleColorBlend(brush.InterpolationColors, t);

            Color edge = Average(brush.SurroundColors);
            return Lerp(brush.CenterColor, edge, t);
        }

        public static Color SampleRadial(RadialGradientBrush brush, float x, float y)
        {
            float[] m = brush.Transform.Elements;
            double det = (double)m[0] * m[3] - (double)m[1] * m[2];
            double px = x, py = y;
            if (Math.Abs(det) > 1e-12)
            {
                // the inverse of the brush transform, applied to the point
                double dx = px - m[4], dy = py - m[5];
                px = (m[3] * dx - m[2] * dy) / det;
                py = (m[0] * dy - m[1] * dx) / det;
            }

            PointF c = brush.Center, o = brush.GradientOrigin;
            double rx = brush.RadiusX, ry = brush.RadiusY;
            double nx = (px - c.X) / rx, ny = (py - c.Y) / ry;
            double fx = (o.X - c.X) / rx, fy = (o.Y - c.Y) / ry;

            // t = how far the point is from the origin in units of the distance from the origin to the far edge along the same ray. An origin outside the
            // ellipse works the same way (as in WPF): the points whose ray from the origin misses the ellipse keep the last color.
            double ddx = nx - fx, ddy = ny - fy;
            double a = ddx * ddx + ddy * ddy;
            double t;
            if (a < 1e-18)
            {
                t = 0.0;
            }
            else
            {
                double b = 2.0 * (fx * ddx + fy * ddy);
                double cc = fx * fx + fy * fy - 1.0;
                double disc = b * b - 4.0 * a * cc;
                if (disc < 0.0)
                {
                    t = 1.0;
                }
                else
                {
                    double s = (-b + Math.Sqrt(disc)) / (2.0 * a);
                    t = s > 1e-12 ? 1.0 / s : 1.0;
                }
            }

            float tf = ApplyWrap((float)t, brush.WrapMode);
            return SampleColorBlend(brush.InterpolationColors, tf);
        }

        /// <summary>
        /// The colour of a blend at <paramref name="t"/>. With <paramref name="gamma"/> the colours between two stops are mixed in linear light (decoded with
        /// a gamma of 2.2, mixed, encoded again), which is what GDI+ does for a brush whose gamma correction is on.
        /// </summary>
        internal static Color SampleColorBlend(ColorBlend blend, float t, bool gamma = false)
        {
            if (blend.Colors == null || blend.Positions == null || blend.Colors.Length == 0 || blend.Positions.Length == 0)
                return Color.Black;

            if (blend.Colors.Length == 1)
                return blend.Colors[0];

            int n = Math.Min(blend.Colors.Length, blend.Positions.Length);
            if (n == 1)
                return blend.Colors[0];

            t = Math.Max(0f, Math.Min(1f, t));
            if (t <= blend.Positions[0]) return blend.Colors[0];
            if (t >= blend.Positions[n - 1]) return blend.Colors[n - 1];

            for (int i = 1; i < n; i++)
            {
                float p0 = blend.Positions[i - 1];
                float p1 = blend.Positions[i];
                if (t > p1) continue;

                float u = Math.Abs(p1 - p0) < 1e-6f ? 0f : (t - p0) / (p1 - p0);
                return gamma ? LerpLinear(blend.Colors[i - 1], blend.Colors[i], u) : Lerp(blend.Colors[i - 1], blend.Colors[i], u);
            }

            return blend.Colors[n - 1];
        }

        private static float ApplyBlend(Blend? blend, float t)
        {
            if (blend == null || blend.Positions == null || blend.Factors == null)
                return Math.Max(0f, Math.Min(1f, t));

            int n = Math.Min(blend.Positions.Length, blend.Factors.Length);
            if (n == 0)
                return Math.Max(0f, Math.Min(1f, t));

            t = Math.Max(0f, Math.Min(1f, t));
            if (t <= blend.Positions[0]) return blend.Factors[0];
            if (t >= blend.Positions[n - 1]) return blend.Factors[n - 1];

            for (int i = 1; i < n; i++)
            {
                float p0 = blend.Positions[i - 1];
                float p1 = blend.Positions[i];
                if (t > p1) continue;

                float u = Math.Abs(p1 - p0) < 1e-6f ? 0f : (t - p0) / (p1 - p0);
                float v = blend.Factors[i - 1] + (blend.Factors[i] - blend.Factors[i - 1]) * u;
                return Math.Max(0f, Math.Min(1f, v));
            }

            return Math.Max(0f, Math.Min(1f, blend.Factors[n - 1]));
        }

        private static float ApplyWrap(float t, WrapMode wrap)
        {
            if (wrap == WrapMode.Clamp)
                return Math.Max(0f, Math.Min(1f, t));

            double floor = Math.Floor(t);
            float frac = (float)(t - floor);
            if (frac < 0f) frac += 1f;

            bool odd = (((int)floor) & 1) != 0;
            switch (wrap)
            {
                case WrapMode.Tile:
                    return frac;
                case WrapMode.TileFlipX:
                case WrapMode.TileFlipY:
                case WrapMode.TileFlipXY:
                    return odd ? 1f - frac : frac;
                default:
                    return Math.Max(0f, Math.Min(1f, t));
            }
        }

        private static PointF TransformToBrushSpace(PointF p, Matrix m)
        {
            Matrix inv = m.Clone();
            if (!inv.IsInvertible)
                return p;
            inv.Invert();
            PointF[] pts = new[] { p };
            inv.TransformPoints(pts);
            return pts[0];
        }

        private static Color Average(Color[] colors)
        {
            if (colors == null || colors.Length == 0)
                return Color.Black;

            int a = 0, r = 0, g = 0, b = 0;
            for (int i = 0; i < colors.Length; i++)
            {
                a += colors[i].A;
                r += colors[i].R;
                g += colors[i].G;
                b += colors[i].B;
            }

            return Color.FromArgb(a / colors.Length, r / colors.Length, g / colors.Length, b / colors.Length);
        }

        private static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            int aa = (int)Math.Round(a.A + (b.A - a.A) * t);
            int rr = (int)Math.Round(a.R + (b.R - a.R) * t);
            int gg = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bb = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(aa, rr, gg, bb);
        }

        // the colour channels are mixed as light, not as stored numbers; the alpha is a coverage and is mixed as it is
        private static Color LerpLinear(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                MixLinear(a.R, b.R, t),
                MixLinear(a.G, b.G, t),
                MixLinear(a.B, b.B, t));
        }

        private static int MixLinear(int from, int to, float t)
        {
            double x = Math.Pow(from / 255.0, 2.2);
            double y = Math.Pow(to / 255.0, 2.2);
            double mixed = Math.Pow(x + (y - x) * t, 1.0 / 2.2);
            return (int)Math.Max(0, Math.Min(255, Math.Round(mixed * 255.0)));
        }
    }
}
