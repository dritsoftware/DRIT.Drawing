using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>MSB-first bit reader over a byte range. Reading past the end of the range is a malformed stream.</summary>
    internal sealed class JxrBitReader
    {
        private readonly byte[] _data;
        private readonly long _endBits;
        private long _pos; // in bits

        public JxrBitReader(byte[] data, int start, int end)
        {
            _data = data;
            _pos = (long)start * 8;
            _endBits = (long)end * 8;
        }

        /// <summary>The current position in bits from the start of the underlying array.</summary>
        public long BitPosition => _pos;

        /// <summary>The position of the next whole byte (the current byte when aligned).</summary>
        public int BytePosition => (int)((_pos + 7) >> 3);

        public long BitsLeft => _endBits - _pos;

        // 40 bits starting at the byte that holds the current bit, zero padded past the data.
        private uint Peek32()
        {
            int p = (int)(_pos >> 3);
            int sh = (int)(_pos & 7);
            ulong v = 0;
            int limit = (int)(_endBits >> 3);
            for (int i = 0; i < 5; i++)
                v = (v << 8) | (p + i < limit ? _data[p + i] : 0u);
            return (uint)(v >> (8 - sh));
        }

        /// <summary>Returns the next <paramref name="n"/> bits (0 to 32) without consuming them.</summary>
        public uint Peek(int n) => n == 0 ? 0 : Peek32() >> (32 - n);

        public void Skip(int n)
        {
            _pos += n;
            if (_pos > _endBits)
                throw new InvalidDataException("The JPEG XR data ends unexpectedly.");
        }

        /// <summary>Reads <paramref name="n"/> bits (0 to 32).</summary>
        public uint GetBits(int n)
        {
            if (n == 0) return 0;
            uint v = Peek32() >> (32 - n);
            Skip(n);
            return v;
        }

        public int GetBit()
        {
            int p = (int)(_pos >> 3);
            if (_pos >= _endBits)
                throw new InvalidDataException("The JPEG XR data ends unexpectedly.");
            int b = (_data[p] >> (7 - (int)(_pos & 7))) & 1;
            _pos++;
            return b;
        }

        /// <summary>The value of n bits read as a signed magnitude: the sign bit follows only a non-zero magnitude.</summary>
        public int GetSignedMagnitude(int n)
        {
            int v = (int)GetBits(n);
            if (v != 0 && GetBit() != 0)
                v = -v;
            return v;
        }

        public void AlignToByte() => _pos = (_pos + 7) & ~7L;

        public void SeekByte(int offset)
        {
            _pos = (long)offset * 8;
            if (_pos > _endBits)
                throw new InvalidDataException("The JPEG XR data ends unexpectedly.");
        }
    }
}
