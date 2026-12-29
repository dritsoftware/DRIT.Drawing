namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// How one shape lies to another, as <see cref="GraphicsPath.FillContainsWithDetail(GraphicsPath)"/> and
    /// <see cref="GraphicsPath.StrokeContainsWithDetail(Pens.Pen, GraphicsPath)"/> report it. The values are those of WPF's <c>IntersectionDetail</c>.
    /// </summary>
    public enum IntersectionDetail
    {
        /// <summary>The result was not calculated. The methods of this library always calculate it; the value is there for code that carries over a WPF value.</summary>
        NotCalculated = 0,

        /// <summary>The two shapes have no area in common (touching along an edge or at a corner is no overlap).</summary>
        Empty = 1,

        /// <summary>The shape that is asked lies completely inside the other one.</summary>
        FullyInside = 2,

        /// <summary>The shape that is asked completely contains the other one.</summary>
        FullyContains = 3,

        /// <summary>The shapes overlap, or they cover the same area.</summary>
        Intersects = 4,
    }
}
