using DRIT.Drawing.Colors;

namespace DRIT.Drawing.Brushes
{
    /// <summary>
    /// Defines a brush of a single color.
    /// </summary>
    /// <remarks>
    /// A <see cref="SolidBrush"/> is the simplest brush that fills shapes with a solid color.
    /// It is commonly used for drawing filled rectangles, ellipses, and other shapes.
    /// </remarks>
    public sealed class SolidBrush : Brush
    {
        private Color _color;

        /// <summary>
        /// Initializes a new <see cref="SolidBrush"/> object of the specified color.
        /// </summary>
        /// <param name="color">The color of the brush.</param>
        public SolidBrush(Color color)
        {
            _color = color;
        }

        /// <summary>
        /// Gets or sets the color of this brush.
        /// </summary>
        public Color Color
        {
            get
            {
                CheckDisposed();
                return _color;
            }
            set
            {
                CheckDisposed();
                if (_readOnly)
                    throw new System.ArgumentException("Brush is read-only and cannot be modified; use Clone() to get a brush that can.");
                _color = value;
            }
        }

        private bool _readOnly;

        /// <summary>
        /// Gets a value indicating whether this brush is read-only: setting <see cref="Color"/> throws <see cref="System.ArgumentException"/> (as System.Drawing does for
        /// <c>Brushes.Red</c>) and <see cref="Brush.Dispose()"/> does nothing, so the brush may be shared and used from several threads at once, as a frozen WPF brush can.
        /// The brushes of the <see cref="Brushes"/> class are read-only.
        /// </summary>
        public bool IsReadOnly => _readOnly;

        /// <summary>Returns a read-only copy of this brush, or this brush when it is read-only already (WPF: <c>Freeze</c>, on a copy).</summary>
        /// <returns>A brush that cannot be modified or disposed.</returns>
        public SolidBrush AsReadOnly()
        {
            if (_readOnly) return this;
            CheckDisposed();
            return new SolidBrush(_color) { _readOnly = true };
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (_readOnly) return;
            base.Dispose(disposing);
        }

        /// <summary>
        /// Creates an exact copy of this <see cref="SolidBrush"/>.
        /// </summary>
        /// <returns>A new <see cref="SolidBrush"/> with the same color.</returns>
        public override Brush Clone() => new SolidBrush(_color);
    }
}
