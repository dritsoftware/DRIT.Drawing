using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Rendering
{
    /// <summary>
    /// Represents the state of a <see cref="Graphics"/> object including transform, clipping, and rendering settings.
    /// </summary>
    public sealed class GraphicsState
    {
        internal GraphicsState(
            Matrix transform,
            Region clip,
            GraphicsUnit pageUnit,
            float pageScale,
            SmoothingMode smoothingMode,
            InterpolationMode interpolationMode,
            CompositingMode compositingMode,
            CompositingQuality compositingQuality,
            PixelOffsetMode pixelOffsetMode,
            TextRenderingHint textRenderingHint,
            Point renderingOrigin,
            int textContrast = 4)
        {
            Transform = transform;
            Clip = clip;
            PageUnit = pageUnit;
            PageScale = pageScale;
            SmoothingMode = smoothingMode;
            InterpolationMode = interpolationMode;
            CompositingMode = compositingMode;
            CompositingQuality = compositingQuality;
            PixelOffsetMode = pixelOffsetMode;
            TextRenderingHint = textRenderingHint;
            RenderingOrigin = renderingOrigin;
            TextContrast = textContrast;
        }

        /// <summary>
        /// Gets the transformation matrix.
        /// </summary>
        internal Matrix Transform { get; }

        /// <summary>
        /// Gets the clipping region.
        /// </summary>
        internal Region Clip { get; }

        /// <summary>
        /// Gets the page unit of measure.
        /// </summary>
        internal GraphicsUnit PageUnit { get; }

        /// <summary>
        /// Gets the page scale factor.
        /// </summary>
        internal float PageScale { get; }

        /// <summary>
        /// Gets the smoothing mode.
        /// </summary>
        internal SmoothingMode SmoothingMode { get; }

        /// <summary>
        /// Gets the interpolation mode.
        /// </summary>
        internal InterpolationMode InterpolationMode { get; }

        /// <summary>
        /// Gets the compositing mode.
        /// </summary>
        internal CompositingMode CompositingMode { get; }

        /// <summary>
        /// Gets the compositing quality.
        /// </summary>
        internal CompositingQuality CompositingQuality { get; }

        /// <summary>
        /// Gets the pixel offset mode.
        /// </summary>
        internal PixelOffsetMode PixelOffsetMode { get; }

        /// <summary>
        /// Gets the text rendering hint.
        /// </summary>
        internal TextRenderingHint TextRenderingHint { get; }

        /// <summary>
        /// Gets the rendering origin point.
        /// </summary>
        internal Point RenderingOrigin { get; }

        /// <summary>
        /// Gets the text contrast value.
        /// </summary>
        internal int TextContrast { get; }

        // Where the pixel mask of the clip is kept: restoring the state brings the mask back, so a picture that saves, draws one small thing and restores for every one
        // of thousands of things does not rasterise the whole clip again for each of them.
        internal ClipMaskCache? ClipMaskCache { get; set; }
    }
}
