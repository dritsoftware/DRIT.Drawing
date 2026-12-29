using System;
using System.Collections.Generic;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Font.Core;
using DRIT.Drawing.Font.Rendering;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Text;
using DRIT.Drawing.Text.Bidi;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Represents a series of connected lines and curves that form a closed or open shape.
    /// </summary>
    /// <remarks>
    /// A <see cref="GraphicsPath"/> can be used to draw and fill complex shapes.
    /// It supports lines, arcs, Bézier curves, rectangles, and ellipses.
    /// </remarks>
    public sealed partial class GraphicsPath : IDisposable
    {
        private readonly List<PointF> _points;
        private readonly List<byte>   _types;
        private FillMode              _fillMode;
        private bool                  _newFigure = true;

        internal bool PreferPolygon16 { get; set; }

        /// <summary>
        /// Gets or sets whether a native polygon record that fills this path must not also
        /// outline it with whichever pen happens to be selected.
        /// </summary>
        internal bool FillPolygon16WithoutOutline { get; set; }

        internal bool PreferPolyPolygon16 { get; set; }

        /// <summary>
        /// Gets or sets whether logical-scale line segments should use 16-bit polyline records.
        /// </summary>
        public bool PreferPolyline16 { get; set; }

        private const float EllipseKappa = 0.5522847498f;
        private const float DefaultFlatness = 0.25f;
        private const float DefaultWidenFlatness = 2f / 3f;

        // -----------------------------------------------------------------------
        // Constructors
        // -----------------------------------------------------------------------

        /// <summary>
        /// Initializes a new <see cref="GraphicsPath"/> with the default fill mode.
        /// </summary>
        public GraphicsPath() : this(FillMode.Alternate) { }

        /// <summary>
        /// Initializes a new <see cref="GraphicsPath"/> with the specified fill mode.
        /// </summary>
        /// <param name="fillMode">The fill mode that determines how the interior of the path is filled.</param>
        public GraphicsPath(FillMode fillMode)
        {
            _fillMode = fillMode;
            _points   = new List<PointF>();
            _types    = new List<byte>();
        }

        /// <summary>
        /// Initializes a new <see cref="GraphicsPath"/> from an array of points and types.
        /// </summary>
        /// <param name="pts">The array of points that define the path.</param>
        /// <param name="types">The array of point types that define the corresponding point types.</param>
        /// <param name="fillMode">The fill mode that determines how the interior of the path is filled.</param>
        public GraphicsPath(PointF[] pts, byte[] types, FillMode fillMode = FillMode.Alternate)
        {
            if (pts   == null) throw new ArgumentNullException(nameof(pts));
            if (types == null) throw new ArgumentNullException(nameof(types));
            if (pts.Length != types.Length)
                throw new ArgumentException("pts and types must be the same length.");
            _fillMode  = fillMode;
            _points    = new List<PointF>(pts);
            _types     = new List<byte>(types);
            _newFigure = _types.Count == 0
                      || (_types[_types.Count - 1] & (byte)PathPointType.CloseSubpath) != 0;
        }

        // -----------------------------------------------------------------------
        // Properties
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets or sets the fill mode for this path.
        /// </summary>
        public FillMode FillMode { get => _fillMode; set => _fillMode = value; }

        /// <summary>
        /// Gets the number of points in this path.
        /// </summary>
        public int PointCount => _points.Count;

        /// <summary>
        /// Gets the array of points in this path.
        /// </summary>
        public PointF[] PathPoints => _points.ToArray();

        /// <summary>
        /// Gets the array of point types in this path.
        /// </summary>
        public byte[] PathTypes => _types.ToArray();

        /// <summary>
        /// Gets the path data for this path.
        /// </summary>
        public PathData PathData => new PathData { Points = _points.ToArray(), Types = _types.ToArray() };

        // -----------------------------------------------------------------------
        // Figure control
        // -----------------------------------------------------------------------

        /// <summary>
        /// Starts a new figure in this path.
        /// </summary>
        public void StartFigure() => _newFigure = true;

        /// <summary>
        /// Closes the current figure by connecting a line from the current point to the start point.
        /// </summary>
        public void CloseFigure()
        {
            if (_types.Count > 0 && !_newFigure)
                _types[_types.Count - 1] |= (byte)PathPointType.CloseSubpath;
            _newFigure = true;
        }

        /// <summary>
        /// Closes all open figures in this path.
        /// </summary>
        public void CloseAllFigures()
        {
            for (int i = 1; i < _types.Count; i++)
                if ((_types[i] & 0x07) == (byte)PathPointType.Start)
                    _types[i - 1] |= (byte)PathPointType.CloseSubpath;

            if (_types.Count > 0)
                _types[_types.Count - 1] |= (byte)PathPointType.CloseSubpath;

            _newFigure = true;
        }

        // -----------------------------------------------------------------------
        // Lines
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a line to this path.
        /// </summary>
        /// <param name="x1">The x-coordinate of the start point.</param>
        /// <param name="y1">The y-coordinate of the start point.</param>
        /// <param name="x2">The x-coordinate of the end point.</param>
        /// <param name="y2">The y-coordinate of the end point.</param>
        public void AddLine(float x1, float y1, float x2, float y2)
            => AddLine(new PointF(x1, y1), new PointF(x2, y2));

        /// <summary>
        /// Adds a line to this path.
        /// </summary>
        /// <param name="pt1">The start point of the line.</param>
        /// <param name="pt2">The end point of the line.</param>
        public void AddLine(PointF pt1, PointF pt2)
        {
            if (!ContinuesAt(pt1))
            {
                _points.Add(pt1);
                _types.Add(_newFigure ? (byte)PathPointType.Start : (byte)PathPointType.Line);
            }

            _newFigure = false;

            _points.Add(pt2);
            _types.Add((byte)PathPointType.Line);
        }

        /// <summary>
        /// Adds a series of connected lines to this path.
        /// </summary>
        /// <param name="points">The array of points that define the lines.</param>
        /// <exception cref="ArgumentNullException"><paramref name="points"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="points"/> is empty.</exception>
        public void AddLines(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length == 0) throw new ArgumentException("Parameter is not valid.", nameof(points));
            AddLinesCore(points);
        }

        // the open figure of the path ends in the point
        private bool ContinuesAt(PointF point)
        {
            if (_newFigure || _points.Count == 0) return false;
            return _points[_points.Count - 1].Equals(point)
                && (_types[_types.Count - 1] & (byte)PathPointType.CloseSubpath) == 0;
        }

        internal void AddLinesCore(PointF[] points)
        {
            if (points == null || points.Length == 0) return;

            for (int i = 0; i < points.Length; i++)
            {
                // as in GDI+, a line that starts where the open figure ends continues it, without repeating the point
                if (i == 0 && ContinuesAt(points[0])) continue;
                _points.Add(points[i]);
                _types.Add(i == 0 && _newFigure
                    ? (byte)PathPointType.Start
                    : (byte)PathPointType.Line);
            }
            _newFigure = false;
        }

        // -----------------------------------------------------------------------
        // Rectangles
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a rectangle to this path.
        /// </summary>
        /// <param name="rect">The rectangle to add.</param>
        public void AddRectangle(RectangleF rect)
        {
            _points.Add(new PointF(rect.X, rect.Y));
            _types.Add((byte)PathPointType.Start);

            _points.Add(new PointF(rect.X + rect.Width, rect.Y));
            _types.Add((byte)PathPointType.Line);

            _points.Add(new PointF(rect.X + rect.Width, rect.Y + rect.Height));
            _types.Add((byte)PathPointType.Line);

            _points.Add(new PointF(rect.X, rect.Y + rect.Height));
            _types.Add((byte)((byte)PathPointType.Line | (byte)PathPointType.CloseSubpath));

            _newFigure = true;
        }

        /// <summary>
        /// Adds a rectangle to this path.
        /// </summary>
        /// <param name="rect">The rectangle to add.</param>
        public void AddRectangle(Rectangle rect)
            => AddRectangle(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        /// <summary>
        /// Adds a series of rectangles to this path.
        /// </summary>
        /// <param name="rects">The array of rectangles to add.</param>
        public void AddRectangles(RectangleF[] rects)
        {
            if (rects == null) return;
            foreach (var r in rects) AddRectangle(r);
        }

        /// <summary>
        /// Adds a series of rectangles to this path.
        /// </summary>
        /// <param name="rects">The array of rectangles to add.</param>
        public void AddRectangles(Rectangle[] rects)
        {
            if (rects == null) return;
            foreach (var r in rects) AddRectangle(r);
        }

        // -----------------------------------------------------------------------
        // Ellipse  (4 cubic Béziers, kappa = 0.5522847498)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds an ellipse to this path.
        /// </summary>
        /// <param name="x">The x-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="y">The y-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="width">The width of the ellipse.</param>
        /// <param name="height">The height of the ellipse.</param>
        public void AddEllipse(float x, float y, float width, float height)
            => AddEllipseCore(x + width * 0.5f, y + height * 0.5f, width * 0.5f, height * 0.5f);

        /// <summary>
        /// Adds an ellipse to this path.
        /// </summary>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void AddEllipse(RectangleF rect)
            => AddEllipseCore(rect.X + rect.Width * 0.5f, rect.Y + rect.Height * 0.5f,
                              rect.Width * 0.5f, rect.Height * 0.5f);

        /// <summary>
        /// Adds an ellipse to this path.
        /// </summary>
        /// <param name="rect">The bounding rectangle of the ellipse.</param>
        public void AddEllipse(Rectangle rect)
            => AddEllipse(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height));

        private void AddEllipseCore(float cx, float cy, float rx, float ry)
        {
            float k = EllipseKappa;

            _points.Add(new PointF(cx + rx, cy)); _types.Add((byte)PathPointType.Start);

            // Segment 0 → (cx, cy+ry)
            AddBez(cx + rx, cy + k * ry,   cx + k * rx, cy + ry,   cx, cy + ry);
            // Segment 1 → (cx-rx, cy)
            AddBez(cx - k * rx, cy + ry,   cx - rx, cy + k * ry,   cx - rx, cy);
            // Segment 2 → (cx, cy-ry)
            AddBez(cx - rx, cy - k * ry,   cx - k * rx, cy - ry,   cx, cy - ry);
            // Segment 3 → (cx+rx, cy) — close
            AddBez(cx + k * rx, cy - ry,   cx + rx, cy - k * ry,   cx + rx, cy, close: true);

            _newFigure = true;
        }

        private void AddBez(float c1x, float c1y, float c2x, float c2y, float ex, float ey,
                            bool close = false)
        {
            _points.Add(new PointF(c1x, c1y)); _types.Add((byte)PathPointType.Bezier);
            _points.Add(new PointF(c2x, c2y)); _types.Add((byte)PathPointType.Bezier);
            _points.Add(new PointF(ex,  ey));
            _types.Add(close
                ? (byte)((byte)PathPointType.Bezier | (byte)PathPointType.CloseSubpath)
                : (byte)PathPointType.Bezier);
        }

        // -----------------------------------------------------------------------
        // Arc  (up to 4 Bézier segments, split at 90° boundaries)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds an arc to this path.
        /// </summary>
        /// <param name="x">The x-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="y">The y-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="width">The width of the bounding rectangle.</param>
        /// <param name="height">The height of the bounding rectangle.</param>
        /// <param name="startAngle">The starting angle of the arc in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the arc in degrees.</param>
        /// <exception cref="ArgumentException">The width or height is zero or negative.</exception>
        public void AddArc(float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            if (!(width > 0f) || !(height > 0f))
                throw new ArgumentException("Parameter is not valid.");
            AddArcCore(x + width * 0.5f, y + height * 0.5f, width * 0.5f, height * 0.5f,
                       startAngle, sweepAngle);
        }

        /// <summary>
        /// Adds an arc to this path.
        /// </summary>
        /// <param name="rect">The bounding rectangle of the arc.</param>
        /// <param name="startAngle">The starting angle of the arc in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the arc in degrees.</param>
        public void AddArc(RectangleF rect, float startAngle, float sweepAngle)
            => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        /// <summary>
        /// Adds an arc to this path.
        /// </summary>
        /// <param name="rect">The bounding rectangle of the arc.</param>
        /// <param name="startAngle">The starting angle of the arc in degrees.</param>
        /// <param name="sweepAngle">The sweep angle of the arc in degrees.</param>
        public void AddArc(Rectangle rect, float startAngle, float sweepAngle)
            => AddArc(rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        private void AddArcCore(float cx, float cy, float rx, float ry,
                                float startAngle, float sweepAngle)
        {
            if (sweepAngle == 0f) return;
            if (sweepAngle >  360f) sweepAngle =  360f;
            if (sweepAngle < -360f) sweepAngle = -360f;

            // GDI+ measures the angles of a non-circular ellipse as the true polar angle of the
            // point on the ellipse; the Bézier construction below works on the parametric angle.
            if (Math.Abs(rx - ry) > 1e-6f * Math.Max(rx, ry))
            {
                float endAngle = startAngle + sweepAngle;
                float pStart   = PolarToParametric(startAngle, rx, ry);
                float pEnd     = PolarToParametric(endAngle, rx, ry);
                startAngle = pStart;
                sweepAngle = pEnd - pStart;
            }

            int   sign      = sweepAngle >= 0 ? 1 : -1;
            float remaining = Math.Abs(sweepAngle);
            float cur       = startAngle;
            bool  isFirst   = true;

            while (remaining > 0f)
            {
                float seg = Math.Min(remaining, 90f) * sign;
                AddArcSegment(cx, cy, rx, ry, cur, seg, isFirst);
                isFirst    = false;
                cur       += seg;
                remaining -= Math.Abs(seg);
            }
        }

        // Converts a polar angle (degrees) into the parametric angle of the same point of the ellipse,
        // keeping the result within half a turn of the input so that sweeps stay continuous.
        private static float PolarToParametric(float degrees, float rx, float ry)
        {
            double a = degrees * (Math.PI / 180.0);
            double t = Math.Atan2(rx * Math.Sin(a), ry * Math.Cos(a));
            t += 2 * Math.PI * Math.Round((a - t) / (2 * Math.PI));
            return (float)(t * (180.0 / Math.PI));
        }

        private void AddArcSegment(float cx, float cy, float rx, float ry,
                                   float startDeg, float sweepDeg, bool isFirst)
        {
            double a0  = startDeg            * (Math.PI / 180.0);
            double a1  = (startDeg + sweepDeg) * (Math.PI / 180.0);
            double da  = a1 - a0;
            double k   = (4.0 / 3.0) * Math.Tan(da / 4.0);

            float cos0 = (float)Math.Cos(a0), sin0 = (float)Math.Sin(a0);
            float cos1 = (float)Math.Cos(a1), sin1 = (float)Math.Sin(a1);

            var p0 = new PointF(cx + rx * cos0, cy + ry * sin0);
            var c1 = new PointF(cx + rx * (cos0 - (float)(k * sin0)),
                                cy + ry * (sin0 + (float)(k * cos0)));
            var c2 = new PointF(cx + rx * (cos1 + (float)(k * sin1)),
                                cy + ry * (sin1 - (float)(k * cos1)));
            var p1 = new PointF(cx + rx * cos1, cy + ry * sin1);

            if (isFirst)
            {
                _points.Add(p0);
                _types.Add(_newFigure ? (byte)PathPointType.Start : (byte)PathPointType.Line);
                _newFigure = false;
            }

            _points.Add(c1); _types.Add((byte)PathPointType.Bezier);
            _points.Add(c2); _types.Add((byte)PathPointType.Bezier);
            _points.Add(p1); _types.Add((byte)PathPointType.Bezier);
        }

        // -----------------------------------------------------------------------
        // Béziers
        // -----------------------------------------------------------------------

        // -----------------------------------------------------------------------
        // Pies
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds the outline of a pie shape to this path: the center of the ellipse, a line to the start of the arc, the arc, and a line back to the center. The shape is a new, closed figure.
        /// </summary>
        /// <param name="x">The x-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="y">The y-coordinate of the upper-left corner of the bounding rectangle.</param>
        /// <param name="width">The width of the bounding rectangle.</param>
        /// <param name="height">The height of the bounding rectangle.</param>
        /// <param name="startAngle">The starting angle in degrees, clockwise from the x-axis.</param>
        /// <param name="sweepAngle">The sweep angle in degrees; more than 360 or less than -360 is limited to a full ellipse.</param>
        /// <exception cref="ArgumentException">The width or height is zero or negative.</exception>
        public void AddPie(float x, float y, float width, float height, float startAngle, float sweepAngle)
        {
            if (!(width > 0f) || !(height > 0f))
                throw new ArgumentException("Parameter is not valid.");

            StartFigure();
            _points.Add(new PointF(x + width * 0.5f, y + height * 0.5f));
            _types.Add((byte)PathPointType.Start);
            _newFigure = false;
            AddArcCore(x + width * 0.5f, y + height * 0.5f, width * 0.5f, height * 0.5f, startAngle, sweepAngle);
            CloseFigure();
        }

        /// <inheritdoc cref="AddPie(float, float, float, float, float, float)"/>
        public void AddPie(int x, int y, int width, int height, float startAngle, float sweepAngle)
            => AddPie((float)x, y, width, height, startAngle, sweepAngle);

        /// <inheritdoc cref="AddPie(float, float, float, float, float, float)"/>
        public void AddPie(Rectangle rect, float startAngle, float sweepAngle)
            => AddPie((float)rect.X, rect.Y, rect.Width, rect.Height, startAngle, sweepAngle);

        // -----------------------------------------------------------------------
        // Last point, markers
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets the last point in <see cref="PathPoints"/>.
        /// </summary>
        /// <returns>The last point of the path.</returns>
        /// <exception cref="ArgumentException">The path has no points.</exception>
        public PointF GetLastPoint()
        {
            if (_points.Count == 0)
                throw new ArgumentException("Parameter is not valid.");
            return _points[_points.Count - 1];
        }

        /// <summary>
        /// Marks the last point of the path (<see cref="PathPointType.PathMarker"/>), which divides the path into sections that
        /// <see cref="GraphicsPathIterator.NextMarker(out int, out int)"/> walks through. Does nothing for an empty path.
        /// </summary>
        public void SetMarkers()
        {
            if (_types.Count > 0)
                _types[_types.Count - 1] |= (byte)PathPointType.PathMarker;
        }

        /// <summary>
        /// Removes all path markers.
        /// </summary>
        public void ClearMarkers()
        {
            for (int i = 0; i < _types.Count; i++)
                _types[i] &= unchecked((byte)~(byte)PathPointType.PathMarker);
        }

        // -----------------------------------------------------------------------
        // Warp
        // -----------------------------------------------------------------------

        /// <summary>
        /// Warps the path: flattens its curves, then maps the source rectangle onto the quadrilateral or parallelogram given by
        /// <paramref name="destPoints"/> (top-left, top-right, bottom-left and, for four points, bottom-right).
        /// </summary>
        /// <param name="destPoints">Three points (a parallelogram) or four points (a quadrilateral). With more than four, the first three are used.</param>
        /// <param name="srcRect">The rectangle in the path's coordinates that is mapped onto the destination.</param>
        /// <exception cref="ArgumentNullException"><paramref name="destPoints"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="destPoints"/> has fewer than three points.</exception>
        public void Warp(PointF[] destPoints, RectangleF srcRect)
            => Warp(destPoints, srcRect, null, WarpMode.Perspective, DefaultFlatness);

        /// <inheritdoc cref="Warp(PointF[], RectangleF)"/>
        /// <param name="matrix">A transform applied to the warped path, or null.</param>
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix? matrix)
            => Warp(destPoints, srcRect, matrix, WarpMode.Perspective, DefaultFlatness);

        /// <inheritdoc cref="Warp(PointF[], RectangleF, Matrix)"/>
        /// <param name="warpMode">Perspective or bilinear mapping; the two are the same for three destination points.</param>
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix? matrix, WarpMode warpMode)
            => Warp(destPoints, srcRect, matrix, warpMode, DefaultFlatness);

        /// <inheritdoc cref="Warp(PointF[], RectangleF, Matrix, WarpMode)"/>
        /// <param name="flatness">The flatness used to turn curves into lines before warping. The number of points added for a curve can differ from GDI+.</param>
        public void Warp(PointF[] destPoints, RectangleF srcRect, Matrix? matrix, WarpMode warpMode, float flatness)
        {
            if (destPoints == null) throw new ArgumentNullException(nameof(destPoints));
            if (destPoints.Length < 3) throw new ArgumentException("At least three destination points are required.", nameof(destPoints));
            if (_points.Count == 0) return;

            Flatten(null, flatness);

            bool quad = destPoints.Length == 4;
            PointF q00 = destPoints[0], q10 = destPoints[1], q01 = destPoints[2];
            PointF q11 = quad ? destPoints[3] : new PointF(q10.X + q01.X - q00.X, q10.Y + q01.Y - q00.Y);

            // Homography of the unit square onto the quadrilateral (Heckbert), used for the perspective warp.
            double dx1 = q10.X - q11.X, dx2 = q01.X - q11.X, dx3 = q00.X - q10.X + q11.X - q01.X;
            double dy1 = q10.Y - q11.Y, dy2 = q01.Y - q11.Y, dy3 = q00.Y - q10.Y + q11.Y - q01.Y;
            double g = 0, h = 0;
            if (dx3 != 0 || dy3 != 0)
            {
                double det = dx1 * dy2 - dx2 * dy1;
                g = (dx3 * dy2 - dx2 * dy3) / det;
                h = (dx1 * dy3 - dx3 * dy1) / det;
            }
            double a = q10.X - q00.X + g * q10.X, b = q01.X - q00.X + h * q01.X;
            double d = q10.Y - q00.Y + g * q10.Y, e = q01.Y - q00.Y + h * q01.Y;
            bool bilinear = warpMode == WarpMode.Bilinear;

            for (int i = 0; i < _points.Count; i++)
            {
                double u = (_points[i].X - srcRect.X) / srcRect.Width;
                double v = (_points[i].Y - srcRect.Y) / srcRect.Height;
                double x, y;
                if (bilinear)
                {
                    x = (1 - u) * (1 - v) * q00.X + u * (1 - v) * q10.X + (1 - u) * v * q01.X + u * v * q11.X;
                    y = (1 - u) * (1 - v) * q00.Y + u * (1 - v) * q10.Y + (1 - u) * v * q01.Y + u * v * q11.Y;
                }
                else
                {
                    double w = g * u + h * v + 1.0;
                    x = (a * u + b * v + q00.X) / w;
                    y = (d * u + e * v + q00.Y) / w;
                }
                _points[i] = new PointF((float)x, (float)y);
            }

            if (matrix != null)
                Transform(matrix);
        }

        /// <summary>
        /// Adds a cubic Bézier curve to this path.
        /// </summary>
        /// <param name="pt1">The starting point of the curve.</param>
        /// <param name="pt2">The first control point for the curve.</param>
        /// <param name="pt3">The second control point for the curve.</param>
        /// <param name="pt4">The ending point of the curve.</param>
        public void AddBezier(PointF pt1, PointF pt2, PointF pt3, PointF pt4)
        {
            if (!ContinuesAt(pt1))
            {
                _points.Add(pt1);
                _types.Add(_newFigure ? (byte)PathPointType.Start : (byte)PathPointType.Line);
            }

            _newFigure = false;
            _points.Add(pt2); _types.Add((byte)PathPointType.Bezier);
            _points.Add(pt3); _types.Add((byte)PathPointType.Bezier);
            _points.Add(pt4); _types.Add((byte)PathPointType.Bezier);
        }

        /// <summary>
        /// Adds a cubic Bézier curve to this path.
        /// </summary>
        /// <param name="x1">The x-coordinate of the starting point.</param>
        /// <param name="y1">The y-coordinate of the starting point.</param>
        /// <param name="x2">The x-coordinate of the first control point.</param>
        /// <param name="y2">The y-coordinate of the first control point.</param>
        /// <param name="x3">The x-coordinate of the second control point.</param>
        /// <param name="y3">The y-coordinate of the second control point.</param>
        /// <param name="x4">The x-coordinate of the ending point.</param>
        /// <param name="y4">The y-coordinate of the ending point.</param>
        public void AddBezier(float x1, float y1, float x2, float y2,
                              float x3, float y3, float x4, float y4)
            => AddBezier(new PointF(x1, y1), new PointF(x2, y2),
                         new PointF(x3, y3), new PointF(x4, y4));

        /// <summary>
        /// Adds a series of connected Bézier curves to this path.
        /// </summary>
        /// <param name="points">The array of points that define the curves. Must have length 1 + 3n, n at least 1.</param>
        /// <exception cref="ArgumentNullException"><paramref name="points"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="points"/> has fewer than 4 points or a length that is not 1 + 3n.</exception>
        public void AddBeziers(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 4 || (points.Length - 1) % 3 != 0)
                throw new ArgumentException("Length must be 1 + 3n, with n at least 1.", nameof(points));
            AddBeziersCore(points);
        }

        /// <summary>Adds a Bézier series; fewer than four points add nothing (as <c>Graphics.DrawBeziers</c> has always behaved).</summary>
        internal void AddBeziersCore(PointF[] points)
        {
            if (points == null || points.Length < 4) return;
            if ((points.Length - 1) % 3 != 0)
                throw new ArgumentException("Length must be 1 + 3n.", nameof(points));

            if (!ContinuesAt(points[0]))
            {
                _points.Add(points[0]);
                _types.Add(_newFigure ? (byte)PathPointType.Start : (byte)PathPointType.Line);
            }

            _newFigure = false;

            for (int i = 1; i < points.Length; i++)
            {
                _points.Add(points[i]);
                _types.Add((byte)PathPointType.Bezier);
            }
        }

        // -----------------------------------------------------------------------
        // Polygon
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a polygon to this path.
        /// </summary>
        /// <param name="points">The array of points that define the polygon.</param>
        /// <exception cref="ArgumentNullException"><paramref name="points"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="points"/> has fewer than 3 points.</exception>
        public void AddPolygon(PointF[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Length < 3) throw new ArgumentException("A polygon needs at least 3 points.", nameof(points));
            AddPolygonCore(points);
        }

        /// <summary>Adds a closed figure for any number of points; used by the metafile players, where degenerate records must render rather than throw.</summary>
        internal void AddPolygonCore(PointF[] points)
        {
            if (points == null || points.Length < 2) return;

            _points.Add(points[0]); _types.Add((byte)PathPointType.Start);
            for (int i = 1; i < points.Length; i++)
            {
                _points.Add(points[i]); _types.Add((byte)PathPointType.Line);
            }
            _types[_types.Count - 1] |= (byte)PathPointType.CloseSubpath;
            _newFigure = true;
        }

        /// <summary>
        /// Adds a polygon to this path.
        /// </summary>
        /// <param name="points">The array of points that define the polygon.</param>
        public void AddPolygon(Point[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            var f = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++) f[i] = new PointF(points[i].X, points[i].Y);
            AddPolygon(f);
        }

        // -----------------------------------------------------------------------
        // Cardinal spline  (Catmull-Rom → Bézier conversion)
        // c1 = p[i] + t*(p[i+1]-p[i-1])/3   c2 = p[i+1] - t*(p[i+2]-p[i])/3
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a cardinal spline curve to this path.
        /// </summary>
        /// <param name="points">The array of points that define the curve.</param>
        public void AddCurve(PointF[] points) => AddCurve(points, 0.5f);

        /// <summary>
        /// Adds a cardinal spline curve to this path with the specified tension.
        /// </summary>
        /// <param name="points">The array of points that define the curve.</param>
        /// <param name="tension">The tension of the curve (0.0 to 1.0).</param>
        public void AddCurve(PointF[] points, float tension)
        {
            if (points == null || points.Length < 2)
                throw new ArgumentException("Need ≥ 2 points.", nameof(points));
            AddCurve(points, 0, points.Length - 1, tension);
        }

        /// <summary>
        /// Adds a cardinal spline curve to this path with the specified offset, number of segments, and tension.
        /// </summary>
        /// <param name="points">The array of points that define the curve.</param>
        /// <param name="offset">The offset in the points array where the curve begins.</param>
        /// <param name="numberOfSegments">The number of segments in the curve.</param>
        /// <param name="tension">The tension of the curve (0.0 to 1.0).</param>
        public void AddCurve(PointF[] points, int offset, int numberOfSegments, float tension)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (numberOfSegments < 1)
                throw new ArgumentException("numberOfSegments ≥ 1 required.");
            if (offset < 0 || offset + numberOfSegments >= points.Length)
                throw new ArgumentOutOfRangeException(nameof(offset));

            if (!ContinuesAt(points[offset]))
            {
                _points.Add(points[offset]);
                _types.Add(_newFigure ? (byte)PathPointType.Start : (byte)PathPointType.Line);
            }

            _newFigure = false;

            for (int i = offset; i < offset + numberOfSegments; i++)
            {
                PointF p0  = points[i];
                PointF p1  = points[i + 1];
                PointF pm1 = i > 0               ? points[i - 1]    : points[i];
                PointF pp2 = i + 2 < points.Length ? points[i + 2]  : points[i + 1];

                var c1 = new PointF(p0.X + tension * (p1.X - pm1.X) / 3f,
                                    p0.Y + tension * (p1.Y - pm1.Y) / 3f);
                var c2 = new PointF(p1.X - tension * (pp2.X - p0.X) / 3f,
                                    p1.Y - tension * (pp2.Y - p0.Y) / 3f);

                _points.Add(c1); _types.Add((byte)PathPointType.Bezier);
                _points.Add(c2); _types.Add((byte)PathPointType.Bezier);
                _points.Add(p1); _types.Add((byte)PathPointType.Bezier);
            }
        }

        /// <summary>
        /// Adds a closed curve to this path.
        /// </summary>
        /// <param name="points">The array of points that define the curve.</param>
        /// <param name="tension">The tension of the curve (0.0 to 1.0).</param>
        public void AddClosedCurve(PointF[] points, float tension = 0.5f)
        {
            if (points == null || points.Length < 3)
                throw new ArgumentException("Need ≥ 3 points.", nameof(points));

            int n = points.Length;
            _points.Add(points[0]); _types.Add((byte)PathPointType.Start);

            for (int i = 0; i < n; i++)
            {
                PointF p0  = points[i];
                PointF p1  = points[(i + 1) % n];
                PointF pm1 = points[(i + n - 1) % n];
                PointF pp2 = points[(i + 2) % n];

                var c1 = new PointF(p0.X + tension * (p1.X - pm1.X) / 3f,
                                    p0.Y + tension * (p1.Y - pm1.Y) / 3f);
                var c2 = new PointF(p1.X - tension * (pp2.X - p0.X) / 3f,
                                    p1.Y - tension * (pp2.Y - p0.Y) / 3f);

                _points.Add(c1); _types.Add((byte)PathPointType.Bezier);
                _points.Add(c2); _types.Add((byte)PathPointType.Bezier);
                byte endType = (byte)PathPointType.Bezier;
                if (i == n - 1) endType |= (byte)PathPointType.CloseSubpath;
                _points.Add(p1); _types.Add(endType);
            }
            _newFigure = true;
        }

        // -----------------------------------------------------------------------
        // Sub-path composition
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds the specified path to this path.
        /// </summary>
        /// <param name="addingPath">The path to add.</param>
        /// <param name="connect">Whether to connect the added path to the current path.</param>
        /// <exception cref="ArgumentNullException"><paramref name="addingPath"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="addingPath"/> has no points.</exception>
        public void AddPath(GraphicsPath addingPath, bool connect)
        {
            if (addingPath == null) throw new ArgumentNullException(nameof(addingPath));
            if (addingPath._points.Count == 0) throw new ArgumentException("Parameter is not valid.", nameof(addingPath));
            AppendPath(addingPath, connect);
        }

        /// <summary>Appends a path that may be empty (for example a glyph outline of a space).</summary>
        internal void AppendPath(GraphicsPath addingPath, bool connect)
        {
            if (addingPath._points.Count == 0) return;

            int insertAt = _points.Count;
            _points.AddRange(addingPath._points);
            _types.AddRange(addingPath._types);

            // If connecting and there is an open figure, change the added path's first
            // Start point into a Line so it continues the current subpath.
            if (connect && !_newFigure && insertAt > 0)
                _types[insertAt] = (byte)((_types[insertAt] & ~0x07) | (byte)PathPointType.Line);

            _newFigure = _types.Count > 0
                      && (_types[_types.Count - 1] & (byte)PathPointType.CloseSubpath) != 0;
        }

        // -----------------------------------------------------------------------
        // AddString — text layout engine (Batch 12)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a text string to this path.
        /// </summary>
        /// <param name="s">The string to add.</param>
        /// <param name="family">The font family.</param>
        /// <param name="style">The font style.</param>
        /// <param name="emSize">The height of the em square in world units (pixels with the default transform), as in System.Drawing.</param>
        /// <param name="origin">The origin point.</param>
        /// <param name="format">The string format.</param>
        public void AddString(string s, FontFamily family, int style, float emSize,
                              PointF origin, StringFormat? format)
            => AddString(s, family, style, emSize,
                new RectangleF(origin.X, origin.Y, 1e7f, 1e7f),
                format ?? new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Adds a text string to this path.
        /// </summary>
        /// <param name="s">The string to add.</param>
        /// <param name="family">The font family.</param>
        /// <param name="style">The font style.</param>
        /// <param name="emSize">The height of the em square in world units (pixels with the default transform), as in System.Drawing.</param>
        /// <param name="layoutRect">The layout rectangle.</param>
        /// <param name="format">The string format.</param>
        public void AddString(string s, FontFamily family, int style, float emSize,
                              RectangleF layoutRect, StringFormat? format)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (family == null) throw new ArgumentNullException(nameof(family));

            var drawingStyle = (Enums.FontStyle)style;
            using var font   = new Text.Font(family, emSize, drawingStyle, GraphicsUnit.Pixel);

            // emSize is in world units, like System.Drawing's: the path takes the size in the units it is drawn in, so the font is sized in pixels.
            const float dpi = 96f;
            var lines = TextLayoutEngine.Layout(s, font, layoutRect, format, dpi, dpi);

            IFont? fontFace = family.GetFontFace(drawingStyle);
            if (fontFace == null) return;   // No real font — cannot produce glyph outlines.

            var metrics   = family.GetMetricsData(drawingStyle);
            float emPixels = emSize;
            float emScale  = metrics.UnitsPerEm > 0
                ? (float)(emPixels / metrics.UnitsPerEm)
                : 1f;

            var renderer   = new GlyphOutlineRenderer(fontFace);
            var rasterizer = new GlyphRasterizer();

            float firstTabOffset;
            float[] tabStops = (format ?? StringFormat.GenericDefault).GetTabStops(out firstTabOffset);

            foreach (var line in lines)
            {
                foreach (var run in line.Runs)
                {
                    float curX = run.X;
                    for (int ci = 0; ci < run.Text.Length; ci++)
                    {
                        char c = run.Text[ci];
                        float adv = TextLayoutEngine.GetAdvanceAt(
                            run.Text, ci, curX - run.X,
                            fontFace, emScale,
                            emPixels * TextLayoutEngine.DefaultCharWidthFactor,
                            firstTabOffset, tabStops, emPixels);

                        if (c != '\t' && !TextLayoutEngine.IsClusterTail(run.Text, ci, fontFace) && !TextLayoutEngine.IsZeroWidth(c) && !TextLayoutEngine.IsTagCharacter(TextLayoutEngine.CodePointAt(run.Text, ci)))
                        {
                            var gid = TextLayoutEngine.GlyphAt(run.Text, ci, fontFace, TextLayoutEngine.CodePointAt(run.Text, ci));
                            if (gid != null)
                            {
                                var sequenceRun = TextLayoutEngine.RunAt(run.Text, ci, fontFace);
                                int pieces = sequenceRun != null ? sequenceRun.Glyphs.Length : 1;
                                for (int piece = 0; piece < pieces; piece++)
                                {
                                    var pieceId = sequenceRun != null ? new DRIT.Drawing.Font.Glyphs.GlyphUInt32Id((uint)sequenceRun.Glyphs[piece]) : gid;
                                    using var glyphPath = rasterizer.RenderGlyph(
                                        renderer, pieceId, emScale,
                                        sequenceRun != null ? curX + sequenceRun.X[piece] * emScale : curX,
                                        sequenceRun != null ? run.Baseline - sequenceRun.Y[piece] * emScale : run.Baseline);
                                    if (glyphPath.PointCount > 0)
                                        AppendPath(glyphPath, false);
                                }
                            }
                        }

                        curX += adv;
                    }
                }
            }
        }

        // -----------------------------------------------------------------------
        // AddRichText — rich text (mixed fonts/styles/sizes/brushes)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds rich text to this path, allowing mixed fonts, styles, sizes, and brushes.
        /// </summary>
        public void AddRichText(string s, FontFamily family, int style, float emSize,
                                RichTextOptions? options, PointF origin, StringFormat? format)
            => AddRichText(s, family, style, emSize, options,
                new RectangleF(origin.X, origin.Y, 1e7f, 1e7f),
                format ?? new StringFormat(StringFormatFlags.NoWrap));

        /// <summary>
        /// Adds rich text to this path within the specified layout rectangle.
        /// </summary>
        public void AddRichText(string s, FontFamily family, int style, float emSize,
                                RichTextOptions? options, RectangleF layoutRect,
                                StringFormat? format)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (family == null) throw new ArgumentNullException(nameof(family));

            var drawingStyle = (Enums.FontStyle)style;
            var sf = format ?? StringFormat.GenericDefault;
            const float dpi = 96f;

            using var defaultFont = new Text.Font(family, emSize, drawingStyle, GraphicsUnit.Pixel);
            var chain = options?.Fallback;
            var runs = RunSegmenter.Segment(s, defaultFont, options, sf, chain);
            var lines = TextLayoutEngine.Layout(runs, layoutRect, sf, dpi, dpi);
            if (lines.Count == 0) return;

            float firstTabOffset;
            float[] tabStops = sf.GetTabStops(out firstTabOffset);

            var rendererCache = new Dictionary<IFont, GlyphOutlineRenderer>();
            var rasterizer = new GlyphRasterizer();

            foreach (var line in lines)
            {
                foreach (var run in line.Runs)
                {
                    var fontFace = run.Font.FontFamily.GetFontFace(run.Font.Style);
                    if (fontFace == null) continue;

                    if (!rendererCache.TryGetValue(fontFace, out var renderer))
                    {
                        renderer = new GlyphOutlineRenderer(fontFace);
                        rendererCache[fontFace] = renderer;
                    }

                    var metrics = run.Font.FontFamily.GetMetricsData(run.Font.Style);
                    float emPixels = TextLayoutEngine.FontSizeToPixels(
                        run.Font.Size, run.Font.Unit, dpi);
                    float emScale = metrics.UnitsPerEm > 0
                        ? (float)(emPixels / metrics.UnitsPerEm) : 1f;
                    float fallbackW = emPixels * TextLayoutEngine.DefaultCharWidthFactor;

                    float curX = run.X;
                    string visual = TextLayoutEngine.VisualOrder(run.Text, run.IsRTL);
                    for (int vi = 0; vi < visual.Length; vi++)
                    {
                        char c = visual[vi];
                        if (c == '\t' || c == '\r' || c == '\n') continue;

                        bool pairTail = TextLayoutEngine.IsClusterTail(visual, vi, fontFace);
                        uint renderPoint = TextLayoutEngine.CodePointAt(visual, vi);
                        char mirrored = c;
                        if (run.IsRTL && renderPoint <= 0xFFFF && BidiMirroring.TryGetMirror(c, out mirrored))
                            renderPoint = mirrored;

                        var gid = pairTail || TextLayoutEngine.IsZeroWidth(c) || TextLayoutEngine.IsTagCharacter(renderPoint) ? null : TextLayoutEngine.GlyphAt(visual, vi, fontFace, renderPoint);
                        if (gid != null)
                        {
                            var sequenceRun = TextLayoutEngine.RunAt(visual, vi, fontFace);
                            int pieces = sequenceRun != null ? sequenceRun.Glyphs.Length : 1;
                            for (int piece = 0; piece < pieces; piece++)
                            {
                                var pieceId = sequenceRun != null ? new DRIT.Drawing.Font.Glyphs.GlyphUInt32Id((uint)sequenceRun.Glyphs[piece]) : gid;
                                using var glyphPath = rasterizer.RenderGlyph(
                                    renderer, pieceId, emScale,
                                    sequenceRun != null ? curX + sequenceRun.X[piece] * emScale : curX,
                                    sequenceRun != null ? run.Baseline - sequenceRun.Y[piece] * emScale : run.Baseline);
                                if (glyphPath.PointCount > 0)
                                    AppendPath(glyphPath, false);
                            }
                        }

                        curX += TextLayoutEngine.GetAdvanceAt(visual, vi, curX - run.X,
                            fontFace, emScale, fallbackW,
                            firstTabOffset, tabStops, emPixels);
                    }
                }
            }
        }

        // -----------------------------------------------------------------------
        // AddStringOnPath — text-on-path (Batch 21)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a text string laid out along the specified baseline path.
        /// Each glyph is positioned on the path and rotated to follow the
        /// path tangent.
        /// </summary>
        /// <param name="s">The string to add.</param>
        /// <param name="family">The font family.</param>
        /// <param name="style">The font style.</param>
        /// <param name="emSize">The height of the em square in world units (pixels with the default transform), as in System.Drawing.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in pixel coordinates.</param>
        public void AddStringOnPath(string s, FontFamily family, int style, float emSize,
                                    GraphicsPath baselinePath)
            => AddStringOnPath(s, family, style, emSize, baselinePath, null, null);

        /// <summary>
        /// Adds a text string laid out along the specified baseline path.
        /// </summary>
        /// <param name="s">The string to add.</param>
        /// <param name="family">The font family.</param>
        /// <param name="style">The font style.</param>
        /// <param name="emSize">The height of the em square in world units (pixels with the default transform), as in System.Drawing.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in pixel coordinates.</param>
        /// <param name="format">The string format (only <see cref="StringFormat.Alignment"/> is used), or null for default.</param>
        public void AddStringOnPath(string s, FontFamily family, int style, float emSize,
                                    GraphicsPath baselinePath, StringFormat? format)
            => AddStringOnPath(s, family, style, emSize, baselinePath, format, null);

        /// <summary>
        /// Adds a text string laid out along the specified baseline path.
        /// </summary>
        /// <param name="s">The string to add.</param>
        /// <param name="family">The font family.</param>
        /// <param name="style">The font style.</param>
        /// <param name="emSize">The height of the em square in world units (pixels with the default transform), as in System.Drawing.</param>
        /// <param name="baselinePath">The baseline path along which to lay out the text, in pixel coordinates.</param>
        /// <param name="format">The string format (only <see cref="StringFormat.Alignment"/> is used), or null for default.</param>
        /// <param name="options">Placement options (start offset, perpendicular offset, overflow), or null for defaults.</param>
        public void AddStringOnPath(string s, FontFamily family, int style, float emSize,
                                    GraphicsPath baselinePath,
                                    StringFormat? format, TextOnPathOptions? options)
        {
            if (family == null) throw new ArgumentNullException(nameof(family));
            if (baselinePath == null) throw new ArgumentNullException(nameof(baselinePath));
            if (string.IsNullOrEmpty(s)) return;

            var drawingStyle = (Enums.FontStyle)style;
            using var font = new Text.Font(family, emSize, drawingStyle, GraphicsUnit.Pixel);

            // emSize is in world units (pixels), as in AddString.
            const float dpi = 96f;
            GraphicsPath result = TextOnPathLayout.BuildPath(
                s, font, baselinePath, format, options, dpi, dpi);

            if (result.PointCount > 0)
                AppendPath(result, false);
        }

        // -----------------------------------------------------------------------
        // Transform
        // -----------------------------------------------------------------------

        /// <summary>
        /// Applies a transformation matrix to this path.
        /// </summary>
        /// <param name="matrix">The transformation matrix.</param>
        public void Transform(Matrix matrix)
        {
            if (matrix == null) throw new ArgumentNullException(nameof(matrix));
            if (_points.Count == 0) return;
            var pts = _points.ToArray();
            matrix.TransformPoints(pts);
            _points.Clear();
            _points.AddRange(pts);
        }

        // -----------------------------------------------------------------------
        // Flatten  (de Casteljau subdivision until chord error < flatness)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Flattens this path using the default flatness.
        /// </summary>
        public void Flatten() => Flatten(null, DefaultFlatness);

        /// <summary>
        /// Flattens this path using the specified transformation matrix and default flatness.
        /// </summary>
        /// <param name="matrix">The transformation matrix to apply before flattening.</param>
        public void Flatten(Matrix? matrix) => Flatten(matrix, DefaultFlatness);

        /// <summary>
        /// Flattens this path using the specified transformation matrix and flatness.
        /// </summary>
        /// <param name="matrix">The transformation matrix to apply before flattening.</param>
        /// <param name="flatness">The maximum allowable error between the curve and the flattened line.</param>
        public void Flatten(Matrix? matrix, float flatness)
        {
            if (matrix != null) Transform(matrix);

            // The grid of GDI+ needs finite numbers; anything else gets the bounded subdivision of the library.
            bool finite = !float.IsNaN(flatness) && !float.IsInfinity(flatness);
            for (int k = 0; finite && k < _points.Count; k++)
                finite = !float.IsNaN(_points[k].X + _points[k].Y) && !float.IsInfinity(_points[k].X + _points[k].Y);
            if (!finite)
            {
                FlattenExact(null, flatness);
                return;
            }

            if (GdiPlusFlattener.TryFlatten(_points, _types, flatness, out var points, out var types))
            {
                _points.Clear();
                _points.AddRange(points);
                _types.Clear();
                _types.AddRange(types);
            }
        }

        // The flattening of the library for drawing: the curves are halved until they are within the flatness of their chord, and the points of the path
        // are kept as they are. Flatten works as GDI+ does, which moves the points onto a grid of a quarter of the flatness.
        internal void FlattenExact(Matrix? matrix, float flatness)
        {
            if (matrix != null) Transform(matrix);

            var newPts   = new List<PointF>(_points.Count);
            var newTypes = new List<byte>(_points.Count);
            int i = 0;

            while (i < _points.Count)
            {
                byte rawType = (byte)(_types[i] & (byte)PathPointType.PathTypeMask);

                if (rawType == (byte)PathPointType.Bezier
                    && newPts.Count > 0 && i + 2 < _points.Count)
                {
                    PointF p0      = newPts[newPts.Count - 1];
                    PointF c1      = _points[i];
                    PointF c2      = _points[i + 1];
                    PointF p1      = _points[i + 2];
                    bool   closeIt = (_types[i + 2] & (byte)PathPointType.CloseSubpath) != 0;

                    FlattenBezier(p0, c1, c2, p1, newPts, newTypes, flatness, closeIt, 0);
                    i += 3;
                }
                else
                {
                    // Preserve point as-is; Bezier that isn't in a valid triplet → Line
                    byte flat = rawType == (byte)PathPointType.Bezier
                        ? (byte)PathPointType.Line
                        : rawType;
                    if ((_types[i] & (byte)PathPointType.CloseSubpath) != 0)
                        flat |= (byte)PathPointType.CloseSubpath;
                    newPts.Add(_points[i]);
                    newTypes.Add(flat);
                    i++;
                }
            }

            _points.Clear();  _points.AddRange(newPts);
            _types.Clear();   _types.AddRange(newTypes);
        }

        /// <summary>
        /// The deepest subdivision of one Bézier: 2^16 segments, which is finer than the flatness for any curve
        /// shorter than about 10^9 units. It ends the recursion when the flatness test can never pass: a NaN or
        /// infinite coordinate or flatness makes every comparison false.
        /// </summary>
        private const int MaxBezierDepth = 16;

        private static void FlattenBezier(PointF p0, PointF c1, PointF c2, PointF p1,
                                          List<PointF> pts, List<byte> types,
                                          float flatness, bool close, int depth)
        {
            float dx    = p1.X - p0.X, dy = p1.Y - p0.Y;
            float lenSq = dx * dx + dy * dy;
            float ftolSq = flatness * flatness * lenSq;

            // Perpendicular cross-product distances (squared)
            float d1sq = CrossSq(c1.X - p0.X, c1.Y - p0.Y, dx, dy);
            float d2sq = CrossSq(c2.X - p0.X, c2.Y - p0.Y, dx, dy);

            // A curve with a non-finite point has no shape to approximate: one segment to its end point, as for a
            // curve that is flat enough. Halving it would only make more non-finite points.
            bool finite = IsFinite(p0) && IsFinite(c1) && IsFinite(c2) && IsFinite(p1);

            if (!finite || depth >= MaxBezierDepth || (d1sq <= ftolSq && d2sq <= ftolSq))
            {
                byte t = (byte)PathPointType.Line;
                if (close) t |= (byte)PathPointType.CloseSubpath;
                pts.Add(p1);
                types.Add(t);
            }
            else
            {
                PointF m01   = Mid(p0, c1);
                PointF m12   = Mid(c1, c2);
                PointF m23   = Mid(c2, p1);
                PointF m012  = Mid(m01, m12);
                PointF m123  = Mid(m12, m23);
                PointF m0123 = Mid(m012, m123);

                FlattenBezier(p0,    m01,  m012,  m0123, pts, types, flatness, false, depth + 1);
                FlattenBezier(m0123, m123, m23,   p1,    pts, types, flatness, close, depth + 1);
            }
        }

        private static bool IsFinite(PointF p)
            => !float.IsNaN(p.X) && !float.IsInfinity(p.X) && !float.IsNaN(p.Y) && !float.IsInfinity(p.Y);

        private static float CrossSq(float ax, float ay, float bx, float by)
        { float c = ax * by - ay * bx; return c * c; }

        private static PointF Mid(PointF a, PointF b)
            => new PointF((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);

        // -----------------------------------------------------------------------
        // GetBounds
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets the bounding rectangle of this path.
        /// </summary>
        /// <returns>The bounding rectangle.</returns>
        public RectangleF GetBounds() => GetBounds(null, null);

        /// <summary>
        /// Gets the bounding rectangle of this path after applying the specified transformation.
        /// </summary>
        /// <param name="matrix">The transformation matrix.</param>
        /// <returns>The bounding rectangle.</returns>
        public RectangleF GetBounds(Matrix? matrix) => GetBounds(matrix, null);

        /// <summary>
        /// Gets the bounding rectangle of this path after applying the specified transformation and pen width.
        /// </summary>
        /// <param name="matrix">The transformation matrix.</param>
        /// <param name="pen">The pen used to determine the width of the bounding rectangle.</param>
        /// <returns>The bounding rectangle.</returns>
        /// <remarks>
        /// As in GDI+, the box is the bounding box of the transformed corners of the bounds of all the points of the path (control points included), not a tight
        /// bound of the transformed path, and a pen adds the worst case of its extent: the width (at least 1.42) times half the miter limit for the miter joins of a
        /// closed figure, scaled by the matrix.
        /// </remarks>
        public RectangleF GetBounds(Matrix? matrix, Pens.Pen? pen)
        {
            if (_points.Count == 0) return RectangleF.Empty;

            float minX = _points[0].X, minY = _points[0].Y;
            float maxX = minX, maxY = minY;
            for (int i = 1; i < _points.Count; i++)
            {
                var p = _points[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            if (matrix != null && !matrix.IsIdentity)
            {
                var corners = new[] { new PointF(minX, minY), new PointF(maxX, minY), new PointF(maxX, maxY), new PointF(minX, maxY) };
                matrix.TransformPoints(corners);
                minX = maxX = corners[0].X;
                minY = maxY = corners[0].Y;
                for (int i = 1; i < 4; i++)
                {
                    if (corners[i].X < minX) minX = corners[i].X;
                    if (corners[i].X > maxX) maxX = corners[i].X;
                    if (corners[i].Y < minY) minY = corners[i].Y;
                    if (corners[i].Y > maxY) maxY = corners[i].Y;
                }
            }

            float g = pen != null ? PenExtent(matrix, pen) : 0f;
            return new RectangleF(minX - g, minY - g, maxX - minX + g * 2f, maxY - minY + g * 2f);
        }

        // how far a pen can reach beyond the path in the worst case (the figure of GDI+, derived from its results)
        private float PenExtent(Matrix? matrix, Pens.Pen pen)
        {
            const double ThinPen = 1.42;
            bool closed = false;
            for (int i = 0; i < _types.Count; i++)
                if ((_types[i] & (byte)PathPointType.CloseSubpath) != 0) { closed = true; break; }

            double miter = 1.0;
            if (closed && (pen.LineJoin == LineJoin.Miter || pen.LineJoin == LineJoin.MiterClipped))
                miter = Math.Max(1.0, pen.MiterLimit / 2.0);

            double width = pen.Width;
            double extent;
            if (matrix == null)
            {
                extent = Math.Max(width, ThinPen) * miter;
            }
            else
            {
                float[] e = matrix.Elements;
                double s1 = Math.Sqrt((double)e[0] * e[0] + (double)e[1] * e[1]);
                double s2 = Math.Sqrt((double)e[2] * e[2] + (double)e[3] * e[3]);
                double scale = Math.Max(s1, s2);
                if (scale <= 0.0) scale = 1.0;
                double wide = width * scale;
                bool uniform = Math.Abs(s1 - s2) <= 1e-3 * scale;
                if (wide <= 1.5)
                    extent = uniform ? Math.Max(wide, ThinPen) : ThinPen;
                else if (!uniform && width < ThinPen)
                    extent = ThinPen * miter;
                else
                    extent = wide * miter;
            }

            if (pen.Alignment == PenAlignment.Inset) extent *= 2.0;
            if (pen.CustomStartCap != null || pen.CustomEndCap != null) extent += 1.771;
            return (float)extent;
        }


        // ── forms with integer coordinates and integer point arrays (System.Drawing has them; they call the floating point forms) ──

        private static PointF[] ToPointFs(Point[] points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            var r = new PointF[points.Length];
            for (int i = 0; i < r.Length; i++) r[i] = new PointF(points[i].X, points[i].Y);
            return r;
        }

        /// <summary>Adds a line segment to this path.</summary>
        /// <param name="pt1">Start point.</param><param name="pt2">End point.</param>
        public void AddLine(Point pt1, Point pt2) => AddLine(new PointF(pt1.X, pt1.Y), new PointF(pt2.X, pt2.Y));

        /// <summary>Adds a series of connected line segments to this path.</summary>
        /// <param name="points">The points.</param>
        public void AddLines(Point[] points) => AddLines(ToPointFs(points));

        /// <summary>Adds a Bézier spline to this path.</summary>
        /// <param name="pt1">Start point.</param><param name="pt2">First control point.</param><param name="pt3">Second control point.</param><param name="pt4">End point.</param>
        public void AddBezier(Point pt1, Point pt2, Point pt3, Point pt4)
            => AddBezier(new PointF(pt1.X, pt1.Y), new PointF(pt2.X, pt2.Y), new PointF(pt3.X, pt3.Y), new PointF(pt4.X, pt4.Y));

        /// <summary>Adds a series of Bézier splines to this path.</summary>
        /// <param name="points">The points.</param>
        public void AddBeziers(Point[] points) => AddBeziers(ToPointFs(points));

        /// <summary>Adds a cardinal spline to this path.</summary>
        /// <param name="points">The points.</param>
        public void AddCurve(Point[] points) => AddCurve(ToPointFs(points));

        /// <summary>Adds a cardinal spline to this path.</summary>
        /// <param name="points">The points.</param><param name="tension">The tension.</param>
        public void AddCurve(Point[] points, float tension) => AddCurve(ToPointFs(points), tension);

        /// <summary>Adds a cardinal spline through a part of the points to this path.</summary>
        /// <param name="points">The points.</param><param name="offset">The first point.</param><param name="numberOfSegments">The number of segments.</param><param name="tension">The tension.</param>
        public void AddCurve(Point[] points, int offset, int numberOfSegments, float tension) => AddCurve(ToPointFs(points), offset, numberOfSegments, tension);

        /// <summary>Adds a closed cardinal spline to this path.</summary>
        /// <param name="points">The points.</param>
        public void AddClosedCurve(Point[] points) => AddClosedCurve(ToPointFs(points), 0.5f);

        /// <summary>Adds a closed cardinal spline to this path.</summary>
        /// <param name="points">The points.</param><param name="tension">The tension.</param>
        public void AddClosedCurve(Point[] points, float tension) => AddClosedCurve(ToPointFs(points), tension);

        /// <summary>Adds a text string to this path.</summary>
        /// <param name="s">The string.</param><param name="family">The font family.</param><param name="style">The font style.</param><param name="emSize">The em size.</param><param name="origin">The origin.</param><param name="format">The string format.</param>
        public void AddString(string s, FontFamily family, int style, float emSize, Point origin, StringFormat? format)
            => AddString(s, family, style, emSize, new PointF(origin.X, origin.Y), format);

        /// <summary>Adds a text string to this path.</summary>
        /// <param name="s">The string.</param><param name="family">The font family.</param><param name="style">The font style.</param><param name="emSize">The em size.</param><param name="layoutRect">The layout rectangle.</param><param name="format">The string format.</param>
        public void AddString(string s, FontFamily family, int style, float emSize, Rectangle layoutRect, StringFormat? format)
            => AddString(s, family, style, emSize, new RectangleF(layoutRect.X, layoutRect.Y, layoutRect.Width, layoutRect.Height), format);

        // -----------------------------------------------------------------------
        // IsVisible / IsOutlineVisible
        // -----------------------------------------------------------------------

        /// <summary>
        /// Determines whether the specified point is contained within this path: the pixel that contains the point (the point is rounded to the nearest pixel)
        /// is inside the path, with the vertices of the path at 1/16 of a pixel as in GDI+.
        /// </summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y)      => IsVisible(new PointF(x, y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(float x, float y, Graphics? graphics) => IsVisible(new PointF(x, y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(int x, int y)          => IsVisible(new PointF(x, y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(int x, int y, Graphics? graphics) => IsVisible(new PointF(x, y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="point">The point to test.</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(Point point)           => IsVisible(new PointF(point.X, point.Y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(Point pt, Graphics? graphics) => IsVisible(new PointF(pt.X, pt.Y));

        /// <summary>Determines whether the specified point is contained within this path.</summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(PointF pt, Graphics? graphics) => IsVisible(pt);

        /// <summary>
        /// Determines whether the specified point is contained within this path.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <returns><c>true</c> if the point is contained within the path; otherwise, <c>false</c>.</returns>
        public bool IsVisible(PointF pt)
        {
            if (_points.Count == 0) return false;
            return CoversPoint(this, pt);
        }

        // the pixel that holds the point (the nearest one) is covered by the shape of the path
        private static bool CoversPoint(GraphicsPath path, PointF pt)
        {
            double px = Math.Floor((double)pt.X + 0.5), py = Math.Floor((double)pt.Y + 0.5);
            if (!(px >= int.MinValue && px <= int.MaxValue && py >= int.MinValue && py <= int.MaxValue)) return false;
            return new LeafPathNode(path).CoversPixel((int)px, (int)py);
        }

        /// <summary>
        /// Determines whether the specified point is contained within the outline of this path, drawn with a pen: inside the widened path
        /// (<see cref="Widen(Pen, Matrix?, float)"/>), a pen thinner than one pixel counts as one pixel wide.
        /// </summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(PointF pt, Pens.Pen pen)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (_points.Count == 0) return false;
            using (var outline = Clone())
            {
                outline.Widen(pen, null, 0.25f);
                return outline._points.Count != 0 && CoversPoint(outline, pt);
            }
        }

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(float x, float y, Pens.Pen pen) => IsOutlineVisible(new PointF(x, y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(float x, float y, Pens.Pen pen, Graphics? graphics) => IsOutlineVisible(new PointF(x, y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(int x, int y, Pens.Pen pen) => IsOutlineVisible(new PointF(x, y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="x">The x-coordinate of the point.</param>
        /// <param name="y">The y-coordinate of the point.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(int x, int y, Pens.Pen pen, Graphics? graphics) => IsOutlineVisible(new PointF(x, y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="point">The point to test.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(Point point, Pens.Pen pen) => IsOutlineVisible(new PointF(point.X, point.Y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(Point pt, Pens.Pen pen, Graphics? graphics) => IsOutlineVisible(new PointF(pt.X, pt.Y), pen);

        /// <summary>Determines whether the specified point is contained within the outline of this path.</summary>
        /// <param name="pt">The point to test.</param>
        /// <param name="pen">The pen used to determine the width of the outline.</param>
        /// <param name="graphics">The graphics context (optional).</param>
        /// <returns><c>true</c> if the point is contained within the outline; otherwise, <c>false</c>.</returns>
        public bool IsOutlineVisible(PointF pt, Pens.Pen pen, Graphics? graphics) => IsOutlineVisible(pt, pen);

        // -----------------------------------------------------------------------
        // Widen (stub — StrokeExpander in Batch 8)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Widens this path using the specified pen.
        /// </summary>
        /// <param name="pen">The pen used to widen the path.</param>
        public void Widen(Pen pen)              => Widen(pen, null, DefaultWidenFlatness);

        /// <summary>
        /// Widens this path using the specified pen and transformation matrix.
        /// </summary>
        /// <param name="pen">The pen used to widen the path.</param>
        /// <param name="m">The transformation matrix.</param>
        public void Widen(Pen pen, Matrix? m)   => Widen(pen, m,    DefaultWidenFlatness);

        /// <summary>
        /// Widens this path using the specified pen, transformation matrix, and flatness.
        /// </summary>
        /// <param name="pen">The pen used to widen the path.</param>
        /// <param name="m">The transformation matrix.</param>
        /// <param name="flatness">The flatness of the widened path.</param>
        public void Widen(Pen pen, Matrix? m, float flatness)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));

            // The outline of the pen is worked out in the space of the path (flattened as GDI+ does) and then transformed with it, so the matrix scales the
            // pen as well; the flatness and the least width of the pen (one pixel) are those of the result.
            double scale = 1.0, narrow = 1.0;
            if (m != null && !m.IsIdentity)
            {
                float[] e = m.Elements;
                double det = Math.Abs((double)e[0] * e[3] - (double)e[1] * e[2]);
                double s1 = Math.Sqrt((double)e[0] * e[0] + (double)e[1] * e[1]);
                double s2 = Math.Sqrt((double)e[2] * e[2] + (double)e[3] * e[3]);
                if (det > 1e-12) scale = Math.Sqrt(det);
                narrow = Math.Min(s1, s2);
                if (narrow <= 1e-6) narrow = 1.0;
            }

            float pathFlatness = (float)(flatness / scale);
            GraphicsPath widened;
            using (var flat = Clone())
            {
                flat.Flatten(null, pathFlatness);
                widened = Rendering.StrokeExpander.Expand(flat, pen, null, pathFlatness, (float)(0.5 / narrow));
            }

            if (m != null && !m.IsIdentity) widened.Transform(m);
            _fillMode = FillMode.Winding; // the pieces of the outline overlap and have the same orientation: the union of them is what the pen covers
            _points.Clear();
            _types.Clear();
            _points.AddRange(widened.PathPoints);
            _types.AddRange(widened.PathTypes);
            _newFigure = _types.Count == 0
                      || (_types[_types.Count - 1] & (byte)PathPointType.CloseSubpath) != 0;
        }

        // -----------------------------------------------------------------------
        // Modify
        // -----------------------------------------------------------------------

        /// <summary>
        /// Clears all points and types from this path.
        /// </summary>
        public void Reset()
        {
            _points.Clear();
            _types.Clear();
            _newFigure = true;
        }

        /// <summary>
        /// Reverses the order of the points in this path, including the order of its figures, as GDI+ does.
        /// Curve segments stay curve segments and closed figures stay closed.
        /// </summary>
        public void Reverse()
        {
            if (_points.Count == 0) return;

            var outPts   = new List<PointF>(_points.Count);
            var outTypes = new List<byte>(_types.Count);

            // Collect subpath ranges
            var starts = new List<int>();
            var ends   = new List<int>();
            int s = -1;

            for (int i = 0; i < _types.Count; i++)
            {
                if ((_types[i] & 0x07) == (byte)PathPointType.Start)
                {
                    if (s >= 0) { starts.Add(s); ends.Add(i - 1); }
                    s = i;
                }
            }
            if (s >= 0) { starts.Add(s); ends.Add(_types.Count - 1); }

            // GDI+ reverses the whole point array: the figures come out in reverse order and each figure
            // runs backwards. The segment from reversed point k-1 to k is the original segment that ended
            // at original point (to - k + 1), so point k takes that point's segment type. This keeps
            // Bezier triples intact (a curve stays a curve) and keeps the close flag on the last point.
            for (int f = starts.Count - 1; f >= 0; f--)
            {
                int from = starts[f], to = ends[f];
                bool closed = (_types[to] & (byte)PathPointType.CloseSubpath) != 0;
                int n = to - from;
                for (int k = 0; k <= n; k++)
                {
                    outPts.Add(_points[to - k]);
                    byte t = k == 0
                        ? (byte)PathPointType.Start
                        : (byte)(_types[to - k + 1] & (byte)PathPointType.PathTypeMask);
                    if (k == n && closed) t |= (byte)PathPointType.CloseSubpath;
                    outTypes.Add(t);
                }
            }

            _points.Clear();  _points.AddRange(outPts);
            _types.Clear();   _types.AddRange(outTypes);
        }

        // -----------------------------------------------------------------------
        // Clone / Dispose
        // -----------------------------------------------------------------------

        /// <summary>
        /// Creates an exact copy of this <see cref="GraphicsPath"/>.
        /// </summary>
        /// <returns>A new <see cref="GraphicsPath"/> that is a copy of this instance.</returns>
        public GraphicsPath Clone()
        {
            var c = new GraphicsPath(_fillMode)
            {
                _newFigure = _newFigure,
                PreferPolygon16 = PreferPolygon16,
                FillPolygon16WithoutOutline = FillPolygon16WithoutOutline,
                PreferPolyPolygon16 = PreferPolyPolygon16,
                PreferPolyline16 = PreferPolyline16,
            };
            c._points.AddRange(_points);
            c._types.AddRange(_types);
            return c;
        }

        /// <summary>
        /// Releases all resources used by this <see cref="GraphicsPath"/>.
        /// </summary>
        public void Dispose() { /* no unmanaged resources */ }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------
    }
}
