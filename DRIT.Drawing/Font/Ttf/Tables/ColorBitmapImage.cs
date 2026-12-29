namespace DRIT.Drawing.Font.Ttf.Tables
{
    /// <summary>A bitmap image of a glyph from a colour bitmap font ("CBDT" or "sbix"): the encoded image and where it sits.</summary>
    internal sealed class ColorBitmapImage
    {
        internal ColorBitmapImage(byte[] data, int left, int bottom, int ppem)
        {
            Data = data;
            Left = left;
            Bottom = bottom;
            Ppem = ppem;
        }

        /// <summary>The encoded image (PNG, JPEG or TIFF).</summary>
        internal byte[] Data { get; }

        /// <summary>The distance from the origin of the glyph to the left edge of the image, in pixels of the strike (to the right is positive).</summary>
        internal int Left { get; }

        /// <summary>The distance from the baseline to the bottom edge of the image, in pixels of the strike (up is positive).</summary>
        internal int Bottom { get; }

        /// <summary>The size of the em the image was made for, in pixels.</summary>
        internal int Ppem { get; }
    }
}
