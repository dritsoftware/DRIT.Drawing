using System;
using System.Collections.Generic;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Glyphs;
using DRIT.Drawing.Font.Ttf;
using DRIT.Drawing.Font.Ttf.Tables;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// Measures text the way GDI+ (System.Drawing) <c>Graphics.MeasureString</c> does, so controls and reports that are
    /// sized from the measured text lay out the same. The rules were derived from System.Drawing.Common 8.0 on Windows:
    /// <list type="bullet">
    /// <item>Default format: every glyph advance is <c>round(1.03 × design advance)</c> font units, the width gets
    /// <c>em/3</c> of side padding, and the height gets <c>em/8</c>. A text that wraps may be at most
    /// <c>layout width − em/3</c> wide.</item>
    /// <item><see cref="StringFormat.GenericTypographic"/>: plain design advances, no padding; trailing spaces of a line
    /// do not count unless <see cref="StringFormatFlags.MeasureTrailingSpaces"/> is set.</item>
    /// <item>Height of one line: <c>winAscent + winDescent</c>; of n ≥ 2 lines: <c>n × lineSpacing</c>, where the line
    /// spacing is the larger of the hhea sum (with line gap) and the win sum.</item>
    /// </list>
    /// Text that spans more than one line is laid out by GDI+ with the font's <c>kern</c> pairs and with the side padding rounded
    /// down to 1/64 pixel; a single line is not kerned. Tabs follow the layout engine's tab stops rather than GDI+'s, a final
    /// line that is cut by a limited layout height is not trimmed at a character boundary, and characters the font lacks
    /// take half an em (GDI+ links another font).
    /// </summary>
    internal static class GdiPlusTextMeasurer
    {
        private const double DefaultAdvanceFactor = 1.03;

        /// <summary>True when the measurer covers the format; vertical text, first-line indents and justified text keep the layout engine.</summary>
        internal static bool CanMeasure(StringFormat? format)
        {
            if (format == null) return true;
            if ((format.FormatFlags & StringFormatFlags.DirectionVertical) != 0) return false;
            if (Math.Abs(format.FirstLineIndent) > 0.001f) return false;
            return format.Alignment != StringAlignment.Justify && format.Alignment != StringAlignment.Distributed;
        }

        internal static SizeF Measure(string text, Font font, float layoutWidth, float layoutHeight,
                                      StringFormat? format, float dpiX, float dpiY)
            => Measure(text, font, layoutWidth, layoutHeight, format, dpiX, dpiY, out _, out _);

        internal static SizeF Measure(string text, Font font, float layoutWidth, float layoutHeight,
                                      StringFormat? format, float dpiX, float dpiY,
                                      out int charactersFitted, out int linesFilled, FontFallbackChain? fallback = null)
        {
            charactersFitted = 0;
            linesFilled = 0;
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;

            bool typographic = format != null && format.IsTypographic;
            bool noWrap = format != null && (format.FormatFlags & StringFormatFlags.NoWrap) != 0;
            bool trailing = format != null && (format.FormatFlags & StringFormatFlags.MeasureTrailingSpaces) != 0;
            HotkeyPrefix hotkey = format?.HotkeyPrefix ?? HotkeyPrefix.None;
            float firstTabOffset = 0f;
            float[] tabStops = format != null ? format.GetTabStops(out firstTabOffset) : Array.Empty<float>();

            FontMetricsData metrics = font.FontFamily.GetMetricsData(font.Style);
            float em = TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, dpiY);
            double unitsPerEm = metrics.UnitsPerEm > 0 ? metrics.UnitsPerEm : 2048;
            float scale = (float)(em / unitsPerEm);
            var face = font.FontFamily.GetFontFace(font.Style);
            float fallbackAdvance = em * TextLayoutEngine.DefaultCharWidthFactor;

            float singleLine = (float)((metrics.HasWinMetrics ? metrics.WinAscent + metrics.WinDescent
                                                              : metrics.Ascender + metrics.HheaDescent) * scale);
            float pitch = (float)(metrics.LineSpacing * scale);
            if (singleLine < 1f) singleLine = em * 1.15f;
            if (pitch < singleLine) pitch = singleLine;

            float padding = typographic ? 0f : em / 3f;
            bool limitedWidth = layoutWidth > 0f && layoutWidth < float.MaxValue / 4f;
            float available = limitedWidth ? Math.Max(0f, layoutWidth - padding) : float.MaxValue;

            TtfKernTable? kernTable = (face as TtfFont)?.TtfTables.KernTable;
            bool kerning = false;

            // characters the font lacks take the advance of the font that drawing falls back to
            bool fallbackEnabled = fallback != null && (format == null || (format.FormatFlags & StringFormatFlags.NoFontFallback) == 0);
            FontFallbackResolver? resolver = fallbackEnabled ? new FontFallbackResolver(font.FontFamily, font.Style, fallback, true) : null;
            var fallbackFaces = new Dictionary<FontFamily, (IFont? Face, float Scale)>();

            float FallbackAdvance(char c, char next)
            {
                if (char.IsLowSurrogate(c))
                    return 0f;
                uint cp = char.IsHighSurrogate(c) && char.IsLowSurrogate(next) ? (uint)char.ConvertToUtf32(c, next) : c;
                FontFamily family = resolver!.ResolveFamily(cp);
                if (family == font.FontFamily)
                    return fallbackAdvance;
                if (!fallbackFaces.TryGetValue(family, out var entry))
                {
                    FontMetricsData fm = family.GetMetricsData(font.Style);
                    entry = (family.GetFontFace(font.Style), (float)(em / (fm.UnitsPerEm > 0 ? fm.UnitsPerEm : 2048)));
                    fallbackFaces[family] = entry;
                }

                var fgid = entry.Face?.Encoding.DecodeToGid(cp);
                if (fgid == null)
                    return fallbackAdvance;
                double units = entry.Face!.Metrics.GetGlyphWidth(fgid);
                if (!typographic) units = Math.Round(units * DefaultAdvanceFactor, MidpointRounding.AwayFromZero);
                return (float)(units * entry.Scale);
            }

            float GlyphAdvance(GlyphId glyph)
            {
                double units = face!.Metrics.GetGlyphWidth(glyph);
                if (!typographic) units = Math.Round(units * DefaultAdvanceFactor, MidpointRounding.AwayFromZero);
                return (float)(units * scale);
            }

            // the text is passed with the index because an emoji sequence is measured as a whole: its first character takes the advance of the glyph the
            // font has for it and the others take none
            float Advance(string t, int index, int limit, float x)
            {
                char c = t[index];
                char next = index + 1 < limit ? t[index + 1] : '\0';
                if (c == '\t' || TextLayoutEngine.IsZeroWidth(c))
                    return TextLayoutEngine.GetCharAdvance(c, x, face, scale, fallbackAdvance, firstTabOffset, tabStops, em);

                if (face != null && t.Length > 1)
                {
                    var sequences = EmojiSequences.For(t, face);
                    if (sequences != null)
                    {
                        if (sequences.IsTail(index))
                            return 0f;
                        if (sequences.TryGetRun(index, out EmojiSequences.GlyphRun run))
                        {
                            double runUnits = run.Advance;
                            if (!typographic) runUnits = Math.Round(runUnits * DefaultAdvanceFactor, MidpointRounding.AwayFromZero);
                            return (float)(runUnits * scale);
                        }
                        if (sequences.TryGetHead(index, out int sequenceGlyph, out _))
                            return GlyphAdvance(new GlyphUInt32Id((uint)sequenceGlyph));
                    }
                }

                if (char.IsSurrogate(c))
                {
                    if (TextLayoutEngine.IsPairTail(t, index))
                        return 0f;
                    uint cp = TextLayoutEngine.CodePointAt(t, index);
                    if (TextLayoutEngine.IsTagCharacter(cp))
                        return 0f;
                    // a character above U+FFFF takes the advance of the font that has it: the font of the text, otherwise the one drawing falls back to
                    if (face != null && face.Encoding.HasGlyph(cp) && face.Encoding.DecodeToGid(cp) is { } astral)
                        return GlyphAdvance(astral);
                    return resolver != null ? FallbackAdvance(c, next) : fallbackAdvance;
                }

                if (face != null)
                {
                    var gid = face.Encoding.DecodeToGid(c);
                    if (resolver != null && c > '\u007F' && !face.Encoding.HasGlyph(c))
                        return FallbackAdvance(c, next);
                    if (gid != null)
                    {
                        double units = face.Metrics.GetGlyphWidth(gid);
                        if (!typographic) units = Math.Round(units * DefaultAdvanceFactor, MidpointRounding.AwayFromZero);
                        float advance = (float)(units * scale);
                        if (kerning && next != '\0' && gid is GlyphUInt32Id left)
                        {
                            var nextGid = face.Encoding.DecodeToGid(next);
                            if (nextGid is GlyphUInt32Id right && left.Value <= ushort.MaxValue && right.Value <= ushort.MaxValue)
                                advance += kernTable!.GetKerning((ushort)left.Value, (ushort)right.Value) * scale;
                        }
                        return advance;
                    }
                }
                return fallbackAdvance;
            }

            // the width of a trimmed line: GDI+ takes the ellipsis at its plain advance and drops the spaces before it
            float TrimmedWidth(string cut)
            {
                string text2 = cut;
                while (text2.Contains(" " + StringBoxFitter.Ellipsis)) text2 = text2.Replace(" " + StringBoxFitter.Ellipsis, StringBoxFitter.Ellipsis);
                text2 = text2.TrimEnd(' ');
                float w = WidthOf(text2, 0, text2.Length, Advance);
                if (!typographic)
                    foreach (char ch in text2)
                        if (ch == '\u2026' && face != null && face.Encoding.DecodeToGid(ch) is { } gid)
                        {
                            double units = face.Metrics.GetGlyphWidth(gid);
                            w -= (float)((Math.Round(units * DefaultAdvanceFactor, MidpointRounding.AwayFromZero) - units) * scale);
                        }
                return w;
            }

            var paragraphs = new List<string>();
            var terminators = new List<int>();     // the characters a paragraph counts beyond its own text: the line break and any hotkey markers
            foreach (string rawParagraph in SplitParagraphs(text, out List<int> breakLengths))
            {
                string stripped = hotkey == HotkeyPrefix.None ? rawParagraph : StripHotkeys(rawParagraph);
                terminators.Add(breakLengths[paragraphs.Count] + rawParagraph.Length - stripped.Length);
                // Arabic letters are measured in the joined forms that are drawn
                if (face != null && ArabicShaper.NeedsShaping(stripped, 0, stripped.Length))
                    stripped = ArabicShaper.Shape(stripped, 0, stripped.Length, c => face.Encoding.HasGlyph(c));
                paragraphs.Add(stripped);
            }

            var lineWidths = new List<float>();
            var lineChars = new List<int>();
            var lineStarts = new List<int>();
            var lineParagraphs = new List<int>();
            void Collect()
            {
                lineWidths.Clear(); lineChars.Clear(); lineStarts.Clear(); lineParagraphs.Clear();
                for (int p = 0; p < paragraphs.Count; p++)
                {
                    int before = lineWidths.Count;
                    AddLines(paragraphs[p], Advance, available, noWrap, trailing, lineWidths, lineChars, lineStarts);
                    for (int i = before; i < lineWidths.Count; i++) lineParagraphs.Add(p);
                    if (lineWidths.Count > before) lineChars[lineChars.Count - 1] += terminators[p];
                }
            }

            Collect();
            if (lineWidths.Count == 0) return SizeF.Empty;

            if (lineWidths.Count > 1)
            {
                if (kernTable != null && kernTable.PairCount > 0)
                {
                    kerning = true;
                    Collect();
                }

                padding = (float)Math.Floor(padding * 64f) / 64f;
            }

            int lines = lineWidths.Count;
            bool lineLimit = format != null && (format.FormatFlags & StringFormatFlags.LineLimit) != 0;
            float gap = typographic ? 0f : em / 8f;
            float Natural(int count) => (count == 1 ? singleLine : count * pitch) + gap;

            // A box shows the lines that fit whole. Without LineLimit a line that is only partly inside also counts once about a third of its ascent is visible.
            // With neither LineLimit nor trimming the lines run past the box: they are all counted and only the height is cut to the box.
            StringTrimming trimming = format?.Trimming ?? StringTrimming.Character;
            int shown = lines;
            bool boxed = layoutHeight > 0f && layoutHeight < float.MaxValue / 4f;
            bool heightLimited = boxed && Natural(lines) > layoutHeight && (lineLimit || trimming != StringTrimming.None);
            if (heightLimited)
            {
                float ascent = (float)((metrics.HasWinMetrics ? metrics.WinAscent : metrics.Ascender) * scale);
                shown = 0;
                while (shown < lines)
                {
                    float used = shown == 0 ? 0f : shown * pitch;
                    bool visible = lineLimit ? (shown + 1) * pitch <= layoutHeight + 0.01f
                                             : layoutHeight - used >= 0.32f * ascent;
                    if (!visible) break;
                    shown++;
                }

                if (shown == 0 && lineLimit)
                    return new SizeF(0f, gap);
                if (shown == 0)
                    shown = 1;
            }

            bool anyTrimmed = false;
            // the characters of the lines that are shown; trimming cuts the last of them, and any line that is too wide for a box that does not wrap
            int fitted = 0;
            for (int i = 0; i < shown; i++)
            {
                int chars = lineChars[i];
                bool lastShown = i == shown - 1 && shown < lines;
                bool tooWide = noWrap && limitedWidth && lineWidths[i] > available + 0.01f;
                if (trimming != StringTrimming.None && (lastShown || tooWide))
                {
                    string paragraph = paragraphs[lineParagraphs[i]];
                    string rest = paragraph.Substring(lineStarts[i]);
                    string? cut = StringBoxFitter.Trim(rest, available, trimming, lastShown,
                        candidate => WidthOf(candidate, 0, candidate.Length, Advance));
                    if (cut != null)
                    {
                        bool ellipsis = trimming == StringTrimming.EllipsisCharacter || trimming == StringTrimming.EllipsisWord || trimming == StringTrimming.EllipsisPath;
                        int kept = ellipsis && cut.EndsWith(StringBoxFitter.Ellipsis, StringComparison.Ordinal) ? cut.Length - 1 : cut.Length;
                        if (trimming == StringTrimming.EllipsisPath)
                            kept = rest.Length;   // the middle is replaced, so the rest of the text counts as fitted
                        if (trimming == StringTrimming.Word || trimming == StringTrimming.EllipsisWord)
                            while (kept < rest.Length && rest[kept] == ' ') kept++;   // a word that ends the cut takes the spaces after it
                        int p = lineParagraphs[i];
                        bool endsParagraph = i + 1 >= lineParagraphs.Count || lineParagraphs[i + 1] != p;
                        int ownChars = endsParagraph ? chars - terminators[p] : chars;
                        if (cut != rest || lastShown)
                        {
                            if (!endsParagraph || kept < ownChars) chars = kept;
                            lineWidths[i] = TrimmedWidth(cut);
                            anyTrimmed = true;
                        }
                    }
                }

                fitted += chars;
            }

            charactersFitted = fitted;
            linesFilled = shown;

            // a single line of a longer or trimmed text is as tall as a line of a longer text
            float height = shown == 1 && (anyTrimmed || lines > 1) ? pitch + gap : Natural(shown);
            if (boxed && height > layoutHeight && (format == null || (format.FormatFlags & StringFormatFlags.NoClip) == 0))
                height = layoutHeight;

            float width = 0f;
            for (int i = 0; i < shown; i++)
                if (lineWidths[i] > width) width = lineWidths[i];
            width += padding;
            if (limitedWidth && width > layoutWidth) width = layoutWidth;
            return new SizeF(width, height);
        }

        private static void AddLines(string paragraph, Func<string, int, int, float, float> advance, float available,
                                     bool noWrap, bool countTrailingSpaces, List<float> lineWidths, List<int> lineChars, List<int> lineStarts)
        {
            int length = paragraph.Length;
            if (length == 0)
            {
                lineWidths.Add(0f);
                lineChars.Add(0);
                lineStarts.Add(0);
                return;
            }

            int start = 0;
            while (start < length)
            {
                float x = 0f;
                float visible = 0f;      // width up to and including the last non-space character
                int lastBreak = -1;      // index just after the last space seen on this line
                int end = length;
                for (int i = start; i < length; i++)
                {
                    char c = paragraph[i];
                    float a = advance(paragraph, i, length, x);
                    if (!noWrap && c != ' ' && x + a > available && i > start)
                    {
                        end = lastBreak > start ? lastBreak : i;
                        break;
                    }

                    x += a;
                    if (c == ' ') lastBreak = i + 1;
                    else visible = x;
                }

                float lineWidth;
                if (end == length || countTrailingSpaces)
                {
                    // the final line of a paragraph and every line of a format that measures trailing spaces
                    lineWidth = countTrailingSpaces ? WidthOf(paragraph, start, end, advance) : visible;
                }
                else
                {
                    lineWidth = WidthOf(paragraph, start, end, advance, trimTrailingSpaces: true);
                }

                lineWidths.Add(lineWidth);
                lineStarts.Add(start);
                start = end;
                while (start < length && paragraph[start] == ' ' && !countTrailingSpaces) start++;   // spaces hang at the end of the wrapped line
                lineChars.Add(start - lineStarts[lineStarts.Count - 1]);
            }
        }

        private static float WidthOf(string text, int start, int end, Func<string, int, int, float, float> advance, bool trimTrailingSpaces = false)
        {
            int last = end;
            if (trimTrailingSpaces)
                while (last > start && text[last - 1] == ' ') last--;
            float x = 0f;
            for (int i = start; i < last; i++) x += advance(text, i, last, x);
            return x;
        }

        private static List<string> SplitParagraphs(string text, out List<int> breakLengths)
        {
            var result = new List<string>();
            breakLengths = new List<int>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\n')
                {
                    result.Add(text.Substring(start, i - start));
                    int breakLength = 1;
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { i++; breakLength = 2; }
                    breakLengths.Add(breakLength);
                    start = i + 1;
                }
            }

            // a final line break does not start another line
            if (start < text.Length || result.Count == 0)
            {
                result.Add(text.Substring(start));
                breakLengths.Add(0);
            }
            return result;
        }

        private static string StripHotkeys(string text)
        {
            if (text.IndexOf('&') < 0) return text;
            var sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '&')
                {
                    if (i + 1 < text.Length && text[i + 1] == '&') { sb.Append('&'); i++; }
                    continue;
                }
                sb.Append(text[i]);
            }
            return sb.ToString();
        }
    }
}
