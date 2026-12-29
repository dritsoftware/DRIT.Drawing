using DRIT.Drawing.Colors;
using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Defines an array of colors that make up a color palette.
    /// </summary>
    public sealed class ColorPalette
    {
        /// <summary>
        /// Gets or sets the array of colors in the palette.
        /// </summary>
        public Color[] Entries { get; set; }

        /// <summary>
        /// Gets or sets the flags for the palette.
        /// </summary>
        public int     Flags   { get; set; }

        /// <summary>
        /// Initializes a new <see cref="ColorPalette"/> with an empty entries array.
        /// </summary>
        public ColorPalette()
        {
            Entries = Array.Empty<Color>();
        }

        /// <summary>
        /// Initializes a new <see cref="ColorPalette"/> with the specified flags and entries.
        /// </summary>
        /// <param name="flags">The palette flags.</param>
        /// <param name="entries">The color entries for the palette.</param>
        public ColorPalette(int flags, Color[] entries)
        {
            Flags   = flags;
            Entries = entries ?? Array.Empty<Color>();
        }

        // ── Predefined palettes (WPF: BitmapPalettes) ────────────────────────────────

        private const int AlphaFlag = 1, GrayFlag = 2, HalftoneFlag = 4;

        /// <summary>Black and white.</summary>
        public static ColorPalette BlackAndWhite => new ColorPalette(0, StandardPalettes.Gray(2));

        /// <summary>The same two entries as <see cref="BlackAndWhite"/>, as in WPF.</summary>
        public static ColorPalette BlackAndWhiteTransparent => new ColorPalette(AlphaFlag, StandardPalettes.Gray(2));

        /// <summary>Four grays.</summary>
        public static ColorPalette Gray4 => new ColorPalette(GrayFlag, StandardPalettes.Gray(4));

        /// <summary>The same four grays as <see cref="Gray4"/>, as in WPF.</summary>
        public static ColorPalette Gray4Transparent => new ColorPalette(GrayFlag | AlphaFlag, StandardPalettes.Gray(4));

        /// <summary>Sixteen grays.</summary>
        public static ColorPalette Gray16 => new ColorPalette(GrayFlag, StandardPalettes.Gray(16));

        /// <summary>The same sixteen grays as <see cref="Gray16"/>, as in WPF.</summary>
        public static ColorPalette Gray16Transparent => new ColorPalette(GrayFlag | AlphaFlag, StandardPalettes.Gray(16));

        /// <summary>All 256 grays.</summary>
        public static ColorPalette Gray256 => new ColorPalette(GrayFlag, StandardPalettes.Gray(256));

        /// <summary>The same 256 grays as <see cref="Gray256"/>, as in WPF.</summary>
        public static ColorPalette Gray256Transparent => new ColorPalette(GrayFlag | AlphaFlag, StandardPalettes.Gray(256));

        /// <summary>The halftone palette built on 2 levels per channel, 16 entries (the entries of WPF's <c>BitmapPalettes.Halftone8</c>).</summary>
        public static ColorPalette Halftone8 => Halftone(8, false);

        /// <summary><see cref="Halftone8"/> and a transparent entry (17 entries).</summary>
        public static ColorPalette Halftone8Transparent => Halftone(8, true);

        /// <summary>The halftone palette built on 3 levels per channel, 28 entries.</summary>
        public static ColorPalette Halftone27 => Halftone(27, false);

        /// <summary><see cref="Halftone27"/> and a transparent entry (29 entries).</summary>
        public static ColorPalette Halftone27Transparent => Halftone(27, true);

        /// <summary>The halftone palette built on 4 levels per channel, 72 entries.</summary>
        public static ColorPalette Halftone64 => Halftone(64, false);

        /// <summary><see cref="Halftone64"/> and a transparent entry (73 entries).</summary>
        public static ColorPalette Halftone64Transparent => Halftone(64, true);

        /// <summary>The halftone palette built on 5 levels per channel, 126 entries.</summary>
        public static ColorPalette Halftone125 => Halftone(125, false);

        /// <summary><see cref="Halftone125"/> and a transparent entry (127 entries).</summary>
        public static ColorPalette Halftone125Transparent => Halftone(125, true);

        /// <summary>The halftone palette built on 6 levels per channel, 224 entries; the same colors as <see cref="WebPalette"/>.</summary>
        public static ColorPalette Halftone216 => Halftone(216, false);

        /// <summary><see cref="Halftone216"/> and a transparent entry (225 entries).</summary>
        public static ColorPalette Halftone216Transparent => Halftone(216, true);

        /// <summary>The 252-entry halftone palette.</summary>
        public static ColorPalette Halftone252 => Halftone(252, false);

        /// <summary><see cref="Halftone252"/> and a transparent entry (253 entries).</summary>
        public static ColorPalette Halftone252Transparent => Halftone(252, true);

        /// <summary>The 256-color halftone palette.</summary>
        public static ColorPalette Halftone256 => Halftone(256, false);

        /// <summary><see cref="Halftone256"/> with its last entry replaced by a transparent one (256 entries).</summary>
        public static ColorPalette Halftone256Transparent => Halftone(256, true);

        /// <summary>The web-safe palette, 224 entries.</summary>
        public static ColorPalette WebPalette => Halftone(216, false);

        /// <summary><see cref="WebPalette"/> and a transparent entry (225 entries).</summary>
        public static ColorPalette WebPaletteTransparent => Halftone(216, true);

        private static ColorPalette Halftone(int kind, bool transparent)
            => new ColorPalette(HalftoneFlag | (transparent ? AlphaFlag : 0), StandardPalettes.Halftone(kind, transparent));
    }
}
