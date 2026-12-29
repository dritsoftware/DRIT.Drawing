using System;
using System.Collections.Generic;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// What GDI+ does with text that does not fit its layout rectangle, applied to lines the layout engine has made: which lines are shown
    /// (<see cref="StringFormatFlags.LineLimit"/>, and the last line that fits when the text is trimmed), how the last visible line or a
    /// line that is too wide is cut (<see cref="StringTrimming"/>), and whether what is left is clipped to the rectangle
    /// (<see cref="StringFormatFlags.NoClip"/>).
    /// </summary>
    /// <remarks>
    /// The rules were taken from System.Drawing.Common 8.0 on Windows: with a trimming other than <c>None</c> the lines that do not fit are
    /// not drawn and the last line that fits is cut from the rest of its paragraph (so it ends in the ellipsis), at the character or the word
    /// that still fits; <c>EllipsisPath</c> keeps the beginning and the end and puts the ellipsis between, with the last path component kept whole
    /// when it fits. Without a trimming the lines are clipped by the rectangle, but only whole lines are drawn when <c>LineLimit</c> is set.
    /// The place of the cut of <c>EllipsisPath</c> can differ from GDI+ by a character.
    /// </remarks>
    internal static class StringBoxFitter
    {
        internal const string Ellipsis = "\u2026";

        /// <summary>Lays out one line of text in a rectangle (no wrapping, the alignment of the format); null when there is nothing to draw.</summary>
        internal delegate TextLine? LineLayout(string text, RectangleF rect);

        internal static List<TextLine> Fit(string source, List<TextLine> lines, RectangleF rect, RectangleF laid, StringFormat sf,
                                           LineLayout layoutOne, out bool clip)
        {
            bool hasWidth = rect.Width > 0f && rect.Width < 1e6f;
            bool hasHeight = rect.Height > 0f && rect.Height < 1e6f;
            clip = (sf.FormatFlags & StringFormatFlags.NoClip) == 0 && (hasWidth || hasHeight);
            if (lines.Count == 0)
                return lines;

            StringTrimming mode = sf.Trimming;
            bool lineLimit = (sf.FormatFlags & StringFormatFlags.LineLimit) != 0;

            // A line is shown when it fits whole (LineLimit) or when enough of it is inside the rectangle for GDI+ to take it as visible: about a third of its ascent.
            int fitting = lines.Count;
            if (hasHeight)
            {
                float used = 0f;
                fitting = 0;
                foreach (TextLine line in lines)
                {
                    bool shown = lineLimit ? used + line.LineHeight <= rect.Height + 0.01f
                                           : fitting == 0 || rect.Height - used >= 0.32f * line.Ascent;
                    if (!shown)
                        break;
                    used += line.LineHeight;
                    fitting++;
                }

                if (fitting == 0)
                    fitting = 1;
            }

            int original = lines.Count;
            bool more = original > fitting;
            var result = lines;
            if (more && (mode != StringTrimming.None || lineLimit))
            {
                result = lines.GetRange(0, fitting);
                Reposition(result, laid, sf);
            }

            if (mode != StringTrimming.None && (hasWidth || more))
            {
                for (int i = 0; i < result.Count; i++)
                {
                    TextLine line = result[i];
                    bool last = i == fitting - 1 && more;
                    bool tooWide = hasWidth && line.BreakWidth > laid.Width + 0.01f;
                    if (!last && !tooWide)
                        continue;
                    if (!TryRange(line, source, out int start, out int end))
                        continue;

                    int paragraphEnd = end;
                    if (last)
                    {
                        paragraphEnd = start;
                        while (paragraphEnd < source.Length && source[paragraphEnd] != '\r' && source[paragraphEnd] != '\n')
                            paragraphEnd++;
                    }

                    string remainder = source.Substring(start, Math.Max(0, paragraphEnd - start));
                    float top = line.Baseline - line.Ascent;
                    string? trimmed = Trim(remainder, laid.Width, mode, last, text =>
                    {
                        TextLine? one = layoutOne(text, new RectangleF(0f, 0f, 1e6f, line.LineHeight));
                        return one == null ? 0f : one.BreakWidth;
                    });
                    if (trimmed == null || trimmed == remainder)
                        continue;
                    TextLine? replaced = layoutOne(trimmed, new RectangleF(laid.X, top, laid.Width, line.LineHeight));
                    if (replaced != null)
                    {
                        replaced.Baseline = line.Baseline;
                        foreach (TextRun run in replaced.Runs)
                            run.Baseline = line.Baseline;
                        result[i] = replaced;
                    }
                }
            }

            return result;
        }

        // The characters of the source that a line shows: from the first of its runs to the end of the last.
        private static bool TryRange(TextLine line, string source, out int start, out int end)
        {
            start = int.MaxValue;
            end = 0;
            foreach (TextRun run in line.Runs)
            {
                start = Math.Min(start, run.SourceStart);
                end = Math.Max(end, run.SourceStart + run.Text.Length);
            }

            return line.Runs.Count > 0 && start <= end && end <= source.Length;
        }

        // After lines are dropped the block is placed again by the line alignment of the format.
        private static void Reposition(List<TextLine> lines, RectangleF laid, StringFormat sf)
        {
            float total = 0f;
            foreach (TextLine line in lines)
                total += line.LineHeight;
            float y;
            switch (sf.LineAlignment)
            {
                case StringAlignment.Center: y = laid.Y + (laid.Height - total) / 2f; break;
                case StringAlignment.Far: y = laid.Y + laid.Height - total; break;
                default: y = laid.Y; break;
            }

            foreach (TextLine line in lines)
            {
                line.Baseline = y + line.Ascent;
                foreach (TextRun run in line.Runs)
                    run.Baseline = line.Baseline;
                y += line.LineHeight;
            }
        }

        /// <summary>The text cut to fit <paramref name="available"/>, or the text itself when it fits and nothing follows it.</summary>
        internal static string? Trim(string text, float available, StringTrimming mode, bool more, Func<string, float> width)
        {
            const float tolerance = 0.01f;
            bool fits = width(text) <= available + tolerance;
            bool ellipsis = mode == StringTrimming.EllipsisCharacter || mode == StringTrimming.EllipsisWord || mode == StringTrimming.EllipsisPath;
            if (fits && !(more && ellipsis))
                return text;

            if (mode == StringTrimming.EllipsisPath)
                return TrimPath(text, available, width, fits);

            float ellipsisWidth = ellipsis ? width(Ellipsis) : 0f;
            if (fits)
            {
                // the text is complete but more of it follows: it only needs the ellipsis, when that fits as well
                string whole = mode == StringTrimming.EllipsisWord ? text.TrimEnd() : text;
                if (width(whole + Ellipsis) <= available + tolerance)
                    return whole + Ellipsis;
            }

            int count = LongestPrefix(text, available - ellipsisWidth, width, !ellipsis);
            string prefix = text.Substring(0, count);
            if (mode == StringTrimming.Word || mode == StringTrimming.EllipsisWord)
            {
                int cut = -1;
                if (count < text.Length && char.IsWhiteSpace(text[count]))
                    cut = count;
                else
                    for (int i = count - 1; i > 0; i--)
                        if (char.IsWhiteSpace(text[i])) { cut = i; break; }
                if (cut > 0)
                    prefix = text.Substring(0, cut).TrimEnd();
            }

            return ellipsis ? prefix + Ellipsis : prefix;
        }

        private static int LongestPrefix(string text, float room, Func<string, float> width, bool spacesEndFree = false)
        {
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                int safe = mid;
                if (safe > 0 && safe < text.Length && char.IsLowSurrogate(text[safe]))
                    safe--;
                if (safe > 0 && width(spacesEndFree ? text.Substring(0, safe).TrimEnd(' ') : text.Substring(0, safe)) <= room + 0.01f)
                    lo = mid;
                else
                    hi = mid - 1;
            }

            if (lo > 0 && lo < text.Length && char.IsLowSurrogate(text[lo]))
                lo--;
            return lo;
        }

        private static string TrimPath(string text, float available, Func<string, float> width, bool fits)
        {
            float budget = available - width(Ellipsis);
            if (budget <= 0f)
                return Ellipsis;

            float headRoom = budget / 2f, tailRoom = budget / 2f;
            string tail = string.Empty;

            int head = LongestPrefix(text, headRoom, width);
            if (tail.Length == 0)
            {
                int tailLength = LongestSuffix(text.Substring(head), tailRoom, width);
                tail = text.Substring(text.Length - tailLength);
            }

            return text.Substring(0, head) + Ellipsis + tail;
        }

        private static int LongestSuffix(string text, float room, Func<string, float> width)
        {
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                int from = text.Length - mid;
                if (from > 0 && char.IsLowSurrogate(text[from]))
                    from++;
                if (from < text.Length && width(text.Substring(from)) <= room + 0.01f)
                    lo = mid;
                else
                    hi = mid - 1;
            }

            return lo;
        }
    }
}
