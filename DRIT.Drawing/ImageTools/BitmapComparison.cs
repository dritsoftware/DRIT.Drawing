using System;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.ImageTools
{
    /// <summary>The result of <see cref="BitmapComparer.Compare(Bitmap, Bitmap, int, bool)"/>.</summary>
    /// <remarks>
    /// The comparison covers the union of both bitmaps. A pixel that exists in only one of them counts as different, with the largest possible delta (255).
    /// </remarks>
    public sealed class BitmapComparison
    {
        internal BitmapComparison(int width, int height, bool sizesMatch, long total, long differing, int maxDelta, Point maxDeltaLocation, int tolerance, Bitmap? diff)
        {
            Width = width;
            Height = height;
            SizesMatch = sizesMatch;
            TotalPixels = total;
            DifferingPixels = differing;
            MaxDelta = maxDelta;
            MaxDeltaLocation = maxDeltaLocation;
            Tolerance = tolerance;
            DiffImage = diff;
        }

        /// <summary>The width of the compared area: the larger width of the two bitmaps.</summary>
        public int Width { get; }

        /// <summary>The height of the compared area: the larger height of the two bitmaps.</summary>
        public int Height { get; }

        /// <summary><see langword="true"/> when both bitmaps have the same width and height.</summary>
        public bool SizesMatch { get; }

        /// <summary>The number of pixels in the compared area.</summary>
        public long TotalPixels { get; }

        /// <summary>The number of pixels whose largest channel difference is greater than the tolerance.</summary>
        public long DifferingPixels { get; }

        /// <summary>The largest difference of any channel (alpha, red, green or blue, 0 to 255) of any pixel, whether it is within the tolerance or not.</summary>
        public int MaxDelta { get; }

        /// <summary>The first pixel (in row order) that has <see cref="MaxDelta"/>; the origin when the bitmaps are identical.</summary>
        public Point MaxDeltaLocation { get; }

        /// <summary>The per-channel tolerance that was used.</summary>
        public int Tolerance { get; }

        /// <summary><see langword="true"/> when the sizes match and no pixel differs by more than the tolerance.</summary>
        public bool IsMatch => SizesMatch && DifferingPixels == 0;

        /// <summary>The fraction of differing pixels, from 0 to 1.</summary>
        public double DifferingFraction => TotalPixels == 0 ? 0 : (double)DifferingPixels / TotalPixels;

        /// <summary>
        /// An image of the differences, or <see langword="null"/> when it was not requested. It has the size of the compared area: differing pixels are opaque red and
        /// all other pixels are transparent. The caller owns it and disposes it.
        /// </summary>
        public Bitmap? DiffImage { get; }

        /// <inheritdoc/>
        public override string ToString()
            => IsMatch ? $"match (max delta {MaxDelta}, tolerance {Tolerance})"
                       : $"{DifferingPixels} of {TotalPixels} pixels differ (max delta {MaxDelta} at {MaxDeltaLocation.X},{MaxDeltaLocation.Y}, tolerance {Tolerance}{(SizesMatch ? "" : ", sizes differ")})";
    }
}
