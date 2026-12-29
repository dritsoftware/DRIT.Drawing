namespace DRIT.Drawing.Drawing2D
{
    /// <summary>Specifies the type of warp transformation applied in a <see cref="GraphicsPath.Warp(Geometry.PointF[], Geometry.RectangleF, Matrix, WarpMode, float)"/> call.</summary>
    public enum WarpMode
    {
        /// <summary>A perspective warp: straight lines stay straight, parallel lines may converge.</summary>
        Perspective = 0,

        /// <summary>A bilinear warp: the sides of the source rectangle become straight sides of the destination quadrilateral and lines may bend.</summary>
        Bilinear = 1,
    }
}
