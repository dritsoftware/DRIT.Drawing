namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>The reconstructed sample arrays of one plane, before the output formatting.</summary>
    internal sealed class JxrSamples
    {
        public int[][] Data = null!;
        public int[] Width = null!;      // extended width of every channel
        public int[] Height = null!;
        public int Channels;
    }

    /// <summary>Sample reconstruction of ITU-T T.832 9.9: first level transform and overlap, second level transform and overlap.</summary>
    internal static class JxrReconstructor
    {
        // The coefficients are numbered like in the reference decoder: inside a 4x4 array the number is 4 * column + row.
        // inputs: the number of a low pass coefficient in the reference decoder -> its index in the specification
        private static readonly int[] In420 = { 0, 2, 1, 3 };
        private static readonly int[] In422 = { 0, 2, 1, 3, 4, 6, 5, 7 };

        private static int Transpose4(int f) => 4 * (f & 3) + (f >> 2);

        public static JxrSamples Reconstruct(JxrImageHeader h, JxrCoefficients co)
        {
            int channels = co.Channels;
            int cf = co.ColorFormat;
            bool scaled = co.Header.Scaled;
            var result = new JxrSamples { Channels = channels, Data = new int[channels][], Width = new int[channels], Height = new int[channels] };
            var tmp = new int[16];
            var blk = new int[16];
            int mbW = co.MbWidth, mbH = co.MbHeight;
            bool overlap1 = h.Overlap == 2, overlap2 = h.Overlap != 0;

            for (int ch = 0; ch < channels; ch++)
            {
                bool subsampled = ch > 0 && (cf == JxrColorFormat.Yuv420 || cf == JxrColorFormat.Yuv422);
                int gx = subsampled ? 2 : 4;
                int gy = subsampled ? (cf == JxrColorFormat.Yuv420 ? 2 : 4) : 4;
                int coefs = gx * gy;
                int[] src = co.DcLp[ch];
                int gw = mbW * gx, gh = mbH * gy;
                var grid = new int[CodecValidation.CheckedBufferLength((long)gw * gh * 4, "JPEG XR plane") / 4];

                // first level inverse transform, one macroblock at a time, into the grid
                var mb = new int[16];
                for (int my = 0; my < mbH; my++)
                    for (int mx = 0; mx < mbW; mx++)
                    {
                        int baseIdx = (my * mbW + mx) * 16;
                        if (!subsampled)
                        {
                            for (int f = 0; f < 16; f++) mb[Transpose4(f)] = src[baseIdx + f];
                            JxrKernels.Ict4x4(mb, 0, tmp);
                            if (ch > 0 && scaled)
                                for (int j = 0; j < 16; j++) mb[j] *= 2;
                        }
                        else if (cf == JxrColorFormat.Yuv420)
                        {
                            for (int f = 0; f < 4; f++) mb[In420[f]] = src[baseIdx + f];
                            JxrKernels.T2x2h(ref mb[0], ref mb[1], ref mb[2], ref mb[3], 0);
                            int t = mb[1]; mb[1] = mb[2]; mb[2] = t;
                            if (scaled)
                                for (int j = 0; j < 4; j++) mb[j] *= 2;
                        }
                        else
                        {
                            for (int f = 0; f < 8; f++) mb[In422[f]] = src[baseIdx + f];
                            JxrKernels.T2pt(ref mb[0], ref mb[4]);
                            JxrKernels.T2x2h(ref mb[0], ref mb[1], ref mb[2], ref mb[3], 0);
                            int t = mb[1]; mb[1] = mb[2]; mb[2] = t;
                            JxrKernels.T2x2h(ref mb[4], ref mb[6], ref mb[5], ref mb[7], 0);
                            t = mb[5]; mb[5] = mb[6]; mb[6] = t;
                            if (scaled)
                                for (int j = 0; j < 8; j++) mb[j] *= 2;
                        }

                        for (int r = 0; r < gy; r++)
                            for (int c = 0; c < gx; c++)
                                grid[(my * gy + r) * gw + mx * gx + c] = mb[gx * r + c];
                    }

                // first level overlap
                if (overlap1)
                    JxrOverlap.Apply(grid, gw, subsampled ? 2 : 4, subsampled ? 2 : 4,
                        Segments(h.TileX, gx, h.HardTiles), Segments(h.TileY, gy, h.HardTiles), subsampled);

                // second level combination
                int pxSize = subsampled ? 8 : 16;
                int pw = mbW * pxSize;
                int ph = mbH * (subsampled && cf == JxrColorFormat.Yuv420 ? 8 : 16);
                var plane = new int[CodecValidation.CheckedBufferLength((long)pw * ph * 4, "JPEG XR plane") / 4];
                int[] hp = co.Hp[ch];
                int hpStride = co.HpStride[ch];
                int blocksX = pxSize / 4;
                for (int my = 0; my < mbH; my++)
                    for (int mx = 0; mx < mbW; mx++)
                    {
                        int x0 = mx * pxSize, y0 = my * gy * 4;
                        for (int r = 0; r < gy; r++)
                            for (int c = 0; c < gx; c++)
                                plane[(y0 + 4 * r) * pw + x0 + 4 * c] = grid[(my * gy + r) * gw + mx * gx + c];
                        if (hp.Length == 0) continue;
                        int hbase = (my * mbW + mx) * hpStride;
                        int slots = hpStride / 16;
                        for (int slot = 0; slot < slots; slot++)
                        {
                            int specBlock;
                            if (!subsampled) specBlock = 4 * (slot & 3) + (slot >> 2);
                            else if (cf == JxrColorFormat.Yuv420) specBlock = 2 * (slot & 1) + (slot >> 1);
                            else specBlock = 2 * (slot & 3) + (slot >> 2);
                            int bx = x0 + 4 * (specBlock % blocksX), by = y0 + 4 * (specBlock / blocksX);
                            for (int f = 1; f < 16; f++)
                            {
                                int k = Transpose4(f);
                                plane[(by + (k >> 2)) * pw + bx + (k & 3)] = hp[hbase + slot * 16 + f];
                            }
                        }
                    }

                // second level transform
                for (int y = 0; y < ph; y += 4)
                    for (int x = 0; x < pw; x += 4)
                    {
                        for (int r = 0; r < 4; r++)
                            for (int c = 0; c < 4; c++)
                                blk[4 * r + c] = plane[(y + r) * pw + x + c];
                        JxrKernels.Ict4x4(blk, 0, tmp);
                        for (int r = 0; r < 4; r++)
                            for (int c = 0; c < 4; c++)
                                plane[(y + r) * pw + x + c] = blk[4 * r + c];
                    }

                // second level overlap
                if (overlap2)
                {
                    int sx = 16 / (subsampled ? 2 : 1);
                    int sy = 16 / (subsampled && cf == JxrColorFormat.Yuv420 ? 2 : 1);
                    JxrOverlap.Apply(plane, pw, 4, 4, Segments(h.TileX, sx, h.HardTiles), Segments(h.TileY, sy, h.HardTiles), false);
                }

                // the coefficients of this channel are not needed again: give them back before the next channel is rebuilt
                co.DcLp[ch] = System.Array.Empty<int>();
                co.Hp[ch] = System.Array.Empty<int>();
                result.Data[ch] = plane;
                result.Width[ch] = pw;
                result.Height[ch] = ph;
            }
            return result;
        }

        /// <summary>The filtering regions along one axis: the whole plane, or every tile when the tiles are hard.</summary>
        private static int[] Segments(int[] tileStarts, int unit, bool hard)
        {
            if (!hard) return new[] { 0, tileStarts[tileStarts.Length - 1] * unit };
            var s = new int[tileStarts.Length];
            for (int i = 0; i < s.Length; i++) s[i] = tileStarts[i] * unit;
            return s;
        }
    }
}
