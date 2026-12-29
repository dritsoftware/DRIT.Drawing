namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Specifies the unit of measurement for metafile frames.
    /// </summary>
    public enum MetafileFrameUnit
    {
        /// <summary>
        /// Pixel units.
        /// </summary>
        Pixel = 2,

        /// <summary>
        /// Point units (1/72 inch).
        /// </summary>
        Point = 3,

        /// <summary>
        /// Inch units.
        /// </summary>
        Inch = 4,

        /// <summary>
        /// Document units (1/300 inch).
        /// </summary>
        Document = 5,

        /// <summary>
        /// Millimeter units.
        /// </summary>
        Millimeter = 6,

        /// <summary>
        /// GDI-compatible units.
        /// </summary>
        GdiCompatible = 7,
    }
}
