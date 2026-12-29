using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Rendering;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Text;
using DRIT.Drawing.Text.Bidi;

namespace DRIT.Drawing
{
    /// <summary>
    /// Encapsulates a GDI+ drawing surface and provides methods for rendering shapes, text, and images.
    /// </summary>
    /// <remarks>
    /// A <see cref="Graphics"/> object is associated with a specific device context and is used to
    /// perform drawing operations. It is typically obtained from a <see cref="Bitmap"/> via <see cref="FromImage"/>.
    /// </remarks>
    public partial class Graphics : IDrawingContext
    {
        private readonly Bitmap? _target;
        private Matrix _transform;
        private Region _clip;
        private Point _renderingOrigin;
        private int _textContrast = 4;
        private bool _disposed;

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ Rendering-hint backing fields Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬
        private SmoothingMode      _smoothingMode;
        private InterpolationMode  _interpolationMode;
        private CompositingMode    _compositingMode;
        private CompositingQuality _compositingQuality;
        private PixelOffsetMode    _pixelOffsetMode;
        private bool               _antiAliasAtCorners;
        private bool               _glyphFill;
        private TextRenderingHint  _textRenderingHint;
        private GraphicsUnit       _pageUnit;
        private float              _pageScale;

        private readonly List<GraphicsState> _stateStack = new List<GraphicsState>();
        private readonly List<GraphicsContainer> _containerStack = new List<GraphicsContainer>();

        /// <summary>
        /// Gets a value indicating whether this graphics surface is a recording
        /// (non-raster) surface. When true, <see cref="_target"/> is null and
        /// raster core methods are never called.
        /// </summary>
        protected virtual bool IsRecording => false;

        /// <summary>
        /// Initializes a new <see cref="Graphics"/> instance associated with the specified bitmap.
        /// </summary>
        /// <param name="target">The target bitmap for drawing operations.</param>
        protected Graphics(Bitmap target)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _transform = new Matrix();
            _clip = new Region();   // like GDI+, the clip of a new Graphics is infinite; what is drawn is limited to the surface

            _pageUnit = GraphicsUnit.Pixel;
            _pageScale = 1f;
            _smoothingMode = SmoothingMode.None;
            _interpolationMode = InterpolationMode.Bilinear;
            _compositingMode = CompositingMode.SourceOver;
            _compositingQuality = CompositingQuality.Default;
            _pixelOffsetMode = PixelOffsetMode.Default;
            _textRenderingHint = TextRenderingHint.SystemDefault;
        }

        /// <summary>
        /// Sentinel constructor for recording surfaces that have no bitmap target.
        /// Initializes transform and clip to safe defaults without allocating a bitmap.
        /// </summary>
        internal Graphics()
        {
            _target = null;
            _transform = new Matrix();
            _clip = new Region();
            _clip.MakeInfinite();

            _pageUnit = GraphicsUnit.Pixel;
            _pageScale = 1f;
            _smoothingMode = SmoothingMode.None;
            _interpolationMode = InterpolationMode.Bilinear;
            _compositingMode = CompositingMode.SourceOver;
            _compositingQuality = CompositingQuality.Default;
            _pixelOffsetMode = PixelOffsetMode.Default;
            _textRenderingHint = TextRenderingHint.SystemDefault;
        }

        /// <summary>
        /// Creates a <see cref="Graphics"/> object from the specified image.
        /// </summary>
        /// <param name="image">The image to create the graphics context from.</param>
        /// <returns>A new <see cref="Graphics"/> instance.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="image"/> is null.</exception>
        /// <exception cref="NotSupportedException">Thrown when the image is not a <see cref="Bitmap"/>.</exception>
        public static Graphics FromImage(Image image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (!(image is Bitmap bmp))
                throw new NotSupportedException("Only Bitmap-backed images are currently supported.");
            return new Graphics(bmp);
        }

        /// <summary>
        /// Creates a <see cref="Graphics"/> object from a device context handle.
        /// </summary>
        /// <param name="hdc">The device context handle.</param>
        /// <returns>A new <see cref="Graphics"/> instance.</returns>
        /// <exception cref="PlatformNotSupportedException">Always thrown as HDC-backed Graphics is not supported.</exception>
        public static Graphics FromHdc(IntPtr hdc)
            => throw new PlatformNotSupportedException("HDC-backed Graphics is not supported.");

        /// <summary>
        /// Creates a <see cref="Graphics"/> object from a window handle.
        /// </summary>
        /// <param name="hwnd">The window handle.</param>
        /// <returns>A new <see cref="Graphics"/> instance.</returns>
        /// <exception cref="PlatformNotSupportedException">Always thrown as HWND-backed Graphics is not supported.</exception>
        public static Graphics FromHwnd(IntPtr hwnd)
            => throw new PlatformNotSupportedException("HWND-backed Graphics is not supported.");

        /// <summary>
        /// Gets or sets the world transformation matrix for this <see cref="Graphics"/>.
        /// </summary>
        public Matrix Transform
        {
            get { ThrowIfDisposed(); return _transform.Clone(); }
            set
            {
                ThrowIfDisposed();
                if (value == null) throw new ArgumentNullException(nameof(value));
                _transform = value.Clone();
                OnTransformChanged();
            }
        }

        /// <summary>
        /// Gets or sets the unit of measure for page coordinates.
        /// </summary>
        public GraphicsUnit PageUnit
        {
            get => _pageUnit;
            set
            {
                if (value == GraphicsUnit.World)
                    throw new ArgumentException("GraphicsUnit.World is not a valid page unit.", nameof(value));
                _pageUnit = value;
                OnHintChanged(value);
            }
        }

        /// <summary>
        /// Gets or sets the scaling factor for page coordinates.
        /// </summary>
        public float PageScale
        {
            get => _pageScale;
            set
            {
                if (!(value > 0f) || float.IsInfinity(value))
                    throw new ArgumentException("The page scale must be a positive, finite number.", nameof(value));
                _pageScale = value;
                OnHintChanged(value);
            }
        }

        /// <summary>
        /// Gets or sets the fallback font chain used when the selected font does not contain a requested glyph.
        /// </summary>
        public Text.FontFallbackChain? FontFallback { get; set; }

        /// <summary>
        /// Gets or sets the smoothing mode for rendering lines and curves.
        /// </summary>
        public SmoothingMode SmoothingMode
        {
            get => _smoothingMode;
            set { _smoothingMode = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Gets or sets the interpolation mode for scaling and rotating images.
        /// </summary>
        public InterpolationMode InterpolationMode
        {
            get => _interpolationMode;
            set { _interpolationMode = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Gets or sets the compositing mode for rendering.
        /// </summary>
        public CompositingMode CompositingMode
        {
            get => _compositingMode;
            set { _compositingMode = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Gets or sets the compositing quality for rendering.
        /// </summary>
        public CompositingQuality CompositingQuality
        {
            get => _compositingQuality;
            set { _compositingQuality = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Gets or sets the pixel offset mode for rendering.
        /// </summary>
        public PixelOffsetMode PixelOffsetMode
        {
            get => _pixelOffsetMode;
            set { _pixelOffsetMode = value; OnHintChanged(value); }
        }

        /// <summary>Whether the pixels of a drawn picture are read at the middle of their squares (<c>Half</c> and <c>HighQuality</c>) and not at their corners.</summary>
        /// <summary>Keeps the anti-aliased shapes where their coordinates put them whatever the pixel offset mode is (the surfaces that the library draws itself).</summary>
        internal bool AntiAliasAtCorners { get => _antiAliasAtCorners; set => _antiAliasAtCorners = value; }

        private bool PixelOffsetIsHalf => _pixelOffsetMode == PixelOffsetMode.Half || _pixelOffsetMode == PixelOffsetMode.HighQuality;

        /// <summary>
        /// Gets or sets the text rendering hint for text quality.
        /// </summary>
        public TextRenderingHint TextRenderingHint
        {
            get => _textRenderingHint;
            set { _textRenderingHint = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Gets or sets the gamma correction value for rendering anti-aliased text, from 0 to 12 (default 4).
        /// </summary>
        /// <remarks>The value is stored and saved with the graphics state; the software renderer does not apply a text gamma.</remarks>
        /// <exception cref="ArgumentException">The value is not between 0 and 12.</exception>
        public int TextContrast
        {
            get { ThrowIfDisposed(); return _textContrast; }
            set
            {
                ThrowIfDisposed();
                if (value < 0 || value > 12) throw new ArgumentException("Parameter is not valid.");
                _textContrast = value;
            }
        }

        /// <summary>
        /// Gets or sets the clipping region for this <see cref="Graphics"/>, in world coordinates: a region that is set is mapped through the world
        /// transform (and the page transform) that is current, and the region that is read is mapped back through it.
        /// </summary>
        public Region Clip
        {
            get { ThrowIfDisposed(); return ClipToWorld(); }
            set
            {
                ThrowIfDisposed();
                if (value == null) throw new ArgumentNullException(nameof(value));
                ReplaceClip(ToClipSpace(value));
                OnClipChanged();
            }
        }

        // the clip in the coordinates of the surface (before the world transform of the caller), which is how the library passes clips around
        internal Region DeviceClip
        {
            get { ThrowIfDisposed(); return _clip.Clone(); }
            set
            {
                ThrowIfDisposed();
                if (value == null) throw new ArgumentNullException(nameof(value));
                ReplaceClip(value.Clone());
                OnClipChanged();
            }
        }

        // the clip as an infinite or whole pixel rectangle in surface coordinates
        private RectangleF DeviceClipBox(bool visible)
        {
            var t = _clip.GetPixelBox();
            if (t.Unbounded && visible)
            {
                // an infinite region that has had parts cut out: what is left of it inside the surface
                using (var inside = _clip.Clone())
                {
                    inside.Intersect(new RectangleF(0f, 0f, Width, Height));
                    t = inside.GetPixelBox();
                }
            }

            RectangleF dev;
            if (t.Unbounded) dev = new RectangleF(-4194304f, -4194304f, 8388608f, 8388608f);
            else if (t.IsEmpty) return RectangleF.Empty;
            else dev = new RectangleF(t.X0, t.Y0, t.Width, t.Height);

            if (visible)
            {
                dev = RectangleF.Intersect(dev, new RectangleF(0f, 0f, Width, Height));
                if (dev.IsEmpty) return RectangleF.Empty;
            }

            return dev;
        }

        // the matrix from the world coordinates of the caller to the surface (the page transform, then the world transform, as the drawing calls apply them)
        private Matrix WorldToClipSpace()
        {
            var m = new Matrix();
            float s = ToPixels(1f, PageUnit);
            if (s != 1f) m.Scale(s, s);
            if (!_transform.IsIdentity) m.Multiply(_transform, MatrixOrder.Append);
            return m;
        }

        // a region given in world coordinates, in the coordinates of the clip
        private Region ToClipSpace(Region world)
        {
            var r = world.Clone();
            using (var m = WorldToClipSpace())
                if (!m.IsIdentity) r.Transform(m);
            return r;
        }

        // the clip in world coordinates
        private Region ClipToWorld()
        {
            var r = _clip.Clone();
            using (var m = WorldToClipSpace())
            {
                if (!m.IsIdentity && m.IsInvertible)
                {
                    m.Invert();
                    r.Transform(m);
                }
            }

            return r;
        }

        // the box of a rectangle of the surface in world coordinates
        private RectangleF DeviceBoxToWorld(RectangleF device)
        {
            using (var m = WorldToClipSpace())
            {
                if (m.IsIdentity || !m.IsInvertible) return device;
                m.Invert();
                var pts = new[]
                {
                    new PointF(device.Left, device.Top), new PointF(device.Right, device.Top),
                    new PointF(device.Right, device.Bottom), new PointF(device.Left, device.Bottom),
                };
                m.TransformPoints(pts);
                float x0 = pts[0].X, x1 = pts[0].X, y0 = pts[0].Y, y1 = pts[0].Y;
                for (int i = 1; i < 4; i++)
                {
                    if (pts[i].X < x0) x0 = pts[i].X;
                    if (pts[i].X > x1) x1 = pts[i].X;
                    if (pts[i].Y < y0) y0 = pts[i].Y;
                    if (pts[i].Y > y1) y1 = pts[i].Y;
                }

                return new RectangleF(x0, y0, x1 - x0, y1 - y0);
            }
        }

        /// <summary>
        /// Gets the bounding rectangle of the clipping region in world coordinates: the box of the pixels the clip covers (an infinite clip has the bounds
        /// of an infinite region, an empty clip has an empty box).
        /// </summary>
        public RectangleF ClipBounds
        {
            get { ThrowIfDisposed(); return DeviceBoxToWorld(DeviceClipBox(false)); }
        }

        /// <summary>
        /// Gets a value indicating whether the clipping region is empty.
        /// </summary>
        public bool IsClipEmpty
        {
            get { ThrowIfDisposed(); return _clip.IsEmpty(this); }
        }

        /// <summary>
        /// Gets a value indicating whether the visible part of the clipping region, the part inside the drawing surface, is empty.
        /// </summary>
        public bool IsVisibleClipEmpty
        {
            get
            {
                ThrowIfDisposed();
                if (_clip.IsEmpty(this)) return true;
                using (var visible = _clip.Clone())
                {
                    visible.Intersect(new RectangleF(0f, 0f, Width, Height));
                    return visible.IsEmpty(this);
                }
            }
        }

        /// <summary>
        /// Gets the bounding rectangle of the part of the clipping region that is inside the drawing surface, in world coordinates.
        /// </summary>
        public RectangleF VisibleClipBounds
        {
            get { ThrowIfDisposed(); return DeviceBoxToWorld(DeviceClipBox(true)); }
        }

        /// <summary>
        /// Gets the width of the drawing surface in pixels.
        /// </summary>
        public virtual int Width => _target!.Width;

        /// <summary>
        /// Gets the height of the drawing surface in pixels.
        /// </summary>
        public virtual int Height => _target!.Height;

        /// <summary>
        /// Gets the horizontal resolution of the graphics context in pixels per inch.
        /// </summary>
        public virtual float DpiX => _target!.HorizontalResolution;

        /// <summary>
        /// Gets the vertical resolution of the graphics context in pixels per inch.
        /// </summary>
        public virtual float DpiY => _target!.VerticalResolution;

        /// <summary>
        /// Gets or sets the rendering origin point for the graphics context.
        /// </summary>
        public Point RenderingOrigin
        {
            get { ThrowIfDisposed(); return _renderingOrigin; }
            set { ThrowIfDisposed(); _renderingOrigin = value; OnHintChanged(value); }
        }

        /// <summary>
        /// Converts points between coordinate spaces: world (before the world transformation), page (after it, in page units) and device (pixels).
        /// </summary>
        /// <param name="destSpace">The space to convert to.</param>
        /// <param name="srcSpace">The space the points are in.</param>
        /// <param name="pts">The points, converted in place.</param>
        /// <exception cref="ArgumentNullException"><paramref name="pts"/> is null.</exception>
        /// <exception cref="ArgumentException">A space is not a defined <see cref="CoordinateSpace"/> value.</exception>
        public void TransformPoints(CoordinateSpace destSpace, CoordinateSpace srcSpace, PointF[] pts)
        {
            ThrowIfDisposed();
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            if (!IsDefined(destSpace) || !IsDefined(srcSpace)) throw new ArgumentException("Parameter is not valid.");
            if (destSpace == srcSpace || pts.Length == 0) return;

            // world -> page is the world transform; page -> device is the page scale.
            float unit = PageToDeviceScaleX();
            float unitY = PageToDeviceScaleY();
            for (int i = 0; i < pts.Length; i++)
            {
                float x = pts[i].X, y = pts[i].Y;
                if (srcSpace == CoordinateSpace.World)
                {
                    var p = new[] { new PointF(x, y) };
                    _transform.TransformPoints(p);
                    x = p[0].X; y = p[0].Y;
                }
                else if (srcSpace == CoordinateSpace.Device)
                {
                    x /= unit; y /= unitY;
                }
                // now in page space
                if (destSpace == CoordinateSpace.World)
                {
                    if (!_transform.IsInvertible) throw new ArgumentException("Parameter is not valid.");
                    using (var inv = _transform.Clone())
                    {
                        inv.Invert();
                        var p = new[] { new PointF(x, y) };
                        inv.TransformPoints(p);
                        x = p[0].X; y = p[0].Y;
                    }
                }
                else if (destSpace == CoordinateSpace.Device)
                {
                    x *= unit; y *= unitY;
                }
                pts[i] = new PointF(x, y);
            }
        }

        /// <inheritdoc cref="TransformPoints(CoordinateSpace, CoordinateSpace, PointF[])"/>
        public void TransformPoints(CoordinateSpace destSpace, CoordinateSpace srcSpace, Point[] pts)
        {
            if (pts == null) throw new ArgumentNullException(nameof(pts));
            var f = new PointF[pts.Length];
            for (int i = 0; i < pts.Length; i++) f[i] = new PointF(pts[i].X, pts[i].Y);
            TransformPoints(destSpace, srcSpace, f);
            for (int i = 0; i < pts.Length; i++)
                pts[i] = new Point((int)Math.Round(f[i].X, MidpointRounding.AwayFromZero), (int)Math.Round(f[i].Y, MidpointRounding.AwayFromZero));
        }

        private static bool IsDefined(CoordinateSpace space)
            => space == CoordinateSpace.World || space == CoordinateSpace.Page || space == CoordinateSpace.Device;

        private float PageToDeviceScaleX() => PageUnitScale(DpiX);

        private float PageToDeviceScaleY() => PageUnitScale(DpiY);

        private float PageUnitScale(float dpi)
        {
            float perUnit;
            switch (_pageUnit)
            {
                case GraphicsUnit.Display: perUnit = dpi / 75f; break;
                case GraphicsUnit.Document: perUnit = dpi / 300f; break;
                case GraphicsUnit.Inch: perUnit = dpi; break;
                case GraphicsUnit.Millimeter: perUnit = dpi / 25.4f; break;
                case GraphicsUnit.Point: perUnit = dpi / 72f; break;
                default: perUnit = 1f; break;
            }
            return perUnit * _pageScale;
        }

        /// <summary>
        /// Resets the world transformation matrix to the identity matrix.
        /// </summary>
        public void ResetTransform()
        {
            ThrowIfDisposed();
            _transform.Reset();
            OnTransformChanged();
        }

        /// <summary>
        /// Multiplies the world transformation matrix by the specified matrix.
        /// </summary>
        /// <param name="matrix">The matrix to multiply.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void MultiplyTransform(Matrix matrix, MatrixOrder order = MatrixOrder.Prepend)
        {
            ThrowIfDisposed();
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            _transform.Multiply(matrix, order);
            OnTransformChanged();
        }

        /// <summary>
        /// Rotates the world transformation matrix by the specified angle.
        /// </summary>
        /// <param name="angle">The angle of rotation in degrees.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void RotateTransform(float angle, MatrixOrder order = MatrixOrder.Prepend)
        {
            ThrowIfDisposed();
            _transform.Rotate(angle, order);
            OnTransformChanged();
        }

        /// <summary>
        /// Scales the world transformation matrix by the specified factors.
        /// </summary>
        /// <param name="sx">The horizontal scale factor.</param>
        /// <param name="sy">The vertical scale factor.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Prepend)
        {
            ThrowIfDisposed();
            _transform.Scale(sx, sy, order);
            OnTransformChanged();
        }

        /// <summary>
        /// Translates the world transformation matrix by the specified offsets.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        /// <param name="order">The order of multiplication (prepend or append).</param>
        public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Prepend)
        {
            ThrowIfDisposed();
            _transform.Translate(dx, dy, order);
            OnTransformChanged();
        }

        /// <summary>
        /// Draws a line connecting two points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="x1">The x-coordinate of the first point.</param>
        /// <param name="y1">The y-coordinate of the first point.</param>
        /// <param name="x2">The x-coordinate of the second point.</param>
        /// <param name="y2">The y-coordinate of the second point.</param>
        public void DrawLine(Pen pen, float x1, float y1, float x2, float y2)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            using var path = new GraphicsPath();
            path.AddLine(ToPointF(x1, y1), ToPointF(x2, y2));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a line connecting two points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="pt1">The first point.</param>
        /// <param name="pt2">The second point.</param>
        public void DrawLine(Pen pen, PointF pt1, PointF pt2)
            => DrawLine(pen, pt1.X, pt1.Y, pt2.X, pt2.Y);

        /// <summary>
        /// Draws a line connecting two points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="x1">The x-coordinate of the first point.</param>
        /// <param name="y1">The y-coordinate of the first point.</param>
        /// <param name="x2">The x-coordinate of the second point.</param>
        /// <param name="y2">The y-coordinate of the second point.</param>
        public void DrawLine(Pen pen, int x1, int y1, int x2, int y2)
            => DrawLine(pen, (float)x1, (float)y1, (float)x2, (float)y2);

        /// <summary>
        /// Draws a series of line segments connecting an array of points.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points to connect.</param>
        public void DrawLines(Pen pen, PointF[] points)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 2) return;

            using var path = new GraphicsPath();
            path.AddLinesCore(ToPointFs(points));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws multiple disconnected polylines with the specified pen.
        /// Recording surfaces preserve the disconnected figures as one grouped
        /// vector operation when the target format supports it.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="polylines">The disconnected polylines to draw.</param>
        public void DrawPolylineGroup(Pen pen, IReadOnlyList<PointF[]> polylines)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (polylines == null) throw new ArgumentNullException(nameof(polylines));

            using var path = new GraphicsPath();
            bool hasPolyline = false;
            foreach (PointF[] points in polylines)
            {
                if (points == null || points.Length < 2)
                    continue;

                if (hasPolyline)
                    path.StartFigure();
                path.AddLinesCore(ToPointFs(points));
                hasPolyline = true;
            }

            if (!hasPolyline)
                return;

            path.PreferPolyPolygon16 = true;
            path.PreferPolyline16 = true;
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a rectangle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The rectangle to draw.</param>
        public void DrawRectangle(Pen pen, Rectangle rect)
            => DrawRectangle(pen, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Draws a rectangle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="x">The x-coordinate of the rectangle.</param>
        /// <param name="y">The y-coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        public void DrawRectangle(Pen pen, float x, float y, float width, float height)
            => DrawRectangle(pen, new RectangleF(x, y, width, height));

        /// <summary>
        /// Draws a rectangle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The rectangle to draw.</param>
        public void DrawRectangle(Pen pen, RectangleF rect)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            using var path = new GraphicsPath();
            path.AddRectangle(ToRectangleF(rect));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a series of rectangles with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rects">The array of rectangles to draw.</param>
        public void DrawRectangles(Pen pen, RectangleF[] rects)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (rects == null) throw new ArgumentNullException(nameof(rects));

            using var path = new GraphicsPath();
            for (int i = 0; i < rects.Length; i++)
                path.AddRectangle(ToRectangleF(rects[i]));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws an ellipse defined by a bounding rectangle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void DrawEllipse(Pen pen, Rectangle rect)
            => DrawEllipse(pen, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Draws an ellipse defined by a bounding rectangle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void DrawEllipse(Pen pen, RectangleF rect)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            using var path = new GraphicsPath();
            path.AddEllipse(ToRectangleF(rect));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws an arc defined by a bounding rectangle, start angle, and sweep angle with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The bounding rectangle of the arc.</param>
        /// <param name="startAngle">The start angle of the arc in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the arc in degrees.</param>
        /// <exception cref="ArgumentException">The width or height of <paramref name="rect"/> is zero or negative.</exception>
        public void DrawArc(Pen pen, RectangleF rect, float startAngle, float sweepAngle)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            ThrowIfEmptyEllipseRect(rect);

            var r = ToRectangleF(rect);
            using var path = new GraphicsPath();
            path.AddArc(r, startAngle, sweepAngle);
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a BÄ‚Â©zier spline defined by four points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="pt1">The starting point.</param>
        /// <param name="pt2">The first control point.</param>
        /// <param name="pt3">The second control point.</param>
        /// <param name="pt4">The ending point.</param>
        public void DrawBezier(Pen pen, PointF pt1, PointF pt2, PointF pt3, PointF pt4)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            using var path = new GraphicsPath();
            path.AddBezier(ToPointF(pt1), ToPointF(pt2), ToPointF(pt3), ToPointF(pt4));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a series of BÄ‚Â©zier splines with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points defining the splines.</param>
        public void DrawBeziers(Pen pen, PointF[] points)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath();
            path.AddBeziersCore(ToPointFs(points));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a curve through a series of points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points to draw through.</param>
        /// <param name="tension">The tension of the curve (default 0.5).</param>
        public void DrawCurve(Pen pen, PointF[] points, float tension = 0.5f)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath();
            path.AddCurve(ToPointFs(points), tension);
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a closed curve through a series of points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points to draw through.</param>
        /// <param name="tension">The tension of the curve (default 0.5).</param>
        /// <param name="fillMode">The fill mode for the curve (default Alternate).</param>
        public void DrawClosedCurve(Pen pen, PointF[] points, float tension = 0.5f, FillMode fillMode = FillMode.Alternate)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath(fillMode);
            path.AddClosedCurve(ToPointFs(points), tension);
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a polygon defined by an array of points with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points defining the polygon.</param>
        public void DrawPolygon(Pen pen, PointF[] points)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath();
            path.AddPolygonCore(ToPointFs(points));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a polygon while requesting a native 16-bit polygon record on vector outputs.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="points">The array of points defining the polygon.</param>
        public void DrawPolygon16(Pen pen, PointF[] points)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath();
            path.PreferPolygon16 = true;
            path.AddPolygonCore(ToPointFs(points));
            DrawPath(pen, path);
        }

        /// <summary>
        /// Draws a path defined by a GraphicsPath object with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="path">The GraphicsPath to draw.</param>
        public void DrawPath(Pen pen, GraphicsPath path)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (path == null) throw new ArgumentNullException(nameof(path));
            DrawPathCore(pen, path);
        }

        /// <summary>
        /// Core implementation that strokes a graphics path. Override in a
        /// recording surface to capture the command instead of rasterizing.
        /// </summary>
        /// <param name="pen">The pen to stroke with.</param>
        /// <param name="path">The path to stroke.</param>
        protected virtual void DrawPathCore(Pen pen, GraphicsPath path)
        {
            if (_layerFrame != null)
            {
                LayerChild()?.DrawPathCore(pen, path);
                return;
            }

            using var toSurface = ShapeTransform();
            Rasterizer.DrawPath(
                _target!,
                path,
                pen,
                toSurface,
                GetClipRect(),
                SmoothingMode,
                CompositingMode,
                InterpolationMode);
        }

        /// <summary>
        /// Draws a pie shape defined by an ellipse and two radial lines with the specified pen.
        /// </summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The bounding rectangle of the pie.</param>
        /// <param name="startAngle">The start angle of the pie in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the pie in degrees.</param>
        /// <exception cref="ArgumentException">The width or height of <paramref name="rect"/> is zero or negative.</exception>
        public void DrawPie(Pen pen, RectangleF rect, float startAngle, float sweepAngle)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            ThrowIfEmptyEllipseRect(rect);

            var r = ToRectangleF(rect);
            float cx = r.X + r.Width * 0.5f;
            float cy = r.Y + r.Height * 0.5f;
            float a0 = startAngle * ((float)Math.PI / 180f);
            float a1 = (startAngle + sweepAngle) * ((float)Math.PI / 180f);

            var p0 = new PointF(cx + (float)Math.Cos(a0) * r.Width * 0.5f,
                                cy + (float)Math.Sin(a0) * r.Height * 0.5f);
            var p1 = new PointF(cx + (float)Math.Cos(a1) * r.Width * 0.5f,
                                cy + (float)Math.Sin(a1) * r.Height * 0.5f);

            using var path = new GraphicsPath();
            path.StartFigure();
            path.AddLine(new PointF(cx, cy), p0);
            path.AddArc(r, startAngle, sweepAngle);
            path.AddLine(p1, new PointF(cx, cy));
            path.CloseFigure();

            DrawPath(pen, path);
        }

        /// <summary>
        /// Fills the interior of a rectangle with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The rectangle to fill.</param>
        public void FillRectangle(Brush brush, Rectangle rect)
            => FillRectangle(brush, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Fills the interior of a rectangle with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="x">The x-coordinate of the rectangle.</param>
        /// <param name="y">The y-coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        public void FillRectangle(Brush brush, float x, float y, float width, float height)
            => FillRectangle(brush, new RectangleF(x, y, width, height));

        /// <summary>
        /// Fills the interior of a rectangle with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The rectangle to fill.</param>
        public void FillRectangle(Brush brush, RectangleF rect)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));

            using var path = new GraphicsPath();
            path.AddRectangle(ToRectangleF(rect));
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interiors of a series of rectangles with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rects">The array of rectangles to fill.</param>
        public void FillRectangles(Brush brush, RectangleF[] rects)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (rects == null) throw new ArgumentNullException(nameof(rects));

            using var path = new GraphicsPath();
            for (int i = 0; i < rects.Length; i++)
                path.AddRectangle(ToRectangleF(rects[i]));
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interior of an ellipse defined by a bounding rectangle with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void FillEllipse(Brush brush, Rectangle rect)
            => FillEllipse(brush, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Fills the interior of an ellipse defined by a bounding rectangle with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void FillEllipse(Brush brush, RectangleF rect)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));

            using var path = new GraphicsPath();
            path.AddEllipse(ToRectangleF(rect));
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interior of a polygon defined by an array of points with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="points">The array of points defining the polygon.</param>
        /// <param name="fillMode">The fill mode for the polygon (default Alternate).</param>
        public void FillPolygon(Brush brush, PointF[] points, FillMode fillMode = FillMode.Alternate)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath(fillMode);
            path.AddPolygonCore(ToPointFs(points));
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills a polygon while requesting a native 16-bit polygon record on vector outputs.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="points">The array of points defining the polygon.</param>
        public void FillPolygon16(Brush brush, PointF[] points)
            => FillPolygon16(brush, points, false);

        /// <summary>
        /// Fills a polygon while requesting a native 16-bit polygon record on vector outputs.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="points">The array of points defining the polygon.</param>
        /// <param name="suppressOutline">
        /// <c>true</c> to keep the native record from outlining the polygon with the pen that
        /// was selected by earlier drawing; use it when the outline is drawn separately.
        /// </param>
        public void FillPolygon16(Brush brush, PointF[] points, bool suppressOutline)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (points == null) throw new ArgumentNullException(nameof(points));

            using var path = new GraphicsPath();
            path.PreferPolygon16 = true;
            path.FillPolygon16WithoutOutline = suppressOutline;
            path.AddPolygonCore(ToPointFs(points));
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills a group of polygons while requesting a native 16-bit polygon-group
        /// record on vector outputs.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="polygons">The polygon point arrays to fill.</param>
        public void FillPolygons16(Brush brush, PointF[][] polygons)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (polygons == null) throw new ArgumentNullException(nameof(polygons));

            using var path = new GraphicsPath();
            path.PreferPolyPolygon16 = true;
            for (int index = 0; index < polygons.Length; index++)
            {
                if (polygons[index] == null)
                    throw new ArgumentException("Polygon points cannot be null.", nameof(polygons));
                path.AddPolygonCore(ToPointFs(polygons[index]));
            }
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interior of a pie shape defined by an ellipse and two radial lines with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The bounding rectangle of the pie.</param>
        /// <param name="startAngle">The start angle of the pie in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the pie in degrees.</param>
        /// <exception cref="ArgumentException">The width or height of <paramref name="rect"/> is zero or negative.</exception>
        public void FillPie(Brush brush, RectangleF rect, float startAngle, float sweepAngle)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            ThrowIfEmptyEllipseRect(rect);

            var r = ToRectangleF(rect);
            float cx = r.X + r.Width * 0.5f;
            float cy = r.Y + r.Height * 0.5f;
            float a0 = startAngle * ((float)Math.PI / 180f);
            float a1 = (startAngle + sweepAngle) * ((float)Math.PI / 180f);

            var p0 = new PointF(cx + (float)Math.Cos(a0) * r.Width * 0.5f,
                                cy + (float)Math.Sin(a0) * r.Height * 0.5f);
            var p1 = new PointF(cx + (float)Math.Cos(a1) * r.Width * 0.5f,
                                cy + (float)Math.Sin(a1) * r.Height * 0.5f);

            using var path = new GraphicsPath();
            path.StartFigure();
            path.AddLine(new PointF(cx, cy), p0);
            path.AddArc(r, startAngle, sweepAngle);
            path.AddLine(p1, new PointF(cx, cy));
            path.CloseFigure();

            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interior of a path defined by a GraphicsPath object with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="path">The GraphicsPath to fill.</param>
        public void FillPath(Brush brush, GraphicsPath path)
            => FillPath(brush, path, path.FillMode);

        /// <summary>
        /// Fills the interior of a path defined by a GraphicsPath object with the specified brush and fill mode.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="path">The GraphicsPath to fill.</param>
        /// <param name="fillMode">The fill mode.</param>
        public void FillPath(Brush brush, GraphicsPath path, FillMode fillMode)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (path == null) throw new ArgumentNullException(nameof(path));
            FillPathCore(brush, path, fillMode);
        }

        /// <summary>
        /// Core implementation that fills a graphics path. Override in a
        /// recording surface to capture the command instead of rasterizing.
        /// </summary>
        protected virtual void FillPathCore(Brush brush, GraphicsPath path, FillMode fillMode)
        {
            if (_layerFrame != null)
            {
                LayerChild()?.FillPathCore(brush, path, fillMode);
                return;
            }

            using var toSurface = ShapeTransform();
            Rasterizer.FillPath(
                _target!,
                path,
                brush is HatchBrush hatch ? WithRenderingOrigin(hatch) : brush,
                toSurface,
                fillMode,
                GetClipRect(),
                SmoothingMode,
                CompositingMode,
                InterpolationMode);
        }

        // a hatch is a pattern of device pixels that starts at the rendering origin of the surface
        private HatchBrush WithRenderingOrigin(HatchBrush hatch)
            => hatch.ForScratch(1, new Point(-_renderingOrigin.X, -_renderingOrigin.Y));

        /// <summary>
        /// Fills the interior of a closed curve with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="points">The array of points defining the curve.</param>
        /// <param name="fillMode">The fill mode for the curve (default Alternate).</param>
        /// <param name="tension">The tension of the curve (default 0.5).</param>
        public void FillClosedCurve(Brush brush, PointF[] points, FillMode fillMode = FillMode.Alternate, float tension = 0.5f)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (points == null) throw new ArgumentNullException(nameof(points));

            // GDI+ accepts fewer than three points here and simply paints nothing; the path API itself rejects them.
            if (points.Length < 3) return;

            using var path = new GraphicsPath(fillMode);
            path.AddClosedCurve(ToPointFs(points), tension);
            FillPath(brush, path);
        }

        /// <summary>
        /// Fills the interior of a region with the specified brush.
        /// </summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="region">The region to fill.</param>
        public void FillRegion(Brush brush, Region region)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (region == null) throw new ArgumentNullException(nameof(region));

            using var identity = new Matrix();
            var scans = region.GetRegionScans(identity);
            for (int i = 0; i < scans.Length; i++)
                FillRectangle(brush, scans[i]);
        }

        /// <summary>
        /// Sets the clipping region to the specified rectangle (in world coordinates: the rectangle is mapped through the current transform).
        /// </summary>
        /// <param name="rect">The rectangle to clip to.</param>
        /// <param name="combineMode">The combine mode for the clipping operation (default Replace).</param>
        public void SetClip(Rectangle rect, CombineMode combineMode = CombineMode.Replace)
            => SetClip(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), combineMode);

        /// <summary>
        /// Sets the clipping region to the specified rectangle (in world coordinates: the rectangle is mapped through the current transform).
        /// A rectangle with a negative size is the same rectangle with its corner at the other end.
        /// </summary>
        /// <param name="rect">The rectangle to clip to.</param>
        /// <param name="combineMode">The combine mode for the clipping operation (default Replace).</param>
        public void SetClip(RectangleF rect, CombineMode combineMode = CombineMode.Replace)
        {
            ThrowIfDisposed();
            using (var world = new Region(NormalizeRect(rect)))
                SetClip(world, combineMode);
        }

        /// <summary>
        /// Sets the clipping region to the specified path (in world coordinates: the path is mapped through the current transform).
        /// </summary>
        /// <param name="path">The path to clip to.</param>
        /// <param name="combineMode">The combine mode for the clipping operation (default Replace).</param>
        public void SetClip(GraphicsPath path, CombineMode combineMode = CombineMode.Replace)
        {
            ThrowIfDisposed();
            if (path == null) throw new ArgumentNullException(nameof(path));
            using (var world = new Region(path))
                SetClip(world, combineMode);
        }

        /// <summary>
        /// Sets the clipping region to the specified region (in world coordinates: the region is mapped through the current transform).
        /// </summary>
        /// <param name="region">The region to clip to.</param>
        /// <param name="combineMode">The combine mode for the clipping operation (default Replace).</param>
        public void SetClip(Region region, CombineMode combineMode = CombineMode.Replace)
        {
            ThrowIfDisposed();
            if (region == null) throw new ArgumentNullException(nameof(region));
            using (var device = ToClipSpace(region))
                ApplyClip(device, combineMode);
            OnClipChanged();
        }

        /// <summary>
        /// Intersects the clipping region with the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to intersect with.</param>
        public void IntersectClip(Rectangle rect) => SetClip(rect, CombineMode.Intersect);

        /// <summary>
        /// Intersects the clipping region with the specified rectangle.
        /// </summary>
        /// <param name="rect">The rectangle to intersect with.</param>
        public void IntersectClip(RectangleF rect) => SetClip(rect, CombineMode.Intersect);

        /// <summary>
        /// Intersects the clipping region with the specified region.
        /// </summary>
        /// <param name="region">The region to intersect with.</param>
        public void IntersectClip(Region region) => SetClip(region, CombineMode.Intersect);

        /// <summary>
        /// Excludes the specified rectangle from the clipping region.
        /// </summary>
        /// <param name="rect">The rectangle to exclude.</param>
        public void ExcludeClip(Rectangle rect) => SetClip(rect, CombineMode.Exclude);

        /// <summary>
        /// Excludes the specified region from the clipping region.
        /// </summary>
        /// <param name="region">The region to exclude.</param>
        public void ExcludeClip(Region region) => SetClip(region, CombineMode.Exclude);

        /// <summary>
        /// Resets the clipping region to an infinite region.
        /// </summary>
        public void ResetClip()
        {
            ThrowIfDisposed();
            ReplaceClip(new Region());
            OnClipChanged();
        }

        /// <summary>
        /// Translates the clipping region by the specified amount, in world coordinates (the offset is mapped through the current transform).
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        public void TranslateClip(float dx, float dy)
        {
            ThrowIfDisposed();
            using (var m = WorldToClipSpace())
            {
                var v = new[] { new PointF(dx, dy) };
                m.TransformVectors(v);
                _clip.Translate(v[0].X, v[0].Y);
            }

            _clipVersion++;
            OnClipChanged();
        }

        /// <summary>
        /// Translates the clipping region by the specified amount, in world coordinates.
        /// </summary>
        /// <param name="dx">The horizontal translation.</param>
        /// <param name="dy">The vertical translation.</param>
        public void TranslateClip(int dx, int dy) => TranslateClip((float)dx, (float)dy);

        // The members of IDrawingContext name clips in the coordinates of the surface: that is how clips are recorded, replayed and passed between the
        // contexts of the library (and an importer works out device coordinates itself). A caller of Graphics uses the world coordinates above.
        Region IDrawingContext.Clip
        {
            get => DeviceClip;
            set => DeviceClip = value;
        }

        void IDrawingContext.SetClip(RectangleF rect, CombineMode mode)
        {
            ThrowIfDisposed();
            using (var region = new Region(ToRectangleF(NormalizeRect(rect))))
                ApplyClipAndNotify(region, mode);
        }

        void IDrawingContext.SetClip(GraphicsPath path, CombineMode mode)
        {
            ThrowIfDisposed();
            if (path == null) throw new ArgumentNullException(nameof(path));
            using (var region = new Region(path))
                ApplyClipAndNotify(region, mode);
        }

        void IDrawingContext.SetClip(Region region, CombineMode mode)
        {
            ThrowIfDisposed();
            if (region == null) throw new ArgumentNullException(nameof(region));
            ApplyClipAndNotify(region, mode);
        }

        void IDrawingContext.IntersectClip(RectangleF rect) => ((IDrawingContext)this).SetClip(rect, CombineMode.Intersect);
        void IDrawingContext.IntersectClip(Region region) => ((IDrawingContext)this).SetClip(region, CombineMode.Intersect);
        void IDrawingContext.ExcludeClip(Rectangle rect) => ((IDrawingContext)this).SetClip(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), CombineMode.Exclude);
        void IDrawingContext.ExcludeClip(Region region) => ((IDrawingContext)this).SetClip(region, CombineMode.Exclude);

        void IDrawingContext.TranslateClip(float dx, float dy)
        {
            ThrowIfDisposed();
            _clip.Translate(ToPixels(dx, PageUnit), ToPixels(dy, PageUnit));
            _clipVersion++;
            OnClipChanged();
        }

        // a region in the coordinates of the surface is combined into the clip
        internal void ApplyDeviceClip(Region region, CombineMode mode) => ((IDrawingContext)this).SetClip(region, mode);

        private void ApplyClipAndNotify(Region region, CombineMode mode)
        {
            try
            {
                ApplyClip(region, mode);
            }
            catch (Drawing2D.RegionTooComplexException)
            {
                // a picture that narrows its clip thousands of times with shapes that cannot be merged: the clip stays as it was (the same as a clip record that was not played),
                // where the library would otherwise run out of stack
            }

            OnClipChanged();
        }

        // no world transform, and a page unit that is the pixel (a page scale does not count)
        internal bool HasNoWorldTransform => _transform.IsIdentity && (PageUnit == GraphicsUnit.Pixel || PageUnit == GraphicsUnit.Display);

        private bool HasRotationOrShear
        {
            get { var e = _transform.Elements; return e[1] != 0f || e[2] != 0f; }
        }

        private static RectangleF NormalizeRect(RectangleF r)
        {
            float x = r.Width < 0f ? r.X + r.Width : r.X;
            float y = r.Height < 0f ? r.Y + r.Height : r.Y;
            return new RectangleF(x, y, Math.Abs(r.Width), Math.Abs(r.Height));
        }

        /// <summary>
        /// Saves the current graphics state and returns a GraphicsState object.
        /// </summary>
        /// <returns>The saved graphics state.</returns>
        public virtual GraphicsState Save()
        {
            ThrowIfDisposed();
            var state = CreateState();
            _stateStack.Add(state);
            return state;
        }

        /// <summary>
        /// Restores the graphics state to the specified state.
        /// </summary>
        /// <param name="graphicsState">The graphics state to restore.</param>
        public virtual void Restore(GraphicsState graphicsState)
        {
            ThrowIfDisposed();
            if (graphicsState == null) throw new ArgumentNullException(nameof(graphicsState));
            ApplyState(graphicsState);

            int idx = _stateStack.LastIndexOf(graphicsState);
            if (idx >= 0)
                _stateStack.RemoveRange(idx, _stateStack.Count - idx);
        }

        /// <summary>
        /// Begins a graphics container and saves the current state.
        /// </summary>
        /// <returns>The graphics container.</returns>
        public virtual GraphicsContainer BeginContainer()
        {
            ThrowIfDisposed();
            var state = Save();
            var container = new GraphicsContainer(state);
            _containerStack.Add(container);
            return container;
        }

        /// <summary>
        /// Begins a graphics container with the specified destination and source rectangles and unit.
        /// </summary>
        /// <param name="dstRect">The destination rectangle.</param>
        /// <param name="srcRect">The source rectangle.</param>
        /// <param name="unit">The graphics unit for the rectangles.</param>
        /// <returns>The graphics container.</returns>
        public virtual GraphicsContainer BeginContainer(RectangleF dstRect, RectangleF srcRect, GraphicsUnit unit)
        {
            ThrowIfDisposed();
            if (unit == GraphicsUnit.World || unit == GraphicsUnit.Display)
                throw new ArgumentException("The unit of a container must not be World or Display.", nameof(unit));
            var container = BeginContainer();

            float sx = srcRect.Width == 0f ? 1f : dstRect.Width / srcRect.Width;
            float sy = srcRect.Height == 0f ? 1f : dstRect.Height / srcRect.Height;

            var m = new Matrix();
            m.Translate(dstRect.X, dstRect.Y, MatrixOrder.Append);
            m.Scale(sx, sy, MatrixOrder.Append);
            m.Translate(-srcRect.X, -srcRect.Y, MatrixOrder.Append);
            MultiplyTransform(m, MatrixOrder.Append);

            PageUnit = unit;
            return container;
        }

        /// <summary>
        /// Ends a graphics container and restores the previous state.
        /// </summary>
        /// <param name="container">The graphics container to end.</param>
        public virtual void EndContainer(GraphicsContainer container)
        {
            ThrowIfDisposed();
            if (container == null) throw new ArgumentNullException(nameof(container));
            Restore(container.State);
            _containerStack.Remove(container);
        }

        /// <summary>
        /// Clears the graphics surface with the specified color.
        /// </summary>
        /// <param name="color">The color to clear with.</param>
        public void Clear(Color color)
        {
            ThrowIfDisposed();
            ClearCore(color);
        }

        /// <summary>
        /// Core implementation that clears the surface. Override in a recording
        /// surface to capture the command instead of rasterizing.
        /// </summary>
        protected virtual void ClearCore(Color color)
        {
            if (_layerFrame != null)
            {
                LayerChild()?.ClearCore(color);
                return;
            }

            int bpp = Bitmap.GetBytesPerPixel(_target!._format);
            if (bpp < 3)
            {
                for (int y = 0; y < _target!._height; y++)
                for (int x = 0; x < _target!._width; x++)
                    _target!.SetPixel(x, y, color);
                return;
            }

            for (int y = 0; y < _target!._height; y++)
            {
                int row = y * _target!._stride;
                for (int x = 0; x < _target!._width; x++)
                {
                    int o = row + x * bpp;
                    _target!._pixels[o] = color.B;
                    _target!._pixels[o + 1] = color.G;
                    _target!._pixels[o + 2] = color.R;
                    if (bpp >= 4)
                        _target!._pixels[o + 3] = color.A;
                }
            }
        }

        /// <summary>
        /// Flushes the graphics buffer to the output device.
        /// </summary>
        public void Flush() { ThrowIfDisposed(); }

        /// <summary>
        /// Flushes the graphics buffer to the output device with the specified intention.
        /// </summary>
        /// <param name="intention">The flush intention.</param>
        public void Flush(FlushIntention intention) { ThrowIfDisposed(); }

        /// <summary>
        /// Copies a block of pixels from the screen to the graphics surface.
        /// </summary>
        /// <param name="sourceX">The x-coordinate of the source location.</param>
        /// <param name="sourceY">The y-coordinate of the source location.</param>
        /// <param name="destinationX">The x-coordinate of the destination location.</param>
        /// <param name="destinationY">The y-coordinate of the destination location.</param>
        /// <param name="blockRegionSize">The size of the block to copy.</param>
        /// <exception cref="PlatformNotSupportedException">Always thrown as screen capture is not supported.</exception>
        public void CopyFromScreen(int sourceX, int sourceY, int destinationX, int destinationY, Size blockRegionSize)
            => throw new PlatformNotSupportedException("Screen capture is not supported in this implementation.");

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ DrawImage overloads Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Draws the specified image at the specified point.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="point">The point where the image will be drawn.</param>
        public void DrawImage(Image image, Point point)
            => DrawImage(image, new Rectangle(point.X, point.Y, image?.Width ?? 0, image?.Height ?? 0));

        /// <summary>
        /// Draws the specified image at the specified point.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="point">The point where the image will be drawn.</param>
        public void DrawImage(Image image, PointF point)
            => DrawImage(image, new RectangleF(point.X, point.Y, image?.Width ?? 0, image?.Height ?? 0));

        /// <summary>
        /// Draws the specified image at the specified coordinates.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="x">The x-coordinate of the location.</param>
        /// <param name="y">The y-coordinate of the location.</param>
        public void DrawImage(Image image, int x, int y)
            => DrawImage(image, new Rectangle(x, y, image?.Width ?? 0, image?.Height ?? 0));

        /// <summary>
        /// Draws the specified image at the specified coordinates.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="x">The x-coordinate of the location.</param>
        /// <param name="y">The y-coordinate of the location.</param>
        public void DrawImage(Image image, float x, float y)
            => DrawImage(image, new RectangleF(x, y, image?.Width ?? 0, image?.Height ?? 0));

        /// <summary>
        /// Draws the specified image scaled to fit the specified rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        public void DrawImage(Image image, Rectangle destRect)
            => DrawImage(image, (RectangleF)destRect,
                         new RectangleF(0, 0, image?.Width ?? 0, image?.Height ?? 0),
                         GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified image scaled to fit the specified rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        public void DrawImage(Image image, RectangleF destRect)
            => DrawImage(image, destRect,
                         new RectangleF(0, 0, image?.Width ?? 0, image?.Height ?? 0),
                         GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified image transformed to fit the specified array of points.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoints">An array of points that define a parallelogram.</param>
        public void DrawImage(Image image, Point[] destPoints)
        {
            if (destPoints == null) throw new ArgumentNullException(nameof(destPoints));
            var pts = new PointF[destPoints.Length];
            for (int i = 0; i < destPoints.Length; i++)
                pts[i] = new PointF(destPoints[i].X, destPoints[i].Y);
            DrawImage(image, pts);
        }

        /// <summary>
        /// Draws the specified image transformed to fit the specified array of points.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoints">An array of points that define a parallelogram.</param>
        public void DrawImage(Image image, PointF[] destPoints)
            => DrawImage(image, destPoints,
                         new RectangleF(0, 0, image?.Width ?? 0, image?.Height ?? 0),
                         GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, Rectangle destRect, Rectangle srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, (RectangleF)destRect,
                         ToSrcPixelRect(new RectangleF(srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height), srcUnit, image),
                         GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, destRect, ToSrcPixelRect(srcRect, srcUnit, image), GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, Rectangle destRect, Rectangle srcRect, GraphicsUnit srcUnit, ImageAttributes? imageAttr)
            => DrawImage(image, (RectangleF)destRect,
                         ToSrcPixelRect(new RectangleF(srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height), srcUnit, image),
                         GraphicsUnit.Pixel, imageAttr);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? imageAttr)
        {
            ThrowIfDisposed();
            if (image == null) throw new ArgumentNullException(nameof(image));
            ThrowIfWorldSourceUnit(srcUnit);
            if (image is SvgImage scene)
            {
                if (imageAttr == null)
                {
                    DrawSceneImage(scene, destRect, ToSrcPixelRect(srcRect, srcUnit, image));
                    return;
                }

                // Image attributes (a color matrix, an opacity) act on pixels: the scene is drawn as the bitmap it renders to
                using (var rendered = scene.RenderToBitmap())
                    DrawImageCore(rendered, destRect, ToSrcPixelRect(srcRect, srcUnit, image), GraphicsUnit.Pixel, imageAttr);
                return;
            }

            if (image is Imaging.Metafile picture && imageAttr == null && IsWholeImage(picture, srcRect, srcUnit))
            {
                // a metafile is played at the size it is drawn, not rasterised at its own size first
                picture.PlayInto(this, destRect);
                return;
            }

            DrawImageCore(image, destRect, srcRect, srcUnit, imageAttr);
        }

        /// <summary>
        /// Core implementation that draws a scaled image. Override in a recording
        /// surface to capture the command instead of rasterizing.
        /// </summary>
        protected virtual void DrawImageCore(Image image, RectangleF destRect, RectangleF srcRect,
                                             GraphicsUnit srcUnit, ImageAttributes? imageAttr)
        {
            if (_layerFrame != null)
            {
                LayerChild()?.DrawImageCore(image, destRect, srcRect, srcUnit, imageAttr);
                return;
            }

            bool disposeSrc;
            Bitmap src = GetBitmapSource(image, out disposeSrc);
            try
            {
                var sr = ToSrcPixelRect(srcRect, srcUnit, image);
                var e = _transform.Elements;
                if (_transform.IsIdentity)
                {
                    var d = DeviceRect(ToRectangleF(destRect));
                    ImageRenderer.Render(_target!, src, d, sr, GetClipRect(), InterpolationMode, CompositingMode, imageAttr, PixelOffsetIsHalf);
                }
                else if (e[1] == 0f && e[2] == 0f && e[0] > 0f && e[3] > 0f)
                {
                    // the world transform scales and moves the rectangle (as it does what a path draws)
                    var d = DeviceRect(new RectangleF(destRect.X * e[0] + e[4], destRect.Y * e[3] + e[5], destRect.Width * e[0], destRect.Height * e[3]));
                    ImageRenderer.Render(_target!, src, d, sr, GetClipRect(), InterpolationMode, CompositingMode, imageAttr, PixelOffsetIsHalf);
                }
                else
                {
                    // turned, skewed or mirrored: the image is drawn into the parallelogram that the rectangle becomes
                    var pts = new[] { new PointF(destRect.Left, destRect.Top), new PointF(destRect.Right, destRect.Top), new PointF(destRect.Left, destRect.Bottom) };
                    _transform.TransformPoints(pts);
                    ImageRenderer.RenderAffine(_target!, src, DevicePoints(pts), sr, GetClipRect(), InterpolationMode, CompositingMode, imageAttr, PixelOffsetIsHalf);
                }
            }
            finally
            {
                if (disposeSrc) src.Dispose();
            }
        }

        /// <summary>
        /// Draws the specified portion of the image at the specified point.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoint">The point where the image will be drawn.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, PointF destPoint, RectangleF srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, destPoint, srcRect, srcUnit, null);

        /// <summary>
        /// Draws the specified portion of the image at the specified point with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoint">The point where the image will be drawn.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, PointF destPoint, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? imageAttr)
            => DrawImage(image, new RectangleF(destPoint.X, destPoint.Y, srcRect.Width, srcRect.Height),
                         srcRect, srcUnit, imageAttr);

        /// <summary>
        /// Draws the specified portion of the image transformed to fit the specified array of points.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoints">An array of points that define a parallelogram.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, destPoints, srcRect, srcUnit, null);

        /// <summary>
        /// Draws the specified portion of the image transformed to fit the specified array of points with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destPoints">An array of points that define a parallelogram.</param>
        /// <param name="srcRect">The portion of the image to draw.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, PointF[] destPoints, RectangleF srcRect, GraphicsUnit srcUnit, ImageAttributes? imageAttr)
        {
            ThrowIfDisposed();
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (destPoints == null) throw new ArgumentNullException(nameof(destPoints));
            ThrowIfWorldSourceUnit(srcUnit);
            if (destPoints.Length != 3)
                throw new ArgumentException("Exactly three points (upper-left, upper-right, lower-left of a parallelogram) are required.", nameof(destPoints));
            if (image is SvgImage scene)
            {
                if (imageAttr == null)
                {
                    DrawSceneImage(scene, destPoints, ToSrcPixelRect(srcRect, srcUnit, image));
                    return;
                }

                using (var rendered = scene.RenderToBitmap())
                    DrawImageCore(rendered, destPoints, ToSrcPixelRect(srcRect, srcUnit, image), GraphicsUnit.Pixel, imageAttr);
                return;
            }

            if (image is Imaging.Metafile picture && imageAttr == null && IsWholeImage(picture, srcRect, srcUnit))
            {
                float w = picture.Width, h = picture.Height;
                float m11 = (destPoints[1].X - destPoints[0].X) / w, m12 = (destPoints[1].Y - destPoints[0].Y) / w;
                float m21 = (destPoints[2].X - destPoints[0].X) / h, m22 = (destPoints[2].Y - destPoints[0].Y) / h;
                GraphicsState saved = Save();
                try
                {
                    using (var map = new Matrix(m11, m12, m21, m22, destPoints[0].X, destPoints[0].Y))
                        MultiplyTransform(map, MatrixOrder.Prepend);
                    picture.PlayInto(this, new RectangleF(0f, 0f, w, h));
                }
                finally
                {
                    Restore(saved);
                }

                return;
            }

            DrawImageCore(image, destPoints, srcRect, srcUnit, imageAttr);
        }

        /// <summary>
        /// Core implementation that draws an affine-transformed image. Override in
        /// a recording surface to capture the command instead of rasterizing.
        /// </summary>
        protected virtual void DrawImageCore(Image image, PointF[] destPoints, RectangleF srcRect,
                                             GraphicsUnit srcUnit, ImageAttributes? imageAttr)
        {
            if (_layerFrame != null)
            {
                LayerChild()?.DrawImageCore(image, destPoints, srcRect, srcUnit, imageAttr);
                return;
            }

            bool disposeSrc;
            Bitmap src = GetBitmapSource(image, out disposeSrc);
            try
            {
                var worldPoints = ToPointFs(destPoints);
                if (!_transform.IsIdentity)
                {
                    _transform.TransformPoints(worldPoints);
                }

                var pts = DevicePoints(worldPoints);
                var sr  = ToSrcPixelRect(srcRect, srcUnit, image);
                ImageRenderer.RenderAffine(_target!, src, pts, sr, GetClipRect(), InterpolationMode, CompositingMode, imageAttr, PixelOffsetIsHalf);
            }
            finally
            {
                if (disposeSrc) src.Dispose();
            }
        }

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcX">The x-coordinate of the source rectangle.</param>
        /// <param name="srcY">The y-coordinate of the source rectangle.</param>
        /// <param name="srcWidth">The width of the source rectangle.</param>
        /// <param name="srcHeight">The height of the source rectangle.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight,
            GraphicsUnit srcUnit)
            => DrawImage(image, (RectangleF)destRect,
                ToSrcPixelRect(new RectangleF(srcX, srcY, srcWidth, srcHeight), srcUnit, image),
                GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcX">The x-coordinate of the source rectangle.</param>
        /// <param name="srcY">The y-coordinate of the source rectangle.</param>
        /// <param name="srcWidth">The width of the source rectangle.</param>
        /// <param name="srcHeight">The height of the source rectangle.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight,
            GraphicsUnit srcUnit, ImageAttributes? imageAttr)
            => DrawImage(image, (RectangleF)destRect,
                ToSrcPixelRect(new RectangleF(srcX, srcY, srcWidth, srcHeight), srcUnit, image),
                GraphicsUnit.Pixel, imageAttr);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcX">The x-coordinate of the source rectangle.</param>
        /// <param name="srcY">The y-coordinate of the source rectangle.</param>
        /// <param name="srcWidth">The width of the source rectangle.</param>
        /// <param name="srcHeight">The height of the source rectangle.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight,
            GraphicsUnit srcUnit)
            => DrawImage(image, (RectangleF)destRect,
                ToSrcPixelRect(new RectangleF(srcX, srcY, srcWidth, srcHeight), srcUnit, image),
                GraphicsUnit.Pixel, null);

        /// <summary>
        /// Draws the specified portion of the image scaled to fit the specified destination rectangle with the specified attributes.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="destRect">The rectangle that specifies the location and size of the drawn image.</param>
        /// <param name="srcX">The x-coordinate of the source rectangle.</param>
        /// <param name="srcY">The y-coordinate of the source rectangle.</param>
        /// <param name="srcWidth">The width of the source rectangle.</param>
        /// <param name="srcHeight">The height of the source rectangle.</param>
        /// <param name="srcUnit">The unit of measure for the source rectangle.</param>
        /// <param name="imageAttr">The image attributes to use for drawing.</param>
        public void DrawImage(Image image, Rectangle destRect, float srcX, float srcY, float srcWidth, float srcHeight,
            GraphicsUnit srcUnit, ImageAttributes? imageAttr)
            => DrawImage(image, (RectangleF)destRect,
                ToSrcPixelRect(new RectangleF(srcX, srcY, srcWidth, srcHeight), srcUnit, image),
                GraphicsUnit.Pixel, imageAttr);

        /// <summary>
        /// Draws the specified image at the specified point without scaling.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="point">The point where the image will be drawn.</param>
        public void DrawImageUnscaled(Image image, Point point)
        {
            ThrowIfDisposed();
            if (image == null) throw new ArgumentNullException(nameof(image));
            DrawImage(image, new Rectangle(point.X, point.Y, image.Width, image.Height));
        }

        /// <summary>
        /// Draws the specified image at the specified point without scaling and clips if necessary.
        /// </summary>
        /// <param name="image">The image to draw.</param>
        /// <param name="rect">The rectangle that specifies the location and size of the drawn image.</param>
        public void DrawImageUnscaledAndClipped(Image image, Rectangle rect)
        {
            ThrowIfDisposed();
            if (image == null) throw new ArgumentNullException(nameof(image));
            var dst = new Rectangle(rect.X, rect.Y,
                Math.Min(rect.Width, image.Width),
                Math.Min(rect.Height, image.Height));
            DrawImage(image, dst);
        }

        private static Bitmap GetBitmapSource(Image image, out bool disposeAfterUse)
        {
            if (image is Bitmap bitmap)
            {
                disposeAfterUse = false;
                return bitmap;
            }

            if (image is Imaging.Metafile metafile)
            {
                disposeAfterUse = true;
                return metafile.RenderToBitmap();
            }

            throw new NotSupportedException("Only Bitmap and Metafile images are currently supported.");
        }

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ DrawImage source-rect unit conversion Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        private static void ThrowIfEmptyEllipseRect(RectangleF rect)
        {
            if (!(rect.Width > 0f) || !(rect.Height > 0f))
                throw new ArgumentException("The width and height of the bounding rectangle must be greater than zero.", nameof(rect));
        }

        private static void ThrowIfWorldSourceUnit(GraphicsUnit srcUnit)
        {
            if (srcUnit == GraphicsUnit.World)
                throw new ArgumentException("GraphicsUnit.World is not a valid unit for a source rectangle.", nameof(srcUnit));
        }

        private static bool IsWholeImage(Image image, RectangleF srcRect, GraphicsUnit srcUnit)
        {
            RectangleF pixels = ToSrcPixelRect(srcRect, srcUnit, image);
            return Math.Abs(pixels.X) < 0.5f && Math.Abs(pixels.Y) < 0.5f
                && Math.Abs(pixels.Width - image.Width) < 0.5f && Math.Abs(pixels.Height - image.Height) < 0.5f;
        }

        private static RectangleF ToSrcPixelRect(RectangleF srcRect, GraphicsUnit srcUnit, Image src)
        {
            ThrowIfWorldSourceUnit(srcUnit);
            if (srcUnit == GraphicsUnit.Pixel) return srcRect;
            float dpiX = src.HorizontalResolution;
            float dpiY = src.VerticalResolution;
            return new RectangleF(
                SrcUnitToPixel(srcRect.X,      srcUnit, dpiX),
                SrcUnitToPixel(srcRect.Y,      srcUnit, dpiY),
                SrcUnitToPixel(srcRect.Width,  srcUnit, dpiX),
                SrcUnitToPixel(srcRect.Height, srcUnit, dpiY));
        }

        private static float SrcUnitToPixel(float value, GraphicsUnit unit, float dpi)
        {
            switch (unit)
            {
                case GraphicsUnit.Pixel:      return value;
                case GraphicsUnit.Point:      return value * dpi / 72f;
                case GraphicsUnit.Inch:       return value * dpi;
                case GraphicsUnit.Document:   return value * dpi / 300f;
                case GraphicsUnit.Millimeter: return value * dpi / 25.4f;
                default:                      return value;
            }
        }

        /// <summary>
        /// Gets the nearest color to the specified color.
        /// </summary>
        /// <param name="color">The color to find the nearest match for.</param>
        /// <returns>The nearest color.</returns>
        public Color GetNearestColor(Color color)
        {
            ThrowIfDisposed();
            return color;
        }

        /// <summary>
        /// Determines whether the specified point (in world coordinates) is visible: the pixel it falls on is inside the clipping region and the surface.
        /// </summary>
        /// <param name="point">The point to check.</param>
        /// <returns>True if the point is visible; otherwise, false.</returns>
        public bool IsVisible(PointF point) => IsVisible(point.X, point.Y);

        /// <summary>
        /// Determines whether the specified point is visible within the clipping region.
        /// </summary>
        /// <param name="point">The point to check.</param>
        /// <returns>True if the point is visible; otherwise, false.</returns>
        public bool IsVisible(Point point) => IsVisible((float)point.X, (float)point.Y);

        /// <summary>
        /// Determines whether the specified point is visible within the clipping region.
        /// </summary>
        /// <param name="x">The X coordinate of the point.</param>
        /// <param name="y">The Y coordinate of the point.</param>
        /// <returns>True if the point is visible; otherwise, false.</returns>
        public bool IsVisible(int x, int y) => IsVisible((float)x, (float)y);

        /// <summary>
        /// Determines whether the specified point is visible within the clipping region.
        /// </summary>
        /// <param name="x">The X coordinate of the point.</param>
        /// <param name="y">The Y coordinate of the point.</param>
        /// <returns>True if the point is visible; otherwise, false.</returns>
        public bool IsVisible(float x, float y)
        {
            ThrowIfDisposed();
            var p = new[] { new PointF(x, y) };
            using (var m = WorldToClipSpace())
                m.TransformPoints(p);
            double px = Math.Floor((double)p[0].X + 0.5), py = Math.Floor((double)p[0].Y + 0.5);
            if (!(px >= int.MinValue && px <= int.MaxValue && py >= int.MinValue && py <= int.MaxValue)) return false;
            if (_device == null && (px < 0 || py < 0 || px >= Width || py >= Height)) return false;
            return _clip.IsVisible((int)px, (int)py, null);
        }

        /// <summary>
        /// Determines whether any part of the specified rectangle (in world coordinates) is visible within the clipping region.
        /// A rectangle with a negative size is the same rectangle with its corner at the other end.
        /// </summary>
        /// <param name="rect">The rectangle to check.</param>
        /// <returns>True if the rectangle is visible; otherwise, false.</returns>
        public bool IsVisible(RectangleF rect)
        {
            ThrowIfDisposed();
            // GDI+ takes a rectangle with a negative size as it is, which has no area, when nothing moves it (no world transform) and when it
            // is rotated or sheared; a rectangle that is only moved or scaled is the same rectangle with its corner at the other end.
            if ((rect.Width < 0f || rect.Height < 0f) && (HasNoWorldTransform || HasRotationOrShear)) return false;
            using (var world = new Region(NormalizeRect(rect)))
            using (var device = ToClipSpace(world))
            {
                var surface = _device == null ? new RectangleF(0f, 0f, Width, Height) : (RectangleF?)null;
                if (surface.HasValue) device.Intersect(surface.Value);
                return _clip.Overlaps(device);
            }
        }

        /// <summary>
        /// Determines whether any part of the specified rectangle is visible within the clipping region.
        /// </summary>
        /// <param name="rect">The rectangle to check.</param>
        /// <returns>True if the rectangle is visible; otherwise, false.</returns>
        public bool IsVisible(Rectangle rect) => IsVisible(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Determines whether any part of the specified rectangle is visible within the clipping region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <returns>True if the rectangle is visible; otherwise, false.</returns>
        public bool IsVisible(float x, float y, float width, float height) => IsVisible(new RectangleF(x, y, width, height));

        /// <summary>
        /// Determines whether any part of the specified rectangle is visible within the clipping region.
        /// </summary>
        /// <param name="x">The X coordinate of the rectangle.</param>
        /// <param name="y">The Y coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <returns>True if the rectangle is visible; otherwise, false.</returns>
        public bool IsVisible(int x, int y, int width, int height) => IsVisible(new RectangleF(x, y, width, height));

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ Virtual hooks for recording surfaces Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Called after the world transform changes. Override in a recording
        /// surface to capture the new transform state.
        /// </summary>
        protected virtual void OnTransformChanged() { }

        /// <summary>
        /// Called after the clip region changes. Override in a recording
        /// surface to capture the new clip state.
        /// </summary>
        protected virtual void OnClipChanged() { }

        /// <summary>
        /// Called after a rendering hint, page unit, page scale, or rendering
        /// origin changes. Override in a recording surface to capture the new value.
        /// </summary>
        /// <param name="hintValue">The new hint value.</param>
        protected virtual void OnHintChanged(object hintValue) { }

        /// <summary>
        /// Releases all resources used by the Graphics object.
        /// </summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_target != null && _clipMask != null && ReferenceEquals(_target.ActiveClip, _clipMask))
                _target.ActiveClip = null;
            if (_target != null)
                _target.BlendInLinearLight = false;
            var openLayers = _layerRecords.Count;
            DisposeLayers();
            _clip.Dispose();
            _transform.Dispose();
            if (openLayers > 0)
                throw new InvalidOperationException("The Graphics was disposed while " + openLayers + " layer(s) were still open: call EndLayer for every BeginLayer.");
        }

        private GraphicsState CreateState()
        {
            var state = NewState();
            state.ClipMaskCache = CurrentMaskCache();
            return state;
        }

        private GraphicsState NewState()
            => new GraphicsState(
                _transform.Clone(),
                _clip.Clone(),
                PageUnit,
                PageScale,
                SmoothingMode,
                InterpolationMode,
                CompositingMode,
                CompositingQuality,
                PixelOffsetMode,
                TextRenderingHint,
                _renderingOrigin,
                _textContrast);

        private void ApplyState(GraphicsState state)
        {
            ReplaceClip(state.Clip.Clone());
            if (state.ClipMaskCache != null)
            {
                _maskCache = state.ClipMaskCache;
                _maskCacheVersion = _clipVersion;
            }

            _transform.Dispose();
            _transform = state.Transform.Clone();
            PageUnit = state.PageUnit;
            PageScale = state.PageScale;
            SmoothingMode = state.SmoothingMode;
            InterpolationMode = state.InterpolationMode;
            CompositingMode = state.CompositingMode;
            CompositingQuality = state.CompositingQuality;
            PixelOffsetMode = state.PixelOffsetMode;
            TextRenderingHint = state.TextRenderingHint;
            _renderingOrigin = state.RenderingOrigin;
            _textContrast = state.TextContrast;
        }

        private void ApplyClip(Region region, CombineMode mode)
        {
            _clipVersion++;
            switch (mode)
            {
                case CombineMode.Replace:
                    ReplaceClip(region.Clone());
                    break;
                case CombineMode.Intersect:
                    _clip.Intersect(region);
                    break;
                case CombineMode.Union:
                    _clip.Union(region);
                    break;
                case CombineMode.Xor:
                    _clip.Xor(region);
                    break;
                case CombineMode.Exclude:
                    _clip.Exclude(region);
                    break;
                case CombineMode.Complement:
                    _clip.Complement(region);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        private void ReplaceClip(Region newClip)
        {
            _clip.Dispose();
            _clip = newClip;
            _clipVersion++;
        }

        // The bounds of the clip are handed to every drawing call. A clip that is more than a rectangle (a path, a union, an exclusion) is also given to the
        // bitmap as a mask of its pixels, which the compositor honours; the mask is rebuilt only when the clip has changed.
        private int _clipVersion;
        private int _clipMaskVersion = -1;
        private Rendering.ClipMask? _clipMask;

        // the mask of the clip as it is now; a state that is saved keeps it, and restoring that state brings it back (the clip is the same then)
        private Rendering.ClipMaskCache? _maskCache;
        private int _maskCacheVersion = -1;

        private Rendering.ClipMaskCache CurrentMaskCache()
        {
            if (_maskCache == null || _maskCacheVersion != _clipVersion)
            {
                _maskCache = new Rendering.ClipMaskCache();
                _maskCacheVersion = _clipVersion;
            }

            return _maskCache;
        }

        private void SyncClipMask()
        {
            if (_target == null)
                return;

            if (_clipMaskVersion != _clipVersion || !ReferenceEquals(_clipMaskSource, _maskCache) || _maskCacheVersion != _clipVersion)
            {
                var cache = CurrentMaskCache();
                if (!cache.Built || !ReferenceEquals(cache.Device, _device))
                {
                    var surfaceRoot = SurfaceClip().Root;
                    cache.Mask = Rendering.ClipMask.IsPlain(surfaceRoot) ? null : Rendering.ClipMask.Build(surfaceRoot, _target.Width, _target.Height);
                    cache.Device = _device;
                    cache.Built = true;
                }

                _clipMask = cache.Mask;
                _clipMaskSource = cache;
                _clipMaskVersion = _clipVersion;
            }

            _target.ActiveClip = _clipMask;
            _target.BlendInLinearLight = _compositingQuality == CompositingQuality.HighQuality || _compositingQuality == CompositingQuality.GammaCorrected;
        }

        private Rendering.ClipMaskCache? _clipMaskSource;

        private Rectangle? GetClipRect()
        {
            SyncClipMask();
            var surface = _device == null ? new Rectangle(0, 0, Width, Height) : new Rectangle(0, 0, _target!.Width, _target.Height);
            return (_device == null ? _clip : SurfaceClip()).PixelRectangle(surface);
        }

        private float ToPixels(float value, GraphicsUnit unit)
        {
            float px;
            switch (unit)
            {
                case GraphicsUnit.Pixel:
                    px = value;
                    break;
                case GraphicsUnit.Point:
                    px = value * DpiX / 72f;
                    break;
                case GraphicsUnit.Inch:
                    px = value * DpiX;
                    break;
                case GraphicsUnit.Document:
                    px = value * DpiX / 300f;
                    break;
                case GraphicsUnit.Millimeter:
                    px = value * DpiX / 25.4f;
                    break;
                default:
                    px = value;
                    break;
            }

            return px * PageScale;
        }

        private PointF ToPointF(float x, float y)
            => new PointF(ToPixels(x, PageUnit), ToPixels(y, PageUnit));
        /// <summary>
        /// Converts a point from the current page unit to pixel coordinates.
        /// </summary>

        protected PointF ToPointF(PointF p)
            => new PointF(ToPixels(p.X, PageUnit), ToPixels(p.Y, PageUnit));

        private PointF[] ToPointFs(PointF[] points)
        {
            var arr = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++)
                arr[i] = ToPointF(points[i]);
            return arr;
        }

        /// <summary>
        /// Converts a rectangle from the current page unit to pixel coordinates.
        /// </summary>
        protected RectangleF ToRectangleF(RectangleF r)
            => new RectangleF(ToPixels(r.X, PageUnit), ToPixels(r.Y, PageUnit), ToPixels(r.Width, PageUnit), ToPixels(r.Height, PageUnit));

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(Graphics));
        }

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ DrawString overloads Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Draws the specified text at the specified location with the specified brush and font.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="x">The x-coordinate of the text location.</param>
        /// <param name="y">The y-coordinate of the text location.</param>
        public void DrawString(string s,Text.Font font, Brush brush, float x, float y)
            => DrawStringCore(s, font, brush,
                new RectangleF(x, y, 1e7f, 1e7f),
                new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Draws the specified text at the specified point with the specified brush and font.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="point">The point representing the text location.</param>
        public void DrawString(string s, Text.Font font, Brush brush, PointF point)
            => DrawStringCore(s, font, brush,
                new RectangleF(point.X, point.Y, 1e7f, 1e7f),
                new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Draws the specified text in the specified layout rectangle with the specified brush and font.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="layoutRect">The layout rectangle for the text.</param>
        public void DrawString(string s, Text.Font font, Brush brush, RectangleF layoutRect)
            => DrawStringCore(s, font, brush, layoutRect, null);

        /// <summary>
        /// Draws the specified text at the specified location with the specified brush, font, and format.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="x">The x-coordinate of the text location.</param>
        /// <param name="y">The y-coordinate of the text location.</param>
        /// <param name="format">The string format, or null for default.</param>
        public void DrawString(string s, Text.Font font, Brush brush, float x, float y, StringFormat? format)
            => DrawStringCore(s, font, brush,
                new RectangleF(x, y, 1e7f, 1e7f),
                format ?? new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Draws the specified text at the specified point with the specified brush, font, and format.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="point">The point representing the text location.</param>
        /// <param name="format">The string format, or null for default.</param>
        public void DrawString(string s, Text.Font font, Brush brush, PointF point, StringFormat? format)
            => DrawStringCore(s, font, brush,
                new RectangleF(point.X, point.Y, 1e7f, 1e7f),
                format ?? new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Draws the specified text in the specified layout rectangle with the specified brush, font, and format.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="layoutRect">The layout rectangle for the text.</param>
        /// <param name="format">The string format, or null for default.</param>
        public void DrawString(string s, Text.Font font, Brush brush, RectangleF layoutRect, StringFormat? format)
            => DrawStringCore(s, font, brush, layoutRect, format);

        /// <summary>
        /// Draws the text with an advance for every character, as the <c>dx</c> array of a text record gives them: the first character starts at the left of
        /// <paramref name="layoutRect"/>, the line at its top, and every next character <c>advances[i]</c> (in the current page units) after the one before it. The text is not wrapped, aligned or trimmed.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="layoutRect">Where the line starts (its left and top).</param>
        /// <param name="format">The string format, of which only the flags that are about the shape of the text are used, or null.</param>
        /// <param name="advances">The advance of every character; one entry for every character of <paramref name="s"/>.</param>
        /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
        /// <exception cref="ArgumentException"><paramref name="advances"/> has not one entry for every character of <paramref name="s"/>.</exception>
        public void DrawString(string s, Text.Font font, Brush brush, RectangleF layoutRect, StringFormat? format, IReadOnlyList<float> advances)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (advances == null) throw new ArgumentNullException(nameof(advances));
            if (advances.Count != s.Length) throw new ArgumentException("The advances need one entry for every character of the text.", nameof(advances));
            DrawStringCore(s, font, brush, layoutRect, format, advances);
        }

        /// <summary>
        /// Draws text with an advance for every character. The default draws every character that is not white space on its own, one advance after the other; a surface that can
        /// keep the string and the advances together (a recording, a metafile) overrides it.
        /// </summary>
        /// <remarks>Experimental: the surface may change before it is declared stable.</remarks>
        protected virtual void DrawStringCore(string s, Text.Font font, Brush brush, RectangleF layoutRect, StringFormat? format, IReadOnlyList<float> advances)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(s)) return;
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (brush == null) throw new ArgumentNullException(nameof(brush));

            using var single = format == null ? new StringFormat(StringFormat.GenericTypographic) : new StringFormat(format);
            single.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            single.Alignment = StringAlignment.Near;
            single.LineAlignment = StringAlignment.Near;
            float x = layoutRect.X;
            float width = Math.Max(layoutRect.Width, 1e5f);
            for (int i = 0; i < s.Length; i++)
            {
                // a character above U+FFFF is two entries of the advances (their sum is its advance) and is one glyph
                int length = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
                if (!char.IsWhiteSpace(s[i]))
                    DrawStringCore(s.Substring(i, length), font, brush, new RectangleF(x, layoutRect.Y, width, layoutRect.Height), single);

                for (int unit = 0; unit < length; unit++)
                    x += advances[i + unit];
                i += length - 1;
            }
        }

        /// <summary>
        /// Draws text using the supplied string, font, brush, and layout rectangle.
        /// </summary>
        protected virtual void DrawStringCore(
            string        s,
            Text.Font          font,
            Brush         brush,
            RectangleF    layoutRect,
            StringFormat? format)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(s)) return;
            if (font  == null) throw new ArgumentNullException(nameof(font));
            if (brush == null) throw new ArgumentNullException(nameof(brush));

            var pixelRect = ToRectangleF(layoutRect);
            var richOptions = new RichTextOptions(font.FontFamily, font.Size, font.Style)
            {
                Unit = font.Unit,
                Fallback = FontFallback ?? FontFallbackChain.Shared,
            };
            StringFormat drawFormat = format ?? StringFormat.GenericDefault;
            var lines = RunSegmenter.Segment(s, font, richOptions, drawFormat, richOptions.Fallback, gdiPlusParagraphDirection: true);

            // GDI+ keeps 1/6 em clear at both sides of the layout rectangle (and 1/8 em of height for the alignment of the block) unless the format is
            // typographic; the lines break against the rectangle without that padding, with advances 3 % wider than the glyphs are drawn at.
            bool typographic = drawFormat.IsTypographic;
            float em = TextLayoutEngine.FontSizeToPixels(font.Size, font.Unit, DpiY);
            RectangleF laid = pixelRect;
            if (!typographic)
            {
                float pad = em / 6f;
                laid.X += pad;
                if (laid.Width > 0f)
                    laid.Width = Math.Max(0.01f, laid.Width - 2f * pad);
                if (drawFormat.LineAlignment != StringAlignment.Near && laid.Height > 0f)
                    laid.Height = Math.Max(0.01f, laid.Height - em / 8f);
            }

            var richLines = TextLayoutEngine.Layout(lines, laid, format, DpiX, DpiY, gdiPlusBreaking: !typographic);
            if (richLines.Count == 0) return;

            richLines = StringBoxFitter.Fit(s, richLines, pixelRect, laid, drawFormat, (text, rect) =>
            {
                using var single = new StringFormat(drawFormat) { Trimming = StringTrimming.None, LineAlignment = StringAlignment.Near };
                single.FormatFlags |= StringFormatFlags.NoWrap;
                var oneRuns = RunSegmenter.Segment(text, font, richOptions, single, richOptions.Fallback, gdiPlusParagraphDirection: true);
                var one = TextLayoutEngine.Layout(oneRuns, rect, single, DpiX, DpiY, gdiPlusBreaking: !typographic);
                return one.Count > 0 ? one[0] : null;
            }, out bool clip);

            if (!clip)
            {
                RenderMultiRunLines(richLines, brush, drawFormat);
                return;
            }

            GraphicsState saved = Save();
            try
            {
                IntersectClip(layoutRect);
                RenderMultiRunLines(richLines, brush, drawFormat);
            }
            finally
            {
                Restore(saved);
            }
        }

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ DrawStringOnPath overloads Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Draws the specified text along the given baseline path.
        /// Each glyph is positioned on the path and rotated to follow the
        /// path tangent.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in the current page units.</param>
        public void DrawStringOnPath(string s, Text.Font font, Brush brush,
                                     Drawing2D.GraphicsPath baselinePath)
            => DrawStringOnPath(s, font, brush, baselinePath, null, null);

        /// <summary>
        /// Draws the specified text along the given baseline path.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in the current page units.</param>
        /// <param name="format">The string format (only <see cref="StringFormat.Alignment"/> is used), or null for default.</param>
        public void DrawStringOnPath(string s, Text.Font font, Brush brush,
                                     Drawing2D.GraphicsPath baselinePath, StringFormat? format)
            => DrawStringOnPath(s, font, brush, baselinePath, format, null);

        /// <summary>
        /// Draws the specified text along the given baseline path.
        /// </summary>
        /// <param name="s">The text to draw.</param>
        /// <param name="font">The font to draw with.</param>
        /// <param name="brush">The brush to draw the text with.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in the current page units.</param>
        /// <param name="format">The string format (only <see cref="StringFormat.Alignment"/> is used), or null for default.</param>
        /// <param name="options">Placement options (start offset, perpendicular offset, overflow), or null for defaults. Offsets are in the current page units.</param>
        public void DrawStringOnPath(string s, Text.Font font, Brush brush,
                                     Drawing2D.GraphicsPath baselinePath,
                                     StringFormat? format, TextOnPathOptions? options)
        {
            ThrowIfDisposed();
            if (font == null) throw new ArgumentNullException(nameof(font));
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            if (baselinePath == null) throw new ArgumentNullException(nameof(baselinePath));
            if (string.IsNullOrEmpty(s)) return;

            // Convert page-unit offsets to pixels (consistent with DrawString).
            TextOnPathOptions? pixelOptions = options != null
                ? new TextOnPathOptions
                {
                    StartOffset         = ToPixels(options.StartOffset, PageUnit),
                    PerpendicularOffset = ToPixels(options.PerpendicularOffset, PageUnit),
                    Alignment           = options.Alignment,
                    Overflow            = options.Overflow,
                }
                : null;

            GraphicsPath result = TextOnPathLayout.BuildPath(
                s, font, baselinePath, format, pixelOptions, DpiX, DpiY);

            if (result.PointCount > 0)
                FillTextPath(brush, result);
        }

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ MeasureString overloads Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Measures the specified text when drawn with the specified font.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font)
            => MeasureStringCore(text, font,
                new RectangleF(0f, 0f, float.MaxValue / 2f, float.MaxValue / 2f),
                new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Measures the specified text when drawn with the specified font within the specified width.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="width">The maximum width in pixels.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, int width, StringFormat? format)
            => MeasureString(text, font, new SizeF(width, 999999f), format);

        /// <summary>
        /// Measures the specified text when drawn with the specified font within the specified width.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="width">The maximum width of the layout area in the current page units.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, int width)
            => MeasureStringCore(text, font,
                new RectangleF(0f, 0f, width, float.MaxValue / 2f),
                null);

        /// <summary>
        /// Measures the specified text when drawn with the specified font within the specified layout area.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="layoutArea">The layout area in the current page units.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, SizeF layoutArea)
            => MeasureStringCore(text, font,
                new RectangleF(0f, 0f,
                    ToPixels(layoutArea.Width,  PageUnit),
                    ToPixels(layoutArea.Height, PageUnit)),
                null);

        /// <summary>
        /// Measures the specified text when drawn with the specified font within the specified layout area and format.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="layoutArea">The layout area in the current page units.</param>
        /// <param name="format">The string format, or null for default.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, SizeF layoutArea, StringFormat? format)
            => MeasureStringCore(text, font,
                new RectangleF(0f, 0f,
                    ToPixels(layoutArea.Width,  PageUnit),
                    ToPixels(layoutArea.Height, PageUnit)),
                format);

        /// <summary>
        /// Measures text in a layout area and reports how much of it fits, the way System.Drawing's overload with <c>charactersFitted</c> and <c>linesFilled</c> does.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="layoutArea">The layout area in the current page units.</param>
        /// <param name="format">The string format, or null for default.</param>
        /// <param name="charactersFitted">The number of characters in the lines that are shown, including the line breaks and the spaces that end a wrapped line.</param>
        /// <param name="linesFilled">The number of lines that are shown.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, SizeF layoutArea, StringFormat? format, out int charactersFitted, out int linesFilled)
        {
            if (font == null) throw new ArgumentNullException(nameof(font));
            charactersFitted = 0;
            linesFilled = 0;
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;

            float width = ToPixels(layoutArea.Width, PageUnit);
            float height = ToPixels(layoutArea.Height, PageUnit);
            if (GdiPlusTextMeasurer.CanMeasure(format))
                return GdiPlusTextMeasurer.Measure(text, font, width, height, format, DpiX, DpiY, out charactersFitted, out linesFilled, FontFallback ?? FontFallbackChain.Shared);

            SizeF size = MeasureStringCore(text, font, new RectangleF(0f, 0f, width, height), format);
            var lines = TextLayoutEngine.Layout(text, font, new RectangleF(0f, 0f, width, height), format, DpiX, DpiY);
            linesFilled = lines.Count;
            charactersFitted = text.Length;
            return size;
        }

        /// <summary>
        /// Measures the specified text when drawn with the specified font at the specified origin and format.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="origin">The origin point in the current page units.</param>
        /// <param name="format">The string format, or null for default.</param>
        /// <returns>The size of the text in pixels.</returns>
        public SizeF MeasureString(string text, Text.Font font, PointF origin, StringFormat? format)
            => MeasureStringCore(text, font,
                new RectangleF(origin.X, origin.Y, float.MaxValue / 2f, float.MaxValue / 2f),
                format ?? new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Core implementation for measuring text.
        /// </summary>
        /// <param name="text">The text to measure.</param>
        /// <param name="font">The font to measure with.</param>
        /// <param name="pixelRect">The layout rectangle in pixels.</param>
        /// <param name="format">The string format, or null for default.</param>
        /// <returns>The size of the text in pixels.</returns>
        private SizeF MeasureStringCore(
            string        text,
            Text.Font          font,
            RectangleF    pixelRect,
            StringFormat? format)
        {
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;
            if (font == null) throw new ArgumentNullException(nameof(font));

            if (GdiPlusTextMeasurer.CanMeasure(format))
                return GdiPlusTextMeasurer.Measure(text, font, pixelRect.Width, pixelRect.Height, format, DpiX, DpiY, out _, out _, FontFallback ?? FontFallbackChain.Shared);

            var lines = TextLayoutEngine.Layout(text, font, pixelRect, format, DpiX, DpiY);
            if (lines.Count == 0) return SizeF.Empty;

            float maxW = 0f;
            foreach (var line in lines)
                if (line.Width > maxW) maxW = line.Width;

            float totalH = lines.Count * lines[0].LineHeight;
            return new SizeF(maxW, totalH);
        }

        // Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬ Rich text methods Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬Ă˘â€ťâ‚¬

        /// <summary>
        /// Draws formatted rich text within the specified layout rectangle.
        /// </summary>
        public void DrawRichText(string text, RichTextOptions options, Brush defaultBrush,
                                  RectangleF layoutRect)
            => DrawRichText(text, options, defaultBrush, layoutRect, null);

        /// <summary>
        /// Draws formatted rich text within the specified layout rectangle.
        /// </summary>
        public void DrawRichText(string text, RichTextOptions options, Brush defaultBrush,
                                  RectangleF layoutRect, StringFormat? format)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(text)) return;
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (defaultBrush == null) throw new ArgumentNullException(nameof(defaultBrush));

            var pixelRect = ToRectangleF(layoutRect);
            var sf = format ?? StringFormat.GenericDefault;

            using var defaultFont = new Text.Font(options.FontFamily, options.EmSize,
                                                   options.FontStyle, options.Unit);
            var chain = options.Fallback ?? FontFallback;
            var runs = RunSegmenter.Segment(text, defaultFont, options, sf, chain);
            var lines = TextLayoutEngine.Layout(runs, pixelRect, sf, DpiX, DpiY);
            if (lines.Count == 0) return;

            RenderMultiRunLines(lines, defaultBrush, sf);
        }

        /// <summary>Measures rich text within the specified layout area.</summary>
        public SizeF MeasureRichText(string text, RichTextOptions options, SizeF layoutArea)
            => MeasureRichText(text, options, layoutArea, null);

        /// <summary>
        /// Measures the formatted rich text within the specified layout area.
        /// </summary>
        public SizeF MeasureRichText(string text, RichTextOptions options, SizeF layoutArea,
                                      StringFormat? format)
        {
            if (string.IsNullOrEmpty(text)) return SizeF.Empty;
            if (options == null) throw new ArgumentNullException(nameof(options));

            var pixelRect = new RectangleF(0f, 0f,
                ToPixels(layoutArea.Width, PageUnit),
                ToPixels(layoutArea.Height, PageUnit));
            var sf = format ?? StringFormat.GenericDefault;

            using var defaultFont = new Text.Font(options.FontFamily, options.EmSize,
                                                   options.FontStyle, options.Unit);
            var chain = options.Fallback ?? FontFallback;
            var runs = RunSegmenter.Segment(text, defaultFont, options, sf, chain);
            var lines = TextLayoutEngine.Layout(runs, pixelRect, sf, DpiX, DpiY);
            if (lines.Count == 0) return SizeF.Empty;

            float maxW = 0f;
            foreach (var line in lines)
                if (line.Width > maxW) maxW = line.Width;

            float totalH = 0f;
            foreach (var line in lines)
                totalH += line.LineHeight;

            return new SizeF(maxW, totalH);
        }

        /// <summary>
        /// Fills glyph geometry. An explicit <see cref="TextRenderingHint"/> decides whether glyph edges are
        /// smoothed: the antialiasing hints smooth them and the single-bit hints do not, whatever the
        /// <see cref="SmoothingMode"/> is. <see cref="TextRenderingHint.SystemDefault"/> follows the smoothing mode.
        /// </summary>
        /// <summary>
        /// Draws a colour glyph (an emoji of a font with COLR layers) as its stack of layers, each in its palette colour; the colour of the text
        /// stands for the layers that ask for the foreground colour. False when the glyph has no layers, and the caller draws its outline.
        /// </summary>
        private bool FillColorGlyph(Font.Ttf.Tables.TtfColorTable table, SolidBrush brush, GlyphOutlineRenderer renderer, GlyphRasterizer rasterizer,
                                    Font.Glyphs.GlyphId gid, float emScale, float x, float y)
        {
            if (!(gid is Font.Glyphs.GlyphUInt32Id id) || !table.TryGetLayers((int)id.Value, out int first, out int count))
                return false;

            for (int k = 0; k < count; k++)
            {
                table.GetLayer(first + k, out int layerGlyph, out int paletteIndex);
                Color color = brush.Color;
                if (paletteIndex != Font.Ttf.Tables.TtfColorTable.ForegroundColor && table.TryGetColor(paletteIndex, out uint argb))
                    color = Color.FromArgb((int)((argb >> 24) * brush.Color.A / 255), (int)(argb >> 16 & 0xFF), (int)(argb >> 8 & 0xFF), (int)(argb & 0xFF));

                using var layerPath = rasterizer.RenderGlyph(renderer, new Font.Glyphs.GlyphUInt32Id((uint)layerGlyph), emScale, x, y);
                if (layerPath.PointCount == 0)
                    continue;
                using var layerBrush = new SolidBrush(color);
                FillTextPath(layerBrush, layerPath);
            }
            return true;
        }

        private void FillTextPath(Brush brush, GraphicsPath path)
        {
            SmoothingMode saved = _smoothingMode;
            switch (_textRenderingHint)
            {
                case TextRenderingHint.AntiAlias:
                case TextRenderingHint.AntiAliasGridFit:
                case TextRenderingHint.ClearTypeGridFit:
                    _smoothingMode = SmoothingMode.AntiAlias;
                    break;
                case TextRenderingHint.SingleBitPerPixel:
                case TextRenderingHint.SingleBitPerPixelGridFit:
                    _smoothingMode = SmoothingMode.None;
                    break;
            }

            try
            {
                _glyphFill = true;
                FillPath(brush, path);
            }
            finally
            {
                _glyphFill = false;
                _smoothingMode = saved;
            }
        }

        private void RenderMultiRunLines(List<TextLine> lines, Brush defaultBrush,
                                          StringFormat sf)
        {
            float firstTabOffset;
            float[] tabStops = sf.GetTabStops(out firstTabOffset);

            var rendererCache = new Dictionary<IFont,
                (GlyphOutlineRenderer renderer, GlyphRasterizer rasterizer)>();

            // every hint except plain AntiAlias puts the text on whole pixels, so that the pixels of a label do not depend on where it is placed
            bool gridFit = _textRenderingHint != TextRenderingHint.AntiAlias;

            // whether the glyphs are filled with anti-aliasing: what FillTextPath does with the hint
            bool textAntiAlias;
            switch (_textRenderingHint)
            {
                case TextRenderingHint.AntiAlias:
                case TextRenderingHint.AntiAliasGridFit:
                case TextRenderingHint.ClearTypeGridFit:
                    textAntiAlias = true;
                    break;
                case TextRenderingHint.SingleBitPerPixel:
                case TextRenderingHint.SingleBitPerPixelGridFit:
                    textAntiAlias = false;
                    break;
                default:
                    textAntiAlias = _smoothingMode == SmoothingMode.AntiAlias || _smoothingMode == SmoothingMode.HighQuality;
                    break;
            }

            // only a plain shift of the page keeps the pixel rows of the text rows: with a scale or a rotation the baseline stays where it is
            float baselineShift = 0f, columnShift = 0f;
            if (gridFit)
            {
                using var surface = SurfaceTransform();
                float[] e = surface.Elements;
                if (Math.Abs(e[0] - 1f) < 1e-4f && Math.Abs(e[3] - 1f) < 1e-4f && Math.Abs(e[1]) < 1e-4f && Math.Abs(e[2]) < 1e-4f)
                    { baselineShift = e[5]; columnShift = e[4]; }
                else
                    gridFit = false;
            }

            // text that keeps its exact position (the AntiAlias hint) is still cached when the page is only shifted: the glyph is kept at each of the
            // sample positions inside a pixel (eighths across, quarters down), which is the resolution of the rasterizer
            float subPixelX = 0f, subPixelY = 0f;
            bool subPixel = false;
            if (!gridFit && _textRenderingHint == TextRenderingHint.AntiAlias)
            {
                using var surface = SurfaceTransform();
                float[] e = surface.Elements;
                if (Math.Abs(e[0] - 1f) < 1e-4f && Math.Abs(e[3] - 1f) < 1e-4f && Math.Abs(e[1]) < 1e-4f && Math.Abs(e[2]) < 1e-4f)
                    { subPixel = true; subPixelX = e[4]; subPixelY = e[5]; }
            }

            foreach (var line in lines)
            {
                int visibleCharacterIndex = 0;
                int visibleCharacterCount = 0;
                foreach (var countRun in line.Runs)
                {
                    var countFace = countRun.Font.FontFamily.GetFontFace(countRun.Font.Style);
                    for (int countIndex = 0; countIndex < countRun.Text.Length; countIndex++)
                    {
                        char countChar = countRun.Text[countIndex];
                        if (countChar != '\t' && countChar != '\r' && countChar != '\n' && !TextLayoutEngine.IsClusterTail(countRun.Text, countIndex, countFace))
                            visibleCharacterCount++;
                    }
                }

                foreach (var run in line.Runs)
                {
                    var fontFace = run.Font.FontFamily.GetFontFace(run.Font.Style);
                    if (fontFace == null) continue;

                    if (!rendererCache.TryGetValue(fontFace, out var cached))
                    {
                        cached = (new GlyphOutlineRenderer(fontFace), new GlyphRasterizer());
                        rendererCache[fontFace] = cached;
                    }
                    var (renderer, rasterizer) = cached;

                    var metrics = run.Font.FontFamily.GetMetricsData(run.Font.Style);
                    float emPixels = TextLayoutEngine.FontSizeToPixels(
                        run.Font.Size, run.Font.Unit, DpiY);
                    float emScale = metrics.UnitsPerEm > 0
                        ? (float)(emPixels / metrics.UnitsPerEm) : 1f;
                    float fallbackW = emPixels * TextLayoutEngine.DefaultCharWidthFactor;

                    var brush = run.Brush ?? defaultBrush;
                    float curX = run.X;

                    // a font with colour glyphs (the emoji fonts) draws them in their own colours when the text has a solid colour
                    var colorFont = fontFace as Font.Ttf.TtfFont;
                    var solidBrush = colorFont != null && HasColorGlyphs(colorFont) ? brush as SolidBrush : null;

                    // a solid colour on whole pixels is blended from the cached coverage of each glyph (the result of filling the outline)
                    var maskBrush = (gridFit || subPixel) && !GlyphMasksDisabled && _layerFrame == null && PaintsPixels && CompositingMode == CompositingMode.SourceOver ? brush as SolidBrush : null;

                    string visual = TextLayoutEngine.VisualOrder(run.Text, run.IsRTL);
                    for (int vi = 0; vi < visual.Length; vi++)
                    {
                        char c = visual[vi];
                        if (c == '\t' || c == '\r' || c == '\n') continue;

                        // a surrogate pair is one glyph: the high half draws it and takes the advance, the low half does neither
                        bool pairTail = TextLayoutEngine.IsClusterTail(visual, vi, fontFace);
                        uint renderPoint = TextLayoutEngine.CodePointAt(visual, vi);
                        char mirrored = c;
                        if (run.IsRTL && renderPoint <= 0xFFFF && BidiMirroring.TryGetMirror(c, out mirrored))
                            renderPoint = mirrored;

                        var gid = pairTail || TextLayoutEngine.IsZeroWidth(c) || TextLayoutEngine.IsTagCharacter(renderPoint) ? null : TextLayoutEngine.GlyphAt(visual, vi, fontFace, renderPoint);
                        if (gid != null)
                        {
                            float glyphX = gridFit ? (float)Math.Round(run.X + columnShift) - columnShift + (float)Math.Round(curX - run.X) : curX;
                            float glyphY = gridFit ? (float)Math.Round(run.Baseline + baselineShift) - baselineShift : run.Baseline;
                            // an emoji sequence the font arranges from several glyphs (a family) is drawn glyph by glyph
                            var sequenceRun = TextLayoutEngine.RunAt(visual, vi, fontFace);
                            int pieces = sequenceRun != null ? sequenceRun.Glyphs.Length : 1;
                            for (int piece = 0; piece < pieces; piece++)
                            {
                                var pieceId = sequenceRun != null ? new DRIT.Drawing.Font.Glyphs.GlyphUInt32Id((uint)sequenceRun.Glyphs[piece]) : gid;
                                float pieceX = sequenceRun != null ? glyphX + sequenceRun.X[piece] * emScale : glyphX;
                                float pieceY = sequenceRun != null ? glyphY - sequenceRun.Y[piece] * emScale : glyphY;
                                if (solidBrush == null || !TryDrawColorGlyph(colorFont!, solidBrush, renderer, rasterizer, pieceId, emScale, emPixels, pieceX, pieceY, gridFit))
                                {
                                    if (maskBrush != null && TryBlitGlyph(fontFace, renderer, rasterizer, pieceId, emScale, pieceX, pieceY, gridFit ? columnShift : subPixelX, gridFit ? baselineShift : subPixelY, maskBrush.Color, textAntiAlias, subPixel))
                                        continue;

                                    using var glyphPath = rasterizer.RenderGlyph(renderer, pieceId, emScale, pieceX, pieceY);
                                    if (glyphPath.PointCount > 0)
                                        FillTextPath(brush, glyphPath);
                                }
                            }
                        }

                        curX += TextLayoutEngine.GetAdvanceAt(visual, vi, curX - run.X,
                            fontFace, emScale, fallbackW,
                            firstTabOffset, tabStops, emPixels);
                        if (c == ' ')
                            curX += line.ExtraSpaceSpacing;
                        if (pairTail)
                            continue;
                        if (visibleCharacterIndex < visibleCharacterCount - 1)
                            curX += line.ExtraCharacterSpacing;
                        visibleCharacterIndex++;
                    }

                    if (run.Font.Underline && run.Width > 0f)
                    {
                        float ulY = run.Baseline - (float)(metrics.UnderlinePosition * emScale);
                        float ulH = Math.Max(1f, (float)(metrics.UnderlineThickness * emScale));
                        using var ulPath = new GraphicsPath();
                        ulPath.AddRectangle(new RectangleF(run.X, ulY, run.Width, ulH));
                        FillTextPath(brush, ulPath);
                    }

                    if (run.Font.Strikeout && run.Width > 0f)
                    {
                        float soY = run.Baseline - (float)(metrics.StrikeoutPosition * emScale);
                        float soH = Math.Max(1f, (float)(metrics.StrikeoutSize * emScale));
                        using var soPath = new GraphicsPath();
                        soPath.AddRectangle(new RectangleF(run.X, soY, run.Width, soH));
                        FillTextPath(brush, soPath);
                    }
                }
            }
        }
    }
}
