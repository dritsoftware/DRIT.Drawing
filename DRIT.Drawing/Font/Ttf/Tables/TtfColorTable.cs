using System;

namespace DRIT.Drawing.Font.Ttf.Tables
{
    /// <summary>
    /// The colour glyphs of a font: the layered glyphs of the "COLR" table (version 0, which version 1 fonts keep next to their paint graphs) with
    /// the colours of the first palette of the "CPAL" table. A colour glyph is a stack of ordinary outlines, each filled with a palette colour.
    /// Ref: OpenType spec, tables COLR and CPAL.
    /// </summary>
    internal sealed class TtfColorTable
    {
        /// <summary>The palette index that stands for the colour of the text.</summary>
        internal const int ForegroundColor = 0xFFFF;

        private readonly byte[] _colr;
        private readonly int _baseCount;
        private readonly int _baseOffset;
        private readonly int _layerOffset;
        private readonly int _layerCount;
        private readonly uint[] _palette;
        private readonly int _baseGlyphList;
        private readonly int _layerList;
        private readonly int _clipList;

        private TtfColorTable(byte[] colr, byte[] cpal, int baseCount, int baseOffset, int layerOffset, int layerCount, uint[] palette,
                              int baseGlyphList, int layerList, int clipList)
        {
            _baseGlyphList = baseGlyphList;
            _layerList = layerList;
            _clipList = clipList;
            _colr = colr;
            CpalBytes = cpal;
            _baseCount = baseCount;
            _baseOffset = baseOffset;
            _layerOffset = layerOffset;
            _layerCount = layerCount;
            _palette = palette;
        }

        /// <summary>The bytes of the "COLR" table, as the font has them.</summary>
        internal byte[] ColrBytes => _colr;

        /// <summary>The bytes of the "CPAL" table, as the font has them.</summary>
        internal byte[] CpalBytes { get; }

        /// <summary>The number of glyphs that have layers.</summary>
        internal int GlyphCount => _baseCount;

        /// <summary>Reads the tables; null when either is damaged or empty.</summary>
        internal static TtfColorTable? Parse(byte[] colr, byte[] cpal)
        {
            try
            {
                if (colr.Length < 14 || cpal.Length < 12)
                    return null;

                int baseCount = U16(colr, 2);
                int baseOffset = (int)U32(colr, 4);
                int layerOffset = (int)U32(colr, 8);
                int layerCount = U16(colr, 12);
                // version 1 adds the paint graphs: a list of base glyphs, a list of layers and the clip boxes
                int baseGlyphList = 0, layerList = 0, clipList = 0;
                if (U16(colr, 0) >= 1 && colr.Length >= 34)
                {
                    baseGlyphList = (int)U32(colr, 14);
                    layerList = (int)U32(colr, 18);
                    clipList = (int)U32(colr, 22);
                    if (baseGlyphList < 0 || baseGlyphList + 4L > colr.Length)
                        baseGlyphList = 0;
                }
                if ((baseCount == 0 && baseGlyphList == 0) || baseOffset < 0 || layerOffset < 0
                    || baseOffset + 6L * baseCount > colr.Length || layerOffset + 4L * layerCount > colr.Length)
                    return null;

                int entries = U16(cpal, 2);
                int palettes = U16(cpal, 4);
                int records = U16(cpal, 6);
                long recordsOffset = U32(cpal, 8);
                if (palettes == 0 || cpal.Length < 12 + 2 * palettes)
                    return null;
                int first = U16(cpal, 12);
                if (first + (long)entries > records || recordsOffset + 4L * records > cpal.Length)
                    return null;

                var palette = new uint[entries];
                for (int i = 0; i < entries; i++)
                {
                    int at = (int)recordsOffset + 4 * (first + i);
                    // BGRA in the file, ARGB here
                    palette[i] = (uint)(cpal[at + 3] << 24 | cpal[at + 2] << 16 | cpal[at + 1] << 8 | cpal[at]);
                }

                return new TtfColorTable(colr, cpal, baseCount, baseOffset, layerOffset, layerCount, palette, baseGlyphList, layerList, clipList);
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
        }

        /// <summary>
        /// Finds the layers of a glyph: the glyph of each layer from the bottom up and the palette index of its colour. False when the glyph is
        /// not a colour glyph.
        /// </summary>
        internal bool TryGetLayers(int glyphId, out int firstLayer, out int layerCount)
        {
            firstLayer = 0;
            layerCount = 0;
            int lo = 0, hi = _baseCount - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int at = _baseOffset + 6 * mid;
                int id = U16(_colr, at);
                if (id == glyphId)
                {
                    firstLayer = U16(_colr, at + 2);
                    layerCount = U16(_colr, at + 4);
                    return layerCount > 0 && firstLayer + layerCount <= _layerCount;
                }
                if (id < glyphId) lo = mid + 1; else hi = mid - 1;
            }
            return false;
        }

        /// <summary>True when the font has paint graphs (version 1).</summary>
        internal bool HasPaintGraphs => _baseGlyphList != 0;

        /// <summary>The offset of the paint list used by layers (PaintColrLayers).</summary>
        internal int LayerListOffset => _layerList;

        /// <summary>The offset of the paint of a base glyph in the table; false when the glyph has no paint graph.</summary>
        internal bool TryGetPaint(int glyphId, out int paintOffset)
        {
            paintOffset = 0;
            if (_baseGlyphList == 0)
                return false;
            long count = U32(_colr, _baseGlyphList);
            long lo = 0, hi = count - 1;
            while (lo <= hi)
            {
                long mid = (lo + hi) >> 1;
                long at = _baseGlyphList + 4 + 6 * mid;
                if (at + 6 > _colr.Length)
                    return false;
                int id = U16(_colr, (int)at);
                if (id == glyphId)
                {
                    long offset = _baseGlyphList + (long)U32(_colr, (int)at + 2);
                    if (offset <= 0 || offset >= _colr.Length)
                        return false;
                    paintOffset = (int)offset;
                    return true;
                }
                if (id < glyphId) lo = mid + 1; else hi = mid - 1;
            }
            return false;
        }

        /// <summary>The clip box of a base glyph in font units: the area its paint graph may draw in.</summary>
        internal bool TryGetClipBox(int glyphId, out int xMin, out int yMin, out int xMax, out int yMax)
        {
            xMin = yMin = xMax = yMax = 0;
            if (_clipList == 0 || _clipList + 6L > _colr.Length)
                return false;
            long count = U32(_colr, _clipList + 1);
            for (long i = 0; i < count; i++)
            {
                long at = _clipList + 5 + 7 * i;
                if (at + 7 > _colr.Length)
                    return false;
                int start = U16(_colr, (int)at), end = U16(_colr, (int)at + 2);
                if (glyphId < start || glyphId > end)
                    continue;
                long box = _clipList + (U8(_colr, (int)at + 4) << 16 | U16(_colr, (int)at + 5));
                if (box + 9 > _colr.Length)
                    return false;
                xMin = S16(_colr, (int)box + 1);
                yMin = S16(_colr, (int)box + 3);
                xMax = S16(_colr, (int)box + 5);
                yMax = S16(_colr, (int)box + 7);
                return true;
            }
            return false;
        }

        /// <summary>The glyph and the palette index of a layer (index from <see cref="TryGetLayers"/>).</summary>
        internal void GetLayer(int layer, out int glyphId, out int paletteIndex)
        {
            int at = _layerOffset + 4 * layer;
            glyphId = U16(_colr, at);
            paletteIndex = U16(_colr, at + 2);
        }

        /// <summary>The colour of a palette entry as ARGB; false for <see cref="ForegroundColor"/> and for an index the palette does not have.</summary>
        internal bool TryGetColor(int paletteIndex, out uint argb)
        {
            if (paletteIndex >= 0 && paletteIndex < _palette.Length)
            {
                argb = _palette[paletteIndex];
                return true;
            }
            argb = 0;
            return false;
        }

        private static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];

        private static int U8(byte[] b, int at) => b[at];

        private static int S16(byte[] b, int at) => (short)(b[at] << 8 | b[at + 1]);

        private static uint U32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    }
}
