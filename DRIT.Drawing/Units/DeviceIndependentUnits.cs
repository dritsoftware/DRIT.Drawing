using System;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Units
{
    /// <summary>
    /// Device-independent units (DIPs, 1/96 inch) next to the pixels that this library uses everywhere else.
    /// </summary>
    /// <remarks>
    /// <see cref="Image.Width"/>, the coordinates of <see cref="Graphics"/> and a bitmap's size are pixels. Frameworks such as WPF, UWP and WinUI measure in DIPs: a
    /// 16 by 16 pixel bitmap at 192 dpi is 8 by 8 units there. These helpers convert between the two and set up a <see cref="Graphics"/> so that code written in DIPs
    /// draws at the right size on any resolution. Nothing here changes the behaviour of existing members.
    /// </remarks>
    public static class DeviceIndependentUnits
    {
        /// <summary>The number of device-independent units in an inch.</summary>
        public const float UnitsPerInch = 96f;

        /// <summary>Converts a length in pixels to device-independent units.</summary>
        /// <param name="pixels">The length in pixels.</param>
        /// <param name="dpi">The resolution in pixels per inch; it must be greater than zero.</param>
        /// <returns>The length in units of 1/96 inch.</returns>
        /// <exception cref="ArgumentException"><paramref name="dpi"/> is zero, negative or not a number.</exception>
        public static float ToUnits(float pixels, float dpi)
        {
            CheckDpi(dpi, nameof(dpi));
            return pixels * UnitsPerInch / dpi;
        }

        /// <summary>Converts a length in device-independent units to pixels.</summary>
        /// <param name="units">The length in units of 1/96 inch.</param>
        /// <param name="dpi">The resolution in pixels per inch; it must be greater than zero.</param>
        /// <returns>The length in pixels (not rounded).</returns>
        /// <exception cref="ArgumentException"><paramref name="dpi"/> is zero, negative or not a number.</exception>
        public static float ToPixels(float units, float dpi)
        {
            CheckDpi(dpi, nameof(dpi));
            return units * dpi / UnitsPerInch;
        }

        /// <summary>Gets the width of an image in device-independent units: its pixel width at its horizontal resolution.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The width in units of 1/96 inch.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
        public static float GetWidthInUnits(this Image image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            return ToUnits(image.Width, image.HorizontalResolution);
        }

        /// <summary>Gets the height of an image in device-independent units: its pixel height at its vertical resolution.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The height in units of 1/96 inch.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
        public static float GetHeightInUnits(this Image image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            return ToUnits(image.Height, image.VerticalResolution);
        }

        /// <summary>Gets the size of an image in device-independent units.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The size in units of 1/96 inch.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
        public static SizeF GetSizeInUnits(this Image image)
            => new SizeF(GetWidthInUnits(image), GetHeightInUnits(image));

        /// <summary>
        /// Creates a bitmap of a given size in device-independent units at a resolution; its pixel size is the size in units times the resolution over 96, rounded to
        /// whole pixels (at least one).
        /// </summary>
        /// <param name="widthInUnits">The width in units of 1/96 inch.</param>
        /// <param name="heightInUnits">The height in units of 1/96 inch.</param>
        /// <param name="dpi">The resolution in pixels per inch, for both directions.</param>
        /// <returns>A new bitmap whose resolution is set to <paramref name="dpi"/>.</returns>
        /// <exception cref="ArgumentException">A size is not greater than zero, or <paramref name="dpi"/> is zero, negative or not a number.</exception>
        public static Bitmap CreateBitmap(float widthInUnits, float heightInUnits, float dpi)
        {
            CheckDpi(dpi, nameof(dpi));
            if (!(widthInUnits > 0f) || !(heightInUnits > 0f))
                throw new ArgumentException("The size must be greater than zero.");
            int width = Math.Max(1, (int)Math.Round(ToPixels(widthInUnits, dpi), MidpointRounding.AwayFromZero));
            int height = Math.Max(1, (int)Math.Round(ToPixels(heightInUnits, dpi), MidpointRounding.AwayFromZero));
            var bitmap = new Bitmap(width, height);
            bitmap.SetResolution(dpi, dpi);
            return bitmap;
        }

        /// <summary>
        /// Scales a graphics object so that one unit of its coordinates is 1/96 inch on the resolution of its target: the coordinates of every call after
        /// this are device-independent units. The scale is applied to the world transform that is already set.
        /// </summary>
        /// <param name="graphics">The graphics object.</param>
        /// <exception cref="ArgumentNullException"><paramref name="graphics"/> is null.</exception>
        public static void UseDeviceIndependentUnits(this Graphics graphics)
        {
            if (graphics == null) throw new ArgumentNullException(nameof(graphics));
            graphics.ScaleTransform(graphics.DpiX / UnitsPerInch, graphics.DpiY / UnitsPerInch);
        }

        /// <summary>
        /// Scales a graphics object so that one unit of its coordinates is 1/96 inch on a target of the given resolution, whatever resolution the target reports.
        /// </summary>
        /// <param name="graphics">The graphics object.</param>
        /// <param name="dpi">The resolution of the target in pixels per inch, for both directions.</param>
        /// <exception cref="ArgumentNullException"><paramref name="graphics"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="dpi"/> is zero, negative or not a number.</exception>
        public static void UseDeviceIndependentUnits(this Graphics graphics, float dpi)
        {
            if (graphics == null) throw new ArgumentNullException(nameof(graphics));
            CheckDpi(dpi, nameof(dpi));
            graphics.ScaleTransform(dpi / UnitsPerInch, dpi / UnitsPerInch);
        }

        private static void CheckDpi(float dpi, string name)
        {
            if (!(dpi > 0f) || float.IsInfinity(dpi))
                throw new ArgumentException("The resolution must be greater than zero.", name);
        }
    }
}
