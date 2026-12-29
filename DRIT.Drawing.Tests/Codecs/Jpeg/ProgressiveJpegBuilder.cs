using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs.Jpeg;

namespace DRIT.Drawing.Tests.Codecs.Jpeg;

/// <summary>
/// Writes a progressive JPEG (spectral selection and successive approximation, with DC and AC refinement scans, as libjpeg's
/// default script does) from coefficients made up in code, so tests can have large progressive files without carrying images.
/// The coefficients are kept in <see cref="Source"/>, so the decoded result can be checked against what was put in.
/// </summary>
internal sealed class ProgressiveJpegBuilder
{
    /// <summary>The quantisation step of every coefficient.</summary>
    public const int Quantizer = 2;

    private static readonly int[] ZigZag = QuantizationTable.ZigZagOrder;

    private readonly int _width;
    private readonly int _height;
    private readonly int[] _h;
    private readonly int[] _v;
    private readonly int _maxH;
    private readonly int _maxV;
    private readonly int _mcusX;
    private readonly int _mcusY;

    /// <summary>Per component: the quantised coefficients, 64 per block in natural order, blocks in raster order over the padded grid.</summary>
    public short[][] Source { get; }

    public int[] BlocksX { get; }
    public int[] BlocksY { get; }

    /// <summary>Blocks per row and column that the AC scans (and a single-component scan) cover.</summary>
    public int[] ActiveBlocksX { get; }
    public int[] ActiveBlocksY { get; }

    public ProgressiveJpegBuilder(int width, int height, int componentCount, bool subsampleChroma, int seed, double acDensity = 1.0)
    {
        _width = width;
        _height = height;
        _h = new int[componentCount];
        _v = new int[componentCount];
        for (int c = 0; c < componentCount; c++)
        {
            _h[c] = _v[c] = c == 0 && subsampleChroma && componentCount == 3 ? 2 : 1;
        }

        _maxH = _h[0];
        _maxV = _v[0];
        _mcusX = (width + 8 * _maxH - 1) / (8 * _maxH);
        _mcusY = (height + 8 * _maxV - 1) / (8 * _maxV);

        Source = new short[componentCount][];
        BlocksX = new int[componentCount];
        BlocksY = new int[componentCount];
        ActiveBlocksX = new int[componentCount];
        ActiveBlocksY = new int[componentCount];
        var random = new Random(seed);
        for (int c = 0; c < componentCount; c++)
        {
            BlocksX[c] = _mcusX * _h[c];
            BlocksY[c] = _mcusY * _v[c];
            ActiveBlocksX[c] = ((width * _h[c] + _maxH - 1) / _maxH + 7) / 8;
            ActiveBlocksY[c] = ((height * _v[c] + _maxV - 1) / _maxV + 7) / 8;
            Source[c] = new short[BlocksX[c] * BlocksY[c] * 64];

            int dc = 0;
            for (int by = 0; by < BlocksY[c]; by++)
            {
                for (int bx = 0; bx < BlocksX[c]; bx++)
                {
                    int offset = (by * BlocksX[c] + bx) * 64;
                    dc = Math.Clamp(dc + random.Next(-40, 41), -500, 500);
                    Source[c][offset] = (short)dc;
                    if (bx >= ActiveBlocksX[c] || by >= ActiveBlocksY[c])
                        continue; // padding blocks have no AC scan data

                    for (int k = 1; k < 64; k++)
                    {
                        if (random.NextDouble() >= acDensity * 0.6 / (1 + k / 5.0))
                            continue;
                        int magnitude = 1 + random.Next(0, Math.Max(1, 40 / (1 + k / 4)));
                        Source[c][offset + ZigZag[k]] = (short)(random.Next(2) == 0 ? magnitude : -magnitude);
                    }
                }
            }
        }
    }

    public int ComponentCount => Source.Length;

    // ── Stream ───────────────────────────────────────────────────────────────

    private readonly record struct Scan(int[] Components, int Ss, int Se, int Ah, int Al);

    private List<Scan> Script()
    {
        var scans = new List<Scan>();
        int[] all = new int[ComponentCount];
        for (int c = 0; c < all.Length; c++)
            all[c] = c;

        scans.Add(new Scan(all, 0, 0, 0, 1));
        if (ComponentCount == 1)
        {
            scans.Add(new Scan(new[] { 0 }, 1, 5, 0, 2));
            scans.Add(new Scan(new[] { 0 }, 6, 63, 0, 2));
            scans.Add(new Scan(new[] { 0 }, 1, 63, 2, 1));
            scans.Add(new Scan(all, 0, 0, 1, 0));
            scans.Add(new Scan(new[] { 0 }, 1, 63, 1, 0));
            return scans;
        }

        scans.Add(new Scan(new[] { 0 }, 1, 5, 0, 2));
        scans.Add(new Scan(new[] { 2 }, 1, 63, 0, 1));
        scans.Add(new Scan(new[] { 1 }, 1, 63, 0, 1));
        scans.Add(new Scan(new[] { 0 }, 6, 63, 0, 2));
        scans.Add(new Scan(new[] { 0 }, 1, 63, 2, 1));
        scans.Add(new Scan(all, 0, 0, 1, 0));
        scans.Add(new Scan(new[] { 2 }, 1, 63, 1, 0));
        scans.Add(new Scan(new[] { 1 }, 1, 63, 1, 0));
        scans.Add(new Scan(new[] { 0 }, 1, 63, 1, 0));
        return scans;
    }

    public byte[] Build()
    {
        using var output = new MemoryStream();
        output.Write(new byte[] { 0xFF, 0xD8 }, 0, 2);

        var dqt = new byte[65];
        for (int i = 1; i < 65; i++)
            dqt[i] = Quantizer;
        Write(output, 0xDB, dqt);

        var sof = new List<byte> { 8, (byte)(_height >> 8), (byte)_height, (byte)(_width >> 8), (byte)_width, (byte)ComponentCount };
        for (int c = 0; c < ComponentCount; c++)
        {
            sof.Add((byte)(c + 1));
            sof.Add((byte)((_h[c] << 4) | _v[c]));
            sof.Add(0);
        }
        Write(output, 0xC2, sof.ToArray());

        var dcTable = new HuffmanCoder(new[] { (4, 12) }, Range(12));
        var acTable = new HuffmanCoder(new[] { (8, 254), (9, 2) }, Range(256));
        var dht = new List<byte>();
        AddTable(dht, 0x00, dcTable);
        AddTable(dht, 0x10, acTable);
        Write(output, 0xC4, dht.ToArray());

        foreach (Scan scan in Script())
        {
            var sos = new List<byte> { (byte)scan.Components.Length };
            foreach (int c in scan.Components)
            {
                sos.Add((byte)(c + 1));
                sos.Add(0x00);
            }
            sos.Add((byte)scan.Ss);
            sos.Add((byte)scan.Se);
            sos.Add((byte)((scan.Ah << 4) | scan.Al));
            Write(output, 0xDA, sos.ToArray());

            var bits = new BitSink();
            EncodeScan(scan, bits, dcTable, acTable);
            byte[] entropy = bits.Finish();
            output.Write(entropy, 0, entropy.Length);
        }

        output.Write(new byte[] { 0xFF, 0xD9 }, 0, 2);
        return output.ToArray();
    }

    private static void Write(Stream stream, byte marker, byte[] payload)
    {
        int length = payload.Length + 2;
        stream.Write(new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length }, 0, 4);
        stream.Write(payload, 0, payload.Length);
    }

    private static byte[] Range(int count)
    {
        var values = new byte[count];
        for (int i = 0; i < count; i++)
            values[i] = (byte)i;
        return values;
    }

    private static void AddTable(List<byte> dht, byte classAndId, HuffmanCoder table)
    {
        dht.Add(classAndId);
        dht.AddRange(table.Counts);
        dht.AddRange(table.Values);
    }

    // ── Entropy coding ───────────────────────────────────────────────────────

    private void EncodeScan(Scan scan, BitSink bits, HuffmanCoder dc, HuffmanCoder ac)
    {
        if (scan.Ss == 0)
        {
            if (scan.Ah == 0)
                EncodeDcFirst(scan, bits, dc);
            else
                EncodeDcRefine(scan, bits);
            return;
        }

        var run = new AcState(bits, ac);
        int c = scan.Components[0];
        for (int by = 0; by < ActiveBlocksY[c]; by++)
        {
            for (int bx = 0; bx < ActiveBlocksX[c]; bx++)
            {
                int offset = (by * BlocksX[c] + bx) * 64;
                if (scan.Ah == 0)
                    run.First(Source[c], offset, scan.Ss, scan.Se, scan.Al);
                else
                    run.Refine(Source[c], offset, scan.Ss, scan.Se, scan.Al);
            }
        }
        run.FlushEobRun();
    }

    /// <summary>The blocks of a DC scan in the order the scan carries them: by MCU when interleaved, by raster over the component otherwise.</summary>
    private IEnumerable<(int Component, int Offset)> DcBlocks(Scan scan)
    {
        if (scan.Components.Length == 1)
        {
            int c = scan.Components[0];
            for (int by = 0; by < ActiveBlocksY[c]; by++)
                for (int bx = 0; bx < ActiveBlocksX[c]; bx++)
                    yield return (c, (by * BlocksX[c] + bx) * 64);
            yield break;
        }

        for (int my = 0; my < _mcusY; my++)
        for (int mx = 0; mx < _mcusX; mx++)
        foreach (int c in scan.Components)
        for (int v = 0; v < _v[c]; v++)
        for (int h = 0; h < _h[c]; h++)
            yield return (c, ((my * _v[c] + v) * BlocksX[c] + mx * _h[c] + h) * 64);
    }

    private void EncodeDcFirst(Scan scan, BitSink bits, HuffmanCoder dc)
    {
        var last = new int[ComponentCount];
        foreach (var (c, offset) in DcBlocks(scan))
        {
            int value = Source[c][offset] >> scan.Al;
            int diff = value - last[c];
            last[c] = value;
            int size = BitLength(Math.Abs(diff));
            dc.Emit(bits, size);
            if (size > 0)
                bits.Put(diff >= 0 ? diff : diff - 1, size);
        }
    }

    private void EncodeDcRefine(Scan scan, BitSink bits)
    {
        foreach (var (c, offset) in DcBlocks(scan))
            bits.Put((Source[c][offset] >> scan.Al) & 1, 1);
    }

    private static int BitLength(int value)
    {
        int n = 0;
        while (value != 0)
        {
            n++;
            value >>= 1;
        }
        return n;
    }

    /// <summary>The state of an AC scan: the run of blocks that are all zero so far and the correction bits waiting behind it (libjpeg's jcphuff.c).</summary>
    private sealed class AcState
    {
        private readonly BitSink _bits;
        private readonly HuffmanCoder _ac;
        private int _eobRun;
        private readonly List<int> _pendingBits = new List<int>();

        public AcState(BitSink bits, HuffmanCoder ac)
        {
            _bits = bits;
            _ac = ac;
        }

        public void FlushEobRun()
        {
            if (_eobRun > 0)
            {
                int size = BitLength(_eobRun) - 1;
                _ac.Emit(_bits, size << 4);
                if (size > 0)
                    _bits.Put(_eobRun & ((1 << size) - 1), size);
                _eobRun = 0;
            }

            EmitBits(_pendingBits);
            _pendingBits.Clear();
        }

        private void EmitBits(List<int> bits)
        {
            foreach (int bit in bits)
                _bits.Put(bit, 1);
        }

        public void First(short[] data, int offset, int ss, int se, int al)
        {
            int run = 0;
            for (int k = ss; k <= se; k++)
            {
                int coefficient = data[offset + ZigZag[k]];
                if (coefficient == 0)
                {
                    run++;
                    continue;
                }

                int magnitude = Math.Abs(coefficient) >> al;
                if (magnitude == 0)
                {
                    run++;
                    continue;
                }

                int extra = coefficient < 0 ? ~magnitude : magnitude;
                FlushEobRun();
                while (run > 15)
                {
                    _ac.Emit(_bits, 0xF0);
                    run -= 16;
                }

                int size = BitLength(magnitude);
                _ac.Emit(_bits, (run << 4) | size);
                _bits.Put(extra, size);
                run = 0;
            }

            if (run > 0)
            {
                _eobRun++;
                if (_eobRun == 0x7FFF)
                    FlushEobRun();
            }
        }

        public void Refine(short[] data, int offset, int ss, int se, int al)
        {
            var absolute = new int[64];
            int eob = 0;
            for (int k = ss; k <= se; k++)
            {
                absolute[k] = Math.Abs((int)data[offset + ZigZag[k]]) >> al;
                if (absolute[k] == 1)
                    eob = k;
            }

            var local = new List<int>();
            int run = 0;
            for (int k = ss; k <= se; k++)
            {
                int magnitude = absolute[k];
                if (magnitude == 0)
                {
                    run++;
                    continue;
                }

                while (run > 15 && k <= eob)
                {
                    FlushEobRun();
                    _ac.Emit(_bits, 0xF0);
                    run -= 16;
                    EmitBits(local);
                    local.Clear();
                }

                if (magnitude > 1)
                {
                    local.Add(magnitude & 1);
                    continue;
                }

                FlushEobRun();
                _ac.Emit(_bits, (run << 4) | 1);
                _bits.Put(data[offset + ZigZag[k]] < 0 ? 0 : 1, 1);
                EmitBits(local);
                local.Clear();
                run = 0;
            }

            if (run > 0 || local.Count > 0)
            {
                _eobRun++;
                _pendingBits.AddRange(local);
                if (_eobRun == 0x7FFF || _pendingBits.Count > 900)
                    FlushEobRun();
            }
        }
    }

    // ── Huffman and bits ─────────────────────────────────────────────────────

    private sealed class HuffmanCoder
    {
        private readonly int[] _code = new int[256];
        private readonly int[] _length = new int[256];

        public byte[] Counts { get; } = new byte[16];
        public byte[] Values { get; }

        /// <param name="lengths">(code length, number of codes of that length) in increasing length.</param>
        /// <param name="values">The symbols in code order.</param>
        public HuffmanCoder((int Length, int Count)[] lengths, byte[] values)
        {
            Values = values;
            int code = 0;
            int index = 0;
            int previousLength = lengths[0].Length;
            foreach (var (length, count) in lengths)
            {
                code <<= length - previousLength;
                previousLength = length;
                Counts[length - 1] = (byte)count;
                for (int i = 0; i < count; i++)
                {
                    _code[values[index]] = code++;
                    _length[values[index]] = length;
                    index++;
                }
            }
        }

        public void Emit(BitSink bits, int symbol) => bits.Put(_code[symbol], _length[symbol]);
    }

    private sealed class BitSink
    {
        private readonly MemoryStream _bytes = new MemoryStream();
        private int _buffer;
        private int _count;

        public void Put(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                _buffer = (_buffer << 1) | ((value >> i) & 1);
                if (++_count == 8)
                    WriteByte();
            }
        }

        private void WriteByte()
        {
            _bytes.WriteByte((byte)_buffer);
            if (_buffer == 0xFF)
                _bytes.WriteByte(0);
            _buffer = 0;
            _count = 0;
        }

        public byte[] Finish()
        {
            while (_count != 0)
                Put(1, 1);
            return _bytes.ToArray();
        }
    }
}
