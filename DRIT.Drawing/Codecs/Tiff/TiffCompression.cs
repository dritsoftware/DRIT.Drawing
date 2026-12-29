using System;
using System.IO;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// The encoding side of the byte-oriented TIFF compressions: LZW (5), Deflate (8) and PackBits (32773). Each call
    /// compresses one strip; <see cref="TiffDecompression"/> is the matching decoder.
    /// </summary>
    internal static class TiffCompression
    {
        private const int ClearCode = 256;
        private const int EoiCode = 257;
        private const int FirstCode = 258;

        // The table is full one entry before 4095, as in libtiff, so that every TIFF decoder can follow it.
        private const int FullTable = 4094;
        private const int HashSize = 8192;

        /// <summary>TIFF 6.0 LZW: codes most significant bit first, 9 to 12 bits, the code length growing one code early.</summary>
        public static byte[] Lzw(byte[] data, int offset, int count)
        {
            var output = new MemoryStream(count / 2 + 64);
            ulong accumulator = 0;
            int bitCount = 0;
            int width = 9;

            void Put(int code)
            {
                accumulator = (accumulator << width) | (uint)code;
                bitCount += width;
                while (bitCount >= 8)
                {
                    bitCount -= 8;
                    output.WriteByte((byte)(accumulator >> bitCount));
                }
                accumulator &= (1UL << bitCount) - 1;
            }

            // Open addressing: a key is (prefix code << 8 | next byte) + 1, so zero marks an empty slot.
            var keys = new int[HashSize];
            var values = new short[HashSize];
            int freeCode = FirstCode;

            Put(ClearCode);
            if (count > 0)
            {
                int current = data[offset];
                for (int i = 1; i < count; i++)
                {
                    int next = data[offset + i];
                    int key = ((current << 8) | next) + 1;
                    int slot = (key * 40503) & (HashSize - 1);
                    while (keys[slot] != 0 && keys[slot] != key)
                        slot = (slot + 1) & (HashSize - 1);

                    if (keys[slot] == key)
                    {
                        current = values[slot];
                        continue;
                    }

                    Put(current);
                    keys[slot] = key;
                    values[slot] = (short)freeCode++;
                    current = next;

                    if (freeCode == FullTable)
                    {
                        Put(ClearCode);
                        Array.Clear(keys, 0, keys.Length);
                        freeCode = FirstCode;
                        width = 9;
                    }
                    else if (freeCode > (1 << width) - 1)
                    {
                        width++;
                    }
                }

                // A decoder adds an entry for the last code as well, so the width follows as if the encoder had.
                Put(current);
                freeCode++;
                if (freeCode == FullTable)
                {
                    Put(ClearCode);
                    width = 9;
                }
                else if (freeCode > (1 << width) - 1)
                {
                    width++;
                }
            }

            Put(EoiCode);
            if (bitCount > 0)
                output.WriteByte((byte)(accumulator << (8 - bitCount)));
            return output.ToArray();
        }

        /// <summary>zlib stream (RFC 1950) around a raw deflate stream, as TIFF "Adobe Deflate" (8) stores it.</summary>
        public static byte[] Deflate(byte[] data, int offset, int count, int level = 6)
        {
            return ZlibHelper.Compress(data, offset, count, level);
        }

        /// <summary>
        /// PackBits (TIFF 6.0 section 9). Rows are packed one by one: a run never crosses a row, which is what the format
        /// asks for and what lets a reader resynchronise at a row start.
        /// </summary>
        public static byte[] PackBits(byte[] data, int offset, int count, int rowBytes)
        {
            var output = new MemoryStream(count + count / 64 + 16);
            for (int rowStart = 0; rowStart < count; rowStart += rowBytes)
            {
                int end = offset + Math.Min(count, rowStart + rowBytes);
                int i = offset + rowStart;
                int literalStart = i;

                void FlushLiteral(int upTo)
                {
                    while (literalStart < upTo)
                    {
                        int length = Math.Min(128, upTo - literalStart);
                        output.WriteByte((byte)(length - 1));
                        output.Write(data, literalStart, length);
                        literalStart += length;
                    }
                }

                while (i < end)
                {
                    int run = 1;
                    while (i + run < end && run < 128 && data[i + run] == data[i])
                        run++;

                    if (run >= 3)
                    {
                        FlushLiteral(i);
                        output.WriteByte((byte)(257 - run));
                        output.WriteByte(data[i]);
                        i += run;
                        literalStart = i;
                    }
                    else
                    {
                        i += run;
                    }
                }

                FlushLiteral(end);
            }

            return output.ToArray();
        }
    }
}
