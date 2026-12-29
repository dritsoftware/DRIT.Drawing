using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;

namespace DRIT.Drawing.Pens
{
    /// <summary>
    /// Defines a pen used to draw lines, curves, and shapes.
    /// </summary>
    /// <remarks>
    /// A <see cref="Pen"/> can be initialized with a color or brush, and customized
    /// with line caps, joins, dash patterns, and alignment. Pens are used with
    /// <see cref="Graphics"/> objects to draw outlines of shapes.
    /// </remarks>
    public sealed class Pen : IDisposable
    {
        private bool         _disposed;
        private Color        _color;
        private float        _width;
        private Brush?       _brush;
        private LineCap      _startCap     = LineCap.Flat;
        private LineCap      _endCap       = LineCap.Flat;
        private LineJoin     _lineJoin     = LineJoin.Miter;
        private float        _miterLimit   = 10f;
        private DashStyle    _dashStyle    = DashStyle.Solid;
        private float        _dashOffset;
        private float[]?     _dashPattern;
        private DashCap      _dashCap      = DashCap.Flat;
        private PenAlignment _alignment    = PenAlignment.Center;
        private float[]?     _compoundArray;
        private CustomLineCap? _customStartCap;
        private CustomLineCap? _customEndCap;
        private Matrix       _transform;

        // -----------------------------------------------------------------------
        // Constructors
        // -----------------------------------------------------------------------

        /// <summary>
        /// Initializes a new <see cref="Pen"/> of the specified color and width of 1.
        /// </summary>
        /// <param name="color">The color of the pen.</param>
        public Pen(Color color) : this(color, 1f) { }

        /// <summary>
        /// Initializes a new <see cref="Pen"/> of the specified color and width.
        /// </summary>
        /// <param name="color">The color of the pen.</param>
        /// <param name="width">The width of the pen.</param>
        public Pen(Color color, float width)
        {
            _color     = color;
            _width     = width;
            _transform = new Matrix();
        }

        /// <summary>
        /// Initializes a new <see cref="Pen"/> of the specified brush and width of 1.
        /// </summary>
        /// <param name="brush">The brush that determines the fill properties of the pen.</param>
        public Pen(Brush brush) : this(brush, 1f) { }

        /// <summary>
        /// Initializes a new <see cref="Pen"/> of the specified brush and width.
        /// </summary>
        /// <param name="brush">The brush that determines the fill properties of the pen.</param>
        /// <param name="width">The width of the pen.</param>
        public Pen(Brush brush, float width)
        {
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            _brush     = brush;
            _color     = brush is SolidBrush sb ? sb.Color : Color.Black;
            _width     = width;
            _transform = new Matrix();
        }

        // -----------------------------------------------------------------------
        // Properties
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets or sets the color of this pen.
        /// </summary>
        public Color Color
        {
            get
            {
                CheckDisposed();
                return _brush is SolidBrush sb ? sb.Color : _color;
            }
            set
            {
                CheckModifiable();
                _color = value;
                _brush = null;
            }
        }

        /// <summary>
        /// Gets or sets the width of this pen.
        /// </summary>
        public float Width
        {
            get { CheckDisposed(); return _width; }
            set { CheckModifiable(); _width = value; }
        }

        /// <summary>
        /// Gets or sets the brush that determines the fill properties of this pen.
        /// </summary>
        public Brush Brush
        {
            get
            {
                CheckDisposed();
                return _brush == null ? new SolidBrush(_color) : _readOnly ? _brush.Clone() : _brush;
            }
            set
            {
                CheckModifiable();
                if (value == null) throw new ArgumentNullException(nameof(value));
                _brush = value;
                if (value is SolidBrush sb)
                    _color = sb.Color;
            }
        }

        /// <summary>
        /// Gets the type of this pen (SolidColor, HatchFill, or LinearGradient).
        /// </summary>
        public PenType PenType
        {
            get
            {
                CheckDisposed();
                return _brush switch
                {
                    null                 => PenType.SolidColor,
                    SolidBrush           => PenType.SolidColor,
                    HatchBrush           => PenType.HatchFill,
                    LinearGradientBrush  => PenType.LinearGradient,
                    _                    => PenType.SolidColor,
                };
            }
        }

        /// <summary>
        /// Gets or sets the cap style at the start of the line.
        /// </summary>
        public LineCap StartCap
        {
            get { CheckDisposed(); return _startCap; }
            set { CheckModifiable(); _startCap = value; }
        }

        /// <summary>
        /// Gets or sets the cap style at the end of the line.
        /// </summary>
        public LineCap EndCap
        {
            get { CheckDisposed(); return _endCap; }
            set { CheckModifiable(); _endCap = value; }
        }

        /// <summary>
        /// Sets the start, end and dash caps of this pen.
        /// </summary>
        /// <param name="startCap">The cap at the start of a line.</param>
        /// <param name="endCap">The cap at the end of a line.</param>
        /// <param name="dashCap">The cap at the ends of dashes.</param>
        public void SetLineCap(LineCap startCap, LineCap endCap, DashCap dashCap)
        {
            CheckModifiable();
            _startCap = startCap;
            _endCap = endCap;
            _dashCap = dashCap;
        }

        /// <summary>
        /// Gets or sets the join style for connected line segments.
        /// </summary>
        public LineJoin LineJoin
        {
            get { CheckDisposed(); return _lineJoin; }
            set { CheckModifiable(); _lineJoin = value; }
        }

        /// <summary>
        /// Gets or sets the miter limit for sharp join angles. Values below 1 are stored as 1, as in System.Drawing.
        /// </summary>
        public float MiterLimit
        {
            get { CheckDisposed(); return _miterLimit; }
            // GDI+ clamps the limit to at least 1 when it is set, so the getter reads back the clamped value.
            set { CheckModifiable(); _miterLimit = value < 1f ? 1f : value; }
        }

        /// <summary>
        /// Gets or sets the dash style for the line.
        /// </summary>
        public DashStyle DashStyle
        {
            get { CheckDisposed(); return _dashStyle; }
            set
            {
                CheckModifiable();
                _dashStyle = value;
                if (value != DashStyle.Custom)
                    _dashPattern = null;
            }
        }

        /// <summary>
        /// Gets or sets the offset of the dash pattern.
        /// </summary>
        public float DashOffset
        {
            get { CheckDisposed(); return _dashOffset; }
            set { CheckModifiable(); _dashOffset = value; }
        }

        /// <summary>
        /// Gets or sets the dash pattern: alternating dash and gap lengths in units of the pen width. For a preset <see cref="DashStyle"/> the getter returns the lengths of that preset (as System.Drawing does), for example 3, 1 for <see cref="DashStyle.Dash"/>; setting a pattern makes the style <see cref="DashStyle.Custom"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        /// <exception cref="ArgumentException">The value is empty or contains a length that is zero, negative or not a number.</exception>
        public float[] DashPattern
        {
            get
            {
                CheckDisposed();
                if (_dashPattern != null) return (float[])_dashPattern.Clone();
                switch (_dashStyle)
                {
                    case DashStyle.Dash:       return new[] { 3f, 1f };
                    case DashStyle.Dot:        return new[] { 1f, 1f };
                    case DashStyle.DashDot:    return new[] { 3f, 1f, 1f, 1f };
                    case DashStyle.DashDotDot: return new[] { 3f, 1f, 1f, 1f, 1f, 1f };
                    default:                   return Array.Empty<float>();
                }
            }
            set
            {
                CheckModifiable();
                if (value == null) throw new ArgumentNullException(nameof(value));
                if (value.Length == 0) throw new ArgumentException("The dash pattern must not be empty.", nameof(value));
                foreach (float length in value)
                    if (!(length > 0f))
                        throw new ArgumentException("Every length in a dash pattern must be greater than zero.", nameof(value));
                SetDashPatternCore(value);
            }
        }

        /// <summary>Sets a custom pattern without System.Drawing's validation; imported documents may contain zero-length dashes (dots drawn with round caps).</summary>
        internal void SetDashPatternCore(float[]? pattern)
        {
            CheckModifiable();
            _dashPattern = pattern != null ? (float[])pattern.Clone() : null;
            _dashStyle   = DashStyle.Custom;
        }

        /// <summary>
        /// Gets or sets the dash cap style for the ends of dashes.
        /// </summary>
        public DashCap DashCap
        {
            get { CheckDisposed(); return _dashCap; }
            set { CheckModifiable(); _dashCap = value; }
        }

        /// <summary>
        /// Gets or sets the alignment of the pen relative to the stroke outline.
        /// </summary>
        public PenAlignment Alignment
        {
            get { CheckDisposed(); return _alignment; }
            set { CheckModifiable(); _alignment = value; }
        }

        /// <summary>
        /// Gets or sets the compound array for compound pen strokes: pairs of start and end positions across the
        /// pen width, each between 0 and 1 and not decreasing; the pairs are the parallel lines that are drawn, counted from the left of the direction of the
        /// path. Empty when the pen is not compound.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        /// <exception cref="ArgumentException">The value is empty, has an odd length, or its numbers are outside 0..1 or decrease.</exception>
        public float[] CompoundArray
        {
            get { CheckDisposed(); return _compoundArray != null ? (float[])_compoundArray.Clone() : Array.Empty<float>(); }
            set
            {
                CheckModifiable();
                if (value == null) throw new ArgumentNullException(nameof(value));
                if (value.Length == 0 || value.Length % 2 != 0)
                    throw new ArgumentException("A compound array needs an even, non-zero number of values.", nameof(value));
                float previous = 0f;
                for (int i = 0; i < value.Length; i++)
                {
                    float v = value[i];
                    if (!(v >= 0f) || v > 1f || (i > 0 && v < previous))
                        throw new ArgumentException("Compound array values must not decrease and must be between 0 and 1.", nameof(value));
                    previous = v;
                }
                _compoundArray = (float[])value.Clone();
            }
        }

        /// <summary>Whether the pen draws parallel lines (<see cref="CompoundArray"/> is set).</summary>
        internal bool IsCompound => _compoundArray != null && _compoundArray.Length >= 2;

        /// <summary>The pen without its compound array: what each parallel line of a compound pen is drawn with.</summary>
        internal Pen WithoutCompound()
        {
            Pen copy = (Pen)Clone();
            copy._compoundArray = null;
            return copy;
        }

        /// <summary>
        /// Gets or sets the custom start cap for the line.
        /// </summary>
        public CustomLineCap? CustomStartCap
        {
            get { CheckDisposed(); return _customStartCap; }
            set { CheckModifiable(); _customStartCap = value; }
        }

        /// <summary>
        /// Gets or sets the custom end cap for the line.
        /// </summary>
        public CustomLineCap? CustomEndCap
        {
            get { CheckDisposed(); return _customEndCap; }
            set { CheckModifiable(); _customEndCap = value; }
        }

        /// <summary>
        /// Gets or sets the transformation matrix for the pen.
        /// </summary>
        public Matrix Transform
        {
            get { CheckDisposed(); return _readOnly ? _transform.Clone() : _transform; }
            set { CheckModifiable(); _transform = value ?? new Matrix(); }
        }

        // -----------------------------------------------------------------------
        // Transform methods
        // -----------------------------------------------------------------------

        /// <summary>
        /// Resets the transformation matrix to the identity matrix.
        /// </summary>
        public void ResetTransform()
        {
            CheckModifiable();
            _transform.Reset();
        }

        /// <summary>
        /// Multiplies the transformation matrix by the specified matrix.
        /// </summary>
        /// <param name="matrix">The matrix to multiply.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void MultiplyTransform(Matrix matrix, MatrixOrder order = MatrixOrder.Prepend)
        {
            CheckModifiable();
            _transform.Multiply(matrix, order);
        }

        /// <summary>
        /// Rotates the transformation matrix by the specified angle.
        /// </summary>
        /// <param name="angle">The angle of rotation in degrees.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend)
        {
            CheckModifiable();
            _transform.Rotate(angle, order);
        }

        /// <summary>
        /// Scales the transformation matrix by the specified factors.
        /// </summary>
        /// <param name="sx">The horizontal scale factor.</param>
        /// <param name="sy">The vertical scale factor.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend)
        {
            CheckModifiable();
            _transform.Scale(sx, sy, order);
        }

        /// <summary>
        /// Translates the transformation matrix by the specified offsets.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend)
        {
            CheckModifiable();
            _transform.Translate(dx, dy, order);
        }

        // -----------------------------------------------------------------------
        // Read-only pens
        // -----------------------------------------------------------------------

        private bool _readOnly;

        /// <summary>
        /// Gets a value indicating whether this pen is read-only: every setter and transform method throws <see cref="ArgumentException"/> (as System.Drawing does for
        /// <c>Pens.Red</c>), <see cref="Dispose"/> does nothing, and so the pen may be shared and drawn with from several threads at once, as a frozen WPF <c>Pen</c> can.
        /// The pens of the <see cref="Pens"/> class are read-only.
        /// </summary>
        public bool IsReadOnly => _readOnly;

        /// <summary>
        /// Returns a read-only copy of this pen, or this pen when it is read-only already (WPF: <c>Freeze</c>, on a copy). The brush of the pen is copied.
        /// </summary>
        /// <returns>A pen that cannot be modified or disposed.</returns>
        public Pen AsReadOnly()
        {
            if (_readOnly) return this;
            Pen copy = Clone();
            copy._readOnly = true;
            return copy;
        }

        // -----------------------------------------------------------------------
        // Clone / Dispose
        // -----------------------------------------------------------------------

        /// <summary>
        /// Creates an exact copy of this <see cref="Pen"/>.
        /// </summary>
        /// <returns>A new <see cref="Pen"/> with the same properties.</returns>
        public Pen Clone()
        {
            CheckDisposed();
            var clone = new Pen(_color, _width)
            {
                _brush         = _brush?.Clone(),
                _startCap      = _startCap,
                _endCap        = _endCap,
                _lineJoin      = _lineJoin,
                _miterLimit    = _miterLimit,
                _dashStyle     = _dashStyle,
                _dashOffset    = _dashOffset,
                _dashPattern   = _dashPattern != null ? (float[])_dashPattern.Clone() : null,
                _dashCap       = _dashCap,
                _alignment     = _alignment,
                _compoundArray = _compoundArray != null ? (float[])_compoundArray.Clone() : null,
            };
            clone._transform = _transform.Clone();
            return clone;
        }

        /// <summary>
        /// Releases all resources used by this pen.
        /// </summary>
        public void Dispose()
        {
            if (_readOnly) return; // a shared pen (Pens.Red, AsReadOnly) outlives every caller that disposes it
            _disposed = true;
            _transform.Dispose();
            GC.SuppressFinalize(this);
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        /// <summary>
        /// Throws an <see cref="ObjectDisposedException"/> if this pen has been disposed.
        /// </summary>
        private void CheckDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(Pen));
        }

        private void CheckModifiable()
        {
            CheckDisposed();
            if (_readOnly)
                throw new ArgumentException("Pen is read-only and cannot be modified; use Clone() to get a pen that can.");
        }
    }
}
