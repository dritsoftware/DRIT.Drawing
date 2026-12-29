using System;
using System.IO;

namespace DRIT.Drawing.Codecs.Deflate
{
    /// <summary>
    /// A managed inflater for raw deflate data (RFC 1951). It checks a stream as zlib does (a code that is over-subscribed or not
    /// complete, a distance that reaches before the start of the output, a stored block whose length does not match, a block of the
    /// reserved type are all errors), and it never produces more than the limit it is given, so a small stream cannot make it allocate
    /// a large buffer.
    /// </summary>
    internal sealed class Inflater
    {
        private const int FastBits = 10;
        private const int MaxBits = 15;

        private readonly byte[] _source;
        private int _position;
        private readonly int _end;

        private ulong _bits;
        private int _bitCount;

        private byte[] _output;
        private int _length;
        private int _capacity;
        private readonly long _limit;
        private readonly bool _failAtLimit;
        private readonly bool _growable;

        private Inflater(byte[] source, int offset, int count, byte[] output, bool growable, long limit, bool failAtLimit)
        {
            _source = source;
            _position = offset;
            _end = offset + count;
            _output = output;
            _growable = growable;
            _limit = limit;
            _capacity = (int)Math.Min(output.Length, limit);
            _failAtLimit = failAtLimit;
        }

        /// <summary>True when the data ended before the last block was complete (the output holds what was decoded before that).</summary>
        public bool Truncated { get; private set; }

        /// <summary>True when the output reached its limit before the data ended (only when the limit is not an error).</summary>
        public bool OutputFull { get; private set; }

        /// <summary>
        /// Inflates raw deflate data into a new array.
        /// </summary>
        /// <param name="source">The data.</param>
        /// <param name="offset">Where the deflate data starts.</param>
        /// <param name="count">How many bytes of it there are.</param>
        /// <param name="maxOutput">The most bytes the data may inflate to.</param>
        /// <exception cref="InvalidDataException">The data is not valid, ends early, or inflates to more than <paramref name="maxOutput"/> bytes.</exception>
        public static byte[] Inflate(byte[] source, int offset, int count, long maxOutput)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (offset < 0 || count < 0 || offset > source.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (maxOutput < 0 || maxOutput > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(maxOutput));

            var inflater = new Inflater(source, offset, count, new byte[(int)Math.Min(maxOutput, Math.Max(4096, count * 4L))], growable: true, maxOutput, failAtLimit: true);
            inflater.Run();
            if (inflater.Truncated)
                throw new InvalidDataException("The deflate data ends before its last block is complete.");
            var result = new byte[inflater._length];
            Buffer.BlockCopy(inflater._output, 0, result, 0, inflater._length);
            return result;
        }

        /// <summary>
        /// Inflates raw deflate data into <paramref name="destination"/> until it is full or the data ends; what comes after is ignored,
        /// and data that ends early is not an error (the number of bytes written says how far it got).
        /// </summary>
        /// <returns>The number of bytes written.</returns>
        /// <exception cref="InvalidDataException">The data is not valid.</exception>
        public static int InflateInto(byte[] source, int offset, int count, byte[] destination, int expected, out bool truncated)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (offset < 0 || count < 0 || offset > source.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (expected < 0 || expected > destination.Length) throw new ArgumentOutOfRangeException(nameof(expected));

            var inflater = new Inflater(source, offset, count, destination, growable: false, expected, failAtLimit: false);
            inflater.Run();
            truncated = inflater.Truncated;
            return inflater._length;
        }

        /// <summary>
        /// Like <see cref="InflateInto"/>, but data that is not valid is not an error either: the bytes that were decoded before the
        /// defect are kept and <paramref name="damaged"/> says that the data stopped for that reason.
        /// </summary>
        /// <returns>The number of bytes written.</returns>
        public static int InflateIntoTolerant(byte[] source, int offset, int count, byte[] destination, int expected, out bool truncated, out bool damaged)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (offset < 0 || count < 0 || offset > source.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (expected < 0 || expected > destination.Length) throw new ArgumentOutOfRangeException(nameof(expected));

            var inflater = new Inflater(source, offset, count, destination, growable: false, expected, failAtLimit: false);
            damaged = false;
            try
            {
                inflater.Run();
            }
            catch (InvalidDataException)
            {
                damaged = true;
            }

            truncated = inflater.Truncated;
            return inflater._length;
        }

        // ── Bits ─────────────────────────────────────────────────────────────

        private void Refill()
        {
            while (_bitCount <= 56 && _position < _end)
            {
                _bits |= (ulong)_source[_position++] << _bitCount;
                _bitCount += 8;
            }
        }

        private int TakeBits(int n)
        {
            if (_bitCount < n)
            {
                Refill();
                if (_bitCount < n)
                    throw new EndOfData();
            }
            int value = (int)(_bits & ((1UL << n) - 1));
            _bits >>= n;
            _bitCount -= n;
            return value;
        }

        /// <summary>Thrown inside the decoder when the data ends; <see cref="Run"/> turns it into <see cref="Truncated"/>.</summary>
        private sealed class EndOfData : Exception
        {
        }

        // ── Blocks ───────────────────────────────────────────────────────────

        private void Run()
        {
            try
            {
                bool last;
                do
                {
                    last = TakeBits(1) == 1;
                    switch (TakeBits(2))
                    {
                        case 0: StoredBlock(); break;
                        case 1: CodedBlock(FixedLiterals, FixedDistances); break;
                        case 2: DynamicBlock(); break;
                        default: throw new InvalidDataException("The deflate data has a block of a reserved type.");
                    }
                    if (OutputFull)
                        return;
                }
                while (!last);
            }
            catch (EndOfData)
            {
                Truncated = true;
            }
        }

        private void StoredBlock()
        {
            // the rest of the byte is padding; what is in the bit buffer is then whole bytes, which are given back
            int drop = _bitCount & 7;
            _bits >>= drop;
            _bitCount -= drop;
            _position -= _bitCount / 8;
            _bits = 0;
            _bitCount = 0;

            if (_end - _position < 4)
                throw new EndOfData();
            int length = _source[_position] | (_source[_position + 1] << 8);
            int complement = _source[_position + 2] | (_source[_position + 3] << 8);
            _position += 4;
            if ((length ^ 0xFFFF) != complement)
                throw new InvalidDataException("A stored deflate block has a length that does not match its complement.");

            int available = _end - _position;
            int copy = Math.Min(length, available);
            copy = Reserve(copy);
            Buffer.BlockCopy(_source, _position, _output, _length, copy);
            _length += copy;
            _position += copy;
            if (OutputFull)
                return;
            if (copy < length)
                throw new EndOfData();
        }

        private void DynamicBlock()
        {
            int literalCount = TakeBits(5) + 257;
            int distanceCount = TakeBits(5) + 1;
            int codeLengthCount = TakeBits(4) + 4;
            if (literalCount > 286 || distanceCount > 30)
                throw new InvalidDataException("A dynamic deflate block declares too many codes.");

            var codeLengths = new byte[19];
            for (int i = 0; i < codeLengthCount; i++)
                codeLengths[DeflateTables.CodeLengthOrder[i]] = (byte)TakeBits(3);
            HuffmanTable codeTable = HuffmanTable.Build(codeLengths, 0, 19, allowSingle: false);

            var lengths = new byte[literalCount + distanceCount];
            int at = 0;
            while (at < lengths.Length)
            {
                int symbol = DecodeSymbol(codeTable);
                if (symbol < 16)
                {
                    lengths[at++] = (byte)symbol;
                    continue;
                }

                int repeat;
                byte value = 0;
                if (symbol == 16)
                {
                    if (at == 0)
                        throw new InvalidDataException("A dynamic deflate block repeats a length before there is one.");
                    value = lengths[at - 1];
                    repeat = 3 + TakeBits(2);
                }
                else if (symbol == 17)
                {
                    repeat = 3 + TakeBits(3);
                }
                else
                {
                    repeat = 11 + TakeBits(7);
                }
                if (at + repeat > lengths.Length)
                    throw new InvalidDataException("A dynamic deflate block has more code lengths than it declared.");
                for (; repeat > 0; repeat--)
                    lengths[at++] = value;
            }

            if (lengths[256] == 0)
                throw new InvalidDataException("A dynamic deflate block has no code for the end of the block.");

            HuffmanTable literals = HuffmanTable.Build(lengths, 0, literalCount, allowSingle: true);
            HuffmanTable distances = HuffmanTable.Build(lengths, literalCount, distanceCount, allowSingle: true);
            CodedBlock(literals, distances);
        }

        private int DecodeSymbol(HuffmanTable table)
        {
            if (_bitCount < MaxBits)
                Refill();
            int entry = table.Fast[(int)(_bits & ((1 << FastBits) - 1))];
            if (entry != 0)
            {
                int length = entry >> 16;
                if (length > _bitCount)
                    throw new EndOfData();
                _bits >>= length;
                _bitCount -= length;
                return entry & 0xFFFF;
            }
            return DecodeSlow(table);
        }

        private int DecodeSlow(HuffmanTable table)
        {
            // canonical decoding, one bit at a time (as in zlib's puff): the codes longer than the fast table, and the invalid ones
            int code = 0, first = 0, index = 0;
            ulong bits = _bits;
            for (int length = 1; length <= MaxBits; length++)
            {
                if (length > _bitCount)
                    throw new EndOfData();
                code |= (int)(bits & 1);
                bits >>= 1;
                int count = table.Count[length];
                if (code - count < first)
                {
                    _bits >>= length;
                    _bitCount -= length;
                    return table.Symbols[index + (code - first)];
                }
                index += count;
                first += count;
                first <<= 1;
                code <<= 1;
            }
            throw new InvalidDataException("The deflate data has a code that is not in its table.");
        }

        private void CodedBlock(HuffmanTable literals, HuffmanTable distances)
        {
            while (true)
            {
                int symbol = DecodeSymbol(literals);
                if (symbol < 256)
                {
                    if (_length >= _capacity && Reserve(1) == 0)
                        return;
                    _output[_length++] = (byte)symbol;
                    continue;
                }
                if (symbol == 256)
                    return;

                symbol -= 257;
                if (symbol >= 29)
                    throw new InvalidDataException("The deflate data has a length code that does not exist.");
                int matchLength = DeflateTables.LengthBase[symbol];
                int extra = DeflateTables.LengthExtra[symbol];
                if (extra > 0)
                    matchLength += TakeBits(extra);

                int distanceSymbol = DecodeSymbol(distances);
                if (distanceSymbol >= 30)
                    throw new InvalidDataException("The deflate data has a distance code that does not exist.");
                int distance = DeflateTables.DistanceBase[distanceSymbol];
                extra = DeflateTables.DistanceExtra[distanceSymbol];
                if (extra > 0)
                    distance += TakeBits(extra);
                if (distance > _length)
                    throw new InvalidDataException("The deflate data has a distance that reaches before the start of the data.");

                int room = Reserve(matchLength);
                int from = _length - distance;
                byte[] output = _output;
                if (distance >= room)
                {
                    Buffer.BlockCopy(output, from, output, _length, room);
                }
                else
                {
                    for (int i = 0; i < room; i++)
                        output[_length + i] = output[from + i];
                }
                _length += room;
                if (room < matchLength)
                    return;
            }
        }

        /// <summary>
        /// Makes room for up to <paramref name="wanted"/> more bytes of output and returns how many fit: all of them, unless the limit
        /// is reached, which is an error or the end of the output depending on how the inflater was made.
        /// </summary>
        private int Reserve(int wanted)
        {
            if ((long)_length + wanted <= _capacity)
                return wanted;

            if ((long)_length + wanted > _limit)
            {
                if (_failAtLimit)
                    throw new InvalidDataException("The deflate data inflates to more than the size that was allowed.");
                OutputFull = true;
                wanted = (int)(_limit - _length);
            }
            long needed = (long)_length + wanted;
            if (needed > _capacity)
            {
                // only a growable output gets here: a fixed one has its capacity at its limit
                long size = Math.Max(needed, Math.Min(_limit, (long)_capacity * 2));
                Array.Resize(ref _output, (int)size);
                _capacity = (int)size;
            }
            return wanted;
        }

        // ── Tables ───────────────────────────────────────────────────────────

        private static readonly HuffmanTable FixedLiterals = BuildFixedLiterals();
        private static readonly HuffmanTable FixedDistances = BuildFixedDistances();

        private static HuffmanTable BuildFixedLiterals()
        {
            var lengths = new byte[288];
            for (int i = 0; i < 144; i++) lengths[i] = 8;
            for (int i = 144; i < 256; i++) lengths[i] = 9;
            for (int i = 256; i < 280; i++) lengths[i] = 7;
            for (int i = 280; i < 288; i++) lengths[i] = 8;
            return HuffmanTable.Build(lengths, 0, 288, allowSingle: false);
        }

        private static HuffmanTable BuildFixedDistances()
        {
            var lengths = new byte[30];
            for (int i = 0; i < 30; i++) lengths[i] = 5;
            return HuffmanTable.Build(lengths, 0, 30, allowSingle: false, allowIncomplete: true);
        }

        /// <summary>A canonical Huffman code for decoding: a table for the codes that fit FastBits and the counts for the rest.</summary>
        private sealed class HuffmanTable
        {
            /// <summary>Indexed by the next FastBits bits of the data: (length of the code) &lt;&lt; 16 | symbol, or 0 when the code is longer.</summary>
            public readonly int[] Fast = new int[1 << FastBits];

            /// <summary>The number of codes of each length.</summary>
            public readonly int[] Count = new int[MaxBits + 1];

            /// <summary>The symbols in the order of their codes.</summary>
            public ushort[] Symbols = Array.Empty<ushort>();

            /// <summary>
            /// Builds the decoding table of the code lengths <paramref name="lengths"/>[offset .. offset + count). As zlib does, a code that is
            /// over-subscribed is an error, and one that is not complete is one too unless it is a single code of length 1 (which a lone
            /// distance or length can need) and <paramref name="allowSingle"/> is true.
            /// </summary>
            public static HuffmanTable Build(byte[] lengths, int offset, int count, bool allowSingle, bool allowIncomplete = false)
            {
                var table = new HuffmanTable();
                int used = 0;
                for (int i = 0; i < count; i++)
                {
                    int length = lengths[offset + i];
                    if (length > MaxBits)
                        throw new InvalidDataException("A deflate code has a length above 15.");
                    table.Count[length]++;
                    if (length != 0) used++;
                }
                table.Count[0] = 0;

                int left = 1;
                for (int length = 1; length <= MaxBits; length++)
                {
                    left <<= 1;
                    left -= table.Count[length];
                    if (left < 0)
                        throw new InvalidDataException("A deflate code is over-subscribed.");
                }
                bool single = used == 1 && table.Count[1] == 1;
                if (left > 0 && used > 0 && !allowIncomplete && !(allowSingle && single))
                    throw new InvalidDataException("A deflate code is not complete.");

                var offsets = new int[MaxBits + 2];
                for (int length = 1; length <= MaxBits; length++)
                    offsets[length + 1] = offsets[length] + table.Count[length];
                table.Symbols = new ushort[used];
                var next = new int[MaxBits + 2];
                Array.Copy(offsets, next, offsets.Length);
                for (int symbol = 0; symbol < count; symbol++)
                {
                    int length = lengths[offset + symbol];
                    if (length != 0)
                        table.Symbols[next[length]++] = (ushort)symbol;
                }

                // codes of the fast table
                int code = 0;
                int index = 0;
                for (int length = 1; length <= MaxBits; length++)
                {
                    for (int n = 0; n < table.Count[length]; n++, index++, code++)
                    {
                        if (length > FastBits)
                            continue;
                        int reversed = Reverse(code, length);
                        int entry = (length << 16) | table.Symbols[index];
                        for (int slot = reversed; slot < (1 << FastBits); slot += 1 << length)
                            table.Fast[slot] = entry;
                    }
                    code <<= 1;
                }
                return table;
            }

            private static int Reverse(int code, int length)
            {
                int result = 0;
                for (int i = 0; i < length; i++)
                {
                    result = (result << 1) | (code & 1);
                    code >>= 1;
                }
                return result;
            }
        }
    }
}
