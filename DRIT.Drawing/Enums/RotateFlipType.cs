namespace DRIT.Drawing.Enums
{
    /// <summary>
    /// Specifies the type of rotation and/or flipping to apply to an image.
    /// </summary>
    public enum RotateFlipType
    {
        /// <summary>
        /// No rotation and no flipping.
        /// </summary>
        RotateNoneFlipNone = 0,

        /// <summary>
        /// 90-degree rotation with no flipping.
        /// </summary>
        Rotate90FlipNone   = 1,

        /// <summary>
        /// 180-degree rotation with no flipping.
        /// </summary>
        Rotate180FlipNone  = 2,

        /// <summary>
        /// 270-degree rotation with no flipping.
        /// </summary>
        Rotate270FlipNone  = 3,

        /// <summary>
        /// No rotation with horizontal flipping.
        /// </summary>
        RotateNoneFlipX    = 4,

        /// <summary>
        /// 90-degree rotation with horizontal flipping.
        /// </summary>
        Rotate90FlipX      = 5,

        /// <summary>
        /// 180-degree rotation with horizontal flipping.
        /// </summary>
        Rotate180FlipX     = 6,

        /// <summary>
        /// 270-degree rotation with horizontal flipping.
        /// </summary>
        Rotate270FlipX     = 7,

        /// <summary>
        /// 180-degree rotation with horizontal and vertical flipping; the same transform as no rotation and no flipping.
        /// </summary>
        Rotate180FlipXY = 0,

        /// <summary>
        /// 270-degree rotation with horizontal and vertical flipping; the same transform as a 90-degree rotation.
        /// </summary>
        Rotate270FlipXY = 1,

        /// <summary>
        /// No rotation with horizontal and vertical flipping; the same transform as a 180-degree rotation.
        /// </summary>
        RotateNoneFlipXY = 2,

        /// <summary>
        /// 90-degree rotation with horizontal and vertical flipping; the same transform as a 270-degree rotation.
        /// </summary>
        Rotate90FlipXY = 3,

        /// <summary>
        /// 180-degree rotation with vertical flipping; the same transform as horizontal flipping.
        /// </summary>
        Rotate180FlipY = 4,

        /// <summary>
        /// 270-degree rotation with vertical flipping; the same transform as a 90-degree rotation with horizontal flipping.
        /// </summary>
        Rotate270FlipY = 5,

        /// <summary>
        /// No rotation with vertical flipping; the same transform as a 180-degree rotation with horizontal flipping.
        /// </summary>
        RotateNoneFlipY = 6,

        /// <summary>
        /// 90-degree rotation with vertical flipping; the same transform as a 270-degree rotation with horizontal flipping.
        /// </summary>
        Rotate90FlipY = 7,
    }
}
