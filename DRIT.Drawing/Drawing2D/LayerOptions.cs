using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// How a layer is composited when it ends (<see cref="Graphics.BeginLayer"/>, <see cref="Graphics.EndLayer"/>): everything drawn into the layer is first put
    /// together as one object, and that object is then drawn onto what is below it with <see cref="Opacity"/> and the alpha of <see cref="OpacityMask"/>.
    /// This is what "the opacity of a group" means, and it differs from drawing each shape with that opacity: where two shapes of a layer overlap the overlap is
    /// not darker.
    /// </summary>
    public sealed class LayerOptions
    {
        private float _opacity = 1f;

        /// <summary>The opacity of the layer as a whole, 0 (invisible) to 1 (as drawn). Values outside 0..1 are clamped; <see cref="float.NaN"/> is 1. The default is 1.</summary>
        public float Opacity
        {
            get => _opacity;
            set => _opacity = float.IsNaN(value) ? 1f : value < 0f ? 0f : value > 1f ? 1f : value;
        }

        /// <summary>
        /// A brush whose alpha scales the layer, pixel by pixel (its colour is not used): where the brush is transparent the layer is invisible. The brush is defined in
        /// the coordinate system that is current when the layer begins (the world transform of the <see cref="Graphics"/> at <see cref="Graphics.BeginLayer"/>) and
        /// covers the whole surface, as a brush that fills an infinite area does. <see langword="null"/> (the default) means no mask.
        /// </summary>
        public Brush? OpacityMask { get; set; }

        /// <summary>
        /// An optional hint, in the coordinate system that is current when the layer begins: the area that the layer's content can change. A bitmap surface sizes its
        /// off-screen buffer by it (and by the clip and the surface), so a small layer on a big page costs little. Content outside the bounds may be cut off.
        /// <see langword="null"/> (the default) means the whole visible area.
        /// </summary>
        public RectangleF? Bounds { get; set; }

        /// <summary>True when the layer changes nothing about how its content is drawn: opacity 1 and no mask.</summary>
        public bool IsTransparent => _opacity >= 1f && OpacityMask == null;

        /// <summary>A copy that does not share the mask brush.</summary>
        public LayerOptions Clone() => new LayerOptions
        {
            _opacity = _opacity,
            OpacityMask = OpacityMask?.Clone(),
            Bounds = Bounds,
        };
    }
}
