namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Specifies the flags for color matrix operations.
    /// </summary>
    public enum ColorMatrixFlag
    {
        /// <summary>
        /// Default color matrix behavior.
        /// </summary>
        Default   = 0,

        /// <summary>
        /// Skip grayscale colors.
        /// </summary>
        SkipGrays = 1,

        /// <summary>
        /// Use the separate gray matrix for gray shades.
        /// </summary>
        AltGrays  = 2,
    }
}
