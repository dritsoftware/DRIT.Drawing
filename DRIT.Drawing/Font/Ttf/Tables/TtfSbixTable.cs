using System;

namespace DRIT.Drawing.Font.Ttf.Tables
{
    /// <summary>
    /// The "sbix" (standard bitmap graphics) table of a font such as Apple Color Emoji: for each size a PNG, JPEG or TIFF image of a glyph and the
    /// position of the image's lower left corner.
    /// Ref: OpenType spec, table sbix.
    /// </summary>
    internal sealed class TtfSbixTable
    {
        private readonly byte[] _d;
        private readonly int _glyphCount;
        private readonly int[] _strikeOffsets;
        private readonly int[] _ppem;

        private TtfSbixTable(byte[] d, int glyphCount, int[] strikeOffsets, int[] ppem)
        {
            _d = d;
            _glyphCount = glyphCount;
            _strikeOffsets = strikeOffsets;
            _ppem = ppem;
        }

        /// <summary>The bytes of the table, as the font has them.</summary>
        internal byte[] RawBytes => _d;

        internal int StrikeCount => _strikeOffsets.Length;

        internal int GetPpem(int strike) => _ppem[strike];

        /// <summary>Reads the strike list; null when the table is damaged or has no strikes.</summary>
        internal static TtfSbixTable? Parse(byte[] d, int glyphCount)
        {
            try
            {
                if (d.Length < 8)
                    return null;
                long strikes = U32(d, 4);
                if (strikes == 0 || strikes > 256 || 8 + 4 * strikes > d.Length)
                    return null;
                var offsets = new int[strikes];
                var ppem = new int[strikes];
                for (int i = 0; i < strikes; i++)
                {
                    long offset = U32(d, 8 + 4 * i);
                    if (offset + 4 + 4L * (glyphCount + 1) > d.Length)
                        return null;
                    offsets[i] = (int)offset;
                    ppem[i] = U16(d, (int)offset);
                }
                return new TtfSbixTable(d, glyphCount, offsets, ppem);
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
        }

        /// <summary>The strike to draw an em of <paramref name="emPixels"/> with: the smallest that is not smaller, otherwise the largest.</summary>
        internal int ChooseStrike(double emPixels)
        {
            int best = -1;
            for (int i = 0; i < _ppem.Length; i++)
            {
                if (_ppem[i] <= 0)
                    continue;
                if (best < 0
                    || (_ppem[i] >= emPixels && (_ppem[best] < emPixels || _ppem[i] < _ppem[best]))
                    || (_ppem[best] < emPixels && _ppem[i] > _ppem[best]))
                    best = i;
            }
            return best;
        }

        /// <summary>The image of a glyph in a strike; null when the glyph has none or it is not a PNG, JPEG or TIFF.</summary>
        internal ColorBitmapImage? GetImage(int glyph, int strike)
        {
            if (strike < 0 || strike >= _strikeOffsets.Length)
                return null;
            try
            {
                for (int hops = 0; hops < 2; hops++)
                {
                    if (glyph < 0 || glyph >= _glyphCount)
                        return null;
                    int strikeAt = _strikeOffsets[strike];
                    long from = (long)strikeAt + U32(_d, strikeAt + 4 + 4 * glyph);
                    long to = (long)strikeAt + U32(_d, strikeAt + 8 + 4 * glyph);
                    if (to - from <= 8 || to > _d.Length)
                        return null;

                    int at = (int)from;
                    int originX = (short)U16(_d, at);
                    int originY = (short)U16(_d, at + 2);
                    string type = new string(new[] { (char)_d[at + 4], (char)_d[at + 5], (char)_d[at + 6], (char)_d[at + 7] });
                    int length = (int)(to - from) - 8;

                    if (type == "dupe" && length >= 2)
                    {
                        glyph = U16(_d, at + 8);
                        continue;
                    }
                    if (type != "png " && type != "jpg " && type != "tiff")
                        return null;

                    var data = new byte[length];
                    Array.Copy(_d, at + 8, data, 0, length);
                    return new ColorBitmapImage(data, originX, originY, _ppem[strike]);
                }
            }
            catch (IndexOutOfRangeException)
            {
            }
            return null;
        }

        private static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];

        private static uint U32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    }
}
