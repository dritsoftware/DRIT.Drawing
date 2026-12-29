namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Specifies the alignment of a <see cref="DRIT.Drawing.Pens.Pen"/> relative to the stroke outline.
    /// </summary>
    public enum PenAlignment
    {
        /// <summary>
        /// The pen stroke is centered on the outline.
        /// </summary>
        Center = 0,

        /// <summary>
        /// The pen stroke is inset from the outline.
        /// </summary>
        Inset  = 1,

        /// <summary>The pen is centered on the outline; GDI+ treats this like <see cref="Center"/> for most shapes.</summary>
        Outset = 2,

        /// <summary>The pen is positioned to the left of the outline; GDI+ treats this like <see cref="Center"/> for most shapes.</summary>
        Left   = 3,

        /// <summary>The pen is positioned to the right of the outline; GDI+ treats this like <see cref="Center"/> for most shapes.</summary>
        Right  = 4,
    }
}
