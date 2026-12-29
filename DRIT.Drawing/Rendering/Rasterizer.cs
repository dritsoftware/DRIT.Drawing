using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    internal static partial class Rasterizer
    {
        public static void FillPath(
            Bitmap target,
            GraphicsPath path,
            Brush brush,
            Matrix? transform,
            FillMode fillMode,
            Rectangle? clip,
            SmoothingMode smoothingMode,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (brush == null) throw new ArgumentNullException(nameof(brush));

            bool aa = smoothingMode == SmoothingMode.AntiAlias || smoothingMode == SmoothingMode.HighQuality;
            if (aa)
            {
                FillPathAntialiased(target, path, brush, transform, fillMode, clip, compositingMode, interpolationMode);
                return;
            }

            GraphicsPath effectivePath = path.Clone();
            if (transform != null)
                effectivePath.Transform(transform);

            Brush deviceBrush = BrushInDeviceSpace(brush, transform);
            try
            {
                FillPathCore(target, effectivePath, deviceBrush, fillMode, clip, compositingMode, interpolationMode);
            }
            finally
            {
                if (!ReferenceEquals(deviceBrush, brush))
                    deviceBrush.Dispose();
            }
        }

        public static void DrawPath(
            Bitmap target,
            GraphicsPath path,
            Pens.Pen pen,
            Matrix? transform,
            Rectangle? clip,
            SmoothingMode smoothingMode,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            // Pen width, dashes and caps are measured in world units, so the stroke is built before the
            // transform is applied: a scaled transform then scales the pen with the geometry. The flatness
            // and the one-pixel minimum width are device quantities and are converted to world units.
            float maxScale = MaxScale(transform);

            // An inset pen strokes the inside of closed figures: move them inwards by half the width and stroke centred.
            GraphicsPath? insetPath = null;
            Pens.Pen? centred = null;
            // A pen that GDI+ draws as a one-pixel line (aliased, at most 1.5 pixels wide) is drawn centred whatever its alignment.
            bool thinAliased = smoothingMode != SmoothingMode.AntiAlias && smoothingMode != SmoothingMode.HighQuality
                && pen.Width * maxScale <= ThinLineRasterizer.MaxThinWidth;
            if (InsetStroke.Applies(pen) && !thinAliased)
            {
                insetPath = InsetStroke.Offset(path, pen.Width);
                centred = pen.Clone();
                centred.Alignment = PenAlignment.Center;
                path = insetPath;
                pen = centred;
            }

            try
            {
                DrawPathCentred(target, path, pen, transform, clip, smoothingMode, compositingMode, interpolationMode, maxScale);
            }
            finally
            {
                insetPath?.Dispose();
                centred?.Dispose();
            }
        }

        private static void DrawPathCentred(
            Bitmap target,
            GraphicsPath path,
            Pens.Pen pen,
            Matrix? transform,
            Rectangle? clip,
            SmoothingMode smoothingMode,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode,
            float maxScale)
        {
            // Without antialiasing GDI+ draws a pen up to 1.5 device pixels wide as a one-pixel line, not as a polygon.
            bool aliased = smoothingMode != SmoothingMode.AntiAlias && smoothingMode != SmoothingMode.HighQuality;
            if (aliased && ThinLineRasterizer.Applies(pen, maxScale))
            {
                ThinLineRasterizer.Draw(target, path, pen, transform, clip, compositingMode, interpolationMode);
                return;
            }

            GraphicsPath widened = StrokeExpander.Expand(path, pen, null, 0.25f / maxScale, 0.5f / maxScale);
            FillPath(target, widened, pen.Brush, transform, FillMode.Winding, clip, smoothingMode, compositingMode, interpolationMode);
        }

        /// <summary>The largest factor by which <paramref name="transform"/> stretches a vector.</summary>
        private static float MaxScale(Matrix? transform)
        {
            if (transform == null || transform.IsIdentity)
                return 1f;

            float[] m = transform.Elements;
            float sx = (float)Math.Sqrt(m[0] * m[0] + m[1] * m[1]);
            float sy = (float)Math.Sqrt(m[2] * m[2] + m[3] * m[3]);
            float scale = Math.Max(sx, sy);
            return scale > 1e-6f && !float.IsNaN(scale) && !float.IsInfinity(scale) ? scale : 1f;
        }

        /// <summary>
        /// Brushes live in world space, like the geometry they fill. Returns a copy of a gradient or
        /// texture brush whose transform also applies <paramref name="toDevice"/>, or the brush itself
        /// when nothing has to change. A returned copy must be disposed by the caller.
        /// </summary>
        internal static Brush BrushInDeviceSpace(Brush brush, Matrix? toDevice)
        {
            // a brush that holds a scene is drawn at the resolution of the surface
            if (brush is TextureBrush sceneBrush && sceneBrush.Scene != null)
                return sceneBrush.ToDeviceBrush(toDevice);

            if (toDevice == null || toDevice.IsIdentity)
                return brush;

            switch (brush)
            {
                case LinearGradientBrush _:
                case PathGradientBrush _:
                case RadialGradientBrush _:
                case TextureBrush _:
                    Brush copy = brush.Clone();
                    switch (copy)
                    {
                        case LinearGradientBrush linear: linear.MultiplyTransform(toDevice, MatrixOrder.Append); break;
                        case PathGradientBrush radial: radial.MultiplyTransform(toDevice, MatrixOrder.Append); break;
                        case RadialGradientBrush ellipse: ellipse.MultiplyTransform(toDevice, MatrixOrder.Append); break;
                        case TextureBrush texture: texture.MultiplyTransform(toDevice, MatrixOrder.Append); break;
                    }
                    return copy;
                default:
                    return brush;
            }
        }

        private static int ClampToInt(double value, int minimum, int maximum)
            => (int)Math.Max(minimum, Math.Min(maximum, value));

        /// <summary>The number of coverage samples of an anti-aliased pixel across and down; GDI+ takes 8 by 4, so a pixel has 33 levels of coverage.</summary>
        internal const int SamplesAcross = 8, SamplesDown = 4;

        private static void FillPathAntialiased(
            Bitmap target,
            GraphicsPath path,
            Brush brush,
            Matrix? transform,
            FillMode fillMode,
            Rectangle? clip,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            // A solid colour does not depend on where an area sits in the bitmap, so the work can be limited to
            // the pixels the path can touch (a page-sized bitmap per path is very slow for a page of many paths).
            // Any other brush samples by bitmap position and keeps the whole bitmap.
            Rectangle clipRect = ClipToBounds(clip, target.Width, target.Height);
            Rectangle area = new Rectangle(0, 0, target.Width, target.Height);
            if (brush is SolidBrush && compositingMode == CompositingMode.SourceOver)
            {
                RectangleF bounds = path.GetBounds(transform);
                if (float.IsNaN(bounds.Left) || float.IsNaN(bounds.Top) || float.IsNaN(bounds.Right) || float.IsNaN(bounds.Bottom))
                    return;

                // Clamp before converting: bounds beyond the int range (huge viewBoxes, extreme zoom) must
                // still cover the clip instead of wrapping around and drawing nothing.
                int left = ClampToInt(Math.Floor((double)bounds.Left) - 2, clipRect.X, clipRect.Right);
                int top = ClampToInt(Math.Floor((double)bounds.Top) - 2, clipRect.Y, clipRect.Bottom);
                int right = ClampToInt(Math.Ceiling((double)bounds.Right) + 2, clipRect.X, clipRect.Right);
                int bottom = ClampToInt(Math.Ceiling((double)bounds.Bottom) + 2, clipRect.Y, clipRect.Bottom);
                if (right <= left || bottom <= top)
                    return;

                clipRect = new Rectangle(left, top, right - left, bottom - top);
                area = clipRect;
            }

            if (clipRect.Width <= 0 || clipRect.Height <= 0)
                return;

            // The coverage of a pixel is the number of 8 by 4 sample points inside the shape, as in GDI+. A sample is inside when the
            // shape covers it from its left edge (included) to its right edge (excluded), likewise from the top. The path goes to a grid
            // where the samples are the whole numbers: the world transform first, then the scaling, then the shift to the area. (The
            // scanline walk reads an edge half a unit below the whole number, hence the added 0.5.)
            GraphicsPath hiPath = path.Clone();
            var toSamples = transform != null ? transform.Clone() : new Matrix();
            toSamples.Scale(SamplesAcross, SamplesDown, MatrixOrder.Append);
            toSamples.Translate(-area.X * (float)SamplesAcross, -area.Y * (float)SamplesDown + 0.5f, MatrixOrder.Append);
            hiPath.Transform(toSamples);

            Brush deviceBrush = BrushInDeviceSpace(brush, transform);
            try
            {
                List<EdgeSeed> seeds = EdgeBuilder.Build(hiPath, 0.25f);
                var counts = new int[clipRect.Width];
                int row = clipRect.Y;

                void Flush(int upTo)
                {
                    for (; row < upTo; row++)
                    {
                        for (int i = 0; i < counts.Length; i++)
                        {
                            int count = counts[i];
                            if (count == 0)
                            {
                                // nothing of the shape is here; a mode that copies (not blends) still writes the transparent pixel
                                if (compositingMode != CompositingMode.SourceOver)
                                    PixelCompositor.BlendPixel(target, clipRect.X + i, row, Color.FromArgb(0, 0, 0, 0), compositingMode);
                                continue;
                            }

                            counts[i] = 0;
                            Color src = BrushSampler.Sample(deviceBrush, clipRect.X + i + 0.5f, row + 0.5f, interpolationMode);
                            int alpha = (src.A * count + SamplesAcross * SamplesDown / 2) / (SamplesAcross * SamplesDown);
                            PixelCompositor.BlendPixel(target, clipRect.X + i, row, Color.FromArgb(alpha, src.R, src.G, src.B), compositingMode);
                        }
                    }
                }

                var samples = new Rectangle(
                    (clipRect.X - area.X) * SamplesAcross, (clipRect.Y - area.Y) * SamplesDown,
                    clipRect.Width * SamplesAcross, clipRect.Height * SamplesDown);
                ScanSpans(seeds, fillMode, samples, (hy, spans) =>
                {
                    int deviceRow = area.Y + (hy / SamplesDown);
                    if (deviceRow > row) Flush(deviceRow);
                    var list = spans.Spans;
                    for (int s = 0; s < list.Count; s++)
                    {
                        // the samples of the span, counted for each pixel they fall in
                        int first = list[s].X0 - samples.X, last = list[s].X1 - samples.X;
                        for (int p = first / SamplesAcross; p <= last / SamplesAcross; p++)
                        {
                            int from = Math.Max(first, p * SamplesAcross), to = Math.Min(last, p * SamplesAcross + SamplesAcross - 1);
                            counts[p] += to - from + 1;
                        }
                    }
                });
                Flush(clipRect.Bottom);
            }
            finally
            {
                hiPath.Dispose();
                if (!ReferenceEquals(deviceBrush, brush))
                    deviceBrush.Dispose();
            }
        }

        private static void FillPathCore(
            Bitmap target,
            GraphicsPath path,
            Brush brush,
            FillMode fillMode,
            Rectangle? clip,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            List<EdgeSeed> seeds = EdgeBuilder.Build(path, 0.25f);
            if (seeds.Count == 0)
                return;

            Rectangle clipRect = ClipToBounds(clip, target.Width, target.Height);
            ScanSpans(seeds, fillMode, clipRect, (y, spans) => DrawSpans(target, y, spans, brush, compositingMode, interpolationMode));
        }

        /// <summary>
        /// Walks the edges of a shape scanline by scanline inside <paramref name="clipRect"/> and gives each scanline its spans of
        /// covered samples: the sample (x, y) is covered from the left edge of a span to just before its right edge, and an edge is read
        /// at the middle of the scanline.
        /// </summary>
        private static void ScanSpans(List<EdgeSeed> seeds, FillMode fillMode, Rectangle clipRect, Action<int, ScanlineBuffer> emit)
        {
            if (seeds.Count == 0)
                return;

            int minY = int.MaxValue;
            int maxYEx = int.MinValue;
            var buckets = new Dictionary<int, List<ActiveEdge>>();

            for (int i = 0; i < seeds.Count; i++)
            {
                EdgeSeed seed = seeds[i];
                if (!buckets.TryGetValue(seed.YStart, out List<ActiveEdge>? list))
                {
                    list = new List<ActiveEdge>();
                    buckets[seed.YStart] = list;
                }

                list.Add(seed.Edge);
                if (seed.YStart < minY) minY = seed.YStart;
                if (seed.Edge.YMaxExclusive > maxYEx) maxYEx = seed.Edge.YMaxExclusive;
            }

            minY = Math.Max(minY, clipRect.Y);
            maxYEx = Math.Min(maxYEx, clipRect.Bottom);

            var active = new List<ActiveEdge>();
            var spans = new ScanlineBuffer();

            foreach (var bucket in buckets)
            {
                if (bucket.Key >= minY)
                    continue;

                foreach (var edge in bucket.Value)
                {
                    var visibleEdge = edge;
                    visibleEdge.CurrentX += visibleEdge.DxPerY * (minY - bucket.Key);
                    active.Add(visibleEdge);
                }
            }

            for (int y = minY; y < maxYEx; y++)
            {
                if (buckets.TryGetValue(y, out List<ActiveEdge>? startEdges))
                    active.AddRange(startEdges);

                for (int i = active.Count - 1; i >= 0; i--)
                {
                    if (active[i].YMaxExclusive <= y)
                        active.RemoveAt(i);
                }

                if (active.Count == 0)
                    continue;

                active.Sort((a, b) => a.CurrentX.CompareTo(b.CurrentX));
                spans.Clear();

                if (fillMode == FillMode.Alternate)
                {
                    for (int i = 0; i + 1 < active.Count; i += 2)
                        AddSpan(spans, active[i].CurrentX, active[i + 1].CurrentX, clipRect);
                }
                else
                {
                    int winding = 0;
                    float startX = 0f;
                    for (int i = 0; i < active.Count; i++)
                    {
                        int prev = winding;
                        winding += active[i].Winding;

                        if (prev == 0 && winding != 0)
                            startX = active[i].CurrentX;
                        else if (prev != 0 && winding == 0)
                            AddSpan(spans, startX, active[i].CurrentX, clipRect);
                    }
                }

                emit(y, spans);

                for (int i = 0; i < active.Count; i++)
                {
                    ActiveEdge edge = active[i];
                    edge.CurrentX += edge.DxPerY;
                    active[i] = edge;
                }
            }
        }

        private static void AddSpan(ScanlineBuffer spans, float x0, float x1, Rectangle clipRect)
        {
            if (x1 <= x0)
                return;

            // Clamp in double precision before converting: spans of huge shapes extend far beyond the int range.
            double xsd = Math.Ceiling((double)x0);
            double xed = Math.Floor((double)x1 - 1e-6);
            if (double.IsNaN(xsd) || double.IsNaN(xed) || xed < xsd)
                return;

            int xs = (int)Math.Max(clipRect.X, Math.Min(clipRect.Right, xsd));
            int xe = (int)Math.Min(clipRect.Right - 1, Math.Max(clipRect.X - 1, xed));
            if (xe < xs)
                return;

            spans.AddSpan(xs, xe);
        }

        private static void DrawSpans(
            Bitmap target,
            int y,
            ScanlineBuffer spans,
            Brush brush,
            CompositingMode compositingMode,
            InterpolationMode interpolationMode)
        {
            var list = spans.Spans;
            for (int i = 0; i < list.Count; i++)
            {
                int x0 = list[i].X0;
                int x1 = list[i].X1;
                for (int x = x0; x <= x1; x++)
                {
                    Color src = BrushSampler.Sample(brush, x + 0.5f, y + 0.5f, interpolationMode);
                    PixelCompositor.BlendPixel(target, x, y, src, compositingMode);
                }
            }
        }

        private static Rectangle ClipToBounds(Rectangle? clip, int width, int height)
        {
            Rectangle bounds = new Rectangle(0, 0, width, height);
            if (!clip.HasValue)
                return bounds;

            Rectangle c = clip.Value;
            int x = Math.Max(bounds.X, c.X);
            int y = Math.Max(bounds.Y, c.Y);
            int r = Math.Min(bounds.Right, c.Right);
            int b = Math.Min(bounds.Bottom, c.Bottom);

            if (r <= x || b <= y)
                return Rectangle.Empty;

            return Rectangle.FromLTRB(x, y, r, b);
        }
    }
}
