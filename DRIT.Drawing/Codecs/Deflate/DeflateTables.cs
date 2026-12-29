namespace DRIT.Drawing.Codecs.Deflate
{
    /// <summary>The constants of RFC 1951 that the inflater and the deflater share.</summary>
    internal static class DeflateTables
    {
        /// <summary>The smallest length of a match.</summary>
        public const int MinMatch = 3;

        /// <summary>The largest length of a match.</summary>
        public const int MaxMatch = 258;

        /// <summary>The size of the window: the largest distance of a match.</summary>
        public const int WindowSize = 32768;

        /// <summary>Length codes 257 to 285: the length each starts at.</summary>
        public static readonly int[] LengthBase =
        {
            3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258,
        };

        /// <summary>Length codes 257 to 285: the number of extra bits.</summary>
        public static readonly int[] LengthExtra =
        {
            0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0,
        };

        /// <summary>Distance codes 0 to 29: the distance each starts at.</summary>
        public static readonly int[] DistanceBase =
        {
            1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577,
        };

        /// <summary>Distance codes 0 to 29: the number of extra bits.</summary>
        public static readonly int[] DistanceExtra =
        {
            0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13,
        };

        /// <summary>The order in which the lengths of the code length alphabet are stored in a dynamic block.</summary>
        public static readonly int[] CodeLengthOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        /// <summary>The length code (0 to 28, for the symbols 257 to 285) of each match length from 0 to 258 (entries below 3 are unused).</summary>
        public static readonly byte[] LengthCode = BuildLengthCodes();

        private static byte[] BuildLengthCodes()
        {
            var codes = new byte[MaxMatch + 1];
            for (int code = 0; code < 29; code++)
            {
                int last = code == 28 ? 258 : LengthBase[code + 1] - 1;
                for (int length = LengthBase[code]; length <= last; length++)
                    codes[length] = (byte)code;
            }
            // 258 has a code of its own, which the loop above would give to 227..258
            codes[258] = 28;
            return codes;
        }

        /// <summary>The distance code (0 to 29) of a distance from 1 to 32768.</summary>
        public static int DistanceCode(int distance)
        {
            // the code of d is 2 * floor(log2(d - 1)) + the next bit, for d > 4; small distances are their own codes
            if (distance <= 4)
                return distance - 1;
            int d = distance - 1;
            int log = 31 - LeadingZeros(d);
            return 2 * log + ((d >> (log - 1)) & 1);
        }

        private static int LeadingZeros(int value)
        {
            int n = 0;
            if ((value & unchecked((int)0xFFFF0000)) == 0) { n += 16; value <<= 16; }
            if ((value & unchecked((int)0xFF000000)) == 0) { n += 8; value <<= 8; }
            if ((value & unchecked((int)0xF0000000)) == 0) { n += 4; value <<= 4; }
            if ((value & unchecked((int)0xC0000000)) == 0) { n += 2; value <<= 2; }
            if ((value & unchecked((int)0x80000000)) == 0) { n += 1; }
            return n;
        }
    }
}
