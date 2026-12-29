using System;
using System.IO;
using DRIT.Drawing.Codecs.Deflate;

namespace DRIT.Drawing.Codecs
{
    // ─────────────────────────────────────────────────────────────────────────
    // CRC-32 (ISO 3309 / PNG use)
    // ─────────────────────────────────────────────────────────────────────────
    internal static class Crc32
    {
        private static readonly uint[] _table = BuildTable();

        private static uint[] BuildTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : (c >> 1);
                t[n] = c;
            }
            return t;
        }

        public static uint Compute(byte[] buf, int offset, int length)
            => Finish(Update(Start, buf, offset, length));

        /// <summary>Initial running value for <see cref="Update"/>.</summary>
        public const uint Start = 0xFFFFFFFF;

        /// <summary>Folds <paramref name="length"/> bytes into a running CRC (see <see cref="Start"/>).</summary>
        public static uint Update(uint crc, byte[] buf, int offset, int length)
        {
            for (int i = offset; i < offset + length; i++)
                crc = _table[(crc ^ buf[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        /// <summary>Converts a running value into the final CRC.</summary>
        public static uint Finish(uint crc) => ~crc;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Zlib helpers (the managed Inflater and Deflater, with the 2-byte header and the Adler-32 tail)
    // ─────────────────────────────────────────────────────────────────────────
    internal static class ZlibHelper
    {
        /// <summary>
        /// Decompress a zlib-framed deflate block (2-byte header + deflate + 4-byte Adler-32).
        /// The header and the Adler-32 checksum are validated, and decompression stops with an
        /// <see cref="InvalidDataException"/> as soon as the output would exceed
        /// <paramref name="maxOutputBytes"/>, so a small compressed stream cannot force a large allocation.
        /// </summary>
        public static byte[] Decompress(byte[] zlibData, long maxOutputBytes)
        {
            if (zlibData == null || zlibData.Length < 6)
                throw new InvalidDataException("Zlib stream too short.");
            if (maxOutputBytes < 0 || maxOutputBytes > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(maxOutputBytes));

            int cmf = zlibData[0], flg = zlibData[1];
            if ((cmf & 0x0F) != 8 || (cmf >> 4) > 7)
                throw new InvalidDataException("Zlib header uses an unsupported compression method or window size.");
            if (((cmf << 8) | flg) % 31 != 0)
                throw new InvalidDataException("Zlib header checksum is invalid.");
            if ((flg & 0x20) != 0)
                throw new InvalidDataException("Zlib preset dictionaries are not valid in PNG data.");

            byte[] result = Inflater.Inflate(zlibData, 2, zlibData.Length - 6, maxOutputBytes);

            uint expected = BinaryBE.ReadUInt32(zlibData, zlibData.Length - 4);
            if (expected != ComputeAdler32(result, 0, result.Length))
                throw new InvalidDataException("Zlib Adler-32 checksum mismatch.");
            return result;
        }

        /// <summary>
        /// Compress <paramref name="data"/> into a zlib-framed deflate block with the managed <see cref="Deflater"/>. The bytes depend
        /// only on the data and the level, not on the runtime.
        /// </summary>
        /// <param name="level">0 (stored) to 9 (the most effort); 6 is zlib's default.</param>
        /// <param name="filtered">zlib's Z_FILTERED strategy, see <see cref="Deflater.Deflate"/>.</param>
        public static byte[] Compress(byte[] data, int level = 6, bool filtered = false) => Compress(data, 0, data.Length, level, filtered);

        /// <summary>Compresses a part of an array; see <see cref="Compress(byte[], int)"/>.</summary>
        public static byte[] Compress(byte[] data, int offset, int count, int level = 6, bool filtered = false)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            byte[] deflated = Deflater.Deflate(data, offset, count, level, filtered);

            var result = new byte[deflated.Length + 6];
            // zlib header: CMF = 0x78 (deflate, window 32 K) and a FLG that names the effort and makes the pair a multiple of 31
            result[0] = 0x78;
            result[1] = level < 2 ? (byte)0x01 : level < 6 ? (byte)0x5E : level == 6 ? (byte)0x9C : (byte)0xDA;
            Buffer.BlockCopy(deflated, 0, result, 2, deflated.Length);

            // Adler-32 checksum of original data, big-endian
            BinaryBE.WriteUInt32(result, result.Length - 4, ComputeAdler32(data, offset, count));
            return result;
        }

        /// <summary>
        /// Decompress gzip data (RFC 1952: header, deflate data, CRC-32 and size), refusing more than <paramref name="maxOutputBytes"/>
        /// of output. Only the first member is read.
        /// </summary>
        /// <exception cref="InvalidDataException">The data is not valid gzip, or its checksum or size is wrong.</exception>
        public static byte[] Gunzip(byte[] data, long maxOutputBytes)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 18 || data[0] != 0x1F || data[1] != 0x8B || data[2] != 8)
                throw new InvalidDataException("The data is not gzip.");
            int flags = data[3];
            if ((flags & 0xE0) != 0)
                throw new InvalidDataException("The gzip header uses reserved flags.");
            int at = 10;
            if ((flags & 4) != 0)
            {
                if (at + 2 > data.Length) throw new InvalidDataException("The gzip header is cut short.");
                at += 2 + (data[at] | (data[at + 1] << 8));
            }
            for (int bit = 8; bit <= 16; bit <<= 1)
            {
                if ((flags & bit) == 0)
                    continue;
                while (at < data.Length && data[at] != 0)
                    at++;
                at++;
            }
            if ((flags & 2) != 0)
                at += 2;
            if (at > data.Length - 8)
                throw new InvalidDataException("The gzip header is cut short.");

            byte[] result = Inflater.Inflate(data, at, data.Length - 8 - at, maxOutputBytes);
            uint crc = (uint)(data[data.Length - 8] | (data[data.Length - 7] << 8) | (data[data.Length - 6] << 16) | (data[data.Length - 5] << 24));
            uint size = (uint)(data[data.Length - 4] | (data[data.Length - 3] << 8) | (data[data.Length - 2] << 16) | (data[data.Length - 1] << 24));
            if (size != (uint)result.Length || crc != Crc32.Compute(result, 0, result.Length))
                throw new InvalidDataException("The gzip checksum or size does not match.");
            return result;
        }

        internal static uint ComputeAdler32(byte[] data, int offset, int length)
        {
            const uint ModAdler = 65521;
            const int Nmax = 5552; // largest n such that 255n(n+1)/2 + (n+1)(65520) fits in 32 bits
            uint a = 1, b = 0;
            int i = offset;
            int remaining = length;
            while (remaining > 0)
            {
                int n = Math.Min(remaining, Nmax);
                remaining -= n;
                for (int end = i + n; i < end; i++)
                {
                    a += data[i];
                    b += a;
                }
                a %= ModAdler;
                b %= ModAdler;
            }
            return (b << 16) | a;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Big-endian read helpers shared by PNG / TIFF
    // ─────────────────────────────────────────────────────────────────────────
    internal static class BinaryBE
    {
        public static uint ReadUInt32(byte[] buf, int off)
            => ((uint)buf[off] << 24) | ((uint)buf[off+1] << 16)
             | ((uint)buf[off+2] << 8) | buf[off+3];

        public static ushort ReadUInt16(byte[] buf, int off)
            => (ushort)(((ushort)buf[off] << 8) | buf[off+1]);

        public static void WriteUInt32(byte[] buf, int off, uint v)
        {
            buf[off]   = (byte)(v >> 24); buf[off+1] = (byte)(v >> 16);
            buf[off+2] = (byte)(v >>  8); buf[off+3] = (byte) v;
        }

        public static void WriteUInt16(byte[] buf, int off, ushort v)
        { buf[off] = (byte)(v >> 8); buf[off+1] = (byte)v; }
    }
}
