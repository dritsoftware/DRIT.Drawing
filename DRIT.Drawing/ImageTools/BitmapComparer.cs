using System;
using System.Runtime.InteropServices;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.ImageTools
{
    /// <summary>
    /// Compares two bitmaps pixel by pixel with a tolerance.
    /// </summary>
    /// <remarks>
    /// Two renderers almost never agree on every anti-aliased edge pixel, so an exact comparison of rendered output is too strict to be useful; this comparer counts
    /// the pixels whose largest channel difference exceeds a tolerance. Both bitmaps are read as non-premultiplied 32-bit ARGB, whatever their own pixel format.
    /// </remarks>
    public static class BitmapComparer
    {
        /// <summary>Compares two bitmaps.</summary>
        /// <param name="a">The first bitmap.</param>
        /// <param name="b">The second bitmap.</param>
        /// <param name="perChannelTolerance">
        /// The largest difference of a channel (alpha, red, green, blue; 0 to 255) that still counts as equal. Zero demands identical pixels.
        /// </param>
        /// <param name="createDiffImage"><see langword="true"/> to fill <see cref="BitmapComparison.DiffImage"/>.</param>
        /// <returns>The counts, the largest delta and, when requested, the difference image.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="a"/> or <paramref name="b"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="perChannelTolerance"/> is not between 0 and 255.</exception>
        public static BitmapComparison Compare(Bitmap a, Bitmap b, int perChannelTolerance = 0, bool createDiffImage = false)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (perChannelTolerance < 0 || perChannelTolerance > 255)
                throw new ArgumentOutOfRangeException(nameof(perChannelTolerance), "The tolerance must be between 0 and 255.");

            int w = Math.Max(a.Width, b.Width), h = Math.Max(a.Height, b.Height);
            byte[] pa = ReadArgb(a), pb = ReadArgb(b);
            int wa = a.Width, wb = b.Width, ha = a.Height, hb = b.Height;

            byte[]? diff = createDiffImage ? new byte[checked(w * h * 4)] : null;
            long differing = 0;
            int maxDelta = 0;
            var maxAt = new Point(0, 0);

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool inA = x < wa && y < ha, inB = x < wb && y < hb;
                int delta;
                if (inA && inB)
                {
                    int oa = (y * wa + x) * 4, ob = (y * wb + x) * 4;
                    delta = Math.Max(Math.Max(Math.Abs(pa[oa] - pb[ob]), Math.Abs(pa[oa + 1] - pb[ob + 1])),
                                     Math.Max(Math.Abs(pa[oa + 2] - pb[ob + 2]), Math.Abs(pa[oa + 3] - pb[ob + 3])));
                }
                else
                {
                    delta = 255;
                }

                if (delta > maxDelta) { maxDelta = delta; maxAt = new Point(x, y); }
                if (delta > perChannelTolerance)
                {
                    differing++;
                    if (diff != null)
                    {
                        int o = (y * w + x) * 4;
                        diff[o + 2] = 255; // red
                        diff[o + 3] = 255; // opaque
                    }
                }
            }

            Bitmap? diffImage = null;
            if (diff != null)
            {
                diffImage = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                WriteArgb(diffImage, diff);
            }
            return new BitmapComparison(w, h, wa == wb && ha == hb, (long)w * h, differing, maxDelta, maxAt, perChannelTolerance, diffImage);
        }

        /// <summary>Reads a bitmap as tightly packed non-premultiplied BGRA bytes, row by row.</summary>
        internal static byte[] ReadArgb(Bitmap bitmap)
        {
            int w = bitmap.Width, h = bitmap.Height;
            var result = new byte[checked(w * h * 4)];
            if (w == 0 || h == 0) return result;
            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), result, y * w * 4, w * 4);
            }
            finally { bitmap.UnlockBits(data); }
            return result;
        }

        /// <summary>Writes tightly packed BGRA bytes into a 32-bit ARGB bitmap of the same size.</summary>
        internal static void WriteArgb(Bitmap bitmap, byte[] bgra)
        {
            int w = bitmap.Width, h = bitmap.Height;
            if (w == 0 || h == 0) return;
            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bgra, y * w * 4, IntPtr.Add(data.Scan0, y * data.Stride), w * 4);
            }
            finally { bitmap.UnlockBits(data); }
        }
    }
}
