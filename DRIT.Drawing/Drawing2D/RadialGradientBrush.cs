using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Defines a brush that blends colors outward from a point inside an ellipse to the ellipse's edge.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gradient is described by an ellipse (<see cref="Center"/>, <see cref="RadiusX"/> and <see cref="RadiusY"/>) and a <see cref="GradientOrigin"/>: the first color
    /// is at the origin, the last color on the edge of the ellipse, and the colors in between lie on the ellipses that shrink from the edge to the origin. When the
    /// origin is not the center, the colors bunch up on the side the origin has moved to. This is the model of SVG's <c>radialGradient</c> and of WPF's
    /// <c>RadialGradientBrush</c>; <see cref="PathGradientBrush"/> remains the GDI+ brush that blends from a center color to the border of an arbitrary path.
    /// </para>
    /// <para>
    /// Outside the ellipse the behavior follows <see cref="WrapMode"/>: <see cref="WrapMode.Clamp"/> continues the last color (WPF's <c>Pad</c>),
    /// <see cref="WrapMode.Tile"/> repeats the gradient (<c>Repeat</c>) and the flip modes mirror it on every second ring (<c>Reflect</c>). An origin outside the
    /// ellipse is allowed, as in WPF: a point takes its color from where the line from the origin through the point leaves the ellipse, and the points whose line
    /// misses the ellipse keep the last color.
    /// </para>
    /// </remarks>
    public sealed class RadialGradientBrush : Brush
    {
        private PointF _center;
        private PointF? _origin;
        private float _radiusX;
        private float _radiusY;
        private ColorBlend _colors;
        private WrapMode _wrapMode = WrapMode.Clamp;
        private Matrix _transform = new Matrix();

        /// <summary>Initializes a brush with two colors.</summary>
        /// <param name="center">The center of the ellipse.</param>
        /// <param name="radiusX">The horizontal radius of the ellipse; it must be greater than zero.</param>
        /// <param name="radiusY">The vertical radius of the ellipse; it must be greater than zero.</param>
        /// <param name="centerColor">The color at the <see cref="GradientOrigin"/>.</param>
        /// <param name="edgeColor">The color on the edge of the ellipse.</param>
        /// <exception cref="ArgumentOutOfRangeException">A radius is zero, negative or not a number.</exception>
        public RadialGradientBrush(PointF center, float radiusX, float radiusY, Color centerColor, Color edgeColor)
            : this(center, radiusX, radiusY, new ColorBlend(2) { Colors = new[] { centerColor, edgeColor }, Positions = new[] { 0f, 1f } })
        {
        }

        /// <summary>Initializes a brush with several color stops.</summary>
        /// <param name="center">The center of the ellipse.</param>
        /// <param name="radiusX">The horizontal radius of the ellipse; it must be greater than zero.</param>
        /// <param name="radiusY">The vertical radius of the ellipse; it must be greater than zero.</param>
        /// <param name="stops">
        /// The colors and their positions, from 0 at the origin to 1 on the edge, in ascending order. At least two are needed. A first position above 0 keeps the first
        /// color up to it, a last position below 1 keeps the last color from it, as the stops of a WPF gradient do.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="stops"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="stops"/> is not a valid list of stops.</exception>
        /// <exception cref="ArgumentOutOfRangeException">A radius is zero, negative or not a number.</exception>
        public RadialGradientBrush(PointF center, float radiusX, float radiusY, ColorBlend stops)
        {
            CheckRadius(radiusX, nameof(radiusX));
            CheckRadius(radiusY, nameof(radiusY));
            _center = center;
            _radiusX = radiusX;
            _radiusY = radiusY;
            _colors = CopyStops(stops);
        }

        /// <summary>Gets or sets the center of the ellipse.</summary>
        /// <remarks>While <see cref="GradientOrigin"/> has not been set, it follows the center.</remarks>
        public PointF Center
        {
            get { CheckDisposed(); return _center; }
            set { CheckDisposed(); _center = value; }
        }

        /// <summary>Gets or sets the point where the first color is. It defaults to <see cref="Center"/>.</summary>
        public PointF GradientOrigin
        {
            get { CheckDisposed(); return _origin ?? _center; }
            set { CheckDisposed(); _origin = value; }
        }

        /// <summary>Gets or sets the horizontal radius of the ellipse.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is zero, negative or not a number.</exception>
        public float RadiusX
        {
            get { CheckDisposed(); return _radiusX; }
            set { CheckDisposed(); CheckRadius(value, nameof(value)); _radiusX = value; }
        }

        /// <summary>Gets or sets the vertical radius of the ellipse.</summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is zero, negative or not a number.</exception>
        public float RadiusY
        {
            get { CheckDisposed(); return _radiusY; }
            set { CheckDisposed(); CheckRadius(value, nameof(value)); _radiusY = value; }
        }

        /// <summary>Gets or sets what happens outside the ellipse. The default is <see cref="WrapMode.Clamp"/>.</summary>
        public WrapMode WrapMode
        {
            get { CheckDisposed(); return _wrapMode; }
            set { CheckDisposed(); _wrapMode = value; }
        }

        /// <summary>Gets or sets the colors and their positions from the origin (0) to the edge (1).</summary>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">The value is not a valid list of stops (see the constructor).</exception>
        public ColorBlend InterpolationColors
        {
            get { CheckDisposed(); return CopyStops(_colors); }
            set { CheckDisposed(); _colors = CopyStops(value); }
        }

        /// <summary>Gets or sets the transformation that maps the brush to the drawing; it is applied to the ellipse and the origin.</summary>
        public Matrix Transform
        {
            get { CheckDisposed(); return _transform; }
            set { CheckDisposed(); _transform = value ?? new Matrix(); }
        }

        /// <summary>Resets the transformation to the identity.</summary>
        public void ResetTransform() { CheckDisposed(); _transform.Reset(); }

        /// <summary>Multiplies the transformation by a matrix.</summary>
        /// <param name="matrix">The matrix to multiply by.</param>
        /// <param name="order">Whether the matrix goes before or after the current transformation.</param>
        public void MultiplyTransform(Matrix matrix, MatrixOrder order = MatrixOrder.Prepend) { CheckDisposed(); _transform.Multiply(matrix, order); }

        /// <summary>Rotates the brush, in degrees.</summary>
        /// <param name="angle">The angle in degrees.</param>
        /// <param name="order">Whether the rotation goes before or after the current transformation.</param>
        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend) { CheckDisposed(); _transform.Rotate(angle, order); }

        /// <summary>Scales the brush.</summary>
        /// <param name="sx">The horizontal factor.</param>
        /// <param name="sy">The vertical factor.</param>
        /// <param name="order">Whether the scaling goes before or after the current transformation.</param>
        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend) { CheckDisposed(); _transform.Scale(sx, sy, order); }

        /// <summary>Moves the brush.</summary>
        /// <param name="dx">The horizontal offset.</param>
        /// <param name="dy">The vertical offset.</param>
        /// <param name="order">Whether the translation goes before or after the current transformation.</param>
        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend) { CheckDisposed(); _transform.Translate(dx, dy, order); }

        /// <summary>
        /// Creates a gradient whose center, origin and radii are given relative to a bounding box, where (0, 0) is its upper-left corner and (1, 1) its lower-right corner
        /// (WPF's <c>BrushMappingMode.RelativeToBoundingBox</c>, whose default is a circle of radius 0.5 around (0.5, 0.5)). The values are resolved against
        /// <paramref name="bounds"/> once, so the result is an ordinary brush for that box.
        /// </summary>
        /// <param name="center">The center in unit coordinates of the box, for example (0.5, 0.5).</param>
        /// <param name="gradientOrigin">The origin in unit coordinates of the box.</param>
        /// <param name="radiusX">The horizontal radius as a fraction of the box's width, for example 0.5.</param>
        /// <param name="radiusY">The vertical radius as a fraction of the box's height, for example 0.5.</param>
        /// <param name="colors">The colors and their positions (0 at the origin, 1 on the edge), like the stops of a WPF gradient.</param>
        /// <param name="bounds">The bounding box of the shape the brush will fill. It must not be empty.</param>
        /// <returns>A new brush; create one per shape.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="colors"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">The bounds are empty, a radius is not greater than zero or the stops are not valid.</exception>
        public static RadialGradientBrush CreateRelative(PointF center, PointF gradientOrigin, float radiusX, float radiusY, ColorBlend colors, RectangleF bounds)
        {
            if (!(bounds.Width > 0f) || !(bounds.Height > 0f))
                throw new ArgumentException("The bounds must have a width and a height greater than zero.", nameof(bounds));
            if (!(radiusX > 0f)) throw new ArgumentOutOfRangeException(nameof(radiusX));
            if (!(radiusY > 0f)) throw new ArgumentOutOfRangeException(nameof(radiusY));

            PointF Resolve(PointF p) => new PointF(bounds.X + p.X * bounds.Width, bounds.Y + p.Y * bounds.Height);
            return new RadialGradientBrush(Resolve(center), radiusX * bounds.Width, radiusY * bounds.Height, colors)
            {
                GradientOrigin = Resolve(gradientOrigin),
            };
        }

        /// <summary>
        /// Creates a two-color gradient relative to a bounding box with the center in the middle of the box and the origin at the center: WPF's
        /// <c>new RadialGradientBrush(centerColor, edgeColor)</c>.
        /// </summary>
        /// <param name="centerColor">The color at the center.</param>
        /// <param name="edgeColor">The color on the edge of the ellipse, which touches the sides of the box.</param>
        /// <param name="bounds">The bounding box of the shape the brush will fill. It must not be empty.</param>
        /// <returns>A new brush.</returns>
        /// <exception cref="ArgumentException">The bounds are empty.</exception>
        public static RadialGradientBrush CreateRelative(Color centerColor, Color edgeColor, RectangleF bounds)
            => CreateRelative(new PointF(0.5f, 0.5f), new PointF(0.5f, 0.5f), 0.5f, 0.5f,
                new ColorBlend(2) { Colors = new[] { centerColor, edgeColor }, Positions = new[] { 0f, 1f } }, bounds);

        /// <summary>Creates an exact copy of this brush.</summary>
        /// <returns>A new <see cref="RadialGradientBrush"/>.</returns>
        public override Brush Clone()
        {
            CheckDisposed();
            var clone = new RadialGradientBrush(_center, _radiusX, _radiusY, _colors)
            {
                _origin = _origin,
                _wrapMode = _wrapMode,
                _transform = _transform.Clone(),
            };
            return clone;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _transform.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>A text that identifies the geometry and colors, to share definitions between equal brushes.</summary>
        internal string CacheKey()
        {
            var sb = new System.Text.StringBuilder();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            PointF o = GradientOrigin;
            sb.Append(_center.X.ToString("R", inv)).Append(',').Append(_center.Y.ToString("R", inv)).Append(';')
              .Append(o.X.ToString("R", inv)).Append(',').Append(o.Y.ToString("R", inv)).Append(';')
              .Append(_radiusX.ToString("R", inv)).Append(',').Append(_radiusY.ToString("R", inv)).Append(';')
              .Append((int)_wrapMode).Append(';');
            for (int i = 0; i < _colors.Colors.Length; i++)
                sb.Append(_colors.Positions[i].ToString("R", inv)).Append(':').Append(_colors.Colors[i].ToArgb().ToString("X8")).Append(',');
            foreach (float e in _transform.Elements)
                sb.Append(e.ToString("R", inv)).Append(',');
            return sb.ToString();
        }

        private static void CheckRadius(float radius, string name)
        {
            if (!(radius > 0f) || float.IsInfinity(radius))
                throw new ArgumentOutOfRangeException(name, "A radius must be a finite number greater than zero.");
        }

        private static ColorBlend CopyStops(ColorBlend? stops)
        {
            if (stops == null) throw new ArgumentNullException(nameof(stops));
            if (stops.Colors == null || stops.Positions == null || stops.Colors.Length < 2)
                throw new ArgumentException("A radial gradient needs at least two color stops.", nameof(stops));
            if (stops.Colors.Length != stops.Positions.Length)
                throw new ArgumentException("The stops need as many positions as colors.", nameof(stops));
            float previous = 0f;
            for (int i = 0; i < stops.Positions.Length; i++)
            {
                float p = stops.Positions[i];
                if (!(p >= 0f && p <= 1f) || p < previous)
                    throw new ArgumentException("The stop positions must be between 0 and 1 and in ascending order.", nameof(stops));
                previous = p;
            }
            return new ColorBlend(stops.Colors.Length)
            {
                Colors = (Color[])stops.Colors.Clone(),
                Positions = (float[])stops.Positions.Clone(),
            };
        }
    }
}
