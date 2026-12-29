namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>
    /// The integer transform and overlap filter kernels of JPEG XR (ITU-T T.832 9.9.7 and 9.9.8).
    /// All kernels work in place on a small scratch array; the arrays use the numbering of the specification
    /// (raster order inside a 4x4 or 2x2 array).
    /// </summary>
    internal static class JxrKernels
    {
        private static readonly int[] InvPermArr = { 0, 8, 4, 13, 2, 15, 3, 14, 1, 12, 5, 9, 7, 11, 6, 10 };

        public static void T2x2h(ref int a, ref int b, ref int c, ref int d, int round)
        {
            a += d;
            b -= c;
            int t1 = (a - b + round) >> 1;
            int t2 = c;
            c = t1 - d;
            d = t1 - t2;
            a -= d;
            b += c;
        }

        public static void InvTodd(ref int a, ref int b, ref int c, ref int d)
        {
            b += d;
            a -= c;
            d -= b >> 1;
            c += (a + 1) >> 1;
            a -= (3 * b + 4) >> 3;
            b += (3 * a + 4) >> 3;
            c -= (3 * d + 4) >> 3;
            d += (3 * c + 4) >> 3;
            c -= (b + 1) >> 1;
            d = ((a + 1) >> 1) - d;
            b += c;
            a -= d;
        }

        public static void InvToddodd(ref int a, ref int b, ref int c, ref int d)
        {
            d += a;
            c -= b;
            int t1 = d >> 1;
            int t2 = c >> 1;
            a -= t1;
            b += t2;
            a -= (b * 3 + 3) >> 3;
            b += (a * 3 + 3) >> 2;
            a -= (b * 3 + 4) >> 3;
            b -= t2;
            a += t1;
            c += b;
            d -= a;
            b = -b;
            c = -c;
        }

        /// <summary>The 4x4 inverse core transform of 16 coefficients stored in raster order from <paramref name="o"/>.</summary>
        public static void Ict4x4(int[] v, int o, int[] tmp)
        {
            for (int i = 0; i < 16; i++) tmp[InvPermArr[i]] = v[o + i];
            // first stage
            T2x2h(ref tmp[0], ref tmp[1], ref tmp[4], ref tmp[5], 1);
            InvTodd(ref tmp[2], ref tmp[3], ref tmp[6], ref tmp[7]);
            InvTodd(ref tmp[8], ref tmp[12], ref tmp[9], ref tmp[13]);
            InvToddodd(ref tmp[10], ref tmp[11], ref tmp[14], ref tmp[15]);
            // second stage
            T2x2h(ref tmp[0], ref tmp[3], ref tmp[12], ref tmp[15], 0);
            T2x2h(ref tmp[5], ref tmp[6], ref tmp[9], ref tmp[10], 0);
            T2x2h(ref tmp[1], ref tmp[2], ref tmp[13], ref tmp[14], 0);
            T2x2h(ref tmp[4], ref tmp[7], ref tmp[8], ref tmp[11], 0);
            for (int i = 0; i < 16; i++) v[o + i] = tmp[i];
        }

        public static void T2pt(ref int a, ref int b)
        {
            a -= (b + 1) >> 1;
            b += a;
        }

        // ---- overlap filters -------------------------------------------------------------------------------

        private static void InvRotate(ref int a, ref int b)
        {
            a -= (b + 1) >> 1;
            b += (a + 1) >> 1;
        }

        private static void InvScale(ref int a, ref int b)
        {
            a += b;
            b = (a >> 1) - b;
            a += (b * 3 + 0) >> 3;
            b += (a * 3 + 0) >> 4;
            b += a >> 7;
            b -= a >> 10;
        }

        private static void T2x2hPost(ref int a, ref int b, ref int c, ref int d)
        {
            b -= c;
            a += (d * 3 + 4) >> 3;
            d -= b >> 1;
            c = ((a - b) >> 1) - c;
            int t = c;
            c = d;
            d = t;
            a -= d;
            b += c;
        }

        private static void InvToddoddPost(ref int a, ref int b, ref int c, ref int d)
        {
            d += a;
            c -= b;
            int t1 = d >> 1;
            int t2 = c >> 1;
            a -= t1;
            b += t2;
            a -= (b * 3 + 6) >> 3;
            b += (a * 3 + 2) >> 2;
            a -= (b * 3 + 4) >> 3;
            b -= t2;
            a += t1;
            c += b;
            d -= a;
        }

        public static void Post4(ref int a, ref int b, ref int c, ref int d)
        {
            a += d;
            b += c;
            d -= (a + 1) >> 1;
            c -= (b + 1) >> 1;
            InvScale(ref a, ref d);
            InvScale(ref b, ref c);
            a += (d * 3 + 4) >> 3;
            b += (c * 3 + 4) >> 3;
            d -= a >> 1;
            c -= b >> 1;
            a += d;
            b += c;
            d = -d;
            c = -c;
            InvRotate(ref c, ref d);
            d += (a + 1) >> 1;
            c += (b + 1) >> 1;
            a -= d;
            b -= c;
        }

        public static void Post2x2(ref int a, ref int b, ref int c, ref int d)
        {
            a += d;
            b += c;
            d -= (a + 1) >> 1;
            c -= (b + 1) >> 1;
            b += (a + 2) >> 2;
            a += (b + 1) >> 1;
            a += b >> 5;
            a += b >> 9;
            a += b >> 13;
            b += (a + 2) >> 2;
            d += (a + 1) >> 1;
            c += (b + 1) >> 1;
            a -= d;
            b -= c;
        }

        public static void Post2(ref int a, ref int b)
        {
            b += (a + 2) >> 2;
            a += (b + 1) >> 1;
            a += b >> 5;
            a += b >> 9;
            a += b >> 13;
            b += (a + 2) >> 2;
        }

        public static void Post4x4(int[] v)
        {
            T2x2h(ref v[0], ref v[3], ref v[12], ref v[15], 0);
            T2x2h(ref v[1], ref v[2], ref v[13], ref v[14], 0);
            T2x2h(ref v[4], ref v[7], ref v[8], ref v[11], 0);
            T2x2h(ref v[5], ref v[6], ref v[9], ref v[10], 0);
            InvRotate(ref v[13], ref v[12]);
            InvRotate(ref v[9], ref v[8]);
            InvRotate(ref v[7], ref v[3]);
            InvRotate(ref v[6], ref v[2]);
            InvToddoddPost(ref v[10], ref v[11], ref v[14], ref v[15]);
            InvScale(ref v[0], ref v[15]);
            InvScale(ref v[1], ref v[14]);
            InvScale(ref v[4], ref v[11]);
            InvScale(ref v[5], ref v[10]);
            T2x2hPost(ref v[0], ref v[3], ref v[12], ref v[15]);
            T2x2hPost(ref v[1], ref v[2], ref v[13], ref v[14]);
            T2x2hPost(ref v[4], ref v[7], ref v[8], ref v[11]);
            T2x2hPost(ref v[5], ref v[6], ref v[9], ref v[10]);
        }
    }

    /// <summary>
    /// Applies the overlap post filters of a whole sample array (ITU-T T.832 9.9.3 and 9.9.6). The array is divided into
    /// blocks of <c>blockX</c> by <c>blockY</c> samples; the filters straddle the block boundaries and are reduced to
    /// one dimensional filters, or to a corner filter, at the edges of the filtering regions (the image, or every tile when
    /// the tiles are hard).
    /// </summary>
    internal static class JxrOverlap
    {
        public static void Apply(int[] g, int stride, int blockX, int blockY, int[] segX, int[] segY, bool chromaCorners)
        {
            int dx = blockX / 2, dy = blockY / 2;
            var w4 = new int[16];
            var w2 = new int[4];

            // positions: boundaries between blocks inside a segment, and the first samples of the edge strips
            var acrossX = new System.Collections.Generic.List<int>();
            var acrossY = new System.Collections.Generic.List<int>();
            var edgeX = new System.Collections.Generic.List<int>();   // first column of every edge strip
            var edgeY = new System.Collections.Generic.List<int>();
            var edgeXStart = new System.Collections.Generic.List<bool>();
            var edgeYStart = new System.Collections.Generic.List<bool>();
            for (int s = 0; s + 1 < segX.Length; s++)
            {
                edgeX.Add(segX[s]); edgeXStart.Add(true);
                edgeX.Add(segX[s + 1] - dx); edgeXStart.Add(false);
                for (int p = segX[s] + blockX; p < segX[s + 1]; p += blockX) acrossX.Add(p);
            }
            for (int s = 0; s + 1 < segY.Length; s++)
            {
                edgeY.Add(segY[s]); edgeYStart.Add(true);
                edgeY.Add(segY[s + 1] - dy); edgeYStart.Add(false);
                for (int p = segY[s] + blockY; p < segY[s + 1]; p += blockY) acrossY.Add(p);
            }

            // chroma corners: remember the difference to the neighbour before the filtering and add it back afterwards
            if (chromaCorners)
                for (int i = 0; i < edgeX.Count; i++)
                    for (int j = 0; j < edgeY.Count; j++)
                    {
                        int x = edgeX[i], y = edgeY[j];
                        g[y * stride + x] -= g[y * stride + x + (edgeXStart[i] ? 1 : -1)];
                    }

            // interior corners
            foreach (int py in acrossY)
                foreach (int px in acrossX)
                    if (dx == 2)
                    {
                        for (int r = 0; r < 4; r++)
                            for (int c = 0; c < 4; c++)
                                w4[4 * r + c] = g[(py - 2 + r) * stride + px - 2 + c];
                        JxrKernels.Post4x4(w4);
                        for (int r = 0; r < 4; r++)
                            for (int c = 0; c < 4; c++)
                                g[(py - 2 + r) * stride + px - 2 + c] = w4[4 * r + c];
                    }
                    else
                    {
                        int i0 = (py - 1) * stride + px - 1;
                        w2[0] = g[i0]; w2[1] = g[i0 + 1]; w2[2] = g[i0 + stride]; w2[3] = g[i0 + stride + 1];
                        JxrKernels.Post2x2(ref w2[0], ref w2[1], ref w2[2], ref w2[3]);
                        g[i0] = w2[0]; g[i0 + 1] = w2[1]; g[i0 + stride] = w2[2]; g[i0 + stride + 1] = w2[3];
                    }

            // across a vertical boundary, along a horizontal edge strip
            foreach (int y0 in edgeY)
                foreach (int px in acrossX)
                    for (int r = 0; r < dy; r++)
                    {
                        int row = (y0 + r) * stride;
                        if (dx == 2)
                            JxrKernels.Post4(ref g[row + px - 2], ref g[row + px - 1], ref g[row + px], ref g[row + px + 1]);
                        else
                            JxrKernels.Post2(ref g[row + px - 1], ref g[row + px]);
                    }

            // across a horizontal boundary, along a vertical edge strip
            foreach (int x0 in edgeX)
                foreach (int py in acrossY)
                    for (int c = 0; c < dx; c++)
                    {
                        int col = x0 + c;
                        if (dy == 2)
                            JxrKernels.Post4(ref g[(py - 2) * stride + col], ref g[(py - 1) * stride + col], ref g[py * stride + col], ref g[(py + 1) * stride + col]);
                        else
                            JxrKernels.Post2(ref g[(py - 1) * stride + col], ref g[py * stride + col]);
                    }

            // the corners of the regions
            if (dx == 2)
                foreach (int y0 in edgeY)
                    foreach (int x0 in edgeX)
                    {
                        int i0 = y0 * stride + x0;
                        JxrKernels.Post4(ref g[i0], ref g[i0 + 1], ref g[i0 + stride], ref g[i0 + stride + 1]);
                    }

            if (chromaCorners)
                for (int i = 0; i < edgeX.Count; i++)
                    for (int j = 0; j < edgeY.Count; j++)
                    {
                        int x = edgeX[i], y = edgeY[j];
                        g[y * stride + x] += g[y * stride + x + (edgeXStart[i] ? 1 : -1)];
                    }
        }
    }
}
