namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>
    /// The dequantised transform coefficients of one plane (colour or alpha), organised by macroblock.
    /// Coefficient positions use the numbering of the reference decoder: inside a 4x4 array the index is 4 * column + row.
    /// </summary>
    internal sealed class JxrCoefficients
    {
        public readonly JxrPlaneHeader Header;
        public readonly int MbWidth, MbHeight, Channels, ColorFormat;

        /// <summary>Per channel and macroblock 16 values: the DC of the macroblock followed by the 15 low-pass coefficients.</summary>
        public readonly int[][] DcLp;

        /// <summary>Per channel and macroblock <see cref="HpStride"/> values: 16 coefficients (0 unused) for each block, in slot order.</summary>
        public readonly int[][] Hp;
        public readonly int[] HpStride;

        public JxrCoefficients(JxrPlaneHeader header, int mbWidth, int mbHeight)
        {
            Header = header;
            MbWidth = mbWidth;
            MbHeight = mbHeight;
            Channels = header.NumChannels;
            ColorFormat = header.ColorFormat;
            long mbs = (long)mbWidth * mbHeight;
            DcLp = new int[Channels][];
            Hp = new int[Channels][];
            HpStride = new int[Channels];
            for (int c = 0; c < Channels; c++)
            {
                int stride = 256;
                if (c > 0 && ColorFormat == JxrColorFormat.Yuv420) stride = 64;
                else if (c > 0 && ColorFormat == JxrColorFormat.Yuv422) stride = 128;
                HpStride[c] = stride;
                DcLp[c] = new int[CodecValidation.CheckedBufferLength(mbs * 16 * 4, "JPEG XR coefficients") / 4];
                if (header.Bands == JxrPlaneHeader.BandsAll || header.Bands == JxrPlaneHeader.BandsNoFlexbits)
                    Hp[c] = new int[CodecValidation.CheckedBufferLength(mbs * stride * 4, "JPEG XR coefficients") / 4];
                else
                    Hp[c] = System.Array.Empty<int>();
            }
        }
    }
}
