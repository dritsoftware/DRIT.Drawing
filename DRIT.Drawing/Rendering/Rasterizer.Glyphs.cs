using System;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// The pixels a glyph covers when it sits on whole pixels: for each pixel the number of the 8 by 4 samples inside the outline (anti-aliased) or 0 and 1
    /// (aliased), exactly as <see cref="Rasterizer.FillPath"/> counts them. A glyph is rasterized once and the mask is blended wherever the glyph is drawn.
    /// </summary>
    internal sealed class GlyphCoverage
    {
        internal int Left, Top, Width, Height;
        internal byte[] Counts = Array.Empty<byte>();
    }

    internal static partial class Rasterizer
    {
        /// <summary>The coverage of <paramref name="path"/>, whose points are relative to the pixel the glyph is placed on.</summary>
        internal static GlyphCoverage? BuildGlyphCoverage(GraphicsPath path, bool antiAlias)
        {
            var coverage = new GlyphCoverage();
            if (path.PointCount == 0)
                return coverage;

            RectangleF bounds = path.GetBounds(null);
            if (float.IsNaN(bounds.Left) || float.IsNaN(bounds.Top) || float.IsNaN(bounds.Right) || float.IsNaN(bounds.Bottom)
                || Math.Abs(bounds.Left) > 4096 || Math.Abs(bounds.Right) > 4096 || Math.Abs(bounds.Top) > 4096 || Math.Abs(bounds.Bottom) > 4096)
                return null;

            int left = (int)Math.Floor((double)bounds.Left) - 2;
            int top = (int)Math.Floor((double)bounds.Top) - 2;
            int right = (int)Math.Ceiling((double)bounds.Right) + 2;
            int bottom = (int)Math.Ceiling((double)bounds.Bottom) + 2;
            int width = right - left, height = bottom - top;
            var counts = new byte[width * height];

            if (antiAlias)
            {
                using GraphicsPath hiPath = path.Clone();
                using var toSamples = new Matrix();
                toSamples.Scale(SamplesAcross, SamplesDown, MatrixOrder.Append);
                toSamples.Translate(-left * (float)SamplesAcross, -top * (float)SamplesDown + 0.5f, MatrixOrder.Append);
                hiPath.Transform(toSamples);

                var seeds = EdgeBuilder.Build(hiPath, 0.25f);
                var samples = new Rectangle(0, 0, width * SamplesAcross, height * SamplesDown);
                ScanSpans(seeds, path.FillMode, samples, (hy, spans) =>
                {
                    int row = hy / SamplesDown;
                    var list = spans.Spans;
                    for (int s = 0; s < list.Count; s++)
                    {
                        int first = list[s].X0, last = list[s].X1;
                        for (int p = first / SamplesAcross; p <= last / SamplesAcross; p++)
                        {
                            int from = Math.Max(first, p * SamplesAcross), to = Math.Min(last, p * SamplesAcross + SamplesAcross - 1);
                            counts[row * width + p] += (byte)(to - from + 1);
                        }
                    }
                });
            }
            else
            {
                var seeds = EdgeBuilder.Build(path, 0.25f);
                var area = new Rectangle(left, top, width, height);
                ScanSpans(seeds, path.FillMode, area, (y, spans) =>
                {
                    var list = spans.Spans;
                    for (int s = 0; s < list.Count; s++)
                        for (int x = list[s].X0; x <= list[s].X1; x++)
                            counts[(y - top) * width + (x - left)] = 1;
                });
            }

            coverage.Left = left;
            coverage.Top = top;
            coverage.Width = width;
            coverage.Height = height;
            coverage.Counts = counts;
            return coverage;
        }

        /// <summary>Blends a solid colour through a glyph coverage placed with its origin on the pixel (<paramref name="x"/>, <paramref name="y"/>), as source-over.</summary>
        internal static void BlendGlyphCoverage(Bitmap target, GlyphCoverage coverage, int x, int y, Color color, bool antiAlias, Rectangle? clip)
        {
            if (coverage.Width == 0)
                return;
            Rectangle clipRect = ClipToBounds(clip, target.Width, target.Height);
            int x0 = Math.Max(clipRect.X, x + coverage.Left), x1 = Math.Min(clipRect.Right, x + coverage.Left + coverage.Width);
            int y0 = Math.Max(clipRect.Y, y + coverage.Top), y1 = Math.Min(clipRect.Bottom, y + coverage.Top + coverage.Height);

            const int full = SamplesAcross * SamplesDown;

            // the common target: no clip mask to ask, the pixels are bytes
            bool direct = target._format == PixelFormat.Format32bppArgb && !target.BlendInLinearLight && target.ActiveClip == null;
            for (int py = y0; py < y1; py++)
            {
                int rowStart = (py - y - coverage.Top) * coverage.Width - x - coverage.Left;
                for (int px = x0; px < x1; px++)
                {
                    int count = coverage.Counts[rowStart + px];
                    if (count == 0)
                        continue;
                    Color src = color;
                    if (antiAlias)
                        src = Color.FromArgb((color.A * count + full / 2) / full, color.R, color.G, color.B);
                    if (direct)
                        PixelCompositor.BlendArgbInPlace(target._pixels, py * target._stride + px * 4, src);
                    else
                        PixelCompositor.BlendPixel(target, px, py, src, CompositingMode.SourceOver);
                }
            }
        }
    }
}
