using DRIT.Drawing.Colors;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Stores color and position information for gradient interpolation.
    /// </summary>
    public sealed class ColorBlend
    {
        /// <summary>
        /// Initializes a new <see cref="ColorBlend"/> with one color and one position, as System.Drawing does.
        /// </summary>
        public ColorBlend()
        {
            Colors    = new Color[1];
            Positions = new float[1];
        }

        /// <summary>
        /// Initializes a new <see cref="ColorBlend"/> with the specified number of colors.
        /// </summary>
        /// <param name="count">The number of colors and positions.</param>
        public ColorBlend(int count)
        {
            Colors    = new Color[count];
            Positions = new float[count];
        }

        /// <summary>
        /// Gets or sets the array of colors for gradient interpolation.
        /// </summary>
        public Color[]  Colors    { get; set; }

        /// <summary>
        /// Gets or sets the array of positions corresponding to each color.
        /// </summary>
        public float[]  Positions { get; set; }

        /// <summary>Checks the rules GDI+ applies when a color blend is assigned to a brush.</summary>
        internal void ValidateForBrush()
        {
            if (Colors == null || Positions == null || Colors.Length != Positions.Length)
                throw new System.ArgumentException("The colors and positions of a color blend must have the same length.");
            if (Colors.Length < 2)
                throw new System.ArgumentException("A color blend needs at least two colors.");
            if (Positions[0] != 0f || Positions[Positions.Length - 1] != 1f)
                throw new System.ArgumentException("The first position of a color blend must be 0 and the last 1.");
        }
    }
}
