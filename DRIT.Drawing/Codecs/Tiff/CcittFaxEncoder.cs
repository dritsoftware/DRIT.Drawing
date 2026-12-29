using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// The CCITT fax encoders of ITU-T T.4 and T.6 for one strip or tile of bilevel rows: modified Huffman (TIFF 2), Group 3
    /// one-dimensional and two-dimensional (TIFF 3) and Group 4 (TIFF 4). Rows are packed bits, most significant first,
    /// 1 = black; the decoder in <see cref="CcittFaxDecoder"/> is the counterpart.
    /// </summary>
    internal static class CcittFaxEncoder
    {
        internal enum Mode { ModifiedHuffman, Group3OneDimensional, Group3TwoDimensional, Group4 }

        // Group 3 two-dimensional: every K-th row is coded one-dimensionally so that an error cannot run on.
        private const int GroupThreeK = 4;

        private const int Eol = 1; // 000000000001, 12 bits

        public static byte[] Encode(byte[] rows, int rowBytes, int width, int height, Mode mode)
        {
            var writer = new BitWriter();
            var reference = new List<int> { width, width, width };
            var current = new List<int>();

            for (int y = 0; y < height; y++)
            {
                Changes(rows, y * rowBytes, width, current);
                switch (mode)
                {
                    case Mode.ModifiedHuffman:
                        OneDimensional(writer, current, width);
                        writer.PadToByte();
                        break;
                    case Mode.Group3OneDimensional:
                        writer.Put(Eol, 12);
                        OneDimensional(writer, current, width);
                        break;
                    case Mode.Group3TwoDimensional:
                        writer.Put(Eol, 12);
                        if (y % GroupThreeK == 0)
                        {
                            writer.Put(1, 1);
                            OneDimensional(writer, current, width);
                        }
                        else
                        {
                            writer.Put(0, 1);
                            TwoDimensional(writer, current, reference, width);
                        }
                        break;
                    default:
                        TwoDimensional(writer, current, reference, width);
                        break;
                }

                List<int> swap = reference;
                reference = current;
                current = swap;
            }

            switch (mode)
            {
                case Mode.Group4:
                    writer.Put(Eol, 12);
                    writer.Put(Eol, 12);
                    break;
                // Group 3 strips end with the last row: no return to control (six EOLs), as libtiff writes them. The end of the
                // strip is known from the strip's byte count, and a reader that wants the RTC stops at the end of the data.
            }
            writer.PadToByte();
            return writer.ToArray();
        }

        /// <summary>The positions where the colour changes along a row (white to black first), then the width three times as a sentinel.</summary>
        private static void Changes(byte[] rows, int rowStart, int width, List<int> changes)
        {
            changes.Clear();
            int previous = 0;
            for (int x = 0; x < width; x++)
            {
                int bit = (rows[rowStart + (x >> 3)] >> (7 - (x & 7))) & 1;
                if (bit != previous)
                {
                    changes.Add(x);
                    previous = bit;
                }
            }

            changes.Add(width);
            changes.Add(width);
            changes.Add(width);
        }

        private static void OneDimensional(BitWriter writer, List<int> changes, int width)
        {
            int position = 0;
            bool black = false;
            for (int i = 0; position < width; i++, black = !black)
            {
                int end = changes[i];
                Run(writer, end - position, black);
                position = end;
            }
        }

        private static void TwoDimensional(BitWriter writer, List<int> coding, List<int> reference, int width)
        {
            int a0 = -1, ci = 0, bi = 0;
            while (a0 < width)
            {
                // a1 is the first change of the coding row right of a0; the colour at a0 follows from its index.
                while (coding[ci] <= a0 && coding[ci] < width) ci++;
                bool black = (ci & 1) == 1;
                int a1 = coding[ci], a2 = coding[ci + 1];

                // b1: the first change on the reference row right of a0 to the colour opposite to a0's.
                while (bi > 0 && reference[bi - 1] > a0) bi--;
                while (reference[bi] <= a0 && reference[bi] < width) bi++;
                if ((bi & 1) != (ci & 1)) bi++;
                int b1 = reference[bi], b2 = reference[bi + 1];

                if (b2 < a1)
                {
                    writer.Put(0b0001, 4); // pass
                    a0 = b2;
                    continue;
                }

                int d = a1 - b1;
                if (d >= -3 && d <= 3)
                {
                    switch (d)
                    {
                        case 0: writer.Put(0b1, 1); break;
                        case 1: writer.Put(0b011, 3); break;
                        case 2: writer.Put(0b000011, 6); break;
                        case 3: writer.Put(0b0000011, 7); break;
                        case -1: writer.Put(0b010, 3); break;
                        case -2: writer.Put(0b000010, 6); break;
                        default: writer.Put(0b0000010, 7); break;
                    }

                    a0 = a1;
                    continue;
                }

                writer.Put(0b001, 3); // horizontal: two runs
                Run(writer, a1 - Math.Max(a0, 0), black);
                Run(writer, a2 - a1, !black);
                a0 = a2;
            }
        }

        private static void Run(BitWriter writer, int length, bool black)
        {
            while (length >= 2560)
            {
                Code(writer, 2560, black);
                length -= 2560;
            }

            if (length >= 64)
            {
                Code(writer, length / 64 * 64, black);
                length %= 64;
            }

            Code(writer, length, black);
        }

        private static void Code(BitWriter writer, int run, bool black)
        {
            if (!CcittFaxTables.TryGetCode(black, run, out int bits, out int length))
                throw new InvalidOperationException("No CCITT code for a run of " + run + ".");
            writer.Put(bits, length);
        }

        private sealed class BitWriter
        {
            private readonly MemoryStream _output = new MemoryStream();
            private int _accumulator, _count;

            public void Put(int bits, int length)
            {
                for (int i = length - 1; i >= 0; i--)
                {
                    _accumulator = (_accumulator << 1) | ((bits >> i) & 1);
                    if (++_count == 8)
                    {
                        _output.WriteByte((byte)_accumulator);
                        _accumulator = _count = 0;
                    }
                }
            }

            public void PadToByte()
            {
                while (_count != 0) Put(0, 1);
            }

            public byte[] ToArray() => _output.ToArray();
        }
    }
}
