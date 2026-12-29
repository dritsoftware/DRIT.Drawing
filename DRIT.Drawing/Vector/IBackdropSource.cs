namespace DRIT.Drawing.Vector
{
    /// <summary>
    /// A drawing context whose output cannot blend (a WMF has no alpha) and that therefore needs to know what is already on the page where something translucent is drawn: it
    /// can draw the page as it is so far. A <see cref="Emf.LayerRasterizer"/> in front of such a context rasterizes a layer over that backdrop, so the image it hands over is opaque
    /// and right.
    /// </summary>
    internal interface IBackdropSource
    {
        /// <summary>The number of the scene command that is being replayed (the commands before it are what is on the page).</summary>
        int Position { get; }

        /// <summary>Draws the page as it was before command <paramref name="position"/> onto <paramref name="target"/> (paper white first), in the coordinates of the page.</summary>
        void PaintBackdrop(Graphics target, int position);

        /// <summary>A layer was written as an image (counted with the other parts that were written as bitmaps).</summary>
        void NoteLayerImage();
    }
}
