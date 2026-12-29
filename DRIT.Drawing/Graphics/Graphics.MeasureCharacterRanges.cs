using System;
using System.Collections.Generic;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>
        /// Gets, for every character range of <paramref name="stringFormat"/>, the region that the characters occupy
        /// when the text is laid out in <paramref name="layoutRect"/>.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="layoutRect">The layout rectangle in the current page units.</param>
        /// <param name="stringFormat">The format; its <see cref="StringFormat.SetMeasurableCharacterRanges(CharacterRange[])"/> ranges are measured.</param>
        /// <returns>One region per range, made of one rectangle for each line the range touches. Null or empty text gives an empty array.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="stringFormat"/> or <paramref name="font"/> is null.</exception>
        /// <exception cref="ArgumentException">A range with a length lies outside the text, or has a negative length.</exception>
        /// <remarks>
        /// The rectangles follow this library's text layout (glyph advances without hinting or GDI+ padding), the same
        /// layout <see cref="MeasureString(string, Text.Font, SizeF, StringFormat)"/> and DrawString use, so their
        /// edges differ from System.Drawing by a few pixels. Lines that are justified are measured proportionally.
        /// </remarks>
        public Region[] MeasureCharacterRanges(string text, Text.Font font, RectangleF layoutRect, StringFormat stringFormat)
        {
            ThrowIfDisposed();
            if (stringFormat == null) throw new ArgumentNullException(nameof(stringFormat));
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (string.IsNullOrEmpty(text)) return new Region[0];

            var ranges = stringFormat.GetMeasurableCharacterRanges();
            foreach (var range in ranges)
            {
                if (range.Length < 0 || (range.Length > 0 && (range.First < 0 || range.First + range.Length > text.Length)))
                    throw new ArgumentException("Parameter is not valid.");
            }

            var segments = BuildCharacterSegments(text, font, ToRectangleF(layoutRect), stringFormat);

            var result = new Region[ranges.Length];
            for (int i = 0; i < ranges.Length; i++)
            {
                var region = new Region();
                region.MakeEmpty();
                int start = ranges[i].First;
                int end = start + ranges[i].Length;
                if (end > start)
                {
                    foreach (var seg in segments)
                    {
                        int from = Math.Max(start, seg.Start);
                        int to = Math.Min(end, seg.End);
                        if (to <= from) continue;
                        float a = seg.Boundaries[from - seg.Start];
                        float b = seg.Boundaries[to - seg.Start];
                        float left = seg.RightToLeft ? seg.Right - b : seg.Left + a;
                        float right = seg.RightToLeft ? seg.Right - a : seg.Left + b;
                        region.Union(new RectangleF(left, seg.Top, right - left, seg.Height));
                    }
                }
                result[i] = region;
            }
            return result;
        }

        /// <summary>One run of one line: which characters it holds and where its character boundaries are.</summary>
        private sealed class CharacterSegment
        {
            public int Start;
            public int End;
            public float Left;
            public float Right;
            public float Top;
            public float Height;
            public bool RightToLeft;
            /// <summary>Distance of the start of every character (and the end of the last) from the logical start of the run.</summary>
            public float[] Boundaries = new float[0];
        }

        private List<CharacterSegment> BuildCharacterSegments(string text, Text.Font font, RectangleF pixelRect, StringFormat format)
        {
            var segments = new List<CharacterSegment>();
            var lines = TextLayoutEngine.Layout(text, font, pixelRect, format, DpiX, DpiY);
            float firstTabOffset;
            float[] tabStops = format.GetTabStops(out firstTabOffset);

            int cursor = 0;
            foreach (var line in lines)
            {
                if (line.Runs.Count == 0) continue;
                float lineLeft = line.Runs[0].X;
                foreach (var run in line.Runs) if (run.X < lineLeft) lineLeft = run.X;

                foreach (var run in line.Runs)
                {
                    if (string.IsNullOrEmpty(run.Text)) continue;
                    int at = text.IndexOf(run.Text, cursor, StringComparison.Ordinal);
                    if (at < 0) at = text.IndexOf(run.Text, StringComparison.Ordinal);
                    if (at < 0) continue;
                    cursor = at + run.Text.Length;

                    var runFont = run.Font ?? font;
                    var metrics = runFont.FontFamily.GetMetricsData(runFont.Style);
                    float emPixels = TextLayoutEngine.FontSizeToPixels(runFont.Size, runFont.Unit, DpiY);
                    float emScale = metrics.UnitsPerEm > 0 ? (float)(emPixels / metrics.UnitsPerEm) : 1f;
                    var face = runFont.FontFamily.GetFontFace(runFont.Style);
                    float fallback = emPixels * TextLayoutEngine.DefaultCharWidthFactor;
                    float ascent = line.Ascent > 0f ? line.Ascent : (float)(metrics.CellAscent * emScale);

                    var boundaries = new float[run.Text.Length + 1];
                    float x = 0f;
                    for (int k = 0; k < run.Text.Length; k++)
                    {
                        boundaries[k] = x;
                        x += TextLayoutEngine.GetAdvanceAt(run.Text, k, run.X - lineLeft + x, face, emScale, fallback,
                                                             firstTabOffset, tabStops, emPixels);
                    }
                    boundaries[run.Text.Length] = x;
                    if (x > 0f && run.Width > 0f && Math.Abs(x - run.Width) > 0.01f)
                    {
                        float scale = run.Width / x; // justified or expanded lines
                        for (int k = 0; k < boundaries.Length; k++) boundaries[k] *= scale;
                    }

                    segments.Add(new CharacterSegment
                    {
                        Start = at,
                        End = at + run.Text.Length,
                        Left = run.X,
                        Right = run.X + run.Width,
                        Top = line.Baseline - ascent,
                        Height = line.LineHeight,
                        RightToLeft = run.IsRTL,
                        Boundaries = boundaries,
                    });
                }
            }
            return segments;
        }
    }
}
