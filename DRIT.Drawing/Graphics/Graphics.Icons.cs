using System;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>Draws an icon, stretched to fill a rectangle.</summary>
        /// <param name="icon">The icon to draw.</param>
        /// <param name="targetRect">The rectangle the icon fills, in the current page units.</param>
        /// <exception cref="ArgumentNullException"><paramref name="icon"/> is null.</exception>
        public void DrawIcon(Icon icon, Rectangle targetRect)
        {
            ThrowIfDisposed();
            if (icon == null) throw new ArgumentNullException(nameof(icon));
            using (var bitmap = icon.ToBitmap())
                DrawImage(bitmap, targetRect, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
        }

        /// <summary>Draws an icon at its own size with its top-left corner at a point.</summary>
        /// <param name="icon">The icon to draw.</param>
        /// <param name="x">The x-coordinate of the top-left corner.</param>
        /// <param name="y">The y-coordinate of the top-left corner.</param>
        /// <exception cref="ArgumentNullException"><paramref name="icon"/> is null.</exception>
        public void DrawIcon(Icon icon, int x, int y)
        {
            ThrowIfDisposed();
            if (icon == null) throw new ArgumentNullException(nameof(icon));
            using (var bitmap = icon.ToBitmap())
                DrawImage(bitmap, new Rectangle(x, y, bitmap.Width, bitmap.Height), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
        }

        /// <summary>Draws an icon at its own size, clipped to a rectangle.</summary>
        /// <param name="icon">The icon to draw.</param>
        /// <param name="targetRect">The rectangle whose top-left corner receives the icon and whose size limits it.</param>
        /// <exception cref="ArgumentNullException"><paramref name="icon"/> is null.</exception>
        public void DrawIconUnstretched(Icon icon, Rectangle targetRect)
        {
            ThrowIfDisposed();
            if (icon == null) throw new ArgumentNullException(nameof(icon));
            using (var bitmap = icon.ToBitmap())
            {
                int w = Math.Min(bitmap.Width, targetRect.Width);
                int h = Math.Min(bitmap.Height, targetRect.Height);
                if (w <= 0 || h <= 0) return;
                DrawImage(bitmap, new Rectangle(targetRect.X, targetRect.Y, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
            }
        }

        /// <summary>Draws a cached bitmap at its own size with its top-left corner at a point.</summary>
        /// <param name="cachedBitmap">The cached bitmap.</param>
        /// <param name="x">The x-coordinate of the top-left corner.</param>
        /// <param name="y">The y-coordinate of the top-left corner.</param>
        /// <exception cref="ArgumentNullException"><paramref name="cachedBitmap"/> is null.</exception>
        public void DrawCachedBitmap(CachedBitmap cachedBitmap, int x, int y)
        {
            ThrowIfDisposed();
            if (cachedBitmap == null) throw new ArgumentNullException(nameof(cachedBitmap));
            var bitmap = cachedBitmap.Bitmap;
            DrawImage(bitmap, new Rectangle(x, y, bitmap.Width, bitmap.Height), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
        }
    }
}
