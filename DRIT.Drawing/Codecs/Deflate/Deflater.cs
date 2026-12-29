using System;

namespace DRIT.Drawing.Codecs.Deflate
{
    /// <summary>
    /// A managed deflate encoder (RFC 1951). It is deterministic: the same data and level give the same bytes on every runtime, which
    /// the framework's <c>DeflateStream</c> (whose zlib changed in .NET 9) does not. It works as zlib does: hash chains over a 32 KiB
    /// window, lazy matching from level 4, blocks of up to 32768 symbols each written as stored, fixed or dynamic Huffman, whichever is
    /// the smallest.
    /// </summary>
    internal sealed class Deflater
    {
        private const int HashBits = 15;
        private const int HashSize = 1 << HashBits;
        private const int WindowMask = DeflateTables.WindowSize - 1;
        private const int BlockSymbols = 1 << 15;
        private const int TooFar = 4096;
        private const int MaxStored = 65535;

        // good length, maximum lazy match (the longest match that is still inserted in a fast level), nice length, longest chain
        private static readonly int[][] Levels =
        {
            new[] { 0, 0, 0, 0 },
            new[] { 4, 4, 8, 4 },
            new[] { 4, 5, 16, 8 },
            new[] { 4, 6, 32, 32 },
            new[] { 4, 4, 16, 16 },
            new[] { 8, 16, 32, 32 },
            new[] { 8, 16, 128, 128 },
            new[] { 8, 32, 128, 256 },
            new[] { 32, 128, 258, 1024 },
            new[] { 32, 258, 258, 4096 },
        };

        private readonly byte[] _src;
        private readonly int _base;
        private readonly int _count;
        private readonly int _level;
        private readonly bool _filtered;
        private readonly int _good, _maxLazy, _nice, _chain;

        private readonly int[] _head = new int[HashSize];
        private readonly int[] _prev = new int[DeflateTables.WindowSize];

        private readonly ushort[] _symDistance = new ushort[BlockSymbols];
        private readonly byte[] _symLiteral = new byte[BlockSymbols];     // a literal, or the match length minus 3
        private int _symCount;
        private int _blockStart;
        private int _blockBytes;
        private readonly int[] _literalFrequency = new int[286];
        private readonly int[] _distanceFrequency = new int[30];

        private byte[] _out;
        private int _outLength;
        private ulong _bitBuffer;
        private int _bitCount;

        private Deflater(byte[] source, int offset, int count, int level, bool filtered)
        {
            _filtered = filtered;
            _src = source;
            _base = offset;
            _count = count;
            _level = level;
            int[] p = Levels[level];
            _good = p[0]; _maxLazy = p[1]; _nice = p[2]; _chain = p[3];
            _out = new byte[Math.Max(64, count / 2 + 64)];
            for (int i = 0; i < _head.Length; i++)
                _head[i] = -1;
        }

        /// <summary>Compresses <paramref name="count"/> bytes into raw deflate data.</summary>
        /// <param name="level">0 (stored) to 9 (the most effort); 6 is zlib's default.</param>
        /// <param name="filtered">
        /// zlib's Z_FILTERED strategy (levels 4 to 9): a match of five bytes or fewer is not used. It is what libpng picks for
        /// rows that went through the PNG filters, whose bytes are mostly small differences where a short match saves less than
        /// the literals cost; on noise it can be a tenth smaller, on data with real repeats it is slightly larger.
        /// </param>
        public static byte[] Deflate(byte[] source, int offset, int count, int level = 6, bool filtered = false)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (offset < 0 || count < 0 || offset > source.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (level < 0 || level > 9) throw new ArgumentOutOfRangeException(nameof(level));

            var deflater = new Deflater(source, offset, count, level, filtered);
            deflater.Run();
            var result = new byte[deflater._outLength];
            Buffer.BlockCopy(deflater._out, 0, result, 0, deflater._outLength);
            return result;
        }

        // ── Matching ─────────────────────────────────────────────────────────

        private void Run()
        {
            if (_count == 0)
            {
                // one final, empty block with the fixed code
                WriteBits(1, 1);
                WriteBits(1, 2);
                WriteBits(0, 7);
                FlushBits();
                return;
            }

            if (_level == 0)
            {
                WriteStored(0, _count, last: true);
                return;
            }

            if (_level <= 3)
                RunFast();
            else
                RunLazy();

            FlushBlock(last: true);
            FlushBits();
        }

        private uint HashAt(int p)
        {
            byte[] s = _src;
            int at = _base + p;
            uint v = (uint)(s[at] | (s[at + 1] << 8) | (s[at + 2] << 16));
            return (v * 506832829u) >> (32 - HashBits);
        }

        /// <summary>Puts position <paramref name="p"/> at the head of its chain and returns the head it replaced (or -1).</summary>
        private int Insert(int p)
        {
            uint h = HashAt(p);
            int head = _head[h];
            _prev[p & WindowMask] = head;
            _head[h] = p;
            return head;
        }

        private int Match(int p, int candidate, int bestSoFar, int maxLength, out int bestCandidate)
        {
            byte[] s = _src;
            int b = _base;
            int best = bestSoFar;
            bestCandidate = -1;
            if (best >= maxLength)
                return best;        // nothing longer can fit before the end of the data
            int chain = _chain;
            if (bestSoFar >= _good)
                chain >>= 2;
            int limit = p > DeflateTables.WindowSize ? p - DeflateTables.WindowSize : 0;
            int nice = Math.Min(_nice, maxLength);

            byte first = s[b + p];
            byte second = s[b + p + 1];
            while (candidate >= limit)
            {
                int c = b + candidate;
                // the byte where the match would have to reach beyond the best so far must agree, then the first two
                if (s[c + best] == s[b + p + best] && s[c] == first && s[c + 1] == second)
                {
                    int length = 2;
                    while (length + 8 <= maxLength)
                    {
                        ulong x = BitConverter.ToUInt64(s, c + length) ^ BitConverter.ToUInt64(s, b + p + length);
                        if (x != 0)
                        {
                            while ((x & 0xFF) == 0)
                            {
                                x >>= 8;
                                length++;
                            }
                            goto measured;
                        }
                        length += 8;
                    }
                    while (length < maxLength && s[c + length] == s[b + p + length])
                        length++;
                measured:
                    if (length > best)
                    {
                        best = length;
                        bestCandidate = candidate;
                        if (length >= nice)
                            break;
                    }
                }

                if (--chain == 0)
                    break;
                int next = _prev[candidate & WindowMask];
                if (next >= candidate)
                    break;      // an entry that the window has moved past
                candidate = next;
            }
            return best;
        }

        private void RunFast()
        {
            int p = 0;
            int end = _count;
            while (p < end)
            {
                int length = 0, candidate = -1;
                int maxLength = Math.Min(DeflateTables.MaxMatch, end - p);
                int head = -1;
                if (maxLength >= DeflateTables.MinMatch)
                {
                    head = Insert(p);
                    if (head >= 0 && p - head <= DeflateTables.WindowSize)
                    {
                        length = Match(p, head, DeflateTables.MinMatch - 1, maxLength, out candidate);
                        if (candidate < 0 || length < DeflateTables.MinMatch)
                            length = 0;
                    }
                }

                if (length >= DeflateTables.MinMatch)
                {
                    EmitMatch(length, p - candidate);
                    // the positions inside a short match are indexed; inside a long one they are not, as in zlib's fast levels
                    if (length <= _maxLazy)
                    {
                        for (int i = 1; i < length; i++)
                            if (end - (p + i) >= DeflateTables.MinMatch)
                                Insert(p + i);
                    }
                    p += length;
                }
                else
                {
                    EmitLiteral(_src[_base + p]);
                    p++;
                }
            }
        }

        private void RunLazy()
        {
            int end = _count;
            int p = 0;
            int previousLength = DeflateTables.MinMatch - 1, previousCandidate = -1;
            bool pending = false;       // the byte before p has not been written: a literal, or the start of previousLength

            while (p < end)
            {
                int length = DeflateTables.MinMatch - 1, candidate = -1;
                int maxLength = Math.Min(DeflateTables.MaxMatch, end - p);
                if (maxLength >= DeflateTables.MinMatch)
                {
                    int head = Insert(p);
                    if (head >= 0 && previousLength < _maxLazy && p - head <= DeflateTables.WindowSize)
                    {
                        length = Match(p, head, previousLength, maxLength, out candidate);
                        if (candidate < 0)
                            length = DeflateTables.MinMatch - 1;
                        else if (length <= 5 && (_filtered || (length == DeflateTables.MinMatch && p - candidate > TooFar)))
                            length = DeflateTables.MinMatch - 1;
                    }
                }

                if (previousLength >= DeflateTables.MinMatch && length <= previousLength)
                {
                    // the match that starts at p - 1 is the best: write it, and index the positions it covers
                    int start = p - 1;
                    EmitMatch(previousLength, start - previousCandidate);
                    int stop = start + previousLength;
                    for (int i = p + 1; i < stop; i++)
                        if (end - i >= DeflateTables.MinMatch)
                            Insert(i);
                    p = stop;
                    pending = false;
                    previousLength = DeflateTables.MinMatch - 1;
                    previousCandidate = -1;
                    continue;
                }

                if (pending)
                    EmitLiteral(_src[_base + p - 1]);
                pending = true;
                previousLength = length;
                previousCandidate = candidate;
                p++;
            }

            if (pending)
                EmitLiteral(_src[_base + end - 1]);
        }

        private void EmitLiteral(byte value)
        {
            _symDistance[_symCount] = 0;
            _symLiteral[_symCount++] = value;
            _literalFrequency[value]++;
            _blockBytes++;
            if (_symCount == BlockSymbols)
                FlushBlock(last: false);
        }

        private void EmitMatch(int length, int distance)
        {
            int lengthCode = DeflateTables.LengthCode[length];
            _symDistance[_symCount] = (ushort)distance;
            _symLiteral[_symCount++] = (byte)(length - DeflateTables.MinMatch);
            _literalFrequency[257 + lengthCode]++;
            _distanceFrequency[DeflateTables.DistanceCode(distance)]++;
            _blockBytes += length;
            if (_symCount == BlockSymbols)
                FlushBlock(last: false);
        }

        // ── Blocks ───────────────────────────────────────────────────────────

        private static readonly byte[] FixedLiteralLengths = BuildFixedLiteralLengths();

        private static byte[] BuildFixedLiteralLengths()
        {
            var lengths = new byte[288];
            for (int i = 0; i < 144; i++) lengths[i] = 8;
            for (int i = 144; i < 256; i++) lengths[i] = 9;
            for (int i = 256; i < 280; i++) lengths[i] = 7;
            for (int i = 280; i < 288; i++) lengths[i] = 8;
            return lengths;
        }

        private readonly byte[] _literalLengths = new byte[286];
        private readonly byte[] _distanceLengths = new byte[30];
        private readonly byte[] _codeLengthLengths = new byte[19];
        private readonly int[] _codeLengthFrequency = new int[19];
        private int[] _tokens = new int[286 + 30 + 8];       // symbol | extra bits value << 8 | extra bit count << 24

        private void FlushBlock(bool last)
        {
            _literalFrequency[256] = 1;

            BuildLengths(_literalFrequency, 286, 15, _literalLengths);
            BuildLengths(_distanceFrequency, 30, 15, _distanceLengths);

            int literalCodes = 286;
            while (literalCodes > 257 && _literalLengths[literalCodes - 1] == 0) literalCodes--;
            int distanceCodes = 30;
            while (distanceCodes > 1 && _distanceLengths[distanceCodes - 1] == 0) distanceCodes--;

            int tokenCount = 0;
            Array.Clear(_codeLengthFrequency, 0, 19);
            EncodeLengths(_literalLengths, literalCodes, ref tokenCount);
            EncodeLengths(_distanceLengths, distanceCodes, ref tokenCount);
            BuildLengths(_codeLengthFrequency, 19, 7, _codeLengthLengths);
            int codeLengthCodes = 19;
            while (codeLengthCodes > 4 && _codeLengthLengths[DeflateTables.CodeLengthOrder[codeLengthCodes - 1]] == 0) codeLengthCodes--;

            // sizes in bits
            long extraBits = 0;
            for (int i = 0; i < 29; i++) extraBits += (long)_literalFrequency[257 + i] * DeflateTables.LengthExtra[i];
            for (int i = 0; i < 30; i++) extraBits += (long)_distanceFrequency[i] * DeflateTables.DistanceExtra[i];

            long dynamic = 3 + 14 + 3L * codeLengthCodes + extraBits;
            for (int i = 0; i < 19; i++)
                dynamic += (long)_codeLengthFrequency[i] * _codeLengthLengths[i];
            for (int t = 0; t < tokenCount; t++)
                dynamic += _tokens[t] >> 24;
            for (int i = 0; i < 286; i++) dynamic += (long)_literalFrequency[i] * _literalLengths[i];
            for (int i = 0; i < 30; i++) dynamic += (long)_distanceFrequency[i] * _distanceLengths[i];

            long fixedBits = 3 + extraBits;
            for (int i = 0; i < 286; i++) fixedBits += (long)_literalFrequency[i] * FixedLiteralLengths[i];
            for (int i = 0; i < 30; i++) fixedBits += (long)_distanceFrequency[i] * 5;

            int chunks = Math.Max(1, (_blockBytes + MaxStored - 1) / MaxStored);
            long storedBits = 3 + ((8 - ((_bitCount + 3) & 7)) & 7) + 32L * chunks + 8L * _blockBytes + 3L * (chunks - 1);

            if (storedBits <= dynamic && storedBits <= fixedBits)
            {
                WriteStored(_blockStart, _blockBytes, last);
            }
            else if (fixedBits <= dynamic)
            {
                WriteBits(last ? 1 : 0, 1);
                WriteBits(1, 2);
                WriteSymbols(FixedLiteralLengths, 288, null, 0, fixedDistances: true);
            }
            else
            {
                WriteBits(last ? 1 : 0, 1);
                WriteBits(2, 2);
                WriteBits(literalCodes - 257, 5);
                WriteBits(distanceCodes - 1, 5);
                WriteBits(codeLengthCodes - 4, 4);
                for (int i = 0; i < codeLengthCodes; i++)
                    WriteBits(_codeLengthLengths[DeflateTables.CodeLengthOrder[i]], 3);
                ushort[] codeLengthCodeValues = AssignCodes(_codeLengthLengths, 19);
                for (int t = 0; t < tokenCount; t++)
                {
                    int token = _tokens[t];
                    int symbol = token & 0xFF;
                    WriteBits(codeLengthCodeValues[symbol], _codeLengthLengths[symbol]);
                    int bits = token >> 24;
                    if (bits > 0)
                        WriteBits((token >> 8) & 0xFFFF, bits);
                }
                WriteSymbols(_literalLengths, 286, _distanceLengths, 30, fixedDistances: false);
            }

            _blockStart += _blockBytes;
            _blockBytes = 0;
            _symCount = 0;
            Array.Clear(_literalFrequency, 0, 286);
            Array.Clear(_distanceFrequency, 0, 30);
        }

        private void WriteSymbols(byte[] literalLengths, int literalCount, byte[]? distanceLengths, int distanceCount, bool fixedDistances)
        {
            ushort[] literalCodes = AssignCodes(literalLengths, literalCount);
            ushort[]? distanceCodes = fixedDistances ? null : AssignCodes(distanceLengths!, distanceCount);

            for (int i = 0; i < _symCount; i++)
            {
                int distance = _symDistance[i];
                if (distance == 0)
                {
                    int value = _symLiteral[i];
                    WriteBits(literalCodes[value], literalLengths[value]);
                    continue;
                }

                int length = _symLiteral[i] + DeflateTables.MinMatch;
                int lengthCode = DeflateTables.LengthCode[length];
                int symbol = 257 + lengthCode;
                WriteBits(literalCodes[symbol], literalLengths[symbol]);
                int extra = DeflateTables.LengthExtra[lengthCode];
                if (extra > 0)
                    WriteBits(length - DeflateTables.LengthBase[lengthCode], extra);

                int distanceCode = DeflateTables.DistanceCode(distance);
                if (fixedDistances)
                    WriteBits(ReverseBits(distanceCode, 5), 5);
                else
                    WriteBits(distanceCodes![distanceCode], distanceLengths![distanceCode]);
                extra = DeflateTables.DistanceExtra[distanceCode];
                if (extra > 0)
                    WriteBits(distance - DeflateTables.DistanceBase[distanceCode], extra);
            }
            WriteBits(literalCodes[256], literalLengths[256]);
        }

        /// <summary>The run-length coded form of a list of code lengths (symbols 0 to 18 with their extra bits), as zlib writes it.</summary>
        private void EncodeLengths(byte[] lengths, int count, ref int tokenCount)
        {
            int i = 0;
            while (i < count)
            {
                int value = lengths[i];
                int run = 1;
                while (i + run < count && lengths[i + run] == value)
                    run++;
                i += run;

                if (value == 0)
                {
                    while (run >= 11)
                    {
                        int n = Math.Min(run, 138);
                        AddToken(18, n - 11, 7, ref tokenCount);
                        run -= n;
                    }
                    if (run >= 3)
                    {
                        AddToken(17, run - 3, 3, ref tokenCount);
                        run = 0;
                    }
                    for (; run > 0; run--)
                        AddToken(0, 0, 0, ref tokenCount);
                }
                else
                {
                    AddToken(value, 0, 0, ref tokenCount);
                    run--;
                    while (run >= 3)
                    {
                        int n = Math.Min(run, 6);
                        AddToken(16, n - 3, 2, ref tokenCount);
                        run -= n;
                    }
                    for (; run > 0; run--)
                        AddToken(value, 0, 0, ref tokenCount);
                }
            }
        }

        private void AddToken(int symbol, int extraValue, int extraBits, ref int tokenCount)
        {
            if (tokenCount == _tokens.Length)
                Array.Resize(ref _tokens, _tokens.Length * 2);
            _tokens[tokenCount++] = symbol | (extraValue << 8) | (extraBits << 24);
            _codeLengthFrequency[symbol]++;
        }

        private void WriteStored(int start, int count, bool last)
        {
            int done = 0;
            do
            {
                int n = Math.Min(MaxStored, count - done);
                bool finalChunk = done + n >= count;
                WriteBits(last && finalChunk ? 1 : 0, 1);
                WriteBits(0, 2);
                FlushBits();
                EnsureOutput(n + 4);
                _out[_outLength++] = (byte)n;
                _out[_outLength++] = (byte)(n >> 8);
                _out[_outLength++] = (byte)~n;
                _out[_outLength++] = (byte)(~n >> 8);
                Buffer.BlockCopy(_src, _base + start + done, _out, _outLength, n);
                _outLength += n;
                done += n;
            }
            while (done < count);
        }

        // ── Huffman codes ────────────────────────────────────────────────────

        /// <summary>
        /// Code lengths for the frequencies <paramref name="frequency"/>[0 .. count) that are optimal and not longer than
        /// <paramref name="maxBits"/> (the overflow is repaired the way zlib does it). Fewer than two used symbols still get two codes of
        /// length 1, which some decoders need.
        /// </summary>
        private static void BuildLengths(int[] frequency, int count, int maxBits, byte[] lengths)
        {
            Array.Clear(lengths, 0, count);
            int n = 0;
            for (int i = 0; i < count; i++)
                if (frequency[i] > 0)
                    n++;

            if (n < 2)
            {
                int used = 0;
                for (int i = 0; i < count; i++)
                    if (frequency[i] > 0)
                    {
                        used = i;
                        break;
                    }
                lengths[used] = 1;
                lengths[used == 0 ? 1 : 0] = 1;
                return;
            }

            var keys = new long[n];
            int k = 0;
            for (int i = 0; i < count; i++)
                if (frequency[i] > 0)
                    keys[k++] = ((long)frequency[i] << 20) | (uint)i;
            Array.Sort(keys);

            // leaves 0 .. n-1 (lightest first), then the nodes made from them, which come out in order of weight too
            var weight = new long[2 * n - 1];
            var parent = new int[2 * n - 1];
            for (int i = 0; i < n; i++)
                weight[i] = keys[i] >> 20;
            int leaf = 0, node = n, nodeEnd = n;
            for (int made = 0; made < n - 1; made++)
            {
                int a = (leaf < n && (node >= nodeEnd || weight[leaf] <= weight[node])) ? leaf++ : node++;
                int b = (leaf < n && (node >= nodeEnd || weight[leaf] <= weight[node])) ? leaf++ : node++;
                weight[nodeEnd] = weight[a] + weight[b];
                parent[a] = parent[b] = nodeEnd;
                nodeEnd++;
            }

            var depth = new int[2 * n - 1];
            for (int i = 2 * n - 3; i >= 0; i--)
                depth[i] = depth[parent[i]] + 1;

            var lengthCount = new int[maxBits + 2];
            int overflow = 0;
            for (int i = 0; i < n; i++)
            {
                int d = depth[i];
                if (d > maxBits)
                {
                    d = maxBits;
                    overflow++;
                }
                lengthCount[d]++;
            }
            while (overflow > 0)
            {
                int bits = maxBits - 1;
                while (lengthCount[bits] == 0)
                    bits--;
                lengthCount[bits]--;
                lengthCount[bits + 1] += 2;
                lengthCount[maxBits]--;
                overflow -= 2;
            }

            // the rarest symbols get the longest codes
            int next = 0;
            for (int bits = maxBits; bits >= 1; bits--)
                for (int c = lengthCount[bits]; c > 0; c--)
                    lengths[(int)(keys[next++] & 0xFFFFF)] = (byte)bits;
        }

        /// <summary>The canonical codes of a list of lengths, bit-reversed for writing least significant bit first.</summary>
        private static ushort[] AssignCodes(byte[] lengths, int count)
        {
            var lengthCount = new int[17];
            for (int i = 0; i < count; i++)
                lengthCount[lengths[i]]++;
            lengthCount[0] = 0;
            var next = new int[17];
            int code = 0;
            for (int bits = 1; bits <= 16; bits++)
            {
                code = (code + lengthCount[bits - 1]) << 1;
                next[bits] = code;
            }
            var codes = new ushort[count];
            for (int i = 0; i < count; i++)
            {
                int length = lengths[i];
                if (length != 0)
                    codes[i] = (ushort)ReverseBits(next[length]++, length);
            }
            return codes;
        }

        private static int ReverseBits(int code, int length)
        {
            int result = 0;
            for (int i = 0; i < length; i++)
            {
                result = (result << 1) | (code & 1);
                code >>= 1;
            }
            return result;
        }

        // ── Bits ─────────────────────────────────────────────────────────────

        private void WriteBits(int value, int count)
        {
            _bitBuffer |= (ulong)(uint)value << _bitCount;
            _bitCount += count;
            if (_bitCount >= 32)
            {
                EnsureOutput(4);
                _out[_outLength++] = (byte)_bitBuffer;
                _out[_outLength++] = (byte)(_bitBuffer >> 8);
                _out[_outLength++] = (byte)(_bitBuffer >> 16);
                _out[_outLength++] = (byte)(_bitBuffer >> 24);
                _bitBuffer >>= 32;
                _bitCount -= 32;
            }
        }

        /// <summary>Writes the bits that are waiting, padded with zeros to a whole byte.</summary>
        private void FlushBits()
        {
            EnsureOutput(8);
            while (_bitCount > 0)
            {
                _out[_outLength++] = (byte)_bitBuffer;
                _bitBuffer >>= 8;
                _bitCount -= 8;
            }
            _bitCount = 0;
            _bitBuffer = 0;
        }

        private void EnsureOutput(int extra)
        {
            if (_outLength + extra > _out.Length)
                Array.Resize(ref _out, Math.Max(_out.Length * 2, _outLength + extra));
        }
    }
}
