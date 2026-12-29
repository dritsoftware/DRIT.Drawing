using System;

namespace DRIT.Drawing.Codecs.Jpeg
{
    internal static class UpsampleBuffer
    {
        /// <summary>
        /// Expands one component plane to the size of the image. A plane that is half as wide (4:2:2), half as wide and
        /// half as high (4:2:0) or half as high (4:4:0) as the largest one is, with <paramref name="fancy"/>, expanded as libjpeg
        /// does by default: each output sample is a weighted mean of the two nearest input samples in each direction (a triangle
        /// filter with weights 3 and 1). Any other ratio, and a plane of two samples or fewer across, repeats samples.
        /// </summary>
        /// <remarks>
        /// <paramref name="sourceWidth"/> and <paramref name="sourceHeight"/> are the size of the stored plane, which is padded to
        /// whole blocks; the filter works on the samples that belong to the image (<c>ceil(target * sampling / maxSampling)</c>)
        /// and treats the last real column and row as the edge, as libjpeg does, so the padding never leaks into the picture.
        /// </remarks>
        public static byte[] UpsampleToFullResolution(
            byte[] source,
            int sourceWidth,
            int sourceHeight,
            int targetWidth,
            int targetHeight,
            int horizontalSampling,
            int verticalSampling,
            int maxHorizontalSampling,
            int maxVerticalSampling,
            bool fancy = false)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (sourceWidth <= 0 || sourceHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceWidth));
            if (targetWidth <= 0 || targetHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(targetWidth));

            if (fancy)
            {
                int usedWidth = Math.Min(sourceWidth, (int)(((long)targetWidth * horizontalSampling + maxHorizontalSampling - 1) / maxHorizontalSampling));
                int usedHeight = Math.Min(sourceHeight, (int)(((long)targetHeight * verticalSampling + maxVerticalSampling - 1) / maxVerticalSampling));
                bool halfAcross = maxHorizontalSampling == 2 * horizontalSampling;
                bool halfDown = maxVerticalSampling == 2 * verticalSampling;
                bool fullAcross = maxHorizontalSampling == horizontalSampling;
                bool fullDown = maxVerticalSampling == verticalSampling;

                if (halfAcross && fullDown && usedWidth > 2)
                    return FancyHalfAcross(source, sourceWidth, usedWidth, usedHeight, targetWidth, targetHeight);
                if (halfAcross && halfDown && usedWidth > 2)
                    return FancyHalfAcrossAndDown(source, sourceWidth, usedWidth, usedHeight, targetWidth, targetHeight);
                if (fullAcross && halfDown)
                    return FancyHalfDown(source, sourceWidth, usedHeight, targetWidth, targetHeight);
            }

            var upsampled = new byte[checked(targetWidth * targetHeight)];

            // Column map computed once instead of two divisions per pixel.
            bool identityColumns = horizontalSampling == maxHorizontalSampling && sourceWidth >= targetWidth;
            int[]? columns = null;
            if (!identityColumns)
            {
                columns = new int[targetWidth];
                for (int x = 0; x < targetWidth; x++)
                {
                    int sx = (x * horizontalSampling) / maxHorizontalSampling;
                    columns[x] = sx >= sourceWidth ? sourceWidth - 1 : sx;
                }
            }

            for (int y = 0; y < targetHeight; y++)
            {
                int sy = (y * verticalSampling) / maxVerticalSampling;
                if (sy >= sourceHeight) sy = sourceHeight - 1;

                int dstRow = y * targetWidth;
                int srcRow = sy * sourceWidth;
                if (identityColumns)
                {
                    Buffer.BlockCopy(source, srcRow, upsampled, dstRow, targetWidth);
                    continue;
                }

                for (int x = 0; x < targetWidth; x++)
                    upsampled[dstRow + x] = source[srcRow + columns![x]];
            }

            return upsampled;
        }

        /// <summary>4:2:2: every input sample becomes two, weighted 3:1 towards the nearer input neighbour.</summary>
        private static byte[] FancyHalfAcross(byte[] src, int stride, int width, int height, int targetWidth, int targetHeight)
        {
            var result = new byte[checked(targetWidth * targetHeight)];
            var row = new byte[width * 2];
            for (int y = 0; y < targetHeight; y++)
            {
                int r = Math.Min(y, height - 1) * stride;
                row[0] = src[r];
                row[1] = (byte)((src[r] * 3 + src[r + 1] + 2) >> 2);
                for (int i = 1; i < width - 1; i++)
                {
                    int v = src[r + i] * 3;
                    row[2 * i] = (byte)((v + src[r + i - 1] + 1) >> 2);
                    row[2 * i + 1] = (byte)((v + src[r + i + 1] + 2) >> 2);
                }
                int last = src[r + width - 1];
                row[2 * (width - 1)] = (byte)((last * 3 + src[r + width - 2] + 1) >> 2);
                row[2 * width - 1] = (byte)last;
                Buffer.BlockCopy(row, 0, result, y * targetWidth, Math.Min(targetWidth, row.Length));
            }
            return result;
        }

        /// <summary>
        /// 4:2:0: every input sample becomes four. The weights are 3:1 towards the nearer row, then 3:1 towards the nearer column
        /// (9/16, 3/16, 3/16 and 1/16 of the four nearest inputs). The row above the first and the row below the last are the
        /// first and the last themselves.
        /// </summary>
        private static byte[] FancyHalfAcrossAndDown(byte[] src, int stride, int width, int height, int targetWidth, int targetHeight)
        {
            var result = new byte[checked(targetWidth * targetHeight)];
            var row = new byte[width * 2];
            for (int y = 0; y < targetHeight; y++)
            {
                int inRow = Math.Min(y >> 1, height - 1);
                int nearRow = (y & 1) == 0 ? Math.Max(inRow - 1, 0) : Math.Min(inRow + 1, height - 1);
                int r0 = inRow * stride, r1 = nearRow * stride;

                int thisSum = src[r0] * 3 + src[r1];
                int nextSum = src[r0 + 1] * 3 + src[r1 + 1];
                row[0] = (byte)((thisSum * 4 + 8) >> 4);
                row[1] = (byte)((thisSum * 3 + nextSum + 7) >> 4);
                int lastSum = thisSum;
                thisSum = nextSum;
                for (int i = 2; i < width; i++)
                {
                    nextSum = src[r0 + i] * 3 + src[r1 + i];
                    row[2 * (i - 1)] = (byte)((thisSum * 3 + lastSum + 8) >> 4);
                    row[2 * (i - 1) + 1] = (byte)((thisSum * 3 + nextSum + 7) >> 4);
                    lastSum = thisSum;
                    thisSum = nextSum;
                }
                row[2 * (width - 1)] = (byte)((thisSum * 3 + lastSum + 8) >> 4);
                row[2 * width - 1] = (byte)((thisSum * 4 + 7) >> 4);
                Buffer.BlockCopy(row, 0, result, y * targetWidth, Math.Min(targetWidth, row.Length));
            }
            return result;
        }

        /// <summary>4:4:0: every input sample becomes two, weighted 3:1 towards the nearer input row.</summary>
        private static byte[] FancyHalfDown(byte[] src, int stride, int height, int targetWidth, int targetHeight)
        {
            var result = new byte[checked(targetWidth * targetHeight)];
            for (int y = 0; y < targetHeight; y++)
            {
                int inRow = Math.Min(y >> 1, height - 1);
                bool upper = (y & 1) == 0;
                int nearRow = upper ? Math.Max(inRow - 1, 0) : Math.Min(inRow + 1, height - 1);
                int bias = upper ? 1 : 2;
                int r0 = inRow * stride, r1 = nearRow * stride, o = y * targetWidth;
                for (int x = 0; x < targetWidth; x++)
                    result[o + x] = (byte)((src[r0 + x] * 3 + src[r1 + x] + bias) >> 2);
            }
            return result;
        }
    }
}
