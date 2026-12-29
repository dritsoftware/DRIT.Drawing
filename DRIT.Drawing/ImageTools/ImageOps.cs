using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.ImageTools
{
    /// <summary>
    /// Whole-image operations that return a new bitmap and leave the source untouched.
    /// </summary>
    /// <remarks>
    /// The members of <see cref="Bitmap"/> change the instance in place (<see cref="Image.RotateFlip"/>) or need several steps (a crop that keeps the source,
    /// a resize that draws into a second bitmap). Code that comes from frameworks with immutable image objects (WPF's <c>CroppedBitmap</c>, <c>TransformedBitmap</c>,
    /// <c>FormatConvertedBitmap</c> and <c>BitmapSizeOptions</c>) is shorter to write with these. Every method returns a bitmap the caller owns and disposes.
    /// </remarks>
    public static class ImageOps
    {
        /// <summary>Copies a part of a bitmap.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <param name="area">The area to copy, inside the bitmap. The result has the pixel format of the source.</param>
        /// <returns>A new bitmap of the size of <paramref name="area"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="area"/> is empty or reaches outside the bitmap.</exception>
        public static Bitmap Crop(Bitmap source, Rectangle area)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (area.Width <= 0 || area.Height <= 0)
                throw new ArgumentOutOfRangeException(nameof(area), "The area must not be empty.");
            return source.Clone(area, source.PixelFormat);
        }

        /// <summary>Rotates a bitmap clockwise by 90 degrees; the result is as wide as the source is high.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <returns>A new bitmap.</returns>
        public static Bitmap Rotate90(Bitmap source) => Transformed(source, RotateFlipType.Rotate90FlipNone);

        /// <summary>Rotates a bitmap by 180 degrees.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <returns>A new bitmap.</returns>
        public static Bitmap Rotate180(Bitmap source) => Transformed(source, RotateFlipType.Rotate180FlipNone);

        /// <summary>Rotates a bitmap clockwise by 270 degrees (counter-clockwise by 90); the result is as wide as the source is high.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <returns>A new bitmap.</returns>
        public static Bitmap Rotate270(Bitmap source) => Transformed(source, RotateFlipType.Rotate270FlipNone);

        /// <summary>Mirrors a bitmap.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <param name="horizontal"><see langword="true"/> to swap left and right.</param>
        /// <param name="vertical"><see langword="true"/> to swap top and bottom.</param>
        /// <returns>A new bitmap; with both flags <see langword="false"/> it is a plain copy.</returns>
        public static Bitmap Flip(Bitmap source, bool horizontal, bool vertical)
        {
            RotateFlipType type = horizontal
                ? (vertical ? RotateFlipType.RotateNoneFlipXY : RotateFlipType.RotateNoneFlipX)
                : (vertical ? RotateFlipType.RotateNoneFlipY : RotateFlipType.RotateNoneFlipNone);
            return Transformed(source, type);
        }

        /// <summary>Turns a photograph upright by applying its Exif orientation (property item 0x0112), the way a viewer or a browser shows it.</summary>
        /// <param name="source">The source bitmap. Decoding never applies the orientation: the pixels are as the file stores them.</param>
        /// <returns>
        /// A new bitmap. When the orientation is 2 to 8 the pixels are rotated or flipped (6 is a quarter turn clockwise, 8 a quarter turn
        /// counter-clockwise, 3 a half turn, 2 and 4 mirrors, 5 and 7 a turn combined with a mirror) and the orientation item is set to 1, so that
        /// saving the result and showing it in a viewer does not turn it a second time. A quarter turn swaps the horizontal and vertical resolution.
        /// Every other property item is kept. When there is no orientation item, it is 1 or it is not a valid value (1 to 8), the result is a
        /// plain copy that is not changed.
        /// </returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
        public static Bitmap AutoOrient(Bitmap source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int orientation = Codecs.ImageMetadata.OrientationOf(source.GetPropertyItem(Codecs.ImageMetadata.Orientation));
            var copy = (Bitmap)source.Clone();
            if (orientation <= 1)
                return copy;
            try
            {
                RotateFlipType type = UprightTransform[orientation - 2];
                copy.RotateFlip(type);
                if (((int)type & 1) != 0)
                    copy.SetResolution(source.VerticalResolution, source.HorizontalResolution);
                copy.SetPropertyItem(Codecs.ImageMetadata.OrientationItem(1));
                return copy;
            }
            catch
            {
                copy.Dispose();
                throw;
            }
        }

        // The transformation that shows an image upright for the orientation values 2 to 8.
        private static readonly RotateFlipType[] UprightTransform =
        {
            RotateFlipType.RotateNoneFlipX,   // 2
            RotateFlipType.Rotate180FlipNone, // 3
            RotateFlipType.Rotate180FlipX,    // 4
            RotateFlipType.Rotate90FlipX,     // 5
            RotateFlipType.Rotate90FlipNone,  // 6
            RotateFlipType.Rotate270FlipX,    // 7
            RotateFlipType.Rotate270FlipNone, // 8
        };

        /// <summary>Converts a bitmap to another pixel format.</summary>
        /// <param name="source">The source bitmap.</param>
        /// <param name="format">
        /// The target format. The formats that <see cref="Bitmap.SetPixel"/> writes are supported: 32bpp ARGB, 32bpp premultiplied ARGB, 32bpp RGB and 24bpp RGB.
        /// Converting to a format without alpha composites nothing: the color channels are kept and the alpha is dropped.
        /// </param>
        /// <returns>A new bitmap of the same size.</returns>
        /// <exception cref="NotSupportedException"><paramref name="format"/> cannot be written pixel by pixel.</exception>
        public static Bitmap ConvertFormat(Bitmap source, PixelFormat format)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Width == 0 || source.Height == 0) return new Bitmap(source.Width, source.Height, format);
            return source.Clone(new Rectangle(0, 0, source.Width, source.Height), format);
        }

        /// <summary>Scales an image to the given size.</summary>
        /// <param name="source">The source image; a bitmap or a recorded vector image.</param>
        /// <param name="width">The width of the result in pixels; at least 1.</param>
        /// <param name="height">The height of the result in pixels; at least 1.</param>
        /// <param name="interpolation">How the pixels are resampled.</param>
        /// <returns>
        /// A new 32bpp ARGB bitmap. The aspect ratio is not kept; use <see cref="ResizeToWidth"/> or <see cref="ResizeToHeight"/> for that.
        /// A bitmap source hands its property items (Exif, GPS, XMP, IPTC, ICC profile) to the result, as <see cref="Image.Clone"/> and <see cref="Crop"/> do; the tags that
        /// give the size of the picture (Exif pixel dimensions) and the Exif thumbnail are not corrected. A source that is not a bitmap has none.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is less than 1.</exception>
        public static Bitmap Resize(Image source, int width, int height, InterpolationMode interpolation = InterpolationMode.HighQualityBicubic)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (width < 1) throw new ArgumentOutOfRangeException(nameof(width));
            if (height < 1) throw new ArgumentOutOfRangeException(nameof(height));

            var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            try
            {
                result.SetResolution(source.HorizontalResolution, source.VerticalResolution);
                if (source is Bitmap sourceBitmap)
                    result.CopyPropertiesFrom(sourceBitmap);
                using (var g = Graphics.FromImage(result))
                {
                    g.InterpolationMode = interpolation;
                    g.DrawImage(source, new Rectangle(0, 0, width, height));
                }
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        /// <summary>Scales an image to a width, keeping the aspect ratio.</summary>
        /// <param name="source">The source image.</param>
        /// <param name="width">The width of the result in pixels; at least 1. The height is rounded and is at least 1.</param>
        /// <param name="interpolation">How the pixels are resampled.</param>
        /// <returns>A new 32bpp ARGB bitmap.</returns>
        public static Bitmap ResizeToWidth(Image source, int width, InterpolationMode interpolation = InterpolationMode.HighQualityBicubic)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (width < 1) throw new ArgumentOutOfRangeException(nameof(width));
            if (source.Width < 1) throw new ArgumentException("The source has no width.", nameof(source));
            int height = Math.Max(1, (int)Math.Round((double)source.Height * width / source.Width, MidpointRounding.AwayFromZero));
            return Resize(source, width, height, interpolation);
        }

        /// <summary>Scales an image to a height, keeping the aspect ratio.</summary>
        /// <param name="source">The source image.</param>
        /// <param name="height">The height of the result in pixels; at least 1. The width is rounded and is at least 1.</param>
        /// <param name="interpolation">How the pixels are resampled.</param>
        /// <returns>A new 32bpp ARGB bitmap.</returns>
        public static Bitmap ResizeToHeight(Image source, int height, InterpolationMode interpolation = InterpolationMode.HighQualityBicubic)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (height < 1) throw new ArgumentOutOfRangeException(nameof(height));
            if (source.Height < 1) throw new ArgumentException("The source has no height.", nameof(source));
            int width = Math.Max(1, (int)Math.Round((double)source.Width * height / source.Height, MidpointRounding.AwayFromZero));
            return Resize(source, width, height, interpolation);
        }

        private static Bitmap Transformed(Bitmap source, RotateFlipType type)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var copy = (Bitmap)source.Clone();
            try
            {
                if (type != RotateFlipType.RotateNoneFlipNone) copy.RotateFlip(type);
                return copy;
            }
            catch
            {
                copy.Dispose();
                throw;
            }
        }
    }
}
