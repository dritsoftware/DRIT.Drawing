using System;

namespace DRIT.Drawing.Font.Ttf
{
    /// <summary>
    /// The glyphs a font has for a character together with a variation selector: the format 14 subtable of the "cmap" table. Emoji fonts use it for
    /// the colour forms of the characters that also have a text form (a heart followed by the selector U+FE0F).
    /// Ref: OpenType spec, table cmap, format 14.
    /// </summary>
    internal static class VariationSelectorMap
    {
        /// <summary>The glyph of <paramref name="baseCodePoint"/> followed by <paramref name="selector"/>; false when the font has no glyph of its own for the pair.</summary>
        internal static bool TryGetGlyph(byte[] cmap, uint baseCodePoint, uint selector, out int glyph)
        {
            glyph = 0;
            try
            {
                int tables = U16(cmap, 2);
                for (int i = 0; i < tables; i++)
                {
                    int record = 4 + 8 * i;
                    if (U16(cmap, record) != 0 || U16(cmap, record + 2) != 5)
                        continue;
                    int sub = (int)U32(cmap, record + 4);
                    if (U16(cmap, sub) != 14)
                        continue;

                    long count = U32(cmap, sub + 6);
                    for (long r = 0; r < count; r++)
                    {
                        int at = sub + 10 + 11 * (int)r;
                        if (U24(cmap, at) != selector)
                            continue;
                        uint nonDefault = U32(cmap, at + 7);
                        if (nonDefault == 0)
                            return false;
                        int table = sub + (int)nonDefault;
                        long mappings = U32(cmap, table);
                        long lo = 0, hi = mappings - 1;
                        while (lo <= hi)
                        {
                            long mid = (lo + hi) >> 1;
                            int m = table + 4 + 5 * (int)mid;
                            uint value = U24(cmap, m);
                            if (value == baseCodePoint)
                            {
                                glyph = U16(cmap, m + 3);
                                return true;
                            }
                            if (value < baseCodePoint) lo = mid + 1; else hi = mid - 1;
                        }
                        return false;
                    }
                }
            }
            catch (IndexOutOfRangeException)
            {
            }
            return false;
        }

        private static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];

        private static uint U24(byte[] b, int at) => (uint)(b[at] << 16 | b[at + 1] << 8 | b[at + 2]);

        private static uint U32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    }
}
