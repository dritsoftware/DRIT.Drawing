namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Stores the blend definition for gradient brushes including position and factor arrays.
    /// </summary>
    public sealed class Blend
    {
        /// <summary>
        /// Initializes a new <see cref="Blend"/> with one factor and one position, as System.Drawing does.
        /// </summary>
        public Blend()
        {
            Factors   = new float[1];
            Positions = new float[1];
        }

        /// <summary>
        /// Initializes a new <see cref="Blend"/> with the specified number of elements.
        /// </summary>
        /// <param name="count">The number of blend positions and factors.</param>
        public Blend(int count)
        {
            Factors   = new float[count];
            Positions = new float[count];
        }

        /// <summary>
        /// Gets or sets the array of blend factors.
        /// </summary>
        public float[] Factors   { get; set; }

        /// <summary>
        /// Gets or sets the array of blend positions.
        /// </summary>
        public float[] Positions { get; set; }

        /// <summary>Checks the rules GDI+ applies when a blend is assigned to a brush.</summary>
        internal void ValidateForBrush()
        {
            if (Factors == null || Positions == null || Factors.Length != Positions.Length)
                throw new System.ArgumentException("The factors and positions of a blend must have the same length.");
            if (Positions.Length >= 2 && (Positions[0] != 0f || Positions[Positions.Length - 1] != 1f))
                throw new System.ArgumentException("The first position of a blend must be 0 and the last 1.");
        }
    }
}
