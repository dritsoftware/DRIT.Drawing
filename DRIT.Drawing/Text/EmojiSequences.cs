using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Glyphs;
using DRIT.Drawing.Font.Ttf;

namespace DRIT.Drawing.Text
{
    /// <summary>
    /// The emoji sequences of a text and the glyphs a font has for them. A flag, a face with a skin tone, a keycap or a family is several code
    /// points, and an emoji font draws it as one glyph: the font substitutes the glyphs of the sequence with the glyph of the whole in its "ccmp"
    /// feature. Without such a font the code points stay what they were and are drawn side by side. Some fonts (Segoe UI Emoji) substitute a family
    /// with the glyphs of its people and arrange them with the "dist", "mark" and "mkmk" positioning features: that is a run of several glyphs with
    /// offsets, drawn as one unit.
    /// </summary>
    internal sealed class EmojiSequences
    {
        private static readonly char[] Triggers = { '\u200D', '\uFE0F', '\u20E3', '\uD83C', '\uDB40' };

        private static readonly ConditionalWeakTable<IFont, EngineHolder> Engines = new ConditionalWeakTable<IFont, EngineHolder>();

        [ThreadStatic] private static string? _lastText;
        [ThreadStatic] private static IFont? _lastFont;
        [ThreadStatic] private static EmojiSequences? _lastResult;

        private static readonly string[] PositioningFeatures = { "dist", "mark", "mkmk" };

        private sealed class EngineHolder
        {
            internal OpenTypeLookups? Engine;
            internal OpenTypeLookups? Positioning;
            internal byte[]? Cmap;
        }

        /// <summary>The glyphs a sequence is drawn with, when there are several: their positions relative to the start of the sequence and its advance, in font units (y up).</summary>
        internal sealed class GlyphRun
        {
            internal int[] Glyphs = Array.Empty<int>();
            internal int[] X = Array.Empty<int>();
            internal int[] Y = Array.Empty<int>();
            internal int Advance;
        }

        private readonly int[] _length;
        private readonly int[] _glyph;
        private readonly int[] _headOf;
        private readonly GlyphRun?[] _run;

        private EmojiSequences(int length)
        {
            _length = new int[length];
            _glyph = new int[length];
            _headOf = new int[length];
            _run = new GlyphRun?[length];
            for (int i = 0; i < length; i++)
                _headOf[i] = -1;
        }

        /// <summary>The sequences of <paramref name="text"/> that <paramref name="font"/> draws as one glyph; null when there are none.</summary>
        internal static EmojiSequences? For(string text, IFont? font)
        {
            if (font == null || text.Length < 2)
                return null;
            if (ReferenceEquals(text, _lastText) && ReferenceEquals(font, _lastFont))
                return _lastResult;

            EmojiSequences? result = Find(text, font);
            _lastText = text;
            _lastFont = font;
            _lastResult = result;
            return result;
        }

        /// <summary>True for a character inside a sequence, after its first one: it is drawn and measured together with the head.</summary>
        internal bool IsTail(int index) => _headOf[index] >= 0;

        /// <summary>The glyph of the sequence that starts at <paramref name="index"/> and the number of UTF-16 units it takes; false when none starts there.</summary>
        internal bool TryGetHead(int index, out int glyph, out int units)
        {
            glyph = _glyph[index];
            units = _length[index];
            return units > 0;
        }

        /// <summary>The glyphs of the sequence that starts at <paramref name="index"/> when it is drawn with several; false for a single glyph or no sequence.</summary>
        internal bool TryGetRun(int index, out GlyphRun run)
        {
            run = _run[index]!;
            return run != null;
        }

        // ── Finding the sequences ────────────────────────────────────────────

        private static EmojiSequences? Find(string text, IFont font)
        {
            if (text.IndexOfAny(Triggers) < 0)
                return null;

            OpenTypeLookups? engine = EngineOf(font);
            EmojiSequences? result = null;
            var glyphs = new List<int>();

            for (int i = 0; i < text.Length;)
            {
                int units = LengthAt(text, i);
                if (units > 0 && TryShape(text, i, units, font, engine, glyphs, out GlyphRun? run))
                {
                    result ??= new EmojiSequences(text.Length);
                    result._length[i] = units;
                    result._glyph[i] = glyphs[0];
                    result._run[i] = run;
                    for (int k = 1; k < units; k++)
                        result._headOf[i + k] = i;
                    i += units;
                }
                else
                {
                    i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                }
            }
            return result;
        }

        private static EngineHolder HolderOf(IFont font)
        {
            EngineOf(font);
            Engines.TryGetValue(font, out EngineHolder? holder);
            return holder!;
        }

        private static OpenTypeLookups? EngineOf(IFont font)
        {
            if (!Engines.TryGetValue(font, out EngineHolder? holder))
            {
                holder = new EngineHolder();
                if (font is TtfFont cmapFont)
                    holder.Cmap = cmapFont.TtfTables.CMapTable?.RawBytes;
                if (font is TtfFont ttf && ttf.TtfTables.GsubTable != null)
                {
                    OpenTypeLookups? engine = OpenTypeLookups.Create(ttf.TtfTables.GsubTable.RawBytes);
                    if (engine != null && (engine.HasFeature("ccmp") || engine.HasFeature("liga")))
                        holder.Engine = engine;
                }
                if (font is TtfFont withGpos && withGpos.TtfTables.GposTable != null)
                    holder.Positioning = OpenTypeLookups.Create(withGpos.TtfTables.GposTable.RawBytes, true);
                Engines.Add(font, holder);
            }
            return holder.Engine;
        }

        // The sequence as the glyphs of the font, run through its substitutions; true when the font turns it into one glyph, or into several that
        // it positions (the run). A sequence the font does not change stays as it is: its parts are drawn side by side.
        private static bool TryShape(string text, int index, int units, IFont font, OpenTypeLookups? engine, List<int> glyphs, out GlyphRun? run)
        {
            run = null;
            glyphs.Clear();
            byte[]? cmap = HolderOf(font).Cmap;
            for (int k = index; k < index + units;)
            {
                uint cp = TextLayoutEngine.CodePointAt(text, k);
                k += cp > 0xFFFF ? 2 : 1;

                // a variation selector after a character is part of it: the glyph of the pair when the font has one, otherwise the glyph of the character
                bool selector = k < index + units && (text[k] == '\uFE0F' || text[k] == '\uFE0E');
                if (selector && cmap != null && VariationSelectorMap.TryGetGlyph(cmap, cp, text[k], out int pairGlyph))
                {
                    glyphs.Add(pairGlyph);
                    k++;
                    continue;
                }
                if (selector)
                    k++;

                if (font.Encoding.HasGlyph(cp) && font.Encoding.DecodeToGid(cp) is GlyphUInt32Id id)
                    glyphs.Add((int)id.Value);
                else if (!IsInvisible(cp))
                    return false;
            }
            if (glyphs.Count == 0)
                return false;

            bool changed = false;
            if (engine != null && glyphs.Count > 1)
            {
                var work = new List<int>(glyphs);
                if (engine.Apply("ccmp", work) && (!engine.HasFeature("liga") || engine.Apply("liga", work)))
                {
                    changed = work.Count != glyphs.Count;
                    for (int i = 0; !changed && i < work.Count; i++)
                        changed = work[i] != glyphs[i];
                    glyphs.Clear();
                    glyphs.AddRange(work);
                }
            }
            if (glyphs.Count == 1)
                return true;
            if (!changed)
                return false;

            run = Arrange(font, glyphs);
            return run != null;
        }

        // Places the glyphs of a sequence one after the other, moved by the positioning features of the font.
        private static GlyphRun? Arrange(IFont font, List<int> glyphs)
        {
            OpenTypeLookups? positioning = HolderOf(font).Positioning;
            GlyphAdjustment[]? adjustments = positioning?.Position(PositioningFeatures, glyphs);
            int count = glyphs.Count;
            var run = new GlyphRun { Glyphs = glyphs.ToArray(), X = new int[count], Y = new int[count] };
            int pen = 0;
            for (int i = 0; i < count; i++)
            {
                GlyphAdjustment a = adjustments != null ? adjustments[i] : new GlyphAdjustment { AttachedTo = -1 };
                if (a.AttachedTo >= 0 && a.AttachedTo < i)
                {
                    run.X[i] = run.X[a.AttachedTo] + a.AttachX + a.XPlacement;
                    run.Y[i] = run.Y[a.AttachedTo] + a.AttachY + a.YPlacement;
                    continue;
                }
                run.X[i] = pen + a.XPlacement;
                run.Y[i] = a.YPlacement;
                pen += (int)Math.Round(font.Metrics.GetGlyphWidth(new GlyphUInt32Id((uint)glyphs[i]))) + a.XAdvance;
            }
            run.Advance = pen;
            return run;
        }

        private static bool IsInvisible(uint cp) => cp == 0x200D || cp == 0xFE0F || cp == 0xFE0E;

        // ── The grammar of a sequence (the part of UTS #51 that does not need the font) ──

        /// <summary>
        /// The number of UTF-16 units of the emoji sequence that starts at <paramref name="index"/>; 0 when the character starts none. A sequence is a
        /// pair of regional indicators, a keycap, or an emoji with a variation selector, a skin tone, tag characters or a zero-width joiner and more emoji.
        /// </summary>
        internal static int LengthAt(string text, int index)
        {
            uint cp = TextLayoutEngine.CodePointAt(text, index);
            int p = index + (cp > 0xFFFF ? 2 : 1);

            if (cp >= 0x1F1E6 && cp <= 0x1F1FF)
            {
                if (p < text.Length)
                {
                    uint next = TextLayoutEngine.CodePointAt(text, p);
                    if (next >= 0x1F1E6 && next <= 0x1F1FF)
                        return p + 2 - index;
                }
                return 0;
            }

            if ((cp >= '0' && cp <= '9') || cp == '#' || cp == '*')
            {
                int q = p;
                if (q < text.Length && text[q] == '\uFE0F')
                    q++;
                return q < text.Length && text[q] == '\u20E3' ? q + 1 - index : 0;
            }

            if (!IsEmojiBase(cp))
                return 0;

            bool joined = false;
            while (true)
            {
                int before = p;
                if (p < text.Length && (text[p] == '\uFE0F' || text[p] == '\uFE0E'))
                    p++;
                if (p < text.Length && text[p] == '\u20E3')
                    p++;
                if (p < text.Length)
                {
                    uint modifier = TextLayoutEngine.CodePointAt(text, p);
                    if (modifier >= 0x1F3FB && modifier <= 0x1F3FF)
                        p += 2;
                }
                // tag characters spell the region of a subdivision flag and end with the cancel tag
                int tags = p;
                while (tags + 1 < text.Length && TextLayoutEngine.CodePointAt(text, tags) >= 0xE0020 && TextLayoutEngine.CodePointAt(text, tags) <= 0xE007E)
                    tags += 2;
                if (tags > p && tags + 1 < text.Length && TextLayoutEngine.CodePointAt(text, tags) == 0xE007F)
                    p = tags + 2;
                if (p > before)
                    joined = true;

                if (p + 1 < text.Length && text[p] == '\u200D')
                {
                    uint following = TextLayoutEngine.CodePointAt(text, p + 1);
                    if (IsEmojiBase(following))
                    {
                        p += 1 + (following > 0xFFFF ? 2 : 1);
                        joined = true;
                        continue;
                    }
                }
                break;
            }
            return joined ? p - index : 0;
        }

        /// <summary>True for the code points that start an emoji: the pictograph blocks, the symbols that have emoji forms and a few single ones.</summary>
        internal static bool IsEmojiBase(uint cp)
            => (cp >= 0x1F000 && cp <= 0x1FAFF)
            || (cp >= 0x2190 && cp <= 0x2BFF)
            || cp == 0xA9 || cp == 0xAE || cp == 0x203C || cp == 0x2049 || cp == 0x2122 || cp == 0x2139
            || cp == 0x3030 || cp == 0x303D || cp == 0x3297 || cp == 0x3299;
    }
}
