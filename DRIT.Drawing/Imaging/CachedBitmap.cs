using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// A copy of a bitmap prepared for fast, unscaled drawing with <see cref="Graphics.DrawCachedBitmap(CachedBitmap, int, int)"/>.
    /// </summary>
    /// <remarks>System.Drawing converts the pixels to the display format of the target; this library keeps a private copy.</remarks>
    public sealed class CachedBitmap : IDisposable
    {
        private Bitmap? _bitmap;

        /// <summary>Creates a cached copy of a bitmap.</summary>
        /// <param name="bitmap">The bitmap to copy.</param>
        /// <param name="graphics">The graphics the copy is meant for.</param>
        /// <exception cref="ArgumentNullException"><paramref name="bitmap"/> or <paramref name="graphics"/> is null.</exception>
        public CachedBitmap(Bitmap bitmap, Graphics graphics)
        {
            if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));
            if (graphics == null) throw new ArgumentNullException(nameof(graphics));
            _bitmap = (Bitmap)bitmap.Clone();
        }

        internal Bitmap Bitmap
            => _bitmap ?? throw new ObjectDisposedException(nameof(CachedBitmap));

        /// <summary>Releases the cached pixels.</summary>
        public void Dispose()
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
    }
}
