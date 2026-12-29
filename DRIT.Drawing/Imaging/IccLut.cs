using System;
using System.Collections.Generic;
using System.Text;

namespace DRIT.Drawing.Imaging
{
    /// <summary>Reading helpers for the binary structures of an ICC profile.</summary>
    internal static class IccBytes
    {
        public static string Sig(byte[] d, int o) => Encoding.ASCII.GetString(d, o, 4);

        public static long U32(byte[] d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

        public static int U16(byte[] d, int o) => (d[o] << 8) | d[o + 1];

        public static double S15(byte[] d, int o) => (int)U32(d, o) / 65536.0;
    }

    /// <summary>The tone curves of an ICC profile: <c>curv</c> (table or gamma) and <c>para</c> (parametric).</summary>
    internal static class IccCurves
    {
        /// <summary>Reads the curve at <paramref name="offset"/> (<paramref name="limit"/> is the end of the data it may use); null when it is damaged or of an unknown type.</summary>
        /// <param name="data">The profile.</param>
        /// <param name="offset">Where the curve starts.</param>
        /// <param name="limit">The end of the data the curve may use.</param>
        /// <param name="consumed">The bytes the curve takes, padded to a multiple of four (curves in a lutAToB tag follow one another).</param>
        public static Func<double, double>? Read(byte[] data, int offset, int limit, out int consumed)
        {
            consumed = 0;
            if (limit - offset < 12) return null;
            string type = IccBytes.Sig(data, offset);
            if (type == "curv")
            {
                long n = IccBytes.U32(data, offset + 8);
                if (12 + n * 2 > limit - offset) return null;
                consumed = (int)((12 + n * 2 + 3) & ~3L);
                if (n == 0) return v => v;
                if (n == 1)
                {
                    double gamma = IccBytes.U16(data, offset + 12) / 256.0;
                    return v => Math.Pow(v, gamma);
                }

                var table = new double[n];
                for (int i = 0; i < n; i++) table[i] = IccBytes.U16(data, offset + 12 + i * 2) / 65535.0;
                return Table(table);
            }

            if (type == "para")
            {
                int function = IccBytes.U16(data, offset + 8);
                int[] counts = { 1, 3, 4, 5, 7 };
                if (function > 4 || 12 + counts[function] * 4 > limit - offset) return null;
                consumed = 12 + counts[function] * 4;
                double[] p = new double[7];
                for (int i = 0; i < counts[function]; i++) p[i] = IccBytes.S15(data, offset + 12 + i * 4);
                double g = p[0], a = p[1], b = p[2], c = p[3], d = p[4], e = p[5], f = p[6];
                switch (function)
                {
                    case 0: return v => Math.Pow(v, g);
                    case 1: return v => v >= -b / a ? Math.Pow(a * v + b, g) : 0;
                    case 2: return v => v >= -b / a ? Math.Pow(a * v + b, g) + c : c;
                    case 3: return v => v >= d ? Math.Pow(a * v + b, g) : c * v;
                    default: return v => v >= d ? Math.Pow(a * v + b, g) + e : c * v + f;
                }
            }

            return null;
        }

        /// <summary>A curve given by evenly spaced samples of 0..1, linearly interpolated.</summary>
        public static Func<double, double> Table(double[] table)
        {
            return v =>
            {
                double x = Math.Max(0, Math.Min(1, v)) * (table.Length - 1);
                int i0 = (int)Math.Floor(x);
                if (i0 >= table.Length - 1) return table[table.Length - 1];
                return table[i0] + (table[i0 + 1] - table[i0]) * (x - i0);
            };
        }
    }

    /// <summary>
    /// The device-to-PCS pipeline of an ICC profile that is built on lookup tables: the <c>lut8Type</c> and <c>lut16Type</c> of ICC v2, and the
    /// <c>lutAToBType</c> of ICC v4 (curves, a colour lookup table, more curves, a matrix and the last curves). It maps device values in 0..1 to PCS values in
    /// natural units (XYZ, or L*a*b* with L* in 0..100).
    /// </summary>
    internal sealed class IccLut
    {
        private const int MaxInputChannels = 8;

        private readonly Func<double, double>[]? _a;
        private readonly Clut? _clut;
        private readonly Func<double, double>[]? _m;
        private readonly double[]? _matrix;      // 3x3 row-major, then 3 offsets
        private readonly Func<double, double>[]? _b;
        private readonly double[] _pcsScale;
        private readonly double[] _pcsOffset;

        private IccLut(int inputs, Func<double, double>[]? a, Clut? clut, Func<double, double>[]? m, double[]? matrix, Func<double, double>[]? b, bool lab, double[] scale, double[] offset)
        {
            InputChannels = inputs;
            _a = a;
            _clut = clut;
            _m = m;
            _matrix = matrix;
            _b = b;
            IsLab = lab;
            _pcsScale = scale;
            _pcsOffset = offset;
        }

        public int InputChannels { get; }

        /// <summary>The pipeline ends in L*a*b* (true) or XYZ (false).</summary>
        public bool IsLab { get; }

        /// <summary>Reads the tag at <paramref name="offset"/>; null when it is not a usable lookup-table pipeline into <paramref name="connectionSpace"/> from <paramref name="deviceChannels"/> channels.</summary>
        public static IccLut? TryRead(byte[] data, int offset, int size, string connectionSpace, int deviceChannels)
        {
            if (size < 32 || connectionSpace != "XYZ" && connectionSpace != "Lab") return null;
            try
            {
                string type = IccBytes.Sig(data, offset);
                IccLut? lut = type == "mft1" ? ReadLegacy(data, offset, size, eightBit: true, connectionSpace)
                    : type == "mft2" ? ReadLegacy(data, offset, size, eightBit: false, connectionSpace)
                    : type == "mAB " ? ReadAToB(data, offset, size, connectionSpace)
                    : null;
                return lut != null && lut.InputChannels == deviceChannels ? lut : null;
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }
        }

        private static double[] LabScale(double l, double ab) => new[] { l, ab, ab };

        // ── lut8Type and lut16Type ───────────────────────────────────────────────

        private static IccLut? ReadLegacy(byte[] d, int o, int size, bool eightBit, string pcs)
        {
            int inputs = d[o + 8], outputs = d[o + 9], grid = d[o + 10];
            if (inputs < 1 || inputs > MaxInputChannels || outputs != 3 || grid < 2) return null;

            int inputEntries = 256, outputEntries = 256, at = o + 48;
            if (!eightBit)
            {
                inputEntries = IccBytes.U16(d, o + 48);
                outputEntries = IccBytes.U16(d, o + 50);
                at = o + 52;
                if (inputEntries < 2 || outputEntries < 2 || inputEntries > 4096 || outputEntries > 4096) return null;
            }

            int width = eightBit ? 1 : 2;
            long clutEntries = 1;
            for (int i = 0; i < inputs; i++)
            {
                clutEntries *= grid;
                if (clutEntries * outputs * width > size) return null;
            }
            clutEntries *= outputs;
            long total = (long)inputs * inputEntries * width + clutEntries * width + (long)outputs * outputEntries * width;
            if (at - o + total > size) return null;

            double Read(int position) => eightBit ? d[position] / 255.0 : IccBytes.U16(d, position) / 65535.0;

            var a = new Func<double, double>[inputs];
            for (int c = 0; c < inputs; c++)
            {
                var table = new double[inputEntries];
                for (int i = 0; i < inputEntries; i++) table[i] = Read(at + (c * inputEntries + i) * width);
                a[c] = IccCurves.Table(table);
            }
            at += inputs * inputEntries * width;

            var gridPoints = new int[inputs];
            for (int i = 0; i < inputs; i++) gridPoints[i] = grid;
            var values = new double[clutEntries];
            for (long i = 0; i < clutEntries; i++) values[i] = Read(at + (int)i * width);
            at += (int)clutEntries * width;

            var b = new Func<double, double>[outputs];
            for (int c = 0; c < outputs; c++)
            {
                var table = new double[outputEntries];
                for (int i = 0; i < outputEntries; i++) table[i] = Read(at + (c * outputEntries + i) * width);
                b[c] = IccCurves.Table(table);
            }

            // PCS encodings of these tags are the legacy ones: Lab 8-bit (L 0..255 = 0..100, a and b offset by 128), Lab 16-bit (L 0..0xFF00 = 0..100, a and b offset by 0x8000), XYZ in 1.15 fixed point.
            bool lab = pcs == "Lab";
            double[] scale = lab ? (eightBit ? LabScale(100, 255) : LabScale(100.0 * 65535 / 65280, 65535.0 / 256)) : new[] { 65535.0 / 32768, 65535.0 / 32768, 65535.0 / 32768 };
            double[] offset = lab ? new[] { 0.0, -128, -128 } : new double[3];
            return new IccLut(inputs, a, new Clut(gridPoints, outputs, values), null, null, b, lab, scale, offset);
        }

        // ── lutAToBType ──────────────────────────────────────────────────────────

        private static IccLut? ReadAToB(byte[] d, int o, int size, string pcs)
        {
            int inputs = d[o + 8], outputs = d[o + 9];
            if (inputs < 1 || inputs > MaxInputChannels || outputs != 3) return null;
            long offsetB = IccBytes.U32(d, o + 12), offsetMatrix = IccBytes.U32(d, o + 16), offsetM = IccBytes.U32(d, o + 20), offsetClut = IccBytes.U32(d, o + 24), offsetA = IccBytes.U32(d, o + 28);

            Func<double, double>[]? ReadCurves(long relative, int count)
            {
                if (relative == 0) return null;
                if (relative < 32 || relative >= size) throw new InvalidOperationException();
                var curves = new Func<double, double>[count];
                int at = o + (int)relative;
                for (int i = 0; i < count; i++)
                {
                    Func<double, double>? curve = IccCurves.Read(d, at, o + size, out int consumed);
                    if (curve == null) throw new InvalidOperationException();
                    curves[i] = curve;
                    at += consumed;
                }
                return curves;
            }

            try
            {
                Func<double, double>[]? b = ReadCurves(offsetB, outputs);
                Func<double, double>[]? m = ReadCurves(offsetM, outputs);
                Func<double, double>[]? a = ReadCurves(offsetA, inputs);

                double[]? matrix = null;
                if (offsetMatrix != 0)
                {
                    if (offsetMatrix < 32 || offsetMatrix + 48 > size) return null;
                    matrix = new double[12];
                    for (int i = 0; i < 12; i++) matrix[i] = IccBytes.S15(d, o + (int)offsetMatrix + i * 4);
                }

                Clut? clut = null;
                if (offsetClut != 0)
                {
                    int at = o + (int)offsetClut;
                    if (offsetClut < 32 || offsetClut + 20 > size) return null;
                    var grid = new int[inputs];
                    long entries = outputs;
                    for (int i = 0; i < inputs; i++)
                    {
                        grid[i] = d[at + i];
                        if (grid[i] < 2) return null;
                        entries *= grid[i];
                        if (entries > size) return null;
                    }
                    int precision = d[at + 16];
                    if (precision != 1 && precision != 2) return null;
                    if (offsetClut + 20 + entries * precision > size) return null;
                    var values = new double[entries];
                    for (long i = 0; i < entries; i++)
                        values[i] = precision == 1 ? d[at + 20 + (int)i] / 255.0 : IccBytes.U16(d, at + 20 + (int)i * 2) / 65535.0;
                    clut = new Clut(grid, outputs, values);
                }
                else if (inputs != outputs || a != null)
                {
                    return null; // without a table the channels pass straight through
                }

                bool lab = pcs == "Lab";
                double[] scale = lab ? new[] { 100.0, 255.0, 255.0 } : new[] { 65535.0 / 32768, 65535.0 / 32768, 65535.0 / 32768 };
                double[] offset = lab ? new[] { 0.0, -128, -128 } : new double[3];
                return new IccLut(inputs, a, clut, m, matrix, b, lab, scale, offset);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        // ── Evaluation ───────────────────────────────────────────────────────────

        /// <summary>Evaluation needs scratch space; one evaluator is used by one thread at a time.</summary>
        public Evaluator CreateEvaluator() => new Evaluator(this);

        public sealed class Evaluator
        {
            private readonly IccLut _lut;
            private readonly double[] _x;
            private readonly double[] _y = new double[3];
            private readonly Clut.Work? _work;

            internal Evaluator(IccLut lut)
            {
                _lut = lut;
                _x = new double[lut.InputChannels];
                _work = lut._clut?.CreateWork();
            }

            /// <summary>Device values (0..1 each, <see cref="IccLut.InputChannels"/> of them) to three PCS values in natural units.</summary>
            public void Evaluate(double[] device, double[] pcs)
            {
                IccLut l = _lut;
                for (int i = 0; i < _x.Length; i++)
                {
                    double v = Math.Max(0, Math.Min(1, device[i]));
                    _x[i] = l._a != null ? Clamp(l._a[i](v)) : v;
                }

                if (l._clut != null)
                {
                    l._clut.Interpolate(_x, _y, _work!);
                }
                else
                {
                    _y[0] = _x[0]; _y[1] = _x[1]; _y[2] = _x[2];
                }

                if (l._m != null)
                    for (int i = 0; i < 3; i++) _y[i] = Clamp(l._m[i](Clamp(_y[i])));

                if (l._matrix != null)
                {
                    double[] m = l._matrix;
                    double y0 = _y[0], y1 = _y[1], y2 = _y[2];
                    _y[0] = m[0] * y0 + m[1] * y1 + m[2] * y2 + m[9];
                    _y[1] = m[3] * y0 + m[4] * y1 + m[5] * y2 + m[10];
                    _y[2] = m[6] * y0 + m[7] * y1 + m[8] * y2 + m[11];
                }

                for (int i = 0; i < 3; i++)
                {
                    double v = Clamp(_y[i]);
                    if (l._b != null) v = Clamp(l._b[i](v));
                    pcs[i] = v * l._pcsScale[i] + l._pcsOffset[i];
                }
            }

            private static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        }

        // ── The colour lookup table ──────────────────────────────────────────────

        /// <summary>A grid of output values over the input channels, the first input varying slowest, with the interpolation LittleCMS uses: tetrahedral over three channels, linear over any before them.</summary>
        private sealed class Clut
        {
            private readonly int[] _grid;
            private readonly int _outputs;
            private readonly double[] _data;
            private readonly int[] _stride;

            public Clut(int[] grid, int outputs, double[] data)
            {
                _grid = grid;
                _outputs = outputs;
                _data = data;
                _stride = new int[grid.Length];
                int s = outputs;
                for (int i = grid.Length - 1; i >= 0; i--)
                {
                    _stride[i] = s;
                    s *= grid[i];
                }
            }

            /// <summary>Scratch arrays for one thread, so that evaluating a pixel does not allocate.</summary>
            public sealed class Work
            {
                public Work(int inputs, int outputs)
                {
                    Index = new int[inputs];
                    Frac = new double[inputs];
                    Cell = new double[outputs];
                }

                public int[] Index { get; }
                public double[] Frac { get; }
                public double[] Cell { get; }
            }

            public Work CreateWork() => new Work(_grid.Length, _outputs);

            public void Interpolate(double[] x, double[] result, Work work)
            {
                int n = _grid.Length;
                int[] index = work.Index;
                double[] frac = work.Frac;
                for (int d = 0; d < n; d++)
                {
                    double position = Math.Max(0, Math.Min(1, x[d])) * (_grid[d] - 1);
                    int i = (int)position;
                    if (i >= _grid[d] - 1) i = _grid[d] - 2;
                    index[d] = i;
                    frac[d] = position - i;
                }

                int baseOffset = 0;
                for (int d = 0; d < n; d++) baseOffset += index[d] * _stride[d];

                if (n == 1)
                {
                    Linear(baseOffset, _stride[0], frac[0], result);
                }
                else if (n == 2)
                {
                    for (int k = 0; k < _outputs; k++)
                    {
                        double c00 = _data[baseOffset + k], c01 = _data[baseOffset + _stride[1] + k];
                        double c10 = _data[baseOffset + _stride[0] + k], c11 = _data[baseOffset + _stride[0] + _stride[1] + k];
                        double lo = c00 + (c01 - c00) * frac[1], hi = c10 + (c11 - c10) * frac[1];
                        result[k] = lo + (hi - lo) * frac[0];
                    }
                }
                else
                {
                    // linear over the channels before the last three, tetrahedral over the last three
                    int leading = n - 3;
                    for (int k = 0; k < _outputs; k++) result[k] = 0;
                    double[] cell = work.Cell;
                    for (int corner = 0; corner < 1 << leading; corner++)
                    {
                        double weight = 1;
                        int offset = baseOffset;
                        for (int d = 0; d < leading; d++)
                        {
                            if ((corner >> d & 1) != 0)
                            {
                                weight *= frac[d];
                                offset += _stride[d];
                            }
                            else
                            {
                                weight *= 1 - frac[d];
                            }
                        }

                        if (weight == 0) continue;
                        Tetrahedral(offset, _stride[leading], _stride[leading + 1], _stride[leading + 2], frac[leading], frac[leading + 1], frac[leading + 2], cell);
                        for (int k = 0; k < _outputs; k++) result[k] += weight * cell[k];
                    }
                }
            }

            private void Linear(int offset, int stride, double f, double[] result)
            {
                for (int k = 0; k < _outputs; k++)
                {
                    double c0 = _data[offset + k], c1 = _data[offset + stride + k];
                    result[k] = c0 + (c1 - c0) * f;
                }
            }

            private void Tetrahedral(int offset, int sx, int sy, int sz, double fx, double fy, double fz, double[] result)
            {
                // the tetrahedron the point lies in is found by ordering the fractions: the value runs from the corner 000 through the corners
                // reached by stepping along the largest fraction first, to the corner 111
                int s1, s2, s3;
                double f1, f2, f3;
                if (fx >= fy)
                {
                    if (fy >= fz) { s1 = sx; s2 = sy; s3 = sz; f1 = fx; f2 = fy; f3 = fz; }
                    else if (fx >= fz) { s1 = sx; s2 = sz; s3 = sy; f1 = fx; f2 = fz; f3 = fy; }
                    else { s1 = sz; s2 = sx; s3 = sy; f1 = fz; f2 = fx; f3 = fy; }
                }
                else
                {
                    if (fx >= fz) { s1 = sy; s2 = sx; s3 = sz; f1 = fy; f2 = fx; f3 = fz; }
                    else if (fy >= fz) { s1 = sy; s2 = sz; s3 = sx; f1 = fy; f2 = fz; f3 = fx; }
                    else { s1 = sz; s2 = sy; s3 = sx; f1 = fz; f2 = fy; f3 = fx; }
                }

                int p0 = offset, p1 = p0 + s1, p2 = p1 + s2, p3 = p2 + s3;
                for (int k = 0; k < _outputs; k++)
                    result[k] = (1 - f1) * _data[p0 + k] + (f1 - f2) * _data[p1 + k] + (f2 - f3) * _data[p2 + k] + f3 * _data[p3 + k];
            }
        }
    }
}
