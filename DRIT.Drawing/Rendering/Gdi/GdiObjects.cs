using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>A pen of the object table of a metafile.</summary>
    internal sealed class GdiPen
    {
        public Color Color = Color.Black;
        /// <summary>Width in logical units; 0 is a one pixel pen.</summary>
        public double Width;
        public bool IsNull;
        /// <summary>PS_SOLID 0, PS_DASH 1, PS_DOT 2, PS_DASHDOT 3, PS_DASHDOTDOT 4, PS_USERSTYLE 7.</summary>
        public int Style;
        public bool Cosmetic;
        /// <summary>An extended pen of the geometric type: its dashes and its width are in logical units.</summary>
        public bool Geometric;
        public bool InsideFrame;
        /// <summary>PS_ENDCAP_ROUND 0, SQUARE 0x100, FLAT 0x200.</summary>
        public int EndCap;
        /// <summary>PS_JOIN_ROUND 0, BEVEL 0x1000, MITER 0x2000.</summary>
        public int Join;
        public double[]? UserStyle;
        /// <summary>The brush of a pen made by ExtCreatePen with a pattern or a hatch: drawn as its colour for now.</summary>
        public Bitmap? Pattern;
    }

    /// <summary>A brush of the object table of a metafile.</summary>
    internal sealed class GdiBrush
    {
        public Color Color = Color.White;
        public bool IsNull;
        /// <summary>-1 for none; else HS_HORIZONTAL 0, HS_VERTICAL 1, HS_FDIAGONAL 2, HS_BDIAGONAL 3, HS_CROSS 4, HS_DIAGCROSS 5.</summary>
        public int Hatch = -1;
        /// <summary>A pattern of one bit per pixel: its black pixels take the text colour and its white pixels the background colour of the DC that fills with it.</summary>
        public bool Mono;
        public Bitmap? Pattern;
    }

    /// <summary>A font of the object table of a metafile.</summary>
    internal sealed class GdiFont
    {
        public string Family = "Arial";
        /// <summary>lfHeight in logical units: negative is the height of the em, positive the height of the cell.</summary>
        public double Height = -12;
        public double Width;
        /// <summary>Escapement in tenths of a degree, counter-clockwise.</summary>
        public int Escapement;
        public int Orientation;
        public int Weight = 400;
        public bool Italic;
        public bool Underline;
        public bool StrikeOut;
        public int CharSet;
        public int PitchAndFamily;
    }

    /// <summary>A region of the object table: rectangles in logical units.</summary>
    internal sealed class GdiRegion
    {
        public readonly System.Collections.Generic.List<(double Left, double Top, double Right, double Bottom)> Rectangles
            = new System.Collections.Generic.List<(double, double, double, double)>();
    }
}
