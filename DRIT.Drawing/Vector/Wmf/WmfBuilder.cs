using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Vector.Wmf
{
    /// <summary>
    /// Writes the records of a placeable WMF (MS-WMF) as bytes. It knows the record layouts and the object table (which slot a created object gets: the lowest free one, as GDI
    /// does when it plays the file), and nothing about drawing; <see cref="WmfDrawingContext"/> decides what to write. The coordinates of a WMF are 16-bit integers.
    /// </summary>
    internal sealed class WmfBuilder
    {
        internal const ushort FnEof = 0x0000;
        internal const ushort FnSaveDc = 0x001E;
        internal const ushort FnSetBkMode = 0x0102;
        internal const ushort FnSetMapMode = 0x0103;
        internal const ushort FnSetPolyFillMode = 0x0106;
        internal const ushort FnSetStretchBltMode = 0x0107;
        internal const ushort FnRestoreDc = 0x0127;
        internal const ushort FnSelectObject = 0x012D;
        internal const ushort FnDeleteObject = 0x01F0;
        internal const ushort FnSetWindowOrg = 0x020B;
        internal const ushort FnSetWindowExt = 0x020C;
        internal const ushort FnCreatePenIndirect = 0x02FA;
        internal const ushort FnCreateBrushIndirect = 0x02FC;
        internal const ushort FnPolygon = 0x0324;
        internal const ushort FnIntersectClipRect = 0x0416;
        internal const ushort FnPolyPolygon = 0x0538;
        internal const ushort FnStretchDib = 0x0F43;
        internal const ushort FnSetTextAlign = 0x012E;
        internal const ushort FnSetTextColor = 0x0209;
        internal const ushort FnCreateFontIndirect = 0x02FB;
        internal const ushort FnExtTextOut = 0x0A32;

        private readonly MemoryStream _body = new MemoryStream();
        private readonly BinaryWriter _w;
        private readonly List<bool> _slots = new List<bool>();
        private long _maxRecordWords;

        internal WmfBuilder()
        {
            _w = new BinaryWriter(_body);
        }

        // ── Records ─────────────────────────────────────────────────────────────────────────────────────────────────

        private void Begin(ushort function, int parameterBytes)
        {
            long bytes = 6L + parameterBytes;
            if ((bytes & 1) != 0) bytes++;
            long words = bytes / 2;
            if (words > _maxRecordWords) _maxRecordWords = words;
            _w.Write((uint)words);
            _w.Write(function);
        }

        private void Pad(int parameterBytes)
        {
            if (((6 + parameterBytes) & 1) != 0) _w.Write((byte)0);
        }

        internal void SetMapMode(ushort mode) { Begin(FnSetMapMode, 2); _w.Write(mode); }

        internal void SetBkMode(ushort mode) { Begin(FnSetBkMode, 4); _w.Write(mode); _w.Write((ushort)0); }

        internal void SetPolyFillMode(ushort mode) { Begin(FnSetPolyFillMode, 4); _w.Write(mode); _w.Write((ushort)0); }

        internal void SetStretchBltMode(ushort mode) { Begin(FnSetStretchBltMode, 4); _w.Write(mode); _w.Write((ushort)0); }

        internal void SetWindowOrg(int x, int y) { Begin(FnSetWindowOrg, 4); _w.Write(Clamp(y)); _w.Write(Clamp(x)); }

        internal void SetWindowExt(int x, int y) { Begin(FnSetWindowExt, 4); _w.Write(Clamp(y)); _w.Write(Clamp(x)); }

        /// <summary>The alignment of text records: the point of a record is on the baseline (24) at the left (0).</summary>
        internal void SetTextAlign(ushort mode) { Begin(FnSetTextAlign, 4); _w.Write(mode); _w.Write((ushort)0); }

        internal void SetTextColor(uint colorRef) { Begin(FnSetTextColor, 4); _w.Write(colorRef); }

        internal void SaveDc() => Begin(FnSaveDc, 0);

        /// <summary>Restores the state saved <paramref name="relative"/> saves ago (-1: the last one).</summary>
        internal void RestoreDc(short relative) { Begin(FnRestoreDc, 2); _w.Write(relative); }

        internal void IntersectClipRect(int left, int top, int right, int bottom)
        {
            Begin(FnIntersectClipRect, 8);
            _w.Write(Clamp(bottom));
            _w.Write(Clamp(right));
            _w.Write(Clamp(top));
            _w.Write(Clamp(left));
        }

        internal void SelectObject(int slot) { Begin(FnSelectObject, 2); _w.Write((ushort)slot); }

        // ── Objects ─────────────────────────────────────────────────────────────────────────────────────────────────

        private int Allocate()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (!_slots[i])
                {
                    _slots[i] = true;
                    return i;
                }
            }

            _slots.Add(true);
            return _slots.Count - 1;
        }

        internal void DeleteObject(int slot)
        {
            Begin(FnDeleteObject, 2);
            _w.Write((ushort)slot);
            if (slot >= 0 && slot < _slots.Count) _slots[slot] = false;
        }

        /// <summary>A pen. <paramref name="style"/>: 0 solid, 5 null. The width is in logical units (0 is one device pixel).</summary>
        internal int CreatePen(ushort style, int width, uint colorRef)
        {
            Begin(FnCreatePenIndirect, 10);
            _w.Write(style);
            _w.Write(Clamp(width));
            _w.Write((short)0); // the y of the width: not used
            _w.Write(colorRef);
            return Allocate();
        }

        /// <summary>A solid brush (<c>BS_SOLID</c>).</summary>
        internal int CreateSolidBrush(uint colorRef)
        {
            Begin(FnCreateBrushIndirect, 8);
            _w.Write((ushort)0); // BS_SOLID
            _w.Write(colorRef);
            _w.Write((ushort)0); // hatch: not used
            return Allocate();
        }

        /// <summary>
        /// A font (<c>META_CREATEFONTINDIRECT</c>): <paramref name="height"/> is the em in logical units when negative, the cell when positive. The face name is a name of ASCII
        /// characters (at most 31).
        /// </summary>
        internal int CreateFont(int height, int weight, bool italic, bool underline, bool strikeOut, string faceName)
        {
            Begin(FnCreateFontIndirect, 50);
            _w.Write(Clamp(height));
            _w.Write((short)0);                  // width: the font's own
            _w.Write((short)0);                  // escapement
            _w.Write((short)0);                  // orientation
            _w.Write((short)weight);
            _w.Write((byte)(italic ? 1 : 0));
            _w.Write((byte)(underline ? 1 : 0));
            _w.Write((byte)(strikeOut ? 1 : 0));
            _w.Write((byte)1);                   // DEFAULT_CHARSET: the characters are those of the string, not of a code page
            _w.Write((byte)0);                   // OUT_DEFAULT_PRECIS
            _w.Write((byte)0);                   // CLIP_DEFAULT_PRECIS
            _w.Write((byte)0);                   // DEFAULT_QUALITY
            _w.Write((byte)0x22);                // VARIABLE_PITCH | FF_SWISS
            var name = new byte[32];
            for (int i = 0; i < faceName.Length && i < 31; i++) name[i] = (byte)faceName[i];
            _w.Write(name);
            return Allocate();
        }

        // ── Drawing ─────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A string at a point (<c>META_EXTTEXTOUT</c>), one byte per character, every character <paramref name="dx"/>[i] after the one before it (the last entry is the advance after the last character).
        /// </summary>
        internal void ExtTextOut(int x, int y, byte[] text, IReadOnlyList<int> dx)
        {
            int count = text.Length;
            int padded = count + (count & 1);
            int bytes = 8 + padded + 2 * count;
            Begin(FnExtTextOut, bytes);
            _w.Write(Clamp(y));
            _w.Write(Clamp(x));
            _w.Write((short)count);
            _w.Write((ushort)0);                 // no rectangle
            _w.Write(text);
            if ((count & 1) != 0) _w.Write((byte)0);
            for (int i = 0; i < count; i++) _w.Write(Clamp(dx[i]));
            Pad(bytes);
        }

        internal void Polygon(IReadOnlyList<int> xy)
        {
            int count = xy.Count / 2;
            Begin(FnPolygon, 2 + 4 * count);
            _w.Write((short)count);
            for (int i = 0; i < count * 2; i++) _w.Write(Clamp(xy[i]));
            Pad(2 + 4 * count);
        }

        /// <summary>Several polygons filled together (the fill mode decides what is inside where they overlap). Each is x,y pairs.</summary>
        internal void PolyPolygon(IReadOnlyList<List<int>> polygons)
        {
            int points = 0;
            foreach (var polygon in polygons) points += polygon.Count / 2;
            int bytes = 2 + 2 * polygons.Count + 4 * points;
            Begin(FnPolyPolygon, bytes);
            _w.Write((short)polygons.Count);
            foreach (var polygon in polygons) _w.Write((short)(polygon.Count / 2));
            foreach (var polygon in polygons)
            {
                foreach (var v in polygon) _w.Write(Clamp(v));
            }

            Pad(bytes);
        }

        /// <summary>
        /// A device-independent bitmap copied to a rectangle: 24 bit, bottom-up, rows padded to four bytes (<paramref name="bgrRows"/> is that, already). The source rectangle is the whole bitmap.
        /// </summary>
        internal void StretchDib(int destX, int destY, int destWidth, int destHeight, int srcWidth, int srcHeight, byte[] bgrRows)
        {
            const int HeaderBytes = 40;
            int bytes = 4 + 2 + 16 + HeaderBytes + bgrRows.Length;
            Begin(FnStretchDib, bytes);
            _w.Write(0x00CC0020u);               // SRCCOPY
            _w.Write((ushort)0);                 // DIB_RGB_COLORS
            _w.Write(Clamp(srcHeight));
            _w.Write(Clamp(srcWidth));
            _w.Write((short)0);                  // ySrc
            _w.Write((short)0);                  // xSrc
            _w.Write(Clamp(destHeight));
            _w.Write(Clamp(destWidth));
            _w.Write(Clamp(destY));
            _w.Write(Clamp(destX));
            _w.Write((uint)HeaderBytes);
            _w.Write(srcWidth);
            _w.Write(srcHeight);                 // positive: bottom-up
            _w.Write((ushort)1);
            _w.Write((ushort)24);
            _w.Write(0u);                        // BI_RGB
            _w.Write((uint)bgrRows.Length);
            _w.Write(0);
            _w.Write(0);
            _w.Write(0u);
            _w.Write(0u);
            _w.Write(bgrRows);
            Pad(bytes);
        }

        // ── The file ────────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The whole file: placeable header, metafile header, the records so far and the end record.</summary>
        internal byte[] ToArray(int width, int height, int unitsPerInch)
        {
            using (var file = new MemoryStream())
            using (var w = new BinaryWriter(file))
            {
                // the placeable header
                w.Write(0x9AC6CDD7u);
                w.Write((ushort)0);
                short[] box = { 0, 0, Clamp(width), Clamp(height) };
                foreach (var v in box) w.Write(v);
                ushort inch = (ushort)Math.Max(1, Math.Min(0xFFFF, unitsPerInch));
                w.Write(inch);
                w.Write(0u);
                ushort checksum = 0;
                checksum ^= 0xCDD7;
                checksum ^= 0x9AC6;
                foreach (var v in box) checksum ^= (ushort)v;
                checksum ^= inch;
                w.Write(checksum);

                // the metafile header, then the records, then the end record
                long bodyWords = _body.Length / 2;
                long totalWords = 9 + bodyWords + 3;
                long maxRecord = Math.Max(_maxRecordWords, 3);
                w.Write((ushort)1);                       // MEMORYMETAFILE
                w.Write((ushort)9);                       // header size in words
                w.Write((ushort)0x0300);
                w.Write((uint)totalWords);
                w.Write((ushort)Math.Max(1, _slots.Count));
                w.Write((uint)maxRecord);
                w.Write((ushort)0);
                w.Write(_body.ToArray());
                w.Write(3u);
                w.Write(FnEof);
                w.Flush();
                return file.ToArray();
            }
        }

        private static short Clamp(int v) => (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, v));
    }
}
