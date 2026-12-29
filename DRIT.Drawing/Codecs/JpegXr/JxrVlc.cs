using System;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>
    /// One adaptive variable-length code (ITU-T T.832 8.7.x): a set of code tables for one alphabet size of which one is
    /// selected by a running discriminant that the decoded symbols push up or down.
    /// </summary>
    internal sealed class JxrVlc
    {
        private static readonly int[] MaxTables = { 0, 0, 0, 0, 1, 2, 4, 2, 2, 2, 0, 0, 5 };
        private static readonly int[] SecondDiscriminant = { 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1 };

        // Decode lookup per alphabet and table: indexed by the next MaxBits bits, value = (symbol << 5) | length.
        private sealed class Lookup
        {
            public int Bits;
            public int[] Entries = Array.Empty<int>();
        }

        private static readonly Lookup[][] Lookups = new Lookup[13][];

        static JxrVlc()
        {
            Build(4, JxrTables.Codes4);
            Build(5, JxrTables.Codes5);
            Build(6, JxrTables.Codes6);
            Build(7, JxrTables.Codes7);
            Build(8, JxrTables.Codes8);
            Build(9, JxrTables.Codes9);
            Build(12, JxrTables.Codes12);
        }

        private static void Build(int n, int[][] tables)
        {
            var list = new Lookup[tables.Length];
            for (int t = 0; t < tables.Length; t++)
            {
                int[] codes = tables[t];
                int max = 0;
                for (int s = 0; s < n; s++)
                    max = Math.Max(max, codes[2 * s + 1]);
                var lookup = new Lookup { Bits = max, Entries = new int[1 << max] };
                for (int s = 0; s < n; s++)
                {
                    int code = codes[2 * s], len = codes[2 * s + 1];
                    int first = code << (max - len);
                    int count = 1 << (max - len);
                    for (int i = 0; i < count; i++)
                        lookup.Entries[first + i] = (s << 5) | len;
                }
                list[t] = lookup;
            }
            Lookups[n] = list;
        }

        private readonly int _n;
        private readonly int[]? _delta;     // per-table delta rows of the discriminant (null: the code never adapts)
        private readonly int _deltaStride;
        private bool _initialized;
        private int _tableIndex;
        private int _lowerBound, _upperBound;
        private Lookup _table;
        private int _deltaRow, _delta1Row;

        public int Discriminant;
        public int Discriminant1;

        public JxrVlc(int alphabetSize)
        {
            if (alphabetSize < 4 || alphabetSize > 12 || Lookups[alphabetSize] == null)
                throw new ArgumentOutOfRangeException(nameof(alphabetSize));
            _n = alphabetSize;
            _table = Lookups[alphabetSize][0];
            switch (alphabetSize)
            {
                case 5: _delta = JxrTables.Delta5; break;
                case 6: _delta = JxrTables.Delta6; break;
                case 7: _delta = JxrTables.Delta7; break;
                case 9: _delta = JxrTables.Delta9; break;
                case 12: _delta = JxrTables.Delta12; break;
            }
            _deltaStride = alphabetSize;
        }

        /// <summary>Forget the adaptation state; the next <see cref="Adapt"/> starts from the initial table.</summary>
        public void Reset() => _initialized = false;

        /// <summary>Selects the table for the following symbols from the discriminants (AdaptDiscriminant of the reference).</summary>
        public void Adapt()
        {
            int n = _n;
            if (!_initialized)
            {
                _initialized = true;
                Discriminant = Discriminant1 = 0;
                _tableIndex = SecondDiscriminant[n];
            }
            int dL = Discriminant, dH = Discriminant;
            if (SecondDiscriminant[n] != 0)
                dH = Discriminant1;
            bool change = false;
            if (dL < _lowerBound)
            {
                _tableIndex--;
                change = true;
            }
            else if (dH > _upperBound)
            {
                _tableIndex++;
                change = true;
            }
            if (change)
                Discriminant = Discriminant1 = 0;
            if (Discriminant < -64) Discriminant = -64; else if (Discriminant > 64) Discriminant = 64;
            if (Discriminant1 < -64) Discriminant1 = -64; else if (Discriminant1 > 64) Discriminant1 = 64;

            int t = _tableIndex;
            int max = MaxTables[n];
            if (t < 0 || t >= max)
                throw new InvalidDataException("The JPEG XR entropy coder state is invalid.");
            _lowerBound = t == 0 ? int.MinValue : -8;
            _upperBound = t == max - 1 ? 1 << 30 : 8;
            _table = Lookups[n][n == 8 ? 0 : t];
            if (n == 6 || n == 12)
            {
                _delta1Row = t - (t + 1 == max ? 1 : 0);
                _deltaRow = t - 1 + (t == 0 ? 1 : 0);
            }
            else
            {
                _deltaRow = _delta1Row = 0;
            }
        }

        /// <summary>Decodes a symbol without touching the discriminants.</summary>
        public int DecodeRaw(JxrBitReader r)
        {
            int e = _table.Entries[r.Peek(_table.Bits)];
            int len = e & 31;
            if (len == 0)
                throw new InvalidDataException("The JPEG XR data contains an invalid code.");
            r.Skip(len);
            return e >> 5;
        }

        /// <summary>Decodes a symbol and moves the first discriminant.</summary>
        public int Decode(JxrBitReader r)
        {
            int s = DecodeRaw(r);
            if (_delta != null)
                Discriminant += _delta[_deltaRow * _deltaStride + s];
            return s;
        }

        /// <summary>Decodes a symbol and moves both discriminants.</summary>
        public int DecodeBoth(JxrBitReader r)
        {
            int s = DecodeRaw(r);
            if (_delta != null)
            {
                Discriminant += _delta[_deltaRow * _deltaStride + s];
                Discriminant1 += _delta[_delta1Row * _deltaStride + s];
            }
            return s;
        }
    }
}
