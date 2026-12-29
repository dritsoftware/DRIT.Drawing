using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Tests.Text
{
    /// <summary>
    /// A small TrueType font made in code, for the tests of colour glyphs and emoji sequences: nothing to install, and every table is known.
    /// 1000 units per em, ascent 800. Glyphs: 1 square, 2 the glyph of U+1F600, 3 of U+1F601, 4 and 5 the regional indicators A and B (U+1F1E6, U+1F1E7),
    /// 6 the flag that the "ccmp" feature makes of the two, 7 a tall bar, 8 (U+1F602) a composite of the bar turned a quarter counter-clockwise.
    /// </summary>
    internal sealed class SyntheticEmojiFont
    {
        internal const string FamilyName = "Synthetic Emoji Test";

        /// <summary>The glyph of U+1F600 gets a COLR version 1 paint graph: the square with a gradient from red on its left edge to blue on its right.</summary>
        internal bool PaintGraph { get; set; }

        /// <summary>The glyph of U+1F600 also gets COLR version 0 layers (the square in green).</summary>
        internal bool Layers { get; set; }

        /// <summary>The glyph of U+1F601 gets a PNG image in a CBDT strike.</summary>
        internal bool CbdtImage { get; set; }

        /// <summary>The glyph of U+1F601 gets a PNG image in an sbix strike.</summary>
        internal bool SbixImage { get; set; }

        /// <summary>The "ccmp" feature turns the two regional indicators into the flag glyph.</summary>
        internal bool FlagLigature { get; set; }

        /// <summary>The PNG of the bitmap glyphs: 16 by 16 pixels, orange.</summary>
        internal static byte[] Png()
        {
            using var bitmap = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = new DRIT.Drawing.Brushes.SolidBrush(Color.FromArgb(255, 255, 128, 0)))
                g.FillRectangle(brush, 0, 0, 16, 16);
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        /// <summary>The font file.</summary>
        internal byte[] Build()
        {
            var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            const int glyphs = 9;

            var glyf = new Writer();
            var loca = new Writer();
            var offsets = new int[glyphs + 1];
            for (int gid = 0; gid < glyphs; gid++)
            {
                offsets[gid] = glyf.Length;
                switch (gid)
                {
                    case 1: case 4: case 5: case 6: Rectangle(glyf, 100, 0, 900, 800); break;
                    case 7: Rectangle(glyf, 0, 0, 400, 800); break;
                    case 8: Composite(glyf, 7); break;
                }
                while (glyf.Length % 4 != 0)
                    glyf.U8(0);
            }
            offsets[glyphs] = glyf.Length;
            foreach (int offset in offsets)
                loca.U32((uint)offset);
            tables["glyf"] = glyf.ToArray();
            tables["loca"] = loca.ToArray();

            var advances = new[] { 500, 1000, 1000, 1000, 600, 600, 1000, 500, 1000 };
            var hmtx = new Writer();
            foreach (int advance in advances)
            {
                hmtx.U16((ushort)advance);
                hmtx.U16(0);
            }
            tables["hmtx"] = hmtx.ToArray();

            tables["head"] = Head();
            tables["hhea"] = Hhea(glyphs);
            tables["maxp"] = Maxp(glyphs);
            tables["name"] = Name();
            tables["cmap"] = Cmap();
            tables["OS/2"] = Os2();
            tables["post"] = Post();

            if (FlagLigature)
                tables["GSUB"] = Gsub();
            if (PaintGraph || Layers)
            {
                tables["COLR"] = Colr();
                tables["CPAL"] = Cpal();
            }
            if (CbdtImage)
            {
                var (cblc, cbdt) = Cbdt();
                tables["CBLC"] = cblc;
                tables["CBDT"] = cbdt;
            }
            if (SbixImage)
                tables["sbix"] = Sbix(glyphs);

            return Sfnt(tables);
        }

        /// <summary>Puts the font in a private collection and returns the family.</summary>
        internal static FontFamily Load(byte[] font, out PrivateFontCollection collection)
        {
            collection = new PrivateFontCollection();
            IntPtr buffer = Marshal.AllocHGlobal(font.Length);
            try
            {
                Marshal.Copy(font, 0, buffer, font.Length);
                collection.AddMemoryFont(buffer, font.Length);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return collection.Families[0];
        }

        // ── Glyphs ───────────────────────────────────────────────────────────

        private static void Rectangle(Writer w, int x0, int y0, int x1, int y1)
        {
            w.S16(1);
            w.S16((short)x0); w.S16((short)y0); w.S16((short)x1); w.S16((short)y1);
            w.U16(3);       // end point of the only contour
            w.U16(0);       // no instructions
            for (int i = 0; i < 4; i++)
                w.U8(1);    // on curve, 16-bit coordinates
            int[] xs = { x0, x1, x1, x0 }, ys = { y0, y0, y1, y1 };
            int last = 0;
            foreach (int x in xs) { w.S16((short)(x - last)); last = x; }
            last = 0;
            foreach (int y in ys) { w.S16((short)(y - last)); last = y; }
        }

        // a composite of one component: the glyph turned a quarter counter-clockwise, x' = -y and y' = x
        private static void Composite(Writer w, int component)
        {
            w.S16(-1);
            w.S16(-800); w.S16(0); w.S16(0); w.S16(400);
            // arguments are words, they are x and y values, and the transform has all four numbers
            w.U16(0x0001 | 0x0002 | 0x0080);
            w.U16((ushort)component);
            w.S16(0); w.S16(0);
            w.S16(0);               // xscale
            w.S16(0x4000);          // scale01: y' gets x
            w.S16(unchecked((short)-0x4000)); // scale10: x' gets -y
            w.S16(0);               // yscale
        }

        // ── The required tables ──────────────────────────────────────────────

        private static byte[] Head()
        {
            var w = new Writer();
            w.U32(0x00010000); w.U32(0x00010000); w.U32(0); w.U32(0x5F0F3CF5);
            w.U16(0); w.U16(1000);
            w.U32(0); w.U32(0); w.U32(0); w.U32(0);
            w.S16(-800); w.S16(0); w.S16(1000); w.S16(800);
            w.U16(0); w.U16(8); w.S16(2); w.S16(1); w.S16(0);
            return w.ToArray();
        }

        private static byte[] Hhea(int glyphs)
        {
            var w = new Writer();
            w.U32(0x00010000);
            w.S16(800); w.S16(-200); w.S16(0);
            w.U16(1000); w.S16(0); w.S16(0); w.S16(1000);
            w.S16(1); w.S16(0); w.S16(0);
            for (int i = 0; i < 4; i++) w.S16(0);
            w.S16(0);
            w.U16((ushort)glyphs);
            return w.ToArray();
        }

        private static byte[] Maxp(int glyphs)
        {
            var w = new Writer();
            w.U32(0x00010000);
            w.U16((ushort)glyphs);
            w.U16(8); w.U16(1); w.U16(8); w.U16(1);
            w.U16(1); w.U16(0); w.U16(0); w.U16(0); w.U16(0); w.U16(0); w.U16(0); w.U16(1); w.U16(1);
            return w.ToArray();
        }

        private static byte[] Name()
        {
            string[] strings = { FamilyName, "Regular", FamilyName, FamilyName.Replace(" ", "") };
            ushort[] ids = { 1, 2, 4, 6 };
            var w = new Writer();
            w.U16(0); w.U16((ushort)ids.Length); w.U16((ushort)(6 + 12 * ids.Length));
            int offset = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                int length = Encoding.BigEndianUnicode.GetByteCount(strings[i]);
                w.U16(3); w.U16(1); w.U16(0x409); w.U16(ids[i]); w.U16((ushort)length); w.U16((ushort)offset);
                offset += length;
            }
            foreach (string s in strings)
                w.Bytes(Encoding.BigEndianUnicode.GetBytes(s));
            return w.ToArray();
        }

        private static byte[] Cmap()
        {
            var groups = new[] { (0x41u, 0x41u, 1u), (0x1F1E6u, 0x1F1E7u, 4u), (0x1F600u, 0x1F601u, 2u), (0x1F602u, 0x1F602u, 8u) };
            var w = new Writer();
            w.U16(0); w.U16(1);
            w.U16(3); w.U16(10); w.U32(12);
            w.U16(12); w.U16(0); w.U32((uint)(16 + 12 * groups.Length)); w.U32(0); w.U32((uint)groups.Length);
            foreach (var (start, end, glyph) in groups)
            {
                w.U32(start); w.U32(end); w.U32(glyph);
            }
            return w.ToArray();
        }

        private static byte[] Os2()
        {
            var w = new Writer();
            w.U16(1); w.S16(500); w.U16(400); w.U16(5); w.U16(0);
            for (int i = 0; i < 10; i++) w.S16(0);   // subscript, superscript and strikeout sizes and positions
            w.S16(0);                                // family class
            w.Bytes(new byte[10]);                   // panose
            w.U32(0); w.U32(0); w.U32(0); w.U32(0);  // unicode ranges
            w.Bytes(new[] { (byte)'T', (byte)'E', (byte)'S', (byte)'T' });
            w.U16(0x40); w.U16(0x20); w.U16(0xFFFF);
            w.S16(800); w.S16(-200); w.S16(0); w.U16(800); w.U16(200);
            w.U32(1); w.U32(0);
            return w.ToArray();
        }

        private static byte[] Post()
        {
            var w = new Writer();
            w.U32(0x00030000); w.U32(0); w.S16(-100); w.S16(50); w.U32(0);
            w.U32(0); w.U32(0); w.U32(0); w.U32(0);
            return w.ToArray();
        }

        // ── GSUB: the regional indicators A and B make the flag ──────────────

        private static byte[] Gsub()
        {
            var w = new Writer();
            // header: version, script list, feature list, lookup list
            w.U16(1); w.U16(0);
            w.U16(10); w.U16(30); w.U16(44);
            // script list at 10: one script, DFLT, with a default language system
            w.U16(1); w.Bytes(Ascii("DFLT")); w.U16(8);
            w.U16(4); w.U16(0);                      // script at 18: default language system at +4, no others
            w.U16(0); w.U16(0xFFFF); w.U16(1); w.U16(0);   // language system at 22
            // feature list at 30: one feature, ccmp, with one lookup
            w.U16(1); w.Bytes(Ascii("ccmp")); w.U16(8);
            w.U16(0); w.U16(1); w.U16(0);            // feature at 38
            // lookup list at 44: one lookup
            w.U16(1); w.U16(4);
            w.U16(4); w.U16(0); w.U16(1); w.U16(8);  // lookup at 48: ligature substitution, one subtable at +8
            // ligature substitution at 56: format 1, coverage at +8, one ligature set at +14
            w.U16(1); w.U16(8); w.U16(1); w.U16(14);
            w.U16(1); w.U16(1); w.U16(4);            // coverage at 64: glyph 4
            w.U16(1); w.U16(4);                      // ligature set at 70: one ligature at +4
            w.U16(6); w.U16(2); w.U16(5);            // ligature at 74: glyph 6 from glyph 4 and glyph 5
            return w.ToArray();
        }

        // ── COLR and CPAL ────────────────────────────────────────────────────

        private byte[] Colr()
        {
            var w = new Writer();
            int headerSize = PaintGraph ? 34 : 14;
            // the paint graph, when there is one, comes first: 10 bytes of list, a 6 byte glyph paint, a 16 byte gradient paint and a 15 byte colour line
            int graphSize = PaintGraph ? 4 + 6 + 6 + 16 + 15 : 0;
            int baseRecords = headerSize + graphSize;
            int layerRecords = baseRecords + 6;

            w.U16((ushort)(PaintGraph ? 1 : 0));
            w.U16((ushort)(Layers ? 1 : 0));
            w.U32(Layers ? (uint)baseRecords : 0u);
            w.U32(Layers ? (uint)layerRecords : 0u);
            w.U16((ushort)(Layers ? 1 : 0));
            if (PaintGraph)
            {
                w.U32(34); w.U32(0); w.U32(0); w.U32(0); w.U32(0);
                // base glyph list at 34: one record for glyph 2, its paint at +10 of the list
                w.U32(1); w.U16(2); w.U32(10);
                // PaintGlyph: the child paint at +6, glyph 1
                w.U8(10); w.U24(6); w.U16(1);
                // PaintLinearGradient: the colour line at +16, then p0, p1 and p2
                w.U8(4); w.U24(16);
                w.S16(100); w.S16(0);
                w.S16(900); w.S16(0);
                w.S16(100); w.S16(800);   // p2 above p0, so the gradient runs along x
                // colour line: pad, two stops (red at 0, blue at 1)
                w.U8(0); w.U16(2);
                w.S16(0); w.U16(0); w.S16(0x4000);
                w.S16(0x4000); w.U16(1); w.S16(0x4000);
            }
            if (Layers)
            {
                w.U16(2); w.U16(0); w.U16(1);   // base glyph record: glyph 2, first layer 0, one layer
                w.U16(1); w.U16(2);             // layer: glyph 1 in palette entry 2 (green)
            }
            return w.ToArray();
        }

        private static byte[] Cpal()
        {
            var w = new Writer();
            w.U16(0); w.U16(3); w.U16(1); w.U16(3); w.U32(14);
            w.U16(0);
            w.Bytes(new byte[] { 0, 0, 255, 255 });   // red (blue, green, red, alpha)
            w.Bytes(new byte[] { 255, 0, 0, 255 });   // blue
            w.Bytes(new byte[] { 0, 200, 0, 255 });   // green
            return w.ToArray();
        }

        // ── CBLC and CBDT ────────────────────────────────────────────────────

        private static (byte[] Cblc, byte[] Cbdt) Cbdt()
        {
            byte[] png = Png();

            var data = new Writer();
            data.U16(3); data.U16(0);
            int imageStart = data.Length;
            data.U8(16); data.U8(16); data.U8(unchecked((byte)2)); data.U8(16); data.U8(16);  // height, width, bearing x and y, advance
            data.U32((uint)png.Length);
            data.Bytes(png);

            var w = new Writer();
            w.U16(3); w.U16(0); w.U32(1);
            // BitmapSize: index subtable array at 56, 28 bytes of index tables
            w.U32(56); w.U32(36); w.U32(1); w.U32(0);
            w.Bytes(new byte[24]);                    // line metrics
            w.U16(3); w.U16(3); w.U8(20); w.U8(20); w.U8(32); w.U8(1);
            // index subtable array: glyph 3 to 3, the subtable at +8
            w.U16(3); w.U16(3); w.U32(8);
            // index subtable (format 1, image format 17): two offsets
            w.U16(1); w.U16(17); w.U32((uint)imageStart);
            w.U32(0); w.U32((uint)(data.Length - imageStart));
            return (w.ToArray(), data.ToArray());
        }

        // ── sbix ─────────────────────────────────────────────────────────────

        private static byte[] Sbix(int glyphs)
        {
            byte[] png = Png();
            var w = new Writer();
            w.U16(1); w.U16(1); w.U32(1); w.U32(12);
            // strike at 12: 20 pixels per em, 72 dpi, offsets to the glyph data
            w.U16(20); w.U16(72);
            int first = 4 + 4 * (glyphs + 1);
            for (int gid = 0; gid <= glyphs; gid++)
                w.U32((uint)(gid <= 3 ? first : first + 8 + png.Length));
            w.S16(2); w.S16(0);                       // the lower left corner of the image: two pixels right of the origin, on the baseline
            w.Bytes(Ascii("png "));
            w.Bytes(png);
            return w.ToArray();
        }

        // ── The file ─────────────────────────────────────────────────────────

        private static byte[] Sfnt(SortedDictionary<string, byte[]> tables)
        {
            var w = new Writer();
            int count = tables.Count;
            w.U32(0x00010000);
            w.U16((ushort)count);
            int power = 1, log = 0;
            while (power * 2 <= count) { power *= 2; log++; }
            w.U16((ushort)(power * 16)); w.U16((ushort)log); w.U16((ushort)(count * 16 - power * 16));

            int offset = 12 + 16 * count;
            var body = new Writer();
            foreach (var pair in tables)
            {
                w.Bytes(Ascii(pair.Key.PadRight(4)));
                w.U32(Checksum(pair.Value));
                w.U32((uint)(offset + body.Length));
                w.U32((uint)pair.Value.Length);
                body.Bytes(pair.Value);
                while (body.Length % 4 != 0)
                    body.U8(0);
            }
            w.Bytes(body.ToArray());
            return w.ToArray();
        }

        private static uint Checksum(byte[] data)
        {
            uint sum = 0;
            for (int i = 0; i < data.Length; i += 4)
            {
                uint word = 0;
                for (int k = 0; k < 4; k++)
                    word = word << 8 | (i + k < data.Length ? data[i + k] : (byte)0);
                sum += word;
            }
            return sum;
        }

        private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

        private sealed class Writer
        {
            private readonly List<byte> _b = new List<byte>();

            internal int Length => _b.Count;

            internal void U8(int v) => _b.Add((byte)v);

            internal void U16(ushort v) { _b.Add((byte)(v >> 8)); _b.Add((byte)v); }

            internal void S16(short v) => U16(unchecked((ushort)v));

            internal void U24(int v) { _b.Add((byte)(v >> 16)); _b.Add((byte)(v >> 8)); _b.Add((byte)v); }

            internal void U32(uint v) { _b.Add((byte)(v >> 24)); _b.Add((byte)(v >> 16)); _b.Add((byte)(v >> 8)); _b.Add((byte)v); }

            internal void Bytes(byte[] b) => _b.AddRange(b);

            internal byte[] ToArray() => _b.ToArray();
        }
    }
}
