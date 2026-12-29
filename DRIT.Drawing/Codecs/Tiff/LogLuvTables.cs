using System;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// The colour index of 24-bit LogLuv (SGILog24, TIFF compression 34677): 14 bits that number the cells of a 163-row grid laid
    /// over the visible colours in the CIE (u', v') plane. Row <c>r</c> starts at u' = <see cref="UStart"/>[r], holds
    /// <see cref="CellsInRow"/>[r] cells of <see cref="CellSize"/> and has <see cref="FirstIndex"/>[r] cells before it.
    /// The table is the one in libtiff's tif_luv.c (Greg Ward's SGI LogLuv), which defines the format; the 16 289 cells are a
    /// property of the format, not of an implementation.
    /// </summary>
    internal static class LogLuvTables
    {
        public const double CellSize = 0.0035;
        public const double VStart = 0.01694;
        public const int RowCount = 163;
        public const int CellCount = 16289;

        public static readonly float[] UStart =
        {
                0.247663f, 0.243779f, 0.241684f, 0.237874f, 0.235906f, 0.232153f, 0.228352f, 0.226259f, 0.222371f, 0.22041f,
                0.21471f, 0.212714f, 0.210721f, 0.204976f, 0.202986f, 0.199245f, 0.195525f, 0.19356f, 0.189878f, 0.186216f,
                0.186216f, 0.182592f, 0.179003f, 0.175466f, 0.172001f, 0.172001f, 0.168612f, 0.168612f, 0.163575f, 0.158642f,
                0.158642f, 0.158642f, 0.153815f, 0.153815f, 0.149097f, 0.149097f, 0.142746f, 0.142746f, 0.142746f, 0.13827f,
                0.13827f, 0.13827f, 0.132166f, 0.132166f, 0.126204f, 0.126204f, 0.126204f, 0.120381f, 0.120381f, 0.120381f,
                0.120381f, 0.112962f, 0.112962f, 0.112962f, 0.10745f, 0.10745f, 0.10745f, 0.10745f, 0.100343f, 0.100343f, 0.100343f,
                0.095126f, 0.095126f, 0.095126f, 0.095126f, 0.088276f, 0.088276f, 0.088276f, 0.088276f, 0.081523f, 0.081523f,
                0.081523f, 0.081523f, 0.074861f, 0.074861f, 0.074861f, 0.074861f, 0.06829f, 0.06829f, 0.06829f, 0.06829f, 0.063573f,
                0.063573f, 0.063573f, 0.063573f, 0.057219f, 0.057219f, 0.057219f, 0.057219f, 0.050985f, 0.050985f, 0.050985f,
                0.050985f, 0.050985f, 0.044859f, 0.044859f, 0.044859f, 0.044859f, 0.040571f, 0.040571f, 0.040571f, 0.040571f,
                0.036339f, 0.036339f, 0.036339f, 0.036339f, 0.032139f, 0.032139f, 0.032139f, 0.032139f, 0.027947f, 0.027947f,
                0.027947f, 0.023739f, 0.023739f, 0.023739f, 0.023739f, 0.019504f, 0.019504f, 0.019504f, 0.016976f, 0.016976f,
                0.016976f, 0.016976f, 0.012639f, 0.012639f, 0.012639f, 0.009991f, 0.009991f, 0.009991f, 0.009016f, 0.009016f,
                0.009016f, 0.006217f, 0.006217f, 0.005097f, 0.005097f, 0.005097f, 0.003909f, 0.003909f, 0.00234f, 0.002389f,
                0.001068f, 0.001653f, 0.000717f, 0.001614f, 0.00027f, 0.000484f, 0.001103f, 0.001242f, 0.001188f, 0.001011f,
                0.000709f, 0.000301f, 0.002416f, 0.003251f, 0.003246f, 0.004141f, 0.005963f, 0.008839f, 0.01049f, 0.016994f,
                0.023659f
        };

        public static readonly short[] CellsInRow =
        {
                4, 6, 7, 9, 10, 12, 14, 15, 17, 18, 21, 22, 23, 26, 27, 29, 31, 32, 34, 36, 36, 38, 40, 42, 44, 44, 46, 46, 49, 52,
                52, 52, 55, 55, 58, 58, 62, 62, 62, 65, 65, 65, 69, 69, 73, 73, 73, 77, 77, 77, 77, 82, 82, 82, 86, 86, 86, 86, 91,
                91, 91, 95, 95, 95, 95, 100, 100, 100, 100, 105, 105, 105, 105, 110, 110, 110, 110, 115, 115, 115, 115, 119, 119,
                119, 119, 124, 124, 124, 124, 129, 129, 129, 129, 129, 134, 134, 134, 134, 138, 138, 138, 138, 142, 142, 142, 142,
                146, 146, 146, 146, 150, 150, 150, 154, 154, 154, 154, 158, 158, 158, 161, 161, 161, 161, 165, 165, 165, 168, 168,
                168, 170, 170, 170, 173, 173, 175, 175, 175, 177, 177, 177, 170, 164, 157, 150, 143, 136, 129, 123, 115, 109, 103,
                97, 89, 82, 76, 69, 62, 55, 47, 40, 31, 21
        };

        /// <summary>The cumulative cell counts: the index of the first cell of each row.</summary>
        public static readonly int[] FirstIndex = BuildFirstIndex();

        private static int[] BuildFirstIndex()
        {
            var first = new int[RowCount];
            int total = 0;
            for (int row = 0; row < RowCount; row++)
            {
                first[row] = total;
                total += CellsInRow[row];
            }

            if (total != CellCount)
                throw new InvalidOperationException("The LogLuv colour table is damaged.");
            return first;
        }

        /// <summary>The (u', v') of cell <paramref name="index"/>, or false when the index is outside the table.</summary>
        public static bool TryDecode(int index, out double u, out double v)
        {
            u = v = 0;
            if (index < 0 || index >= CellCount)
                return false;
            int lower = 0, upper = RowCount;
            while (upper - lower > 1)
            {
                int middle = (lower + upper) >> 1;
                int offset = index - FirstIndex[middle];
                if (offset > 0)
                    lower = middle;
                else if (offset < 0)
                    upper = middle;
                else
                {
                    lower = middle;
                    break;
                }
            }

            u = UStart[lower] + (index - FirstIndex[lower] + 0.5) * CellSize;
            v = VStart + (lower + 0.5) * CellSize;
            return true;
        }
    }
}
