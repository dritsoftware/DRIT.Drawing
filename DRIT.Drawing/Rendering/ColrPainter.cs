using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Ttf.Tables;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Draws the paint graph of a glyph of a COLR version 1 font (Noto Color Emoji, the newer Segoe UI Emoji): layers of glyph outlines filled with
    /// solid colours and linear, radial and sweep gradients, moved by transforms and combined with the Porter-Duff and blend modes. The picture is
    /// made in a buffer of its own and handed over as a bitmap. The variable parts of the format (the delta sets of variable fonts) are not applied.
    /// Ref: OpenType spec, table COLR version 1.
    /// </summary>
    internal sealed class ColrPainter
    {
        private const int MaxDepth = 32;
        private const int MaxPaints = 20000;

        private readonly TtfColorTable _table;
        private readonly byte[] _d;
        private readonly Func<int, GraphicsPath?> _outline;
        private readonly Dictionary<int, GraphicsPath?> _outlines = new Dictionary<int, GraphicsPath?>();

        // the picture being made
        private int _width;
        private int _height;
        private uint _foreground;
        private int _paints;

        /// <param name="table">The colour table of the font.</param>
        /// <param name="outline">The outline of a glyph in font units with y pointing down (as the glyph rasterizer gives it).</param>
        internal ColrPainter(TtfColorTable table, Func<int, GraphicsPath?> outline)
        {
            _table = table;
            _d = table.ColrBytes;
            _outline = outline;
        }

        /// <summary>True when the glyph has a paint graph.</summary>
        internal bool HasPaint(int glyph) => _table.TryGetPaint(glyph, out _);

        /// <summary>
        /// Paints a glyph. The origin of the glyph is at (<paramref name="originX"/>, <paramref name="originY"/>) of the picture the method makes;
        /// <paramref name="left"/> and <paramref name="top"/> are where the corner of the picture lies relative to the origin of the glyph.
        /// </summary>
        /// <param name="glyph">The base glyph.</param>
        /// <param name="scale">Pixels per font unit.</param>
        /// <param name="fractionX">The part of a pixel the origin of the glyph is to the right of a whole pixel.</param>
        /// <param name="fractionY">The part of a pixel the origin is below a whole pixel.</param>
        /// <param name="foreground">The colour of the text (ARGB), for the paints that ask for it.</param>
        /// <param name="opacity">How much of the picture shows, 0 to 1 (the alpha of the brush).</param>
        /// <param name="left">The left edge of the picture relative to the glyph origin, in whole pixels.</param>
        /// <param name="top">The top edge of the picture relative to the glyph origin, in whole pixels.</param>
        /// <param name="fallbackBox">The box to draw in (font units: xMin, yMin, xMax, yMax) when the font has no clip box for the glyph.</param>
        internal Bitmap? Paint(int glyph, double scale, double fractionX, double fractionY, uint foreground, float opacity, int[] fallbackBox, out int left, out int top)
        {
            left = top = 0;
            if (!_table.TryGetPaint(glyph, out int paint) || scale <= 0)
                return null;

            if (!_table.TryGetClipBox(glyph, out int x0, out int y0, out int x1, out int y1))
            {
                x0 = fallbackBox[0]; y0 = fallbackBox[1]; x1 = fallbackBox[2]; y1 = fallbackBox[3];
            }
            // pixels relative to the glyph origin: x grows to the right, y grows down
            int minX = (int)Math.Floor(x0 * scale + fractionX) - 1;
            int maxX = (int)Math.Ceiling(x1 * scale + fractionX) + 1;
            int minY = (int)Math.Floor(-y1 * scale + fractionY) - 1;
            int maxY = (int)Math.Ceiling(-y0 * scale + fractionY) + 1;
            _width = maxX - minX;
            _height = maxY - minY;
            if (_width <= 0 || _height <= 0 || _width > 4096 || _height > 4096)
                return null;

            left = minX;
            top = minY;
            _foreground = foreground;
            _paints = 0;

            // font units (y up) to picture pixels
            var toPixels = new Affine(scale, 0, 0, -scale, fractionX - minX, fractionY - minY);
            var canvas = new Canvas(_width, _height);
            PaintGraph(paint, toPixels, null, canvas, 0, new HashSet<int>());
            return canvas.ToBitmap(opacity);
        }

        // ── The paint graph ──────────────────────────────────────────────────

        private void PaintGraph(int at, Affine t, float[]? clip, Canvas dst, int depth, HashSet<int> glyphsOpen)
        {
            if (depth > MaxDepth || ++_paints > MaxPaints || at <= 0 || at >= _d.Length)
                return;

            int format = _d[at];
            switch (format)
            {
                case 1: // PaintColrLayers
                {
                    int count = _d[at + 1];
                    long first = U32(at + 2);
                    int list = _table.LayerListOffset;
                    if (list == 0 || list + 4L > _d.Length)
                        return;
                    long total = U32(list);
                    for (int i = 0; i < count && first + i < total; i++)
                    {
                        long entry = list + 4 + 4 * (first + i);
                        if (entry + 4 > _d.Length)
                            return;
                        PaintGraph((int)(list + (long)U32((int)entry)), t, clip, dst, depth + 1, glyphsOpen);
                    }
                    return;
                }
                case 2:
                case 3: // PaintSolid
                    Fill(dst, clip, new SolidSource(Color(U16(at + 1), F2(at + 3))), t);
                    return;
                case 4:
                case 5: // PaintLinearGradient
                {
                    var line = ColorLine(at + (int)U24(at + 1), format == 5);
                    if (line == null) return;
                    Fill(dst, clip, new LinearSource(line, S16(at + 4), S16(at + 6), S16(at + 8), S16(at + 10), S16(at + 12), S16(at + 14)), t);
                    return;
                }
                case 6:
                case 7: // PaintRadialGradient
                {
                    var line = ColorLine(at + (int)U24(at + 1), format == 7);
                    if (line == null) return;
                    Fill(dst, clip, new RadialSource(line, S16(at + 4), S16(at + 6), U16(at + 8), S16(at + 10), S16(at + 12), U16(at + 14)), t);
                    return;
                }
                case 8:
                case 9: // PaintSweepGradient
                {
                    var line = ColorLine(at + (int)U24(at + 1), format == 9);
                    if (line == null) return;
                    Fill(dst, clip, new SweepSource(line, S16(at + 4), S16(at + 6), F2(at + 8) * 180.0, F2(at + 10) * 180.0), t);
                    return;
                }
                case 10: // PaintGlyph: the outline clips what the child paints
                {
                    int glyph = U16(at + 4);
                    float[]? mask = Mask(glyph, t);
                    if (mask == null)
                        return;
                    if (clip != null)
                        for (int i = 0; i < mask.Length; i++)
                            mask[i] *= clip[i];
                    PaintGraph(at + (int)U24(at + 1), t, mask, dst, depth + 1, glyphsOpen);
                    return;
                }
                case 11: // PaintColrGlyph: the paint graph of another base glyph
                {
                    int glyph = U16(at + 1);
                    if (!glyphsOpen.Add(glyph))
                        return;
                    if (_table.TryGetPaint(glyph, out int other))
                        PaintGraph(other, t, clip, dst, depth + 1, glyphsOpen);
                    glyphsOpen.Remove(glyph);
                    return;
                }
                case 12:
                case 13: // PaintTransform
                {
                    int m = at + (int)U24(at + 4);
                    if (m + 24 > _d.Length) return;
                    var matrix = new Affine(Fixed(m), Fixed(m + 4), Fixed(m + 8), Fixed(m + 12), Fixed(m + 16), Fixed(m + 20));
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(matrix), clip, dst, depth + 1, glyphsOpen);
                    return;
                }
                case 14:
                case 15: // PaintTranslate
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Affine.Translate(S16(at + 4), S16(at + 6))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 16:
                case 17: // PaintScale
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Affine.Scale(F2(at + 4), F2(at + 6))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 18:
                case 19: // PaintScaleAroundCenter
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Around(Affine.Scale(F2(at + 4), F2(at + 6)), S16(at + 8), S16(at + 10))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 20:
                case 21: // PaintScaleUniform
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Affine.Scale(F2(at + 4), F2(at + 4))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 22:
                case 23: // PaintScaleUniformAroundCenter
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Around(Affine.Scale(F2(at + 4), F2(at + 4)), S16(at + 6), S16(at + 8))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 24:
                case 25: // PaintRotate
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Affine.Rotate(F2(at + 4) * Math.PI)), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 26:
                case 27: // PaintRotateAroundCenter
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Around(Affine.Rotate(F2(at + 4) * Math.PI), S16(at + 6), S16(at + 8))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 28:
                case 29: // PaintSkew
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Affine.Skew(F2(at + 4) * Math.PI, F2(at + 6) * Math.PI)), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 30:
                case 31: // PaintSkewAroundCenter
                    PaintGraph(at + (int)U24(at + 1), t.Multiply(Around(Affine.Skew(F2(at + 4) * Math.PI, F2(at + 6) * Math.PI), S16(at + 8), S16(at + 10))), clip, dst, depth + 1, glyphsOpen);
                    return;
                case 32: // PaintComposite: the source is combined with the backdrop, and the result is drawn through the clip
                {
                    int mode = _d[at + 4];
                    var backdrop = new Canvas(_width, _height);
                    var source = new Canvas(_width, _height);
                    PaintGraph(at + (int)U24(at + 5), t, null, backdrop, depth + 1, glyphsOpen);
                    PaintGraph(at + (int)U24(at + 1), t, null, source, depth + 1, glyphsOpen);
                    backdrop.Combine(source, mode);
                    dst.DrawOver(backdrop, clip);
                    return;
                }
            }
        }

        private static Affine Around(Affine m, double cx, double cy)
            => Affine.Translate(cx, cy).Multiply(m).Multiply(Affine.Translate(-cx, -cy));

        // The coverage of a glyph outline in the picture, 0 to 1 per pixel.
        private float[]? Mask(int glyph, Affine toPixels)
        {
            if (!_outlines.TryGetValue(glyph, out GraphicsPath? outline))
                _outlines[glyph] = outline = _outline(glyph);
            if (outline == null || outline.PointCount == 0)
                return null;

            // the outline has y pointing down, the transform expects y up
            Affine m = toPixels.Multiply(Affine.Scale(1, -1));
            using var path = outline.Clone();
            using (var matrix = new Matrix((float)m.A, (float)m.B, (float)m.C, (float)m.D, (float)m.E, (float)m.F))
                path.Transform(matrix);

            using var target = new Bitmap(_width, _height, PixelFormat.Format32bppPArgb);
            using (var white = new SolidBrush(Colors.Color.White))
                Rasterizer.FillPath(target, path, white, null, FillMode.Winding, null, SmoothingMode.AntiAlias, CompositingMode.SourceOver, InterpolationMode.Bilinear);

            var data = target.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var bytes = new byte[Math.Abs(data.Stride) * _height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                var mask = new float[_width * _height];
                for (int y = 0; y < _height; y++)
                    for (int x = 0; x < _width; x++)
                        mask[y * _width + x] = bytes[y * data.Stride + 4 * x + 3] / 255f;
                return mask;
            }
            finally
            {
                target.UnlockBits(data);
            }
        }

        // ── Colours ──────────────────────────────────────────────────────────

        private RgbaColor Color(int paletteIndex, double alpha)
        {
            uint argb;
            if (paletteIndex == TtfColorTable.ForegroundColor || !_table.TryGetColor(paletteIndex, out argb))
                argb = _foreground;
            return new RgbaColor(
                (argb >> 16 & 0xFF) / 255f, (argb >> 8 & 0xFF) / 255f, (argb & 0xFF) / 255f,
                (float)(Math.Max(0, Math.Min(1, alpha)) * (argb >> 24) / 255.0));
        }

        private ColorLineData? ColorLine(int at, bool variable)
        {
            if (at <= 0 || at + 3 > _d.Length)
                return null;
            int extend = _d[at];
            int count = U16(at + 1);
            int size = variable ? 10 : 6;
            if (count == 0 || at + 3 + (long)size * count > _d.Length)
                return null;
            var stops = new List<(double Offset, RgbaColor Color)>(count);
            for (int i = 0; i < count; i++)
            {
                int s = at + 3 + size * i;
                stops.Add((F2(s), Color(U16(s + 2), F2(s + 4))));
            }
            stops.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            return new ColorLineData(extend, stops.ToArray());
        }

        // ── Painting a source through a mask ─────────────────────────────────

        private void Fill(Canvas dst, float[]? mask, ISource source, Affine toPixels)
        {
            if (!toPixels.TryInvert(out Affine back))
                return;
            source.Prepare();
            for (int y = 0; y < _height; y++)
                for (int x = 0; x < _width; x++)
                {
                    int i = y * _width + x;
                    float k = mask == null ? 1f : mask[i];
                    if (k <= 0f)
                        continue;
                    // the centre of the pixel in font units
                    back.Apply(x + 0.5, y + 0.5, out double fx, out double fy);
                    if (!source.Sample(fx, fy, out RgbaColor c))
                        continue;
                    dst.SrcOver(i, c, k);
                }
        }

        // ── Reading the table ────────────────────────────────────────────────

        private int U16(int at) => _d[at] << 8 | _d[at + 1];

        private int S16(int at) => (short)(_d[at] << 8 | _d[at + 1]);

        private uint U24(int at) => (uint)(_d[at] << 16 | _d[at + 1] << 8 | _d[at + 2]);

        private uint U32(int at) => (uint)(_d[at] << 24 | _d[at + 1] << 16 | _d[at + 2] << 8 | _d[at + 3]);

        private double F2(int at) => S16(at) / 16384.0;

        private double Fixed(int at) => (int)U32(at) / 65536.0;

        // ── Affine maps ──────────────────────────────────────────────────────

        // x' = a x + c y + e,  y' = b x + d y + f
        private readonly struct Affine
        {
            internal readonly double A, B, C, D, E, F;

            internal Affine(double a, double b, double c, double d, double e, double f)
            {
                A = a; B = b; C = c; D = d; E = e; F = f;
            }

            // the map that applies <paramref name="inner"/> first, then this one
            internal Affine Multiply(Affine inner) => new Affine(
                A * inner.A + C * inner.B, B * inner.A + D * inner.B,
                A * inner.C + C * inner.D, B * inner.C + D * inner.D,
                A * inner.E + C * inner.F + E, B * inner.E + D * inner.F + F);

            internal static Affine Translate(double dx, double dy) => new Affine(1, 0, 0, 1, dx, dy);

            internal static Affine Scale(double sx, double sy) => new Affine(sx, 0, 0, sy, 0, 0);

            // counter-clockwise with y pointing up
            internal static Affine Rotate(double radians) => new Affine(Math.Cos(radians), Math.Sin(radians), -Math.Sin(radians), Math.Cos(radians), 0, 0);

            internal static Affine Skew(double xAngle, double yAngle) => new Affine(1, Math.Tan(yAngle), -Math.Tan(xAngle), 1, 0, 0);

            internal void Apply(double x, double y, out double ox, out double oy)
            {
                ox = A * x + C * y + E;
                oy = B * x + D * y + F;
            }

            internal bool TryInvert(out Affine inverse)
            {
                double det = A * D - B * C;
                if (Math.Abs(det) < 1e-12)
                {
                    inverse = default;
                    return false;
                }
                inverse = new Affine(D / det, -B / det, -C / det, A / det,
                                     (C * F - D * E) / det, (B * E - A * F) / det);
                return true;
            }
        }

        // ── Colour lines and the sources built on them ───────────────────────

        private readonly struct RgbaColor
        {
            internal readonly float R, G, B, A;

            internal RgbaColor(float r, float g, float b, float a)
            {
                R = r; G = g; B = b; A = a;
            }
        }

        private sealed class ColorLineData
        {
            private readonly int _extend;
            private readonly (double Offset, RgbaColor Color)[] _stops;

            internal ColorLineData(int extend, (double, RgbaColor)[] stops)
            {
                _extend = extend;
                _stops = stops;
            }

            // the colour at a position along the line; 0 is pad, 1 repeat, 2 reflect
            internal RgbaColor At(double t)
            {
                if (double.IsNaN(t) || double.IsInfinity(t))
                    t = 0;
                double first = _stops[0].Offset, last = _stops[_stops.Length - 1].Offset;
                if (_extend != 0 && last > first)
                {
                    double length = last - first;
                    double p = (t - first) / length;
                    p -= Math.Floor(p);
                    if (_extend == 2)
                    {
                        double q = (t - first) / length;
                        double m = q - 2 * Math.Floor(q / 2);
                        p = m <= 1 ? m : 2 - m;
                    }
                    t = first + p * length;
                }

                if (t <= first) return _stops[0].Color;
                if (t >= last) return _stops[_stops.Length - 1].Color;
                for (int i = 1; i < _stops.Length; i++)
                {
                    if (t > _stops[i].Offset)
                        continue;
                    var a = _stops[i - 1];
                    var b = _stops[i];
                    double span = b.Offset - a.Offset;
                    float f = span <= 0 ? 1f : (float)((t - a.Offset) / span);
                    return new RgbaColor(
                        a.Color.R + (b.Color.R - a.Color.R) * f, a.Color.G + (b.Color.G - a.Color.G) * f,
                        a.Color.B + (b.Color.B - a.Color.B) * f, a.Color.A + (b.Color.A - a.Color.A) * f);
                }
                return _stops[_stops.Length - 1].Color;
            }
        }

        private interface ISource
        {
            void Prepare();

            bool Sample(double x, double y, out RgbaColor color);
        }

        private sealed class SolidSource : ISource
        {
            private readonly RgbaColor _color;

            internal SolidSource(RgbaColor color) { _color = color; }

            public void Prepare() { }

            public bool Sample(double x, double y, out RgbaColor color)
            {
                color = _color;
                return true;
            }
        }

        private sealed class LinearSource : ISource
        {
            private readonly ColorLineData _line;
            private readonly double _x0, _y0, _x1, _y1, _x2, _y2;
            private double _dx, _dy, _lengthSquared;

            internal LinearSource(ColorLineData line, double x0, double y0, double x1, double y1, double x2, double y2)
            {
                _line = line;
                _x0 = x0; _y0 = y0; _x1 = x1; _y1 = y1; _x2 = x2; _y2 = y2;
            }

            public void Prepare()
            {
                // the gradient runs along the projection of (p1 - p0) on the perpendicular to (p2 - p0)
                double ax = _x1 - _x0, ay = _y1 - _y0;
                double px = _y2 - _y0, py = -(_x2 - _x0);
                double pp = px * px + py * py;
                if (pp < 1e-12)
                {
                    _dx = ax; _dy = ay;
                }
                else
                {
                    double k = (ax * px + ay * py) / pp;
                    _dx = px * k; _dy = py * k;
                }
                _lengthSquared = _dx * _dx + _dy * _dy;
            }

            public bool Sample(double x, double y, out RgbaColor color)
            {
                color = default;
                if (_lengthSquared < 1e-12)
                    return false;
                double t = ((x - _x0) * _dx + (y - _y0) * _dy) / _lengthSquared;
                color = _line.At(t);
                return true;
            }
        }

        private sealed class RadialSource : ISource
        {
            private readonly ColorLineData _line;
            private readonly double _x0, _y0, _r0, _x1, _y1, _r1;

            internal RadialSource(ColorLineData line, double x0, double y0, double r0, double x1, double y1, double r1)
            {
                _line = line;
                _x0 = x0; _y0 = y0; _r0 = r0; _x1 = x1; _y1 = y1; _r1 = r1;
            }

            public void Prepare() { }

            public bool Sample(double x, double y, out RgbaColor color)
            {
                color = default;
                // the largest s for which the point lies on the circle that is s of the way from the first circle to the second
                double cdx = _x1 - _x0, cdy = _y1 - _y0, dr = _r1 - _r0;
                double pdx = x - _x0, pdy = y - _y0;
                double a = cdx * cdx + cdy * cdy - dr * dr;
                double b = pdx * cdx + pdy * cdy + _r0 * dr;
                double c = pdx * pdx + pdy * pdy - _r0 * _r0;

                double s;
                if (Math.Abs(a) < 1e-9)
                {
                    if (Math.Abs(b) < 1e-12)
                        return false;
                    s = c / (2 * b);
                    if (_r0 + s * dr < 0)
                        return false;
                }
                else
                {
                    double disc = b * b - a * c;
                    if (disc < 0)
                        return false;
                    double root = Math.Sqrt(disc);
                    double s1 = (b + root) / a, s2 = (b - root) / a;
                    double hi = Math.Max(s1, s2), lo = Math.Min(s1, s2);
                    if (_r0 + hi * dr >= 0) s = hi;
                    else if (_r0 + lo * dr >= 0) s = lo;
                    else return false;
                }
                color = _line.At(s);
                return true;
            }
        }

        private sealed class SweepSource : ISource
        {
            private readonly ColorLineData _line;
            private readonly double _cx, _cy, _start, _end;

            internal SweepSource(ColorLineData line, double cx, double cy, double startDegrees, double endDegrees)
            {
                _line = line;
                _cx = cx; _cy = cy; _start = startDegrees; _end = endDegrees;
            }

            public void Prepare() { }

            public bool Sample(double x, double y, out RgbaColor color)
            {
                color = default;
                double span = _end - _start;
                if (Math.Abs(span) < 1e-9)
                    return false;
                double angle = Math.Atan2(y - _cy, x - _cx) * 180.0 / Math.PI;
                double relative = angle - _start;
                relative -= 360.0 * Math.Floor(relative / 360.0);
                color = _line.At(relative / span);
                return true;
            }
        }

        // ── The picture ──────────────────────────────────────────────────────

        // premultiplied red, green, blue and alpha per pixel
        private sealed class Canvas
        {
            private readonly int _w, _h;
            private readonly float[] _p;

            internal Canvas(int w, int h)
            {
                _w = w; _h = h;
                _p = new float[w * h * 4];
            }

            internal void SrcOver(int pixel, RgbaColor c, float coverage)
            {
                float a = c.A * coverage;
                if (a <= 0f)
                    return;
                int i = pixel * 4;
                float keep = 1f - a;
                _p[i] = c.R * a + _p[i] * keep;
                _p[i + 1] = c.G * a + _p[i + 1] * keep;
                _p[i + 2] = c.B * a + _p[i + 2] * keep;
                _p[i + 3] = a + _p[i + 3] * keep;
            }

            // draws a finished group over this picture through a mask
            internal void DrawOver(Canvas group, float[]? mask)
            {
                for (int pixel = 0; pixel < _w * _h; pixel++)
                {
                    float k = mask == null ? 1f : mask[pixel];
                    if (k <= 0f)
                        continue;
                    int i = pixel * 4;
                    float sa = group._p[i + 3] * k;
                    if (sa <= 0f)
                        continue;
                    float keep = 1f - sa;
                    _p[i] = group._p[i] * k + _p[i] * keep;
                    _p[i + 1] = group._p[i + 1] * k + _p[i + 1] * keep;
                    _p[i + 2] = group._p[i + 2] * k + _p[i + 2] * keep;
                    _p[i + 3] = sa + _p[i + 3] * keep;
                }
            }

            // this picture is the backdrop; the result of source-over-backdrop with the mode replaces it
            internal void Combine(Canvas source, int mode)
            {
                for (int pixel = 0; pixel < _w * _h; pixel++)
                {
                    int i = pixel * 4;
                    CompositeModes.Apply(mode, source._p, _p, i);
                }
            }

            internal Bitmap ToBitmap(float opacity)
            {
                var bitmap = new Bitmap(_w, _h, PixelFormat.Format32bppPArgb);
                var data = bitmap.LockBits(new Rectangle(0, 0, _w, _h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var bytes = new byte[Math.Abs(data.Stride) * _h];
                    for (int y = 0; y < _h; y++)
                        for (int x = 0; x < _w; x++)
                        {
                            int s = (y * _w + x) * 4;
                            int o = y * data.Stride + 4 * x;
                            float a = Clamp(_p[s + 3]);
                            bytes[o] = (byte)Math.Round(Math.Min(Clamp(_p[s + 2]), a) * opacity * 255f);
                            bytes[o + 1] = (byte)Math.Round(Math.Min(Clamp(_p[s + 1]), a) * opacity * 255f);
                            bytes[o + 2] = (byte)Math.Round(Math.Min(Clamp(_p[s]), a) * opacity * 255f);
                            bytes[o + 3] = (byte)Math.Round(a * opacity * 255f);
                        }
                    Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
                return bitmap;
            }

            private static float Clamp(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        }

        // ── Compositing modes (the Porter-Duff operators and the blend modes) ─

        private static class CompositeModes
        {
            // s and b hold premultiplied colours; the result replaces the backdrop at index i
            internal static void Apply(int mode, float[] s, float[] b, int i)
            {
                float sa = s[i + 3], ba = b[i + 3];
                float sr = s[i], sg = s[i + 1], sb = s[i + 2];
                float br = b[i], bg = b[i + 1], bb = b[i + 2];
                float r, g, bl, a;

                switch (mode)
                {
                    case 0: r = g = bl = a = 0; break; // clear
                    case 1: r = sr; g = sg; bl = sb; a = sa; break; // source
                    case 2: return; // destination
                    case 3: r = sr + br * (1 - sa); g = sg + bg * (1 - sa); bl = sb + bb * (1 - sa); a = sa + ba * (1 - sa); break; // source over
                    case 4: r = br + sr * (1 - ba); g = bg + sg * (1 - ba); bl = bb + sb * (1 - ba); a = ba + sa * (1 - ba); break; // destination over
                    case 5: r = sr * ba; g = sg * ba; bl = sb * ba; a = sa * ba; break; // source in
                    case 6: r = br * sa; g = bg * sa; bl = bb * sa; a = ba * sa; break; // destination in
                    case 7: r = sr * (1 - ba); g = sg * (1 - ba); bl = sb * (1 - ba); a = sa * (1 - ba); break; // source out
                    case 8: r = br * (1 - sa); g = bg * (1 - sa); bl = bb * (1 - sa); a = ba * (1 - sa); break; // destination out
                    case 9: r = sr * ba + br * (1 - sa); g = sg * ba + bg * (1 - sa); bl = sb * ba + bb * (1 - sa); a = ba; break; // source atop
                    case 10: r = br * sa + sr * (1 - ba); g = bg * sa + sg * (1 - ba); bl = bb * sa + sb * (1 - ba); a = sa; break; // destination atop
                    case 11: r = sr * (1 - ba) + br * (1 - sa); g = sg * (1 - ba) + bg * (1 - sa); bl = sb * (1 - ba) + bb * (1 - sa); a = sa * (1 - ba) + ba * (1 - sa); break; // xor
                    case 12: r = Math.Min(1f, sr + br); g = Math.Min(1f, sg + bg); bl = Math.Min(1f, sb + bb); a = Math.Min(1f, sa + ba); break; // plus
                    default:
                    {
                        // the blend modes: the colours are mixed where both pictures have paint
                        float[] cs = Unpremultiply(sr, sg, sb, sa), cb = Unpremultiply(br, bg, bb, ba);
                        float[] mixed = Blend(mode, cb, cs);
                        float both = sa * ba;
                        r = sr * (1 - ba) + br * (1 - sa) + both * mixed[0];
                        g = sg * (1 - ba) + bg * (1 - sa) + both * mixed[1];
                        bl = sb * (1 - ba) + bb * (1 - sa) + both * mixed[2];
                        a = sa + ba - both;
                        break;
                    }
                }
                b[i] = r; b[i + 1] = g; b[i + 2] = bl; b[i + 3] = a;
            }

            private static float[] Unpremultiply(float r, float g, float b, float a)
                => a <= 0f ? new float[3] : new[] { Math.Min(1f, r / a), Math.Min(1f, g / a), Math.Min(1f, b / a) };

            private static float[] Blend(int mode, float[] cb, float[] cs)
            {
                switch (mode)
                {
                    case 24: return SetLum(SetSat(cs, Sat(cb)), Lum(cb));    // hue
                    case 25: return SetLum(SetSat(cb, Sat(cs)), Lum(cb));    // saturation
                    case 26: return SetLum(cs, Lum(cb));                     // color
                    case 27: return SetLum(cb, Lum(cs));                     // luminosity
                }
                var result = new float[3];
                for (int k = 0; k < 3; k++)
                    result[k] = Separable(mode, cb[k], cs[k]);
                return result;
            }

            private static float Separable(int mode, float b, float s)
            {
                switch (mode)
                {
                    case 13: return b + s - b * s;                                // screen
                    case 14: return HardLight(s, b);                              // overlay
                    case 15: return Math.Min(b, s);                               // darken
                    case 16: return Math.Max(b, s);                               // lighten
                    case 17: return b <= 0f ? 0f : s >= 1f ? 1f : Math.Min(1f, b / (1f - s)); // color dodge
                    case 18: return b >= 1f ? 1f : s <= 0f ? 0f : 1f - Math.Min(1f, (1f - b) / s); // color burn
                    case 19: return HardLight(b, s);                              // hard light
                    case 20:                                                      // soft light
                    {
                        if (s <= 0.5f)
                            return b - (1f - 2f * s) * b * (1f - b);
                        float d = b <= 0.25f ? ((16f * b - 12f) * b + 4f) * b : (float)Math.Sqrt(b);
                        return b + (2f * s - 1f) * (d - b);
                    }
                    case 21: return Math.Abs(b - s);                              // difference
                    case 22: return b + s - 2f * b * s;                           // exclusion
                    case 23: return b * s;                                        // multiply
                    default: return s;
                }
            }

            private static float HardLight(float b, float s)
                => s <= 0.5f ? b * 2f * s : b + (2f * s - 1f) - b * (2f * s - 1f);

            private static float Lum(float[] c) => 0.3f * c[0] + 0.59f * c[1] + 0.11f * c[2];

            private static float Sat(float[] c) => Math.Max(c[0], Math.Max(c[1], c[2])) - Math.Min(c[0], Math.Min(c[1], c[2]));

            private static float[] ClipColor(float[] c)
            {
                float l = Lum(c);
                float n = Math.Min(c[0], Math.Min(c[1], c[2]));
                float x = Math.Max(c[0], Math.Max(c[1], c[2]));
                var r = (float[])c.Clone();
                if (n < 0f)
                    for (int k = 0; k < 3; k++) r[k] = l + (r[k] - l) * l / (l - n);
                if (x > 1f)
                    for (int k = 0; k < 3; k++) r[k] = l + (r[k] - l) * (1f - l) / (x - l);
                return r;
            }

            private static float[] SetLum(float[] c, float l)
            {
                float d = l - Lum(c);
                return ClipColor(new[] { c[0] + d, c[1] + d, c[2] + d });
            }

            private static float[] SetSat(float[] c, float s)
            {
                int max = 0, min = 0;
                for (int k = 1; k < 3; k++)
                {
                    if (c[k] > c[max]) max = k;
                    if (c[k] < c[min]) min = k;
                }
                var r = new float[3];
                if (max == min)
                    return r;
                int mid = 3 - max - min;
                if (c[max] > c[min])
                {
                    r[mid] = (c[mid] - c[min]) * s / (c[max] - c[min]);
                    r[max] = s;
                }
                return r;
            }
        }
    }
}
