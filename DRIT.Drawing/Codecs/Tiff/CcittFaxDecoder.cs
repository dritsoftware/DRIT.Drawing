// Ported from DRIT.Pdf (Internal/Filters/CcittFaxDecoder.cs); TIFF additions: Modified Huffman rows (compression 2), which
// have no end-of-line codes and start on a byte boundary.
using System;
using System.Collections.Generic;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>How the bits of CCITT fax data are read.</summary>
    internal sealed class CcittFaxParameters
    {
        /// <summary>Below 0: pure two-dimensional (Group 4). 0: one-dimensional (Group 3). Above 0: mixed (Group 3, 2-D).</summary>
        public int K { get; set; }

        /// <summary>Pixels in a row.</summary>
        public int Columns { get; set; } = 1728;

        /// <summary>Rows in the image; 0 when the data says where it ends.</summary>
        public int Rows { get; set; }

        /// <summary>Rows start on a byte boundary.</summary>
        public bool EncodedByteAlign { get; set; }

        /// <summary>The decoded data has black as 1 (otherwise black is 0).</summary>
        public bool BlackIs1 { get; set; }

        /// <summary>
        /// TIFF compression 2 (CCITT modified Huffman run length): one-dimensional rows without end-of-line codes, each
        /// starting on a byte boundary.
        /// </summary>
        public bool ModifiedHuffman { get; set; }
    }

    /// <summary>
    /// Reads CCITT Group 3 (one- and two-dimensional) and Group 4 fax data (ITU-T T.4 and T.6) into packed one-bit rows. A row
    /// that cannot be read is kept as far as it was read and the rest of it is white; data that is damaged past a row ends the
    /// image for Group 4 and modified Huffman, and is skipped to the next end-of-line for Group 3.
    /// </summary>
    internal static class CcittFaxDecoder
    {
        private const int MaximumColumns = 1 << 20;
        private const int Pass = 0, Horizontal = 1, VerticalBase = 2; // VerticalBase + 3 is the vertical mode with offset 0.

        /// <summary>
        /// Decodes <paramref name="data"/> into rows of (Columns + 7) / 8 bytes. The result has Rows rows when the parameters
        /// say how many, otherwise as many as the data holds; rows the data does not reach are white.
        /// <paramref name="rowsRead"/> is the number of rows the data held. Null when not a single row could be read.
        /// </summary>
        internal static byte[]? Decode(byte[] data, CcittFaxParameters parameters, out int rowsRead)
        {
            rowsRead = 0;
            if (data == null || data.Length == 0) return null;
            int columns = parameters.Columns;
            if (columns <= 0 || columns > MaximumColumns) return null;

            int limit = parameters.Rows > 0 ? parameters.Rows : int.MaxValue;
            int rowBytes = (columns + 7) / 8;
            byte white = (byte)(parameters.BlackIs1 ? 0x00 : 0xFF);
            var reader = new BitReader(data);
            int capacity = columns + 8;
            var reference = new int[capacity];
            var current = new int[capacity];
            int referenceCount = 0;
            var output = new List<byte[]>();
            bool twoDimensional = parameters.K < 0;
            bool anyRead = false;
            bool eolSeen = false;     // the data of this strip has end-of-line codes, so every row is expected to start with one
            bool eolPending = false;  // the end-of-line before the next row was consumed already (while skipping damaged data)

            while (output.Count < limit)
            {
                if (parameters.ModifiedHuffman)
                {
                    reader.AlignToByte();
                    if (reader.AtEnd) break;
                }
                else if (parameters.K < 0)
                {
                    if (parameters.EncodedByteAlign) reader.AlignToByte();
                    // The end of the block: two end-of-lines in a row, or any end-of-line where a row would start.
                    if (reader.AtEnd || reader.OnlyPaddingLeft || reader.Peek(12) == 1) break;
                }
                else
                {
                    bool sawEol = eolPending || TryConsumeEol(reader);
                    eolPending = false;
                    if (sawEol && TryConsumeEol(reader)) break;       // the return to control: more than one end-of-line
                    if (!sawEol && parameters.EncodedByteAlign) reader.AlignToByte();
                    if (reader.AtEnd || reader.OnlyPaddingLeft) break;
                    if (!sawEol && eolSeen)
                    {
                        // The previous row ended before or after its end-of-line (a damaged bit changed a code). Like libtiff, throw away
                        // what lies between and start again at the next end-of-line, so that one error costs a row and not the rest.
                        if (!SkipToEol(reader)) break;
                        referenceCount = 0;
                        sawEol = true;
                    }
                    eolSeen |= sawEol;
                    if (parameters.K > 0)
                    {
                        // The bit after the end-of-line says how the row is coded: 1 for one-dimensional.
                        twoDimensional = reader.Read(1) == 0;
                    }
                }

                int count = 0;
                bool ok = twoDimensional
                    ? DecodeTwoDimensionalRow(reader, reference, referenceCount, current, ref count, columns)
                    : DecodeOneDimensionalRow(reader, current, ref count, columns);

                // Turn the changing elements into pixels; what was not read stays white.
                var row = new byte[rowBytes];
                if (white != 0) Fill(row, white, 0, rowBytes);
                for (int i = 0; i < count; i += 2)
                {
                    int from = current[i];
                    int to = i + 1 < count ? current[i + 1] : columns;
                    FillBlack(row, from, to, parameters.BlackIs1);
                }
                if (ok || count > 0)
                {
                    output.Add(row);
                    anyRead |= ok;
                }

                if (!ok)
                {
                    if (parameters.K < 0 || parameters.ModifiedHuffman || !SkipToEol(reader)) break;
                    // Damaged Group 3 data: the next row has no reference worth using.
                    referenceCount = 0;
                    eolPending = true;
                    continue;
                }

                // The row just read is the reference for the next one; past its last change the right edge stands.
                (reference, current) = (current, reference);
                referenceCount = count;
            }

            if (!anyRead) return null;

            rowsRead = output.Count;
            int rows = limit == int.MaxValue ? output.Count : limit;
            var result = new byte[(long)rowBytes * rows];
            for (int y = 0; y < rows; y++)
            {
                if (y < output.Count) Buffer.BlockCopy(output[y], 0, result, y * rowBytes, rowBytes);
                else if (white != 0) Fill(result, white, y * rowBytes, rowBytes);
            }
            return result;
        }

        // ── Rows ──────────────────────────────────────────────────────────────────

        private static bool DecodeOneDimensionalRow(BitReader reader, int[] current, ref int count, int columns)
        {
            int x = 0;
            bool colorBlack = false;
            while (x < columns)
            {
                int run = ReadRun(reader, colorBlack);
                if (run < 0 || count >= current.Length - 2) return false;
                x = Math.Min(columns, x + run);
                current[count++] = x;
                colorBlack = !colorBlack;
            }
            return true;
        }

        private static bool DecodeTwoDimensionalRow(
            BitReader reader, int[] reference, int referenceCount, int[] current, ref int count, int columns)
        {
            int a0 = -1;
            bool colorBlack = false;
            int b1Index = 0;

            while (a0 < columns)
            {
                // b1: the first changing element on the reference row right of a0 and of the opposite colour to a0's.
                int parity = colorBlack ? 1 : 0;
                int i = Math.Min(b1Index, referenceCount);
                if ((i & 1) != parity) i++;
                while (i >= 2 && i - 2 < referenceCount && reference[i - 2] > a0) i -= 2;
                while (i < referenceCount && reference[i] <= a0) i += 2;
                b1Index = i;
                int b1 = i < referenceCount ? reference[i] : columns;
                int b2 = i + 1 < referenceCount ? reference[i + 1] : columns;

                int mode = ReadMode(reader);
                if (mode < 0) return false;

                if (mode == Pass)
                {
                    a0 = b2;
                }
                else if (mode == Horizontal)
                {
                    int first = ReadRun(reader, colorBlack);
                    if (first < 0) return false;
                    int second = ReadRun(reader, !colorBlack);
                    if (second < 0 || count >= current.Length - 3) return false;
                    int start = Math.Max(a0, 0);
                    int a1 = Math.Min(columns, start + first);
                    int a2 = Math.Min(columns, a1 + second);
                    current[count++] = a1;
                    current[count++] = a2;
                    a0 = a2;
                }
                else
                {
                    int a1 = b1 + (mode - VerticalBase - 3);
                    if (a1 < Math.Max(a0, 0) || count >= current.Length - 2) return false;
                    a1 = Math.Min(columns, a1);
                    current[count++] = a1;
                    a0 = a1;
                    colorBlack = !colorBlack;
                }
            }
            return true;
        }

        private static void Fill(byte[] array, byte value, int start, int count)
        {
            for (int i = 0; i < count; i++) array[start + i] = value;
        }

        private static void FillBlack(byte[] row, int from, int to, bool blackIsOne)
        {
            for (int x = from; x < to; x++)
            {
                byte mask = (byte)(0x80 >> (x & 7));
                if (blackIsOne) row[x >> 3] |= mask;
                else row[x >> 3] &= (byte)~mask;
            }
        }

        // ── Codes ─────────────────────────────────────────────────────────────────

        /// <summary>A run of one colour: makeup codes add up until a terminating code. -1 when the bits are no code.</summary>
        private static int ReadRun(BitReader reader, bool black)
        {
            var table = black ? CcittFaxTables.Black : CcittFaxTables.White;
            int total = 0;
            for (int guard = 0; guard < 64; guard++)
            {
                int run = -1;
                int bits = reader.Peek(CcittFaxTables.MaximumLength);
                for (int length = 2; length <= CcittFaxTables.MaximumLength; length++)
                {
                    int code = bits >> (CcittFaxTables.MaximumLength - length);
                    if (table.TryGetValue((length << 16) | code, out run))
                    {
                        reader.Skip(length);
                        break;
                    }
                    run = -1;
                }
                if (run < 0) return -1;
                total += run;
                if (run < 64) return total;
            }
            return -1;
        }

        /// <summary>The two-dimensional mode: Pass, Horizontal, or VerticalBase + 3 + the offset. -1 for anything else.</summary>
        private static int ReadMode(BitReader reader)
        {
            int bits = reader.Peek(7);
            if ((bits >> 6) == 1) { reader.Skip(1); return VerticalBase + 3; }
            switch (bits >> 4)
            {
                case 0b011: reader.Skip(3); return VerticalBase + 4;
                case 0b010: reader.Skip(3); return VerticalBase + 2;
                case 0b001: reader.Skip(3); return Horizontal;
            }
            if ((bits >> 3) == 0b0001) { reader.Skip(4); return Pass; }
            switch (bits >> 1)
            {
                case 0b000011: reader.Skip(6); return VerticalBase + 5;
                case 0b000010: reader.Skip(6); return VerticalBase + 1;
            }
            switch (bits)
            {
                case 0b0000011: reader.Skip(7); return VerticalBase + 6;
                case 0b0000010: reader.Skip(7); return VerticalBase;
            }
            return -1; // the extension codes (uncompressed mode) and the end-of-line are not rows
        }

        // ── End of line ───────────────────────────────────────────────────────────

        /// <summary>An end-of-line: at least eleven 0 bits (fill bits included) and a 1. Consumed when there.</summary>
        private static bool TryConsumeEol(BitReader reader)
        {
            long position = reader.Position;
            long zeros = 0;
            while (position + zeros < reader.Length && reader.BitAt(position + zeros) == 0) zeros++;
            if (zeros < 11 || position + zeros >= reader.Length) return false;
            reader.Position = position + zeros + 1;
            return true;
        }

        /// <summary>Moves past the next end-of-line; false when there is none.</summary>
        private static bool SkipToEol(BitReader reader)
        {
            int zeros = 0;
            while (reader.Position < reader.Length)
            {
                if (reader.Read(1) == 0) { zeros++; continue; }
                if (zeros >= 11) return true;
                zeros = 0;
            }
            return false;
        }

        // ── Bits ──────────────────────────────────────────────────────────────────

        private sealed class BitReader
        {
            private readonly byte[] _data;

            public BitReader(byte[] data) { _data = data; }

            public long Position { get; set; }
            public long Length => (long)_data.Length * 8;
            public bool AtEnd => Position >= Length;

            /// <summary>Only 0 bits are left, and not a whole byte of them: the padding of the last byte.</summary>
            public bool OnlyPaddingLeft
            {
                get
                {
                    if (Length - Position >= 8) return false;
                    for (long at = Position; at < Length; at++)
                        if (BitAt(at) != 0) return false;
                    return true;
                }
            }

            public int BitAt(long at) => (_data[at >> 3] >> (7 - (int)(at & 7))) & 1;

            /// <summary>The next <paramref name="count"/> bits (at most 24); 0 bits past the end.</summary>
            public int Peek(int count)
            {
                long byteIndex = Position >> 3;
                int bitOffset = (int)(Position & 7);
                // Four bytes cover any 24 bits at any bit offset.
                uint window = 0;
                for (int i = 0; i < 4; i++)
                {
                    long at = byteIndex + i;
                    window = (window << 8) | (at < _data.Length ? _data[at] : 0u);
                }
                return (int)((window << bitOffset) >> (32 - count));
            }

            public void Skip(int count) => Position += count;

            public int Read(int count)
            {
                int value = Peek(count);
                Position += count;
                return value;
            }

            public void AlignToByte() => Position = (Position + 7) & ~7L;
        }
    }
}
