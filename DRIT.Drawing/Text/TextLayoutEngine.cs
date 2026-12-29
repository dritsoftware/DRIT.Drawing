using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Glyphs;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Lays out text into a sequence of <see cref="TextLine"/> objects within a
    /// pixel-space rectangle, applying word-wrap, tab expansion, and alignment.
    /// All input coordinates and returned positions are in pixels.
    /// </summary>
    internal static class TextLayoutEngine
    {
        internal const float DefaultCharWidthFactor = 0.5f;

        // ── Single-run layout (preserved for backward compat) ────────────────

        public static List<TextLine> Layout(
            string        text,
            Font          font,
            RectangleF    layoutRect,
            StringFormat? sf,
            float         dpiX,
            float         dpiY)
        {
            if (string.IsNullOrEmpty(text))
                return new List<TextLine>();

            sf = sf ?? StringFormat.GenericDefault;

            // Formatted single-run text must use the same line breaking and
            // spacing calculations as rich text; Graphics.MeasureString and
            // SVG text mode both enter through this overload.
            if (Math.Abs(sf.FirstLineIndent) > 0.001f ||
                sf.Alignment == StringAlignment.Justify ||
                sf.Alignment == StringAlignment.Distributed)
            {
                int bidiLevel = (sf.FormatFlags & StringFormatFlags.DirectionRightToLeft) != 0 ? 1 : 0;
                return Layout(new List<ResolvedRun>
                {
                    new ResolvedRun(text, font, null, bidiLevel, 0)
                }, layoutRect, sf, dpiX, dpiY);
            }

            var metrics    = font.FontFamily.GetMetricsData(font.Style);
            float emPixels = FontSizeToPixels(font.Size, font.Unit, dpiY);
            float emScale  = metrics.UnitsPerEm > 0
                ? (float)(emPixels / metrics.UnitsPerEm)
                : 1f;

            // GDI+ puts the baseline of the first line one cell ascent (OS/2 usWinAscent, else the hhea ascender) below the top of the layout
            // rectangle, and the lines one line spacing apart: the same for every font, but only for a font whose hhea ascender differs from its
            // win ascent (Calibri, Cambria, Segoe UI) does it show
            float  ascender = (float)(metrics.CellAscent * emScale);
            float  descender = (float)(metrics.CellDescent * emScale);
            float  lineGap   = (float)(Math.Max(0.0, metrics.LineSpacing - metrics.CellAscent - metrics.CellDescent) * emScale);
            float  lineHeight = ascender + descender + lineGap;
            if (lineHeight < 1f) lineHeight = emPixels * 1.2f;

            IFont? fontFace      = font.FontFamily.GetFontFace(font.Style);
            float  fallbackWidth = emPixels * DefaultCharWidthFactor;

            float   firstTabOffset;
            float[] tabStops = sf.GetTabStops(out firstTabOffset);

            bool  noWrap = (sf.FormatFlags & StringFormatFlags.NoWrap) != 0;
            float maxW   = layoutRect.Width > 0f ? layoutRect.Width : float.MaxValue;

            var paragraphs = SplitOnHardBreaks(text);
            var lines      = new List<TextLine>();

            foreach (string para in paragraphs)
            {
                IReadOnlyList<string> segments = noWrap
                    ? (IReadOnlyList<string>)new[] { para }
                    : WordWrap(para, fontFace, emScale, fallbackWidth, maxW,
                               firstTabOffset, tabStops, emPixels);

                foreach (string seg in segments)
                {
                    float w = MeasureLineWidth(seg, fontFace, emScale, fallbackWidth,
                                               firstTabOffset, tabStops, emPixels);
                    var line = new TextLine { Width = w, LineHeight = lineHeight };
                    line.Runs.Add(new TextRun(seg, font, 0f, 0f, w));
                    lines.Add(line);
                }
            }

            if (lines.Count == 0)
                return lines;

            float totalH = lines.Count * lineHeight;
            float startBaseline;

            switch (sf.LineAlignment)
            {
                case StringAlignment.Center:
                    startBaseline = layoutRect.Y + (layoutRect.Height - totalH) / 2f + ascender;
                    break;
                case StringAlignment.Far:
                    startBaseline = layoutRect.Y + layoutRect.Height - totalH + ascender;
                    break;
                default:
                    startBaseline = layoutRect.Y + ascender;
                    break;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                float bl = startBaseline + i * lineHeight;
                lines[i].Baseline = bl;
                foreach (var run in lines[i].Runs)
                    run.Baseline = bl;
            }

            foreach (var line in lines)
            {
                float lineX;
                switch (sf.Alignment)
                {
                    case StringAlignment.Center:
                        lineX = layoutRect.X + (layoutRect.Width - line.Width) / 2f;
                        break;
                    case StringAlignment.Far:
                        lineX = layoutRect.X + layoutRect.Width - line.Width;
                        break;
                    default:
                        lineX = layoutRect.X;
                        break;
                }

                float curX = lineX;
                foreach (var run in line.Runs)
                {
                    run.X = curX;
                    curX += run.Width;
                }
            }

            return lines;
        }

        // ── Multi-run layout (rich text / bidi / fallback) ──────────────────

        public static List<TextLine> Layout(
            List<ResolvedRun> runs,
            RectangleF        layoutRect,
            StringFormat?     sf,
            float             dpiX,
            float             dpiY,
            bool              gdiPlusBreaking = false)
        {
            if (runs == null || runs.Count == 0)
                return new List<TextLine>();

            sf = sf ?? StringFormat.GenericDefault;

            var runData = new List<RunMetrics>(runs.Count);
            foreach (var run in runs)
            {
                var metrics    = run.Font.FontFamily.GetMetricsData(run.Font.Style);
                float emPixels = FontSizeToPixels(run.Font.Size, run.Font.Unit, dpiY);
                float emScale  = metrics.UnitsPerEm > 0
                    ? (float)(emPixels / metrics.UnitsPerEm)
                    : 1f;

                // the cell of GDI+, see the single-run layout above
                float  ascent  = (float)(metrics.CellAscent * emScale);
                float  descent = (float)(metrics.CellDescent * emScale);
                float  lineGap = (float)(Math.Max(0.0, metrics.LineSpacing - metrics.CellAscent - metrics.CellDescent) * emScale);

                runData.Add(new RunMetrics
                {
                    Font = run.Font,
                    FontFace = run.Font.FontFamily.GetFontFace(run.Font.Style),
                    EmScale = emScale,
                    EmPixels = emPixels,
                    Ascent = ascent,
                    Descent = descent,
                    LineGap = lineGap,
                    FallbackWidth = emPixels * DefaultCharWidthFactor,
                    Brush = run.Brush,
                    BidiLevel = run.BidiLevel,
                    IsRTL = run.IsRTL,
                });
            }

            float firstTabOffset;
            float[] tabStops = sf.GetTabStops(out firstTabOffset);
            bool noWrap = (sf.FormatFlags & StringFormatFlags.NoWrap) != 0;
            float maxW = layoutRect.Width > 0f ? layoutRect.Width : float.MaxValue;
            bool hasFirstLineIndent = Math.Abs(sf.FirstLineIndent) > 0.001f;

            var lines = new List<TextLine>();

            var flatChars = new List<(int RunIdx, int CharIdx, char C, float Advance, bool IsBreak)>();
            for (int ri = 0; ri < runs.Count; ri++)
            {
                var rd = runData[ri];
                var runText = runs[ri].Text;
                for (int ci = 0; ci < runText.Length; ci++)
                {
                    char c = runText[ci];
                    float adv = gdiPlusBreaking
                        ? GetBreakAdvanceAt(runText, ci, 0f, rd.FontFace, rd.EmScale, rd.FallbackWidth, firstTabOffset, tabStops, rd.EmPixels)
                        : GetAdvanceAt(runText, ci, 0f, rd.FontFace, rd.EmScale,
                                               rd.FallbackWidth, firstTabOffset, tabStops, rd.EmPixels);
                    bool isBreak = c == '\r' || c == '\n';
                    flatChars.Add((ri, ci, c, adv, isBreak));
                }
            }

            var paragraphs = new List<List<(int, int, char, float, bool)>>();
            var curPara = new List<(int, int, char, float, bool)>();
            bool skipNextLF = false;
            foreach (var fc in flatChars)
            {
                if (fc.IsBreak)
                {
                    if (fc.C == '\r') { skipNextLF = true; }
                    else if (fc.C == '\n' && skipNextLF) { skipNextLF = false; continue; }
                    skipNextLF = fc.C == '\r';
                    paragraphs.Add(curPara);
                    curPara = new List<(int, int, char, float, bool)>();
                }
                else
                {
                    curPara.Add(fc);
                    skipNextLF = false;
                }
            }
            paragraphs.Add(curPara);

            foreach (var para in paragraphs)
            {
                int paragraphLineStart = lines.Count;
                if (para.Count == 0)
                {
                    var rd0 = runData[0];
                    lines.Add(new TextLine
                    {
                        Width = 0,
                        LineHeight = rd0.Ascent + rd0.Descent + rd0.LineGap,
                        Ascent = rd0.Ascent,
                        Descent = rd0.Descent,
                        IsLastLineOfParagraph = true
                    });
                    continue;
                }

                if (noWrap || maxW <= 0f)
                {
                    AddLineFromFlat(para, runs, runData, firstTabOffset, tabStops, lines, gdiPlusBreaking);
                    continue;
                }

                int start = 0;
                while (start < para.Count)
                {
                    int end = start == 0 && hasFirstLineIndent
                        ? FindLineEndMulti(para, start,
                            maxW - Math.Max(0, sf.FirstLineIndent))
                        : FindLineEndMulti(para, start, maxW);
                    var lineChars = para.GetRange(start, end - start);
                    if (end < para.Count && para[end].Item3 == ' ')
                        end++;
                    AddLineFromFlat(lineChars, runs, runData, firstTabOffset, tabStops, lines, gdiPlusBreaking);
                    start = end;
                }

                for (int lineIndex = paragraphLineStart; lineIndex < lines.Count - 1; lineIndex++)
                    lines[lineIndex].IsLastLineOfParagraph = false;
                if (lines.Count > paragraphLineStart)
                    lines[lines.Count - 1].IsLastLineOfParagraph = true;
            }

            if (lines.Count == 0)
                return lines;

            foreach (var line in lines)
                ApplyBidiL2(line);

            foreach (var line in lines)
            {
                float maxA = 0, maxD = 0, maxG = 0;
                foreach (var run in line.Runs)
                {
                    var rd = FindRunMetrics(runData, run.Font);
                    if (rd != null)
                    {
                        var r = rd.Value;
                        if (r.Ascent > maxA) maxA = r.Ascent;
                        if (r.Descent > maxD) maxD = r.Descent;
                        if (r.LineGap > maxG) maxG = r.LineGap;
                    }
                }
                line.Ascent = maxA;
                line.Descent = maxD;
                line.LineHeight = maxA + maxD + maxG;
                if (line.LineHeight < 1f) line.LineHeight = 12f;
            }

            float totalH = 0;
            foreach (var line in lines)
                totalH += line.LineHeight;

            float startBaselineY;
            switch (sf.LineAlignment)
            {
                case StringAlignment.Center:
                    startBaselineY = layoutRect.Y + (layoutRect.Height - totalH) / 2f + lines[0].Ascent;
                    break;
                case StringAlignment.Far:
                    startBaselineY = layoutRect.Y + layoutRect.Height - totalH + lines[0].Ascent;
                    break;
                default:
                    startBaselineY = layoutRect.Y + lines[0].Ascent;
                    break;
            }

            float curY = startBaselineY;
            for (int i = 0; i < lines.Count; i++)
            {
                lines[i].Baseline = curY;
                foreach (var run in lines[i].Runs)
                    run.Baseline = curY;
                curY += lines[i].LineHeight;
            }

            bool paragraphRTL = (sf.FormatFlags & StringFormatFlags.DirectionRightToLeft) != 0;
            int paragraphLineIndex = 0;
            foreach (var line in lines)
            {
                line.TokenizeNativeText = sf.Alignment == StringAlignment.Justify ||
                    sf.Alignment == StringAlignment.Distributed;
                float lineIndent = hasFirstLineIndent && paragraphLineIndex == 0
                    ? sf.FirstLineIndent
                    : 0;
                float lineX;
                bool expandSpaces = sf.Alignment == StringAlignment.Distributed ||
                    (sf.Alignment == StringAlignment.Justify && !line.IsLastLineOfParagraph);
                if (expandSpaces)
                    ApplySpacingExpansion(line, layoutRect.Width - lineIndent,
                        sf.Alignment == StringAlignment.Distributed);

                if (paragraphRTL)
                {
                    switch (sf.Alignment)
                    {
                        case StringAlignment.Center:
                            lineX = layoutRect.X + lineIndent +
                                (layoutRect.Width - lineIndent - line.Width) / 2f;
                            break;
                        case StringAlignment.Far:
                            lineX = layoutRect.X + lineIndent;
                            break;
                        default:
                            lineX = layoutRect.X + lineIndent +
                                layoutRect.Width - lineIndent - line.Width;
                            break;
                    }
                }
                else
                {
                    switch (sf.Alignment)
                    {
                        case StringAlignment.Center:
                            lineX = layoutRect.X + lineIndent +
                                (layoutRect.Width - lineIndent - line.Width) / 2f;
                            break;
                        case StringAlignment.Far:
                            lineX = layoutRect.X + lineIndent +
                                layoutRect.Width - lineIndent - line.Width;
                            break;
                        default:
                            lineX = layoutRect.X + lineIndent;
                            break;
                    }
                }

                float curX = lineX;
                foreach (var run in line.Runs)
                {
                    run.X = curX;
                    curX += run.Width;
                }
                if (line.IsLastLineOfParagraph)
                    paragraphLineIndex = 0;
                else
                    paragraphLineIndex++;
            }

            return lines;
        }

        private static void ApplySpacingExpansion(TextLine line, float layoutWidth,
                               bool distributeCharacters)
        {
            if (line.Width >= layoutWidth || line.Runs.Count == 0)
                return;

            int characterCount = 0;
            int spaceCount = 0;
            foreach (var run in line.Runs)
            {
                foreach (char c in run.Text)
                {
                    characterCount++;
                    if (c == ' ') spaceCount++;
                }
            }

            float extra = layoutWidth - line.Width;
            bool expanded = false;
            if (distributeCharacters && characterCount > 1)
            {
                line.ExtraCharacterSpacing = extra / (characterCount - 1);
                expanded = true;
            }
            else if (spaceCount > 0)
            {
                line.ExtraSpaceSpacing = extra / spaceCount;
                expanded = true;
            }

            if (!expanded)
                return;

            for (int i = 0; i < line.Runs.Count; i++)
            {
                TextRun run = line.Runs[i];
                int characterGaps = run.Text.Length - (i == line.Runs.Count - 1 ? 1 : 0);
                int spaces = 0;
                foreach (char c in run.Text)
                {
                    if (c == ' ')
                        spaces++;
                }
                run.Width += characterGaps * line.ExtraCharacterSpacing + spaces * line.ExtraSpaceSpacing;
            }

            line.Width = layoutWidth;
        }

        private struct RunMetrics
        {
            public Font Font;
            public IFont? FontFace;
            public float EmScale;
            public float EmPixels;
            public float Ascent;
            public float Descent;
            public float LineGap;
            public float FallbackWidth;
            public Brush? Brush;
            public int BidiLevel;
            public bool IsRTL;
        }

        private static RunMetrics? FindRunMetrics(List<RunMetrics> runData, Font font)
        {
            foreach (var rd in runData)
            {
                if (ReferenceEquals(rd.Font, font))
                    return rd;
            }
            return null;
        }

        private static int FindLineEndMulti(
            List<(int RunIdx, int CharIdx, char C, float Advance, bool IsBreak)> para,
            int startIdx,
            float maxWidth)
        {
            float x = 0f;
            int lastSpace = startIdx;

            for (int i = startIdx; i < para.Count; i++)
            {
                var (_, _, c, adv, _) = para[i];
                x += adv;

                if (c == ' ')
                    lastSpace = i;

                if (x > maxWidth && i > startIdx)
                    return lastSpace > startIdx ? lastSpace + 1 : i;
            }

            return para.Count;
        }

        /// <summary>
        /// The characters of a run in the order they are drawn from left to right: a right-to-left run is drawn back to front, with the combining marks
        /// that follow a letter staying behind it, and surrogate pairs kept whole.
        /// </summary>
        internal static string VisualOrder(string text, bool rightToLeft)
        {
            if (!rightToLeft || text.Length < 2)
                return text;

            var clusters = new List<string>(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int start = i;
                i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                while (i < text.Length)
                {
                    var category = char.GetUnicodeCategory(text[i]);
                    if (category != System.Globalization.UnicodeCategory.NonSpacingMark && category != System.Globalization.UnicodeCategory.EnclosingMark)
                        break;
                    i++;
                }

                clusters.Add(text.Substring(start, i - start));
            }

            var sb = new System.Text.StringBuilder(text.Length);
            for (int k = clusters.Count - 1; k >= 0; k--)
                sb.Append(clusters[k]);
            return sb.ToString();
        }

        private static void AddLineFromFlat(
            List<(int RunIdx, int CharIdx, char C, float Advance, bool IsBreak)> lineChars,
            List<ResolvedRun> runs,
            List<RunMetrics> runData,
            float firstTabOffset,
            float[] tabStops,
            List<TextLine> lines,
            bool gdiPlusBreaking)
        {
            var line = new TextLine();
            float lineW = 0f;
            float breakW = 0f;

            int i = 0;
            while (i < lineChars.Count)
            {
                int runIdx = lineChars[i].RunIdx;
                int segStart = i;
                while (i < lineChars.Count && lineChars[i].RunIdx == runIdx)
                    i++;
                int segEnd = i;

                var runText = runs[runIdx].Text;
                int charStart = lineChars[segStart].CharIdx;
                int charLen = lineChars[segEnd - 1].CharIdx - charStart + 1;

                var subText = runText.Substring(charStart, charLen);
                var rd = runData[runIdx];

                float segW = 0f;
                for (int k = 0; k < subText.Length; k++)
                {
                    segW += GetAdvanceAt(subText, k, 0f, rd.FontFace, rd.EmScale,
                                         rd.FallbackWidth, firstTabOffset, tabStops, rd.EmPixels);
                    breakW += gdiPlusBreaking
                        ? GetBreakAdvanceAt(subText, k, 0f, rd.FontFace, rd.EmScale, rd.FallbackWidth, firstTabOffset, tabStops, rd.EmPixels)
                        : GetAdvanceAt(subText, k, 0f, rd.FontFace, rd.EmScale, rd.FallbackWidth, firstTabOffset, tabStops, rd.EmPixels);
                }

                line.Runs.Add(new TextRun(
                    subText, runs[runIdx].Font, rd.Brush, rd.BidiLevel, rd.IsRTL,
                    0f, 0f, segW) { SourceStart = runs[runIdx].SourceStart + charStart });
                lineW += segW;
            }

            line.Width = lineW;
            line.BreakWidth = breakW;
            lines.Add(line);
        }

        private static void ApplyBidiL2(TextLine line)
        {
            if (line.Runs.Count <= 1)
                return;

            // rule L2: from the highest level down to the lowest odd level
            int maxLevel = 0;
            int lowestOdd = int.MaxValue;
            foreach (var run in line.Runs)
            {
                if (run.BidiLevel > maxLevel) maxLevel = run.BidiLevel;
                if ((run.BidiLevel & 1) == 1 && run.BidiLevel < lowestOdd) lowestOdd = run.BidiLevel;
            }

            if (lowestOdd == int.MaxValue)
                return;

            for (int level = maxLevel; level >= lowestOdd; level--)
            {
                int start = -1;
                for (int i = 0; i < line.Runs.Count; i++)
                {
                    if (line.Runs[i].BidiLevel >= level)
                    {
                        if (start < 0) start = i;
                    }
                    else
                    {
                        if (start >= 0)
                        {
                            ReverseRange(line.Runs, start, i - 1);
                            start = -1;
                        }
                    }
                }
                if (start >= 0)
                    ReverseRange(line.Runs, start, line.Runs.Count - 1);
            }
        }

        private static void ReverseRange(List<TextRun> runs, int lo, int hi)
        {
            while (lo < hi)
            {
                var tmp = runs[lo];
                runs[lo] = runs[hi];
                runs[hi] = tmp;
                lo++;
                hi--;
            }
        }

        // ── Advance-width helper ─────────────────────────────────────────────

        internal static float GetCharAdvance(
            char    c,
            float   currentX,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            if (c == '\t')
                return AdvanceToNextTabStop(currentX, firstTabOffset, tabStops, emPixels) - currentX;

            if (IsZeroWidth(c))
                return 0f;

            if (fontFace != null)
            {
                var gid = fontFace.Encoding.DecodeToGid(c);
                if (gid != null)
                    return (float)(fontFace.Metrics.GetGlyphWidth(gid) * emScale);
            }

            return fallbackWidth;
        }

        /// <summary>Characters that take no room and are not drawn: the zero-width space, joiners and the byte order mark.</summary>
        internal static bool IsZeroWidth(char c) => c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF' || (c >= '\uFE00' && c <= '\uFE0F');

        /// <summary>The tag characters (U+E0000 to U+E0FFF): invisible, they only spell out the region of a subdivision flag.</summary>
        internal static bool IsTagCharacter(uint codePoint) => codePoint >= 0xE0000 && codePoint <= 0xE0FFF;

        /// <summary>True for the low half of a surrogate pair: the character that is drawn and measured together with the high half before it.</summary>
        internal static bool IsPairTail(string text, int index)
            => index > 0 && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);

        /// <summary>
        /// True for a character that is drawn and measured together with the one before it: the low half of a surrogate pair, and the characters of an
        /// emoji sequence (a flag, a skin tone, a family) after the first when <paramref name="font"/> has a glyph for the whole sequence.
        /// </summary>
        internal static bool IsClusterTail(string text, int index, IFont? font)
        {
            if (IsPairTail(text, index))
                return true;
            return text.Length > 1 && EmojiSequences.For(text, font)?.IsTail(index) == true;
        }

        /// <summary>The glyph to draw for the character at <paramref name="index"/>: the glyph of the emoji sequence that starts there, otherwise the glyph of the code point.</summary>
        internal static GlyphId? GlyphAt(string text, int index, IFont font, uint codePoint)
        {
            if (text.Length > 1 && EmojiSequences.For(text, font) is EmojiSequences sequences && sequences.TryGetHead(index, out int glyph, out _))
                return new GlyphUInt32Id((uint)glyph);
            return font.Encoding.DecodeToGid(codePoint);
        }

        /// <summary>The glyphs of the emoji sequence that starts at <paramref name="index"/> when the font draws it with several (a family arranged by its positioning features); null otherwise.</summary>
        internal static EmojiSequences.GlyphRun? RunAt(string text, int index, IFont? font)
        {
            if (font == null || text.Length < 2)
                return null;
            return EmojiSequences.For(text, font) is EmojiSequences sequences && sequences.TryGetRun(index, out EmojiSequences.GlyphRun run) ? run : null;
        }

        /// <summary>The code point that starts at <paramref name="index"/>: both halves of a surrogate pair, otherwise the character itself.</summary>
        internal static uint CodePointAt(string text, int index)
            => char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
                ? (uint)char.ConvertToUtf32(text[index], text[index + 1])
                : text[index];

        /// <summary>
        /// The advance of the character at <paramref name="index"/> of <paramref name="text"/>. A surrogate pair is one glyph: the high half takes the
        /// advance of the code point and the low half takes none, so the length of the text and the character indices stay as they are.
        /// </summary>
        internal static float GetAdvanceAt(
            string  text,
            int     index,
            float   currentX,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            if (IsClusterTail(text, index, fontFace))
                return 0f;
            uint cp = CodePointAt(text, index);
            if (IsTagCharacter(cp))
                return 0f;
            if (cp > 0xFFFF || (fontFace != null && text.Length > 1 && EmojiSequences.For(text, fontFace)?.TryGetHead(index, out _, out _) == true))
            {
                if (RunAt(text, index, fontFace) is EmojiSequences.GlyphRun run)
                    return run.Advance * emScale;
                var gid = fontFace != null ? GlyphAt(text, index, fontFace, cp) : null;
                return gid != null ? (float)(fontFace!.Metrics.GetGlyphWidth(gid) * emScale) : fallbackWidth;
            }
            return GetCharAdvance(text[index], currentX, fontFace, emScale, fallbackWidth, firstTabOffset, tabStops, emPixels);
        }

        /// <summary>The advance GDI+ breaks lines with (see <see cref="GetBreakAdvance"/>) for the character at <paramref name="index"/>, a surrogate pair counting once.</summary>
        internal static float GetBreakAdvanceAt(
            string  text,
            int     index,
            float   currentX,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            if (IsClusterTail(text, index, fontFace))
                return 0f;
            uint cp = CodePointAt(text, index);
            if (IsTagCharacter(cp))
                return 0f;
            if (cp > 0xFFFF || (fontFace != null && text.Length > 1 && EmojiSequences.For(text, fontFace)?.TryGetHead(index, out _, out _) == true))
            {
                if (RunAt(text, index, fontFace) is EmojiSequences.GlyphRun run)
                    return (float)(Math.Round(run.Advance * 1.03, MidpointRounding.AwayFromZero) * emScale);
                var gid = fontFace != null ? GlyphAt(text, index, fontFace, cp) : null;
                return gid != null
                    ? (float)(Math.Round(fontFace!.Metrics.GetGlyphWidth(gid) * 1.03, MidpointRounding.AwayFromZero) * emScale)
                    : fallbackWidth;
            }
            return GetBreakAdvance(text[index], currentX, fontFace, emScale, fallbackWidth, firstTabOffset, tabStops, emPixels);
        }

        /// <summary>
        /// The advance GDI+ uses to decide where a line ends with the default format: the design advance grown by 3 % and rounded to a font
        /// unit. The glyphs are drawn at the design advances, so a line can end a little before the right edge.
        /// </summary>
        internal static float GetBreakAdvance(
            char    c,
            float   currentX,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            if (c != '\t' && !IsZeroWidth(c) && fontFace != null)
            {
                var gid = fontFace.Encoding.DecodeToGid(c);
                if (gid != null)
                    return (float)(Math.Round(fontFace.Metrics.GetGlyphWidth(gid) * 1.03, MidpointRounding.AwayFromZero) * emScale);
            }

            return GetCharAdvance(c, currentX, fontFace, emScale, fallbackWidth, firstTabOffset, tabStops, emPixels);
        }

        // ── Font-size conversion ─────────────────────────────────────────────

        internal static float FontSizeToPixels(float size, GraphicsUnit unit, float dpi)
        {
            switch (unit)
            {
                case GraphicsUnit.Pixel:      return size;
                case GraphicsUnit.Point:      return size * dpi / 72f;
                case GraphicsUnit.Inch:       return size * dpi;
                case GraphicsUnit.Document:   return size * dpi / 300f;
                case GraphicsUnit.Millimeter: return size * dpi / 25.4f;
                default:                      return size;
            }
        }

        // ── Private helpers ──────────────────────────────────────────────────

        private static List<string> SplitOnHardBreaks(string text)
        {
            var result = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    result.Add(text.Substring(start, i - start));
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    start = i + 1;
                }
                else if (text[i] == '\n')
                {
                    result.Add(text.Substring(start, i - start));
                    start = i + 1;
                }
            }
            result.Add(text.Substring(start));
            return result;
        }

        private static List<string> WordWrap(
            string  text,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   maxWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            var lines = new List<string>();
            if (maxWidth <= 0f || string.IsNullOrEmpty(text))
            {
                lines.Add(text ?? string.Empty);
                return lines;
            }

            int start = 0;
            while (start < text.Length)
            {
                int end = FindLineEnd(text, start, fontFace, emScale, fallbackWidth,
                                      maxWidth, firstTabOffset, tabStops, emPixels);
                lines.Add(text.Substring(start, end - start));
                start = end;
                if (start < text.Length && text[start] == ' ')
                    start++;
            }

            if (lines.Count == 0)
                lines.Add(string.Empty);

            return lines;
        }

        private static int FindLineEnd(
            string  text,
            int     startIdx,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   maxWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            float x = 0f;
            int lastSpace = startIdx;

            for (int i = startIdx; i < text.Length; i++)
            {
                char c = text[i];
                float adv = GetAdvanceAt(text, i, x, fontFace, emScale, fallbackWidth,
                                         firstTabOffset, tabStops, emPixels);
                x += adv;

                if (c == ' ') lastSpace = i;

                if (x > maxWidth && i > startIdx)
                    return lastSpace > startIdx ? lastSpace : i;
            }

            return text.Length;
        }

        private static float MeasureLineWidth(
            string  text,
            IFont?  fontFace,
            float   emScale,
            float   fallbackWidth,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            float x = 0f;
            for (int i = 0; i < text.Length; i++)
                x += GetAdvanceAt(text, i, x, fontFace, emScale, fallbackWidth,
                                  firstTabOffset, tabStops, emPixels);
            return x;
        }

        private static float AdvanceToNextTabStop(
            float   x,
            float   firstTabOffset,
            float[] tabStops,
            float   emPixels)
        {
            float defaultInterval = emPixels * 4f;
            if (defaultInterval <= 0f) defaultInterval = 48f;

            if (tabStops == null || tabStops.Length == 0)
                return (float)(Math.Floor(x / defaultInterval) + 1.0) * defaultInterval;

            float pos = firstTabOffset;
            if (x < pos) return pos;

            for (int i = 0; i < tabStops.Length; i++)
            {
                pos += tabStops[i];
                if (x < pos) return pos;
            }

            float lastInterval = tabStops[tabStops.Length - 1];
            if (lastInterval <= 0f) lastInterval = defaultInterval;
            float over = x - pos;
            return pos + ((float)Math.Floor(over / lastInterval) + 1f) * lastInterval;
        }
    }
}
