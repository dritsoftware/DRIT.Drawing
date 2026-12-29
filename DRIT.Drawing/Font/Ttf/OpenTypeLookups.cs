using System;
using System.Collections.Generic;

namespace DRIT.Drawing.Font.Ttf
{
    /// <summary>
    /// What a positioning lookup did to one glyph, in font units: it moves the glyph, widens its advance, or attaches it to an earlier glyph.
    /// </summary>
    internal struct GlyphAdjustment
    {
        internal int XPlacement, YPlacement, XAdvance, YAdvance;

        /// <summary>The index of the glyph this one is attached to (a mark on its base), or -1.</summary>
        internal int AttachedTo;

        /// <summary>Where the glyph lies relative to the origin of the glyph it is attached to.</summary>
        internal int AttachX, AttachY;
    }

    /// <summary>
    /// Applies the lookups of an OpenType "GSUB" table (glyph substitution) or "GPOS" table (glyph positioning) to a string of glyphs. Substitution:
    /// single, multiple, alternate (first alternate) and ligature lookups. Positioning: single adjustments and mark attachment (a mark on a base, a mark
    /// on a mark). Both: the two context lookups with their nested lookups, and the extension wrapper. It exists for the sequences of the emoji fonts
    /// (flags, skin tones, families), which those fonts store as ligatures under "ccmp" and arrange with positioning. The lookup flags (ignored marks and
    /// so on), pair adjustments and the reverse chaining lookup are not applied.
    /// Ref: OpenType spec, tables GSUB and GPOS.
    /// </summary>
    internal sealed class OpenTypeLookups
    {
        private const int MaxNesting = 6;

        private readonly byte[] _d;
        private readonly bool _positioning;
        private GlyphAdjustment[]? _adjustments;
        private readonly int _lookupList;
        private readonly int _lookupCount;
        private readonly Dictionary<string, int[]> _featureLookups = new Dictionary<string, int[]>(StringComparer.Ordinal);

        private OpenTypeLookups(byte[] d, bool positioning, int lookupList, int lookupCount)
        {
            _d = d;
            _positioning = positioning;
            _lookupList = lookupList;
            _lookupCount = lookupCount;
        }

        /// <summary>Reads the lookup and feature lists of a GSUB (<paramref name="positioning"/> false) or GPOS table; null when the table is damaged or has no lookups.</summary>
        internal static OpenTypeLookups? Create(byte[] gsub, bool positioning = false)
        {
            try
            {
                if (gsub == null || gsub.Length < 10)
                    return null;
                int featureList = U16(gsub, 6);
                int lookupList = U16(gsub, 8);
                if (featureList == 0 || lookupList == 0)
                    return null;

                var engine = new OpenTypeLookups(gsub, positioning, lookupList, U16(gsub, lookupList));
                var byTag = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);
                int featureCount = U16(gsub, featureList);
                for (int i = 0; i < featureCount; i++)
                {
                    int record = featureList + 2 + 6 * i;
                    string tag = new string(new[] { (char)gsub[record], (char)gsub[record + 1], (char)gsub[record + 2], (char)gsub[record + 3] });
                    int feature = featureList + U16(gsub, record + 4);
                    int lookups = U16(gsub, feature + 2);
                    if (!byTag.TryGetValue(tag, out var set))
                        byTag[tag] = set = new SortedSet<int>();
                    for (int k = 0; k < lookups; k++)
                        set.Add(U16(gsub, feature + 4 + 2 * k));
                }
                foreach (var pair in byTag)
                {
                    var list = new int[pair.Value.Count];
                    pair.Value.CopyTo(list);
                    engine._featureLookups[pair.Key] = list;
                }
                return engine._lookupCount > 0 ? engine : null;
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
        }

        /// <summary>True when the table has a feature with this tag.</summary>
        internal bool HasFeature(string tag) => _featureLookups.ContainsKey(tag);

        /// <summary>
        /// Applies the lookups of a feature, in lookup order, to the glyphs. False (the glyphs may be half changed, so callers work on a copy) when the
        /// table is damaged.
        /// </summary>
        internal bool Apply(string featureTag, List<int> glyphs)
        {
            if (!_featureLookups.TryGetValue(featureTag, out int[]? lookups))
                return true;
            try
            {
                foreach (int lookup in lookups)
                    ApplyLookup(lookup, glyphs);
                return true;
            }
            catch (IndexOutOfRangeException)
            {
                return false;
            }
        }

        /// <summary>
        /// Applies the lookups of positioning features, all together in lookup order, and returns the adjustments, one per glyph. The glyphs are not
        /// changed. Null when the table is damaged.
        /// </summary>
        internal GlyphAdjustment[]? Position(IReadOnlyList<string> featureTags, IReadOnlyList<int> glyphs)
        {
            var adjustments = new GlyphAdjustment[glyphs.Count];
            for (int i = 0; i < adjustments.Length; i++)
                adjustments[i].AttachedTo = -1;
            var merged = new SortedSet<int>();
            foreach (string tag in featureTags)
                if (_featureLookups.TryGetValue(tag, out int[]? found))
                    merged.UnionWith(found);
            if (merged.Count == 0)
                return adjustments;
            int[] lookups = new int[merged.Count];
            merged.CopyTo(lookups);

            _adjustments = adjustments;
            var list = new List<int>(glyphs);
            try
            {
                foreach (int lookup in lookups)
                    ApplyLookup(lookup, list);
                return adjustments;
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
            finally
            {
                _adjustments = null;
            }
        }

        private void ApplyLookup(int lookup, List<int> g)
        {
            int pos = 0;
            int budget = g.Count * 8 + 64;
            while (pos < g.Count && budget-- > 0)
            {
                if (ApplyAt(lookup, g, pos, 0, out int advance))
                    pos += Math.Max(advance, 0);
                else
                    pos++;
            }
        }

        // Applies one lookup at one position (the first subtable that matches); advance is how far the position moves in the changed string.
        private bool ApplyAt(int lookup, List<int> g, int pos, int depth, out int advance)
        {
            advance = 1;
            if (lookup < 0 || lookup >= _lookupCount || pos < 0 || pos >= g.Count)
                return false;

            int lookupOffset = _lookupList + U16(_d, _lookupList + 2 + 2 * lookup);
            int type = U16(_d, lookupOffset);
            int subtables = U16(_d, lookupOffset + 4);
            for (int s = 0; s < subtables; s++)
            {
                int sub = lookupOffset + U16(_d, lookupOffset + 6 + 2 * s);
                int subType = type;
                if (type == (_positioning ? 9 : 7))
                {
                    subType = U16(_d, sub + 2);
                    sub += (int)U32(_d, sub + 4);
                }
                if (ApplySubtable(subType, sub, g, pos, depth, out advance))
                    return true;
            }
            advance = 1;
            return false;
        }

        private bool ApplySubtable(int type, int sub, List<int> g, int pos, int depth, out int advance)
        {
            advance = 1;
            if (_positioning)
            {
                switch (type)
                {
                    case 1: return SinglePosition(sub, g, pos);
                    case 4: return MarkAttachment(sub, g, pos, false);
                    case 6: return MarkAttachment(sub, g, pos, true);
                    case 7: return Context(sub, g, pos, depth, out advance);
                    case 8: return ChainContext(sub, g, pos, depth, out advance);
                    default: return false;
                }
            }
            switch (type)
            {
                case 1: return Single(sub, g, pos);
                case 2: return Multiple(sub, g, pos, out advance);
                case 3: return Alternate(sub, g, pos);
                case 4: return Ligature(sub, g, pos);
                case 5: return Context(sub, g, pos, depth, out advance);
                case 6: return ChainContext(sub, g, pos, depth, out advance);
                default: return false;
            }
        }

        // ── Positioning lookups ──────────────────────────────────────────────

        private bool SinglePosition(int sub, List<int> g, int pos)
        {
            if (_adjustments == null)
                return false;
            int format = U16(_d, sub);
            int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (index < 0)
                return false;
            int valueFormat = U16(_d, sub + 4);
            int size = ValueSize(valueFormat);
            if (format == 1)
                AddValue(valueFormat, sub + 6, ref _adjustments[pos]);
            else if (format == 2 && index < U16(_d, sub + 6))
                AddValue(valueFormat, sub + 8 + size * index, ref _adjustments[pos]);
            else
                return false;
            return true;
        }

        private static int ValueSize(int format)
        {
            int size = 0;
            for (int bit = 0; bit < 8; bit++)
                if ((format >> bit & 1) != 0)
                    size += 2;
            return size;
        }

        // reads a value record: placement and advance in font units; the device tables are skipped
        private void AddValue(int format, int at, ref GlyphAdjustment adjustment)
        {
            if ((format & 0x1) != 0) { adjustment.XPlacement += S16(_d, at); at += 2; }
            if ((format & 0x2) != 0) { adjustment.YPlacement += S16(_d, at); at += 2; }
            if ((format & 0x4) != 0) { adjustment.XAdvance += S16(_d, at); at += 2; }
            if ((format & 0x8) != 0) { adjustment.YAdvance += S16(_d, at); }
        }

        // a mark glyph on a base glyph (type 4) or on another mark (type 6): the mark's anchor goes onto the anchor of the base for the mark's class
        private bool MarkAttachment(int sub, List<int> g, int pos, bool onMark)
        {
            if (_adjustments == null || pos == 0 || U16(_d, sub) != 1)
                return false;
            int markIndex = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (markIndex < 0)
                return false;

            // the base is the glyph before the mark; for a mark on a mark that is the previous mark, for a mark on a base the nearest glyph before the marks
            int baseCoverage = sub + U16(_d, sub + 4);
            int j = pos - 1;
            if (!onMark)
                while (j > 0 && _adjustments[j].AttachedTo >= 0)
                    j--;
            int baseIndex = Coverage(baseCoverage, g[j]);
            if (baseIndex < 0)
                return false;

            int classCount = U16(_d, sub + 6);
            int markArray = sub + U16(_d, sub + 8);
            int baseArray = sub + U16(_d, sub + 10);
            if (markIndex >= U16(_d, markArray))
                return false;
            int markRecord = markArray + 2 + 4 * markIndex;
            int markClass = U16(_d, markRecord);
            if (markClass >= classCount || baseIndex >= U16(_d, baseArray))
                return false;
            int markAnchor = markArray + U16(_d, markRecord + 2);
            int baseAnchorOffset = U16(_d, baseArray + 2 + 2 * (baseIndex * classCount + markClass));
            if (baseAnchorOffset == 0)
                return false;
            int baseAnchor = baseArray + baseAnchorOffset;

            _adjustments[pos].AttachedTo = j;
            _adjustments[pos].AttachX = S16(_d, baseAnchor + 2) - S16(_d, markAnchor + 2);
            _adjustments[pos].AttachY = S16(_d, baseAnchor + 4) - S16(_d, markAnchor + 4);
            return true;
        }

        // ── Lookup types ─────────────────────────────────────────────────────

        private bool Single(int sub, List<int> g, int pos)
        {
            int format = U16(_d, sub);
            int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (index < 0)
                return false;
            if (format == 1)
                g[pos] = (g[pos] + S16(_d, sub + 4)) & 0xFFFF;
            else if (format == 2)
            {
                if (index >= U16(_d, sub + 4))
                    return false;
                g[pos] = U16(_d, sub + 6 + 2 * index);
            }
            else
                return false;
            return true;
        }

        private bool Multiple(int sub, List<int> g, int pos, out int advance)
        {
            advance = 1;
            int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (U16(_d, sub) != 1 || index < 0 || index >= U16(_d, sub + 4))
                return false;
            int sequence = sub + U16(_d, sub + 6 + 2 * index);
            int count = U16(_d, sequence);
            var replacement = new int[count];
            for (int i = 0; i < count; i++)
                replacement[i] = U16(_d, sequence + 2 + 2 * i);
            g.RemoveAt(pos);
            g.InsertRange(pos, replacement);
            advance = count;
            return true;
        }

        private bool Alternate(int sub, List<int> g, int pos)
        {
            int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (U16(_d, sub) != 1 || index < 0 || index >= U16(_d, sub + 4))
                return false;
            int set = sub + U16(_d, sub + 6 + 2 * index);
            if (U16(_d, set) == 0)
                return false;
            g[pos] = U16(_d, set + 2);
            return true;
        }

        private bool Ligature(int sub, List<int> g, int pos)
        {
            int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
            if (U16(_d, sub) != 1 || index < 0 || index >= U16(_d, sub + 4))
                return false;
            int set = sub + U16(_d, sub + 6 + 2 * index);
            int ligatures = U16(_d, set);
            for (int i = 0; i < ligatures; i++)
            {
                int lig = set + U16(_d, set + 2 + 2 * i);
                int components = U16(_d, lig + 2);
                if (components < 1 || pos + components > g.Count)
                    continue;
                bool match = true;
                for (int k = 1; k < components && match; k++)
                    match = g[pos + k] == U16(_d, lig + 4 + 2 * (k - 1));
                if (!match)
                    continue;
                g[pos] = U16(_d, lig);
                g.RemoveRange(pos + 1, components - 1);
                return true;
            }
            return false;
        }

        private bool Context(int sub, List<int> g, int pos, int depth, out int advance)
        {
            advance = 1;
            int format = U16(_d, sub);
            if (format == 1)
            {
                int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
                if (index < 0 || index >= U16(_d, sub + 4))
                    return false;
                int offset = U16(_d, sub + 6 + 2 * index);
                if (offset == 0)
                    return false;
                int set = sub + offset;
                int rules = U16(_d, set);
                for (int r = 0; r < rules; r++)
                {
                    int rule = set + U16(_d, set + 2 + 2 * r);
                    int glyphCount = U16(_d, rule);
                    int lookupCount = U16(_d, rule + 2);
                    if (pos + glyphCount > g.Count)
                        continue;
                    bool match = true;
                    for (int k = 1; k < glyphCount && match; k++)
                        match = g[pos + k] == U16(_d, rule + 4 + 2 * (k - 1));
                    if (match)
                        return Nested(rule + 4 + 2 * (glyphCount - 1), lookupCount, g, pos, glyphCount, depth, out advance);
                }
                return false;
            }
            if (format == 2)
            {
                if (Coverage(sub + U16(_d, sub + 2), g[pos]) < 0)
                    return false;
                int classDef = sub + U16(_d, sub + 4);
                int firstClass = Class(classDef, g[pos]);
                int setCount = U16(_d, sub + 6);
                if (firstClass >= setCount)
                    return false;
                int offset = U16(_d, sub + 8 + 2 * firstClass);
                if (offset == 0)
                    return false;
                int set = sub + offset;
                int rules = U16(_d, set);
                for (int r = 0; r < rules; r++)
                {
                    int rule = set + U16(_d, set + 2 + 2 * r);
                    int glyphCount = U16(_d, rule);
                    int lookupCount = U16(_d, rule + 2);
                    if (pos + glyphCount > g.Count)
                        continue;
                    bool match = true;
                    for (int k = 1; k < glyphCount && match; k++)
                        match = Class(classDef, g[pos + k]) == U16(_d, rule + 4 + 2 * (k - 1));
                    if (match)
                        return Nested(rule + 4 + 2 * (glyphCount - 1), lookupCount, g, pos, glyphCount, depth, out advance);
                }
                return false;
            }
            if (format == 3)
            {
                int glyphCount = U16(_d, sub + 2);
                int lookupCount = U16(_d, sub + 4);
                if (pos + glyphCount > g.Count)
                    return false;
                for (int k = 0; k < glyphCount; k++)
                    if (Coverage(sub + U16(_d, sub + 6 + 2 * k), g[pos + k]) < 0)
                        return false;
                return Nested(sub + 6 + 2 * glyphCount, lookupCount, g, pos, glyphCount, depth, out advance);
            }
            return false;
        }

        private bool ChainContext(int sub, List<int> g, int pos, int depth, out int advance)
        {
            advance = 1;
            int format = U16(_d, sub);
            if (format == 1 || format == 2)
            {
                int index = Coverage(sub + U16(_d, sub + 2), g[pos]);
                if (index < 0)
                    return false;
                int backtrackClasses = 0, inputClasses = 0, lookaheadClasses = 0, setsAt;
                int setIndex;
                if (format == 1)
                {
                    setsAt = sub + 6;
                    setIndex = index;
                }
                else
                {
                    backtrackClasses = sub + U16(_d, sub + 4);
                    inputClasses = sub + U16(_d, sub + 6);
                    lookaheadClasses = sub + U16(_d, sub + 8);
                    setsAt = sub + 12;
                    setIndex = Class(inputClasses, g[pos]);
                }
                int setCount = U16(_d, setsAt - 2);
                if (setIndex >= setCount)
                    return false;
                int offset = U16(_d, setsAt + 2 * setIndex);
                if (offset == 0)
                    return false;
                int set = sub + offset;
                int rules = U16(_d, set);
                for (int r = 0; r < rules; r++)
                {
                    int rule = set + U16(_d, set + 2 + 2 * r);
                    int at = rule;
                    int backtrack = U16(_d, at); at += 2;
                    int backtrackAt = at; at += 2 * backtrack;
                    int input = U16(_d, at); at += 2;
                    int inputAt = at; at += 2 * Math.Max(input - 1, 0);
                    int lookahead = U16(_d, at); at += 2;
                    int lookaheadAt = at; at += 2 * lookahead;
                    int lookupCount = U16(_d, at); at += 2;

                    if (pos + input + lookahead > g.Count || backtrack > pos)
                        continue;
                    bool match = true;
                    for (int k = 0; k < backtrack && match; k++)
                    {
                        int want = U16(_d, backtrackAt + 2 * k);
                        int have = g[pos - 1 - k];
                        match = format == 1 ? have == want : Class(backtrackClasses, have) == want;
                    }
                    for (int k = 1; k < input && match; k++)
                    {
                        int want = U16(_d, inputAt + 2 * (k - 1));
                        int have = g[pos + k];
                        match = format == 1 ? have == want : Class(inputClasses, have) == want;
                    }
                    for (int k = 0; k < lookahead && match; k++)
                    {
                        int want = U16(_d, lookaheadAt + 2 * k);
                        int have = g[pos + input + k];
                        match = format == 1 ? have == want : Class(lookaheadClasses, have) == want;
                    }
                    if (match)
                        return Nested(at, lookupCount, g, pos, input, depth, out advance);
                }
                return false;
            }
            if (format == 3)
            {
                int at = sub + 2;
                int backtrack = U16(_d, at); at += 2;
                int backtrackAt = at; at += 2 * backtrack;
                int input = U16(_d, at); at += 2;
                int inputAt = at; at += 2 * input;
                int lookahead = U16(_d, at); at += 2;
                int lookaheadAt = at; at += 2 * lookahead;
                int lookupCount = U16(_d, at); at += 2;

                if (input == 0 || pos + input + lookahead > g.Count || backtrack > pos)
                    return false;
                for (int k = 0; k < backtrack; k++)
                    if (Coverage(sub + U16(_d, backtrackAt + 2 * k), g[pos - 1 - k]) < 0)
                        return false;
                for (int k = 0; k < input; k++)
                    if (Coverage(sub + U16(_d, inputAt + 2 * k), g[pos + k]) < 0)
                        return false;
                for (int k = 0; k < lookahead; k++)
                    if (Coverage(sub + U16(_d, lookaheadAt + 2 * k), g[pos + input + k]) < 0)
                        return false;
                return Nested(at, lookupCount, g, pos, input, depth, out advance);
            }
            return false;
        }

        // Applies the lookups a context rule names, each at its place in the matched glyphs; the position moves past the matched glyphs as they are now.
        private bool Nested(int records, int count, List<int> g, int pos, int matched, int depth, out int advance)
        {
            advance = matched;
            if (depth >= MaxNesting)
                return true;
            int delta = 0;
            for (int i = 0; i < count; i++)
            {
                int sequenceIndex = U16(_d, records + 4 * i);
                int lookup = U16(_d, records + 4 * i + 2);
                int before = g.Count;
                ApplyAt(lookup, g, pos + sequenceIndex + delta, depth + 1, out _);
                delta += g.Count - before;
            }
            advance = Math.Max(matched + delta, 1);
            return true;
        }

        // ── Shared structures ────────────────────────────────────────────────

        private int Coverage(int at, int glyph)
        {
            int format = U16(_d, at);
            int count = U16(_d, at + 2);
            if (format == 1)
            {
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    int value = U16(_d, at + 4 + 2 * mid);
                    if (value == glyph) return mid;
                    if (value < glyph) lo = mid + 1; else hi = mid - 1;
                }
                return -1;
            }
            if (format == 2)
            {
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    int record = at + 4 + 6 * mid;
                    int start = U16(_d, record), end = U16(_d, record + 2);
                    if (glyph < start) hi = mid - 1;
                    else if (glyph > end) lo = mid + 1;
                    else return U16(_d, record + 4) + glyph - start;
                }
            }
            return -1;
        }

        private int Class(int at, int glyph)
        {
            int format = U16(_d, at);
            if (format == 1)
            {
                int start = U16(_d, at + 2), count = U16(_d, at + 4);
                int index = glyph - start;
                return index >= 0 && index < count ? U16(_d, at + 6 + 2 * index) : 0;
            }
            if (format == 2)
            {
                int count = U16(_d, at + 2);
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    int record = at + 4 + 6 * mid;
                    int start = U16(_d, record), end = U16(_d, record + 2);
                    if (glyph < start) hi = mid - 1;
                    else if (glyph > end) lo = mid + 1;
                    else return U16(_d, record + 4);
                }
            }
            return 0;
        }

        private static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];

        private static int S16(byte[] b, int at) => (short)(b[at] << 8 | b[at + 1]);

        private static uint U32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    }
}
