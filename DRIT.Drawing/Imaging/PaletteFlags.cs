using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Specifies the type of colour data in a <see cref="ColorPalette"/> (the value of <see cref="ColorPalette.Flags"/>).
    /// </summary>
    [Flags]
    public enum PaletteFlags
    {
        /// <summary>At least one entry has an alpha value other than 255.</summary>
        HasAlpha = 0x0001,

        /// <summary>The colours are gray shades.</summary>
        GrayScale = 0x0002,

        /// <summary>The colours are the halftone palette.</summary>
        Halftone = 0x0004,
    }
}
