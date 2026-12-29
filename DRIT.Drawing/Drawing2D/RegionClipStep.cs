namespace DRIT.Drawing.Drawing2D
{
    /// <summary>What a <see cref="RegionClipStep"/> does with its shape.</summary>
    public enum RegionClipOperation
    {
        /// <summary>Only what is inside the shape stays visible.</summary>
        Intersect = 0,

        /// <summary>What is inside the shape is cut out.</summary>
        Exclude = 1,
    }

    /// <summary>
    /// One step of the clip that a <see cref="Region"/> describes: a shape that is intersected with the area that is still visible, or cut out of it.
    /// </summary>
    /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
    public sealed class RegionClipStep
    {
        internal RegionClipStep(RegionClipOperation operation, GraphicsPath shape)
        {
            Operation = operation;
            Shape = shape;
        }

        /// <summary>Gets what the step does with its <see cref="Shape"/>.</summary>
        public RegionClipOperation Operation { get; }

        /// <summary>
        /// Gets the shape, in the coordinates of the region. A rectangle is a closed path of four points. A shape without points is empty: intersecting with it leaves nothing visible,
        /// and cutting it out changes nothing. The fill mode of the path tells which of its points are inside.
        /// </summary>
        public GraphicsPath Shape { get; }
    }
}
