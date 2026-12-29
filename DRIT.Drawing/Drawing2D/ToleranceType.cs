namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// How a tolerance is measured, as in WPF's <c>ToleranceType</c>: in the units of the path, or as a fraction of its size.
    /// </summary>
    public enum ToleranceType
    {
        /// <summary>The tolerance is a distance in the units of the path.</summary>
        Absolute = 0,

        /// <summary>
        /// The tolerance is a fraction of the size of the path: the larger side of its bounds (<see cref="GraphicsPath.GetTightBounds()"/>). A relative
        /// tolerance of 0.01 for a path 200 units wide is 2 units. (This is what WPF does: its flattening and hit radius for 0.01 on a 100 by 40
        /// rectangle were 1 unit.)
        /// </summary>
        Relative = 1,
    }
}
