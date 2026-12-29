using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Defines a rectangular, horizontal, vertical, or crosshatch brush.
    /// </summary>
    /// <remarks>
    /// A <see cref="HatchBrush"/> fills shapes with a hatching pattern defined by
    /// <see cref="HatchStyle"/>, using a foreground and background color.
    /// </remarks>
    public sealed class HatchBrush : Brush
    {
        /// <summary>
        /// Initializes a new <see cref="HatchBrush"/> with the specified hatch style and foreground color.
        /// The background color defaults to black.
        /// </summary>
        /// <param name="hatchStyle">The hatch style enumeration specifying the pattern.</param>
        /// <param name="foreColor">The foreground color.</param>
        public HatchBrush(HatchStyle hatchStyle, Color foreColor)
            : this(hatchStyle, foreColor, Color.Black) { }

        /// <summary>
        /// Initializes a new <see cref="HatchBrush"/> with the specified hatch style, foreground color, and background color.
        /// </summary>
        /// <param name="hatchStyle">The hatch style enumeration specifying the pattern.</param>
        /// <param name="foreColor">The foreground color.</param>
        /// <param name="backColor">The background color.</param>
        /// <exception cref="System.ArgumentException"><paramref name="hatchStyle"/> is not a defined hatch style.</exception>
        public HatchBrush(HatchStyle hatchStyle, Color foreColor, Color backColor)
        {
            if (hatchStyle < HatchStyle.Min || hatchStyle > HatchStyle.SolidDiamond)
                throw new System.ArgumentException("The hatch style is not valid.", nameof(hatchStyle));
            HatchStyle       = hatchStyle;
            ForegroundColor  = foreColor;
            BackgroundColor  = backColor;
        }

        /// <summary>
        /// Gets the hatch style of this brush.
        /// </summary>
        public HatchStyle HatchStyle      { get; }

        /// <summary>
        /// Gets the foreground color of this brush.
        /// </summary>
        public Color      ForegroundColor { get; }

        /// <summary>
        /// Gets the background color of this brush.
        /// </summary>
        public Color      BackgroundColor { get; }

        /// <summary>
        /// Creates an exact copy of this <see cref="HatchBrush"/>.
        /// </summary>
        /// <returns>A new <see cref="HatchBrush"/> with the same properties.</returns>
        public override Brush Clone()
            => new HatchBrush(HatchStyle, ForegroundColor, BackgroundColor) { PatternOffset = PatternOffset, SampleScale = SampleScale };

        /// <summary>
        /// Added to the device pixel to give the cell of the pattern: minus the rendering origin of the surface (and plus where a scratch bitmap sits in the device, when the
        /// fill is made in one). A hatch is a pattern of device pixels; it does not follow the transformation of the shape.
        /// </summary>
        internal Point PatternOffset { get; set; }

        /// <summary>How many sampled pixels make one device pixel (2 while an anti-aliased fill is made at twice the resolution), so that every device pixel has one colour of the pattern.</summary>
        internal int SampleScale { get; set; } = 1;

        /// <summary>A copy that samples the pattern for a scratch bitmap of <paramref name="scale"/> times the resolution, whose pixel (0, 0) is the device pixel <paramref name="deviceOrigin"/>.</summary>
        internal HatchBrush ForScratch(int scale, Point deviceOrigin)
            => new HatchBrush(HatchStyle, ForegroundColor, BackgroundColor)
            {
                SampleScale = scale,
                PatternOffset = new Point(PatternOffset.X + deviceOrigin.X, PatternOffset.Y + deviceOrigin.Y),
            };
    }
}
