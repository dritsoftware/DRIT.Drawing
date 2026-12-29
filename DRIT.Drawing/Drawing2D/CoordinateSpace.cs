namespace DRIT.Drawing.Drawing2D
{
    /// <summary>Specifies the system of coordinates used by <c>Graphics.TransformPoints</c>.</summary>
    public enum CoordinateSpace
    {
        /// <summary>World coordinates: the coordinates of drawing calls, before the world transform.</summary>
        World = 0,

        /// <summary>Page coordinates: after the world transform, in the page unit.</summary>
        Page = 1,

        /// <summary>Device coordinates: pixels of the target.</summary>
        Device = 2,
    }
}
