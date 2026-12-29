using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using System;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Defines a brush that blends two colors along a linear gradient.
    /// </summary>
    /// <remarks>
    /// A <see cref="LinearGradientBrush"/> fills shapes with a gradient that transitions
    /// linearly from a start point to an end point. The gradient can be customized with
    /// <see cref="Blend"/> and <see cref="ColorBlend"/> for non-linear interpolation.
    /// </remarks>
    public sealed class LinearGradientBrush : Brush
    {
        private Color[]    _colors;        // always length 2
        private PointF     _pt1;
        private PointF     _pt2;
        private RectangleF _rectangle;
        private WrapMode   _wrapMode;
        private bool       _gammaCorrection;
        private Blend?     _blend;
        private ColorBlend? _interpolationColors;
        private Matrix     _transform;

        // -----------------------------------------------------------------------
        // Constructors
        // -----------------------------------------------------------------------

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified start and end points and colors.
        /// </summary>
        /// <param name="pt1">The starting point of the gradient.</param>
        /// <param name="pt2">The ending point of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        public LinearGradientBrush(PointF pt1, PointF pt2, Color color1, Color color2)
        {
            _pt1 = pt1;
            _pt2 = pt2;
            _colors    = new[] { color1, color2 };
            _rectangle = new RectangleF(
                Math.Min(pt1.X, pt2.X), Math.Min(pt1.Y, pt2.Y),
                Math.Abs(pt2.X - pt1.X), Math.Abs(pt2.Y - pt1.Y));
            _wrapMode  = WrapMode.Tile;
            _transform = new Matrix();
        }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified start and end points and colors.
        /// </summary>
        /// <param name="pt1">The starting point of the gradient.</param>
        /// <param name="pt2">The ending point of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        public LinearGradientBrush(Point pt1, Point pt2, Color color1, Color color2)
            : this(new PointF(pt1.X, pt1.Y), new PointF(pt2.X, pt2.Y), color1, color2) { }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified rectangle and colors, using a gradient mode.
        /// </summary>
        /// <param name="rect">The rectangle that defines the start and end points of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        /// <param name="mode">The linear gradient mode specifying the direction.</param>
        /// <exception cref="ArgumentException">The width or height of <paramref name="rect"/> is zero.</exception>
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, LinearGradientMode mode)
        {
            ThrowIfEmptyRect(rect);
            _colors    = new[] { color1, color2 };
            _rectangle = rect;
            _wrapMode  = WrapMode.Tile;
            _transform = new Matrix();
            ComputePointsFromMode(rect, mode);
        }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified rectangle and colors, using a gradient mode.
        /// </summary>
        /// <param name="rect">The rectangle that defines the start and end points of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        /// <param name="mode">The linear gradient mode specifying the direction.</param>
        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, LinearGradientMode mode)
            : this(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), color1, color2, mode) { }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified rectangle, colors, and angle.
        /// </summary>
        /// <param name="rect">The rectangle that defines the center of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        /// <param name="angle">The angle of the gradient in degrees.</param>
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, float angle)
            : this(rect, color1, color2, angle, false) { }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified rectangle, colors, angle, and scaleability.
        /// </summary>
        /// <param name="rect">The rectangle that defines the center of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        /// <param name="angle">The angle of the gradient in degrees.</param>
        /// <param name="isAngleScaleable">If <c>true</c>, the angle scales with the shape.</param>
        /// <exception cref="ArgumentException">The width or height of <paramref name="rect"/> is zero.</exception>
        public LinearGradientBrush(RectangleF rect, Color color1, Color color2, float angle, bool isAngleScaleable)
        {
            ThrowIfEmptyRect(rect);
            _colors    = new[] { color1, color2 };
            _rectangle = rect;
            _wrapMode  = WrapMode.Tile;
            _transform = new Matrix();
            ComputePointsFromAngle(rect, angle, isAngleScaleable);
        }

        /// <summary>
        /// Initializes a new <see cref="LinearGradientBrush"/> with the specified rectangle, colors, angle, and scaleability.
        /// </summary>
        /// <param name="rect">The rectangle that defines the center of the gradient.</param>
        /// <param name="color1">The starting color.</param>
        /// <param name="color2">The ending color.</param>
        /// <param name="angle">The angle of the gradient in degrees.</param>
        /// <param name="isAngleScaleable">If <c>true</c>, the angle scales with the shape.</param>
        public LinearGradientBrush(Rectangle rect, Color color1, Color color2, float angle, bool isAngleScaleable)
            : this(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), color1, color2, angle, isAngleScaleable) { }

        // -----------------------------------------------------------------------
        // Properties
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets or sets the starting and ending colors of the gradient.
        /// </summary>
        public Color[] LinearColors
        {
            get => new[] { _colors[0], _colors[1] };
            set
            {
                if (value == null || value.Length < 2)
                    throw new ArgumentException("LinearColors requires at least 2 colours.", nameof(value));
                _colors[0] = value[0];
                _colors[1] = value[1];
            }
        }

        /// <summary>
        /// Gets the rectangle that defines the bounds of this gradient brush.
        /// </summary>
        public RectangleF Rectangle => _rectangle;

        /// <summary>
        /// Gets or sets the transformation matrix for this brush.
        /// </summary>
        public Matrix Transform
        {
            get => _transform;
            set => _transform = value ?? new Matrix();
        }

        /// <summary>
        /// Gets or sets the wrap mode for filling areas outside the gradient.
        /// </summary>
        public WrapMode WrapMode
        {
            get => _wrapMode;
            set => _wrapMode = value;
        }

        /// <summary>
        /// Gets or sets whether gamma correction is enabled for the gradient.
        /// </summary>
        public bool GammaCorrection
        {
            get => _gammaCorrection;
            set => _gammaCorrection = value;
        }

        /// <summary>
        /// Gets or sets the blend factors for custom gradient blending.
        /// </summary>
        /// <exception cref="ArgumentException">The factors and positions differ in length, or the first position is not 0 or the last is not 1.</exception>
        public Blend? Blend
        {
            get => _blend;
            set { value?.ValidateForBrush(); _blend = value; if (value != null) _interpolationColors = null; }
        }

        /// <summary>
        /// Gets or sets the color blend for custom gradient interpolation.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        /// <exception cref="ArgumentException">The blend has fewer than two colors, its colors and positions differ in length, or its first position is not 0 or its last is not 1.</exception>
        public ColorBlend InterpolationColors
        {
            get => _interpolationColors ?? DefaultColorBlend();
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                value.ValidateForBrush();
                SetInterpolationColorsCore(value);
            }
        }

        /// <summary>Assigns stops without validation; imported SVG gradients can start after 0 or end before 1.</summary>
        internal void SetInterpolationColorsCore(ColorBlend value) { _interpolationColors = value; _blend = null; }

        /// <summary>
        /// Creates a gradient whose start and end points are given relative to a bounding box, where (0, 0) is its upper-left corner and (1, 1) its lower-right corner
        /// (WPF's <c>BrushMappingMode.RelativeToBoundingBox</c>). The points are resolved against <paramref name="bounds"/> once, so the result is an ordinary
        /// brush; the color of the end points continues beyond them (<see cref="WrapMode.Clamp"/>), as a WPF gradient pads.
        /// </summary>
        /// <param name="startPoint">The start point of the gradient in unit coordinates of the box, for example (0, 0.5) for the middle of the left edge.</param>
        /// <param name="endPoint">The end point of the gradient in unit coordinates of the box, for example (1, 0.5).</param>
        /// <param name="startColor">The color at the start point.</param>
        /// <param name="endColor">The color at the end point.</param>
        /// <param name="bounds">The bounding box of the shape the brush will fill. It must not be empty.</param>
        /// <returns>A new brush; create one per shape.</returns>
        /// <remarks>
        /// As in WPF, the lines of equal color are perpendicular to the gradient vector in the coordinates of the drawing, not in the unit square: on a box that is not
        /// square, a diagonal gradient is not stretched with the box.
        /// </remarks>
        /// <exception cref="ArgumentException">The bounds have no width or no height, or the two points are the same.</exception>
        public static LinearGradientBrush CreateRelative(PointF startPoint, PointF endPoint, Color startColor, Color endColor, RectangleF bounds)
        {
            ThrowIfEmptyRect(bounds);
            if (startPoint.X == endPoint.X && startPoint.Y == endPoint.Y)
                throw new ArgumentException("The start and end points of a linear gradient must differ.");

            return new LinearGradientBrush(ResolveRelative(startPoint, bounds), ResolveRelative(endPoint, bounds), startColor, endColor)
            {
                WrapMode = WrapMode.Clamp
            };
        }

        /// <summary>
        /// Creates a gradient with several color stops whose start and end points are given relative to a bounding box (see
        /// <see cref="CreateRelative(PointF, PointF, Color, Color, RectangleF)"/>).
        /// </summary>
        /// <param name="startPoint">The start point of the gradient in unit coordinates of the box.</param>
        /// <param name="endPoint">The end point of the gradient in unit coordinates of the box.</param>
        /// <param name="colors">The colors and their positions (0 at the start point, 1 at the end point), like the stops of a WPF gradient.</param>
        /// <param name="bounds">The bounding box of the shape the brush will fill. It must not be empty.</param>
        /// <returns>A new brush.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="colors"/> is null.</exception>
        /// <exception cref="ArgumentException">The bounds are empty, the points are the same, or the blend is not valid for a brush.</exception>
        public static LinearGradientBrush CreateRelative(PointF startPoint, PointF endPoint, ColorBlend colors, RectangleF bounds)
        {
            if (colors == null) throw new ArgumentNullException(nameof(colors));
            if (colors.Colors == null || colors.Colors.Length < 2) throw new ArgumentException("The blend needs at least two colors.", nameof(colors));
            var brush = CreateRelative(startPoint, endPoint, colors.Colors[0], colors.Colors[colors.Colors.Length - 1], bounds);
            try { brush.InterpolationColors = colors; }
            catch { brush.Dispose(); throw; }
            return brush;
        }

        private static PointF ResolveRelative(PointF point, RectangleF bounds)
            => new PointF(bounds.X + point.X * bounds.Width, bounds.Y + point.Y * bounds.Height);

        private static void ThrowIfEmptyRect(RectangleF rect)
        {
            if (rect.Width == 0f || rect.Height == 0f)
                throw new ArgumentException("The rectangle of a linear gradient must not be empty.", nameof(rect));
        }

        /// <summary>
        /// Gets the starting point of the gradient.
        /// </summary>
        public PointF Point1 => _pt1;

        /// <summary>
        /// Gets the ending point of the gradient.
        /// </summary>
        public PointF Point2 => _pt2;

        // -----------------------------------------------------------------------
        // Transform helpers
        // -----------------------------------------------------------------------

        /// <summary>
        /// Resets the transformation matrix to the identity matrix.
        /// </summary>
        public void ResetTransform()                                                                => _transform.Reset();

        /// <summary>
        /// Multiplies the transformation matrix by the specified matrix.
        /// </summary>
        /// <param name="matrix">The matrix to multiply.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void MultiplyTransform(Matrix matrix, MatrixOrder order = MatrixOrder.Prepend)       => _transform.Multiply(matrix, order);

        /// <summary>
        /// Rotates the transformation matrix by the specified angle.
        /// </summary>
        /// <param name="angle">The angle of rotation in degrees.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend)           => _transform.Rotate(angle, order);

        /// <summary>
        /// Scales the transformation matrix by the specified factors.
        /// </summary>
        /// <param name="sx">The horizontal scale factor.</param>
        /// <param name="sy">The vertical scale factor.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend)     => _transform.Scale(sx, sy, order);

        /// <summary>
        /// Translates the transformation matrix by the specified offsets.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend) => _transform.Translate(dx, dy, order);

        // -----------------------------------------------------------------------
        // Blend shape helpers
        // -----------------------------------------------------------------------

        /// <summary>
        /// Creates a triangular blend that emphasizes colors at the specified focus.
        /// </summary>
        /// <param name="focus">The focus position (0.0 to 1.0).</param>
        /// <param name="scale">The scale factor for the blend.</param>
        /// <exception cref="ArgumentException"><paramref name="focus"/> or <paramref name="scale"/> is outside 0..1.</exception>
        public void SetBlendTriangularShape(float focus, float scale = 1f)
        {
            if (!(focus >= 0f && focus <= 1f)) throw new ArgumentException("The focus must be between 0 and 1.", nameof(focus));
            if (!(scale >= 0f && scale <= 1f)) throw new ArgumentException("The scale must be between 0 and 1.", nameof(scale));
            // Creates a triangular blend: 0 → scale at focus → 0
            float mid = Math.Max(0f, Math.Min(1f, focus));
            _blend = new Blend(3)
            {
                Positions = new[] { 0f, mid, 1f },
                Factors   = new[] { 0f, scale, 0f },
            };
            _interpolationColors = null;
        }

        /// <summary>
        /// Creates a bell-shaped blend that emphasizes colors at the specified focus.
        /// </summary>
        /// <param name="focus">The focus position (0.0 to 1.0).</param>
        /// <param name="scale">The scale factor for the blend.</param>
        /// <exception cref="ArgumentException"><paramref name="focus"/> or <paramref name="scale"/> is outside 0..1.</exception>
        public void SetSigmaBellShape(float focus, float scale = 1f)
        {
            if (!(focus >= 0f && focus <= 1f)) throw new ArgumentException("The focus must be between 0 and 1.", nameof(focus));
            if (!(scale >= 0f && scale <= 1f)) throw new ArgumentException("The scale must be between 0 and 1.", nameof(scale));
            // Creates a bell-curve blend approximated with 7 sample points
            const int pts = 7;
            float mid = Math.Max(0f, Math.Min(1f, focus));
            var positions = new float[pts];
            var factors   = new float[pts];

            for (int i = 0; i < pts; i++)
            {
                float t = i / (float)(pts - 1);
                positions[i] = t;
                // Gaussian-like curve centred at mid
                float dist = (t - mid) * 4f; // scale so bell fits [0,1]
                factors[i] = scale * (float)Math.Exp(-dist * dist);
            }
            _blend = new Blend(pts) { Positions = positions, Factors = factors };
            _interpolationColors = null;
        }

        /// <summary>
        /// Creates an exact copy of this <see cref="LinearGradientBrush"/>.
        /// </summary>
        /// <returns>A new <see cref="LinearGradientBrush"/> with the same properties.</returns>
        public override Brush Clone()
        {
            var clone = new LinearGradientBrush(_pt1, _pt2, _colors[0], _colors[1])
            {
                _rectangle        = _rectangle,
                _wrapMode         = _wrapMode,
                _gammaCorrection  = _gammaCorrection,
            };
            clone._transform = _transform.Clone();
            if (_blend != null)
            {
                clone._blend = new Blend(_blend.Positions.Length)
                {
                    Positions = (float[])_blend.Positions.Clone(),
                    Factors   = (float[])_blend.Factors.Clone(),
                };
            }
            if (_interpolationColors != null)
            {
                clone._interpolationColors = new ColorBlend(_interpolationColors.Positions.Length)
                {
                    Positions = (float[])_interpolationColors.Positions.Clone(),
                    Colors    = (Color[])_interpolationColors.Colors.Clone(),
                };
            }
            return clone;
        }

        /// <summary>
        /// Releases the unmanaged and optionally the managed resources used by this <see cref="LinearGradientBrush"/>.
        /// </summary>
        /// <param name="disposing">If <c>true</c>, releases both managed and unmanaged resources; if <c>false</c>, releases only unmanaged resources.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _transform.Dispose();
            base.Dispose(disposing);
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        private void ComputePointsFromMode(RectangleF rect, LinearGradientMode mode)
        {
            switch (mode)
            {
                case LinearGradientMode.Horizontal:
                    _pt1 = new PointF(rect.Left, rect.Top);
                    _pt2 = new PointF(rect.Right, rect.Top);
                    break;
                case LinearGradientMode.Vertical:
                    _pt1 = new PointF(rect.Left, rect.Top);
                    _pt2 = new PointF(rect.Left, rect.Bottom);
                    break;
                case LinearGradientMode.ForwardDiagonal:
                    _pt1 = new PointF(rect.Left, rect.Top);
                    _pt2 = new PointF(rect.Right, rect.Bottom);
                    break;
                default: // BackwardDiagonal
                    _pt1 = new PointF(rect.Right, rect.Top);
                    _pt2 = new PointF(rect.Left, rect.Bottom);
                    break;
            }
        }

        private void ComputePointsFromAngle(RectangleF rect, float angle, bool scaleAngle)
        {
            float effectiveAngle = angle;
            if (scaleAngle && rect.Width != 0f && rect.Height != 0f)
            {
                double radians = angle * (Math.PI / 180.0);
                effectiveAngle = (float)(Math.Atan2(
                    Math.Tan(radians) * rect.Height,
                    rect.Width) * (180.0 / Math.PI));
            }

            float cx  = rect.X + rect.Width  * 0.5f;
            float cy  = rect.Y + rect.Height * 0.5f;
            double rad = effectiveAngle * (Math.PI / 180.0);
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);
            float halfLen = (Math.Abs(rect.Width * cos) + Math.Abs(rect.Height * sin)) * 0.5f;

            _pt1 = new PointF(cx - cos * halfLen, cy - sin * halfLen);
            _pt2 = new PointF(cx + cos * halfLen, cy + sin * halfLen);
        }

        private ColorBlend DefaultColorBlend() => new ColorBlend(2)
        {
            Colors    = new[] { _colors[0], _colors[1] },
            Positions = new[] { 0f, 1f },
        };
    }
}
