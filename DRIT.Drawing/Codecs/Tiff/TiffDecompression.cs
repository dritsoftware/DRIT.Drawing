using System;
using System.IO;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// The byte-oriented TIFF compressions: LZW (5), Deflate (8, 32946) and PackBits (32773). Each decodes one strip or tile into exactly the
    /// number of bytes the layout needs, so a small segment can never expand past its share of the image.
    /// </summary>
    internal static class TiffDecompression
    {
        private const int ClearCode = 256;
        private const int EoiCode = 257;
        private const int FirstCode = 258;
        private const int TableSize = 4096;

        /// <summary>
        /// TIFF LZW (TIFF 6.0 section 13): codes most significant bit first, 9 to 12 bits, the code length growing one code
        /// early. Files written before TIFF 6.0 store the codes least significant bit first and grow the code length on
        /// time; as libtiff does, they are recognised by their first code (Clear, 256), which then starts 0x00 0x01.
        /// Returns the bytes decoded, at most <paramref name="expected"/>; the caller decides what too few means.
        /// </summary>
        public static byte[] Lzw(byte[] data, int expected, out int produced)
        {
            bool oldStyle = data.Length >= 2 && data[0] == 0x00 && (data[1] & 0x01) != 0;
            int early = oldStyle ? 0 : 1;

            var output = new byte[expected];
            var prefix = new short[TableSize];
            var suffix = new byte[TableSize];
            var first = new byte[TableSize];
            var length = new int[TableSize];
            for (int i = 0; i < 256; i++)
            {
                suffix[i] = (byte)i;
                first[i] = (byte)i;
                length[i] = 1;
                prefix[i] = -1;
            }

            int next = FirstCode, codeLength = 9, previous = -1, outPos = 0;
            long bitPos = 0, bitLength = (long)data.Length * 8;

            while (outPos < expected && bitPos + codeLength <= bitLength)
            {
                int code = oldStyle ? ReadCodeLsbFirst(data, bitPos, codeLength) : ReadCode(data, bitPos, codeLength);
                bitPos += codeLength;

                if (code == EoiCode)
                    break;
                if (code == ClearCode)
                {
                    next = FirstCode;
                    codeLength = 9;
                    previous = -1;
                    continue;
                }

                int entry;
                if (previous < 0)
                {
                    if (code > 255)
                        throw new InvalidDataException("TIFF LZW data starts with a code that is not a byte.");
                    entry = code;
                }
                else if (code < next)
                {
                    entry = code;
                    if (next < TableSize)
                        AddEntry(previous, first[code]);
                }
                else if (code == next && next < TableSize)
                {
                    // The code being defined: the previous string and its own first byte.
                    AddEntry(previous, first[previous]);
                    entry = code;
                }
                else
                {
                    throw new InvalidDataException($"TIFF LZW code {code} is not defined (next is {next}).");
                }

                // Write the string of entry backwards from its end.
                int len = length[entry];
                int end = outPos + len;
                int c = entry;
                for (int p = end - 1; p >= outPos; p--)
                {
                    if (p < expected) output[p] = suffix[c];
                    c = prefix[c];
                }
                outPos = Math.Min(end, expected);
                previous = entry;

                // The code length grows when the next code would not fit: one code early in TIFF 6.0 LZW, on time in the
                // old style.
                if (next + early >= (1 << codeLength) && codeLength < 12)
                    codeLength++;
            }

            produced = outPos;
            return output;

            void AddEntry(int pre, byte last)
            {
                prefix[next] = (short)pre;
                suffix[next] = last;
                first[next] = first[pre];
                length[next] = length[pre] + 1;
                next++;
            }
        }

        private static int ReadCode(byte[] data, long bitPos, int count)
        {
            long byteIndex = bitPos >> 3;
            int offset = (int)(bitPos & 7);
            int window = 0;
            for (int i = 0; i < 3; i++)
            {
                long at = byteIndex + i;
                window = (window << 8) | (at < data.Length ? data[at] : 0);
            }
            return (window >> (24 - offset - count)) & ((1 << count) - 1);
        }

        private static int ReadCodeLsbFirst(byte[] data, long bitPos, int count)
        {
            long byteIndex = bitPos >> 3;
            int offset = (int)(bitPos & 7);
            int window = 0;
            for (int i = 2; i >= 0; i--)
            {
                long at = byteIndex + i;
                window = (window << 8) | (at < data.Length ? data[at] : 0);
            }
            return (window >> offset) & ((1 << count) - 1);
        }

        /// <summary>
        /// Deflate (8 and 32946): a zlib stream inflated into at most <paramref name="expected"/> bytes. As in libtiff, data
        /// past what the strip needs is ignored. The Adler-32 checksum is not checked: a strip's byte count may include
        /// padding after the stream, so where the checksum lies is not known, and data inflated only in part has none.
        /// </summary>
        public static byte[] Deflate(byte[] data, int expected, out int produced)
        {
            if (data.Length < 2)
                throw new InvalidDataException("TIFF Deflate strip is too short.");
            int cmf = data[0], flg = data[1];
            if ((cmf & 0x0F) != 8 || (cmf >> 4) > 7 || ((cmf << 8) | flg) % 31 != 0)
                throw new InvalidDataException("TIFF Deflate strip has no valid zlib header.");
            if ((flg & 0x20) != 0)
                throw new NotSupportedException("TIFF Deflate strips with a preset dictionary are not supported.");

            var output = new byte[expected];
            // data that ends early gives what it had; data that is not deflate is an InvalidDataException
            produced = DRIT.Drawing.Codecs.Deflate.Inflater.InflateInto(data, 2, data.Length - 2, output, expected, out _);
            return output;
        }

        /// <summary>
        /// ThunderScan (compression 32809): 4-bit grey pixels coded as runs of the last pixel, 2-bit and 3-bit deltas and raw
        /// values, as libtiff reads them. Every row starts again from pixel 0 and ends exactly at its width; what a code holds past the
        /// end of the row is dropped. Rows are packed two pixels to the byte, first pixel in the high nibble. Rows the data does
        /// not reach are not counted in <paramref name="produced"/>.
        /// </summary>
        public static byte[] ThunderScan(byte[] data, int width, int rows, int expected, out int produced)
        {
            int rowBytes = (width + 1) / 2;
            var output = new byte[expected];
            int i = 0, completed = 0;
            var row = new int[width];
            for (; completed < rows; completed++)
            {
                int pixels = 0, last = 0;
                while (pixels < width && i < data.Length)
                {
                    int n = data[i++];
                    switch (n & 0xC0)
                    {
                        case 0x00: // run of the last pixel, length in the low six bits
                            for (int k = n & 0x3F; k > 0 && pixels < width; k--)
                                row[pixels++] = last;
                            break;
                        case 0x40: // three 2-bit deltas; 2 means "no pixel"
                            for (int shift = 4; shift >= 0; shift -= 2)
                            {
                                int delta = (n >> shift) & 3;
                                if (delta == 2)
                                    continue;
                                last = (last + (delta == 1 ? 1 : delta == 3 ? -1 : 0)) & 0xF;
                                if (pixels < width) row[pixels++] = last;
                            }
                            break;
                        case 0x80: // two 3-bit deltas; 4 means "no pixel"
                            for (int shift = 3; shift >= 0; shift -= 3)
                            {
                                int delta = (n >> shift) & 7;
                                if (delta == 4)
                                    continue;
                                last = (last + (delta == 1 ? 1 : delta == 2 ? 2 : delta == 3 ? 3 : delta == 5 ? -3 : delta == 6 ? -2 : delta == 7 ? -1 : 0)) & 0xF;
                                if (pixels < width) row[pixels++] = last;
                            }
                            break;
                        default: // raw pixel
                            last = n & 0xF;
                            row[pixels++] = last;
                            break;
                    }
                }

                if (pixels < width)
                    break;
                int at = completed * rowBytes;
                for (int x = 0; x < width; x++)
                    output[at + (x >> 1)] |= (byte)((x & 1) == 0 ? row[x] << 4 : row[x]);
            }

            produced = completed * rowBytes;
            return output;
        }

        /// <summary>PackBits (Apple run-length): returns the bytes decoded, at most <paramref name="expected"/>.</summary>
        public static byte[] PackBits(byte[] data, int expected, out int produced)
        {
            var output = new byte[expected];
            int i = 0, outPos = 0;
            while (outPos < expected && i < data.Length)
            {
                int n = (sbyte)data[i++];
                if (n >= 0)
                {
                    int count = Math.Min(n + 1, Math.Min(expected - outPos, data.Length - i));
                    Buffer.BlockCopy(data, i, output, outPos, count);
                    i += n + 1;
                    outPos += count;
                }
                else if (n != -128)
                {
                    if (i >= data.Length) break;
                    byte value = data[i++];
                    int count = Math.Min(1 - n, expected - outPos);
                    for (int k = 0; k < count; k++) output[outPos++] = value;
                }
                // -128 is a no-op.
            }
            produced = outPos;
            return output;
        }
    }
}
