using System;
using System.Collections.Generic;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Rendering;

namespace DRIT.Drawing.Drawing2D
{
    // Members that describe geometry the way vector libraries do (rounded rectangles, elliptical arcs between two points, quadratic curves, exact
    // hit tests and tight bounds). The GDI+-shaped members of GraphicsPath are unchanged: IsVisible and IsOutlineVisible test the nearest pixel and
    // GetBounds follows the control points; the members here answer for the exact shape.
    public sealed partial class GraphicsPath
    {
        // how finely curves are flattened for the exact tests and the tight stroke bounds (units of the path)
        private const float ExactFlatness = 0.01f;

        // the hit radius that WPF uses when a hit test gives none (Geometry.StandardFlatteningTolerance)
        private const float DefaultHitTolerance = 0.25f;

        // -----------------------------------------------------------------------
        // Rounded rectangle, elliptical arc between two points, quadratic curve
        // -----------------------------------------------------------------------

        /// <summary>
        /// Adds a rectangle with rounded corners to this path as a new, closed figure.
        /// </summary>
        /// <param name="rect">The rectangle.</param>
        /// <param name="radiusX">The horizontal radius of the corners; it is limited to half the width. Zero (or less) gives square corners.</param>
        /// <param name="radiusY">The vertical radius of the corners; it is limited to half the height. Zero (or less) gives square corners.</param>
        /// <remarks>The corners are quarter ellipses, drawn as the four-Bézier approximation that <see cref="AddEllipse(RectangleF)"/> uses.</remarks>
        public void AddRoundedRectangle(RectangleF rect, float radiusX, float radiusY)
        {
            float w = rect.Width, h = rect.Height;
            if (!(w > 0f) || !(h > 0f) || !(radiusX > 0f) || !(radiusY > 0f))
            {
                AddRectangle(rect);
                return;
            }

            float rx = Math.Min(radiusX, w * 0.5f), ry = Math.Min(radiusY, h * 0.5f);
            float l = rect.X, t = rect.Y, r = rect.X + w, b = rect.Y + h;
            float kx = EllipseKappa * rx, ky = EllipseKappa * ry;

            _newFigure = true;
            AddLine(new PointF(l + rx, t), new PointF(r - rx, t));
            AddBez(r - rx + kx, t, r, t + ry - ky, r, t + ry);
            AddLine(new PointF(r, t + ry), new PointF(r, b - ry));
            AddBez(r, b - ry + ky, r - rx + kx, b, r - rx, b);
            AddLine(new PointF(r - rx, b), new PointF(l + rx, b));
            AddBez(l + rx - kx, b, l, b - ry + ky, l, b - ry);
            AddLine(new PointF(l, b - ry), new PointF(l, t + ry));
            AddBez(l, t + ry - ky, l + rx - kx, t, l + rx, t);
            CloseFigure();
        }

        /// <summary>
        /// Adds a rectangle with rounded corners to this path as a new, closed figure.
        /// </summary>
        /// <param name="x">The x-coordinate of the upper-left corner.</param>
        /// <param name="y">The y-coordinate of the upper-left corner.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="radiusX">The horizontal radius of the corners (limited to half the width).</param>
        /// <param name="radiusY">The vertical radius of the corners (limited to half the height).</param>
        public void AddRoundedRectangle(float x, float y, float width, float height, float radiusX, float radiusY)
            => AddRoundedRectangle(new RectangleF(x, y, width, height), radiusX, radiusY);

        /// <summary>
        /// Adds an elliptical arc between two points to this path, as the arc segment of SVG and WPF describes it: the arc of an ellipse
        /// with the given radii and rotation that passes through both points.
        /// </summary>
        /// <param name="start">The start point of the arc. The arc continues the open figure when this is its last point, otherwise it starts a figure there.</param>
        /// <param name="end">The end point of the arc.</param>
        /// <param name="radius">The horizontal and vertical radius of the ellipse. Radii that are too small to reach the end point are scaled up, as in SVG; a radius of zero gives a straight line.</param>
        /// <param name="rotationAngle">The rotation of the ellipse in degrees, clockwise.</param>
        /// <param name="isLargeArc"><c>true</c> to take the arc that spans more than 180 degrees of the two possible arcs.</param>
        /// <param name="clockwise"><c>true</c> if the arc runs clockwise (increasing angle in a y-down coordinate system) from the start to the end point.</param>
        /// <remarks>The arc is cut into Bézier segments of at most 90 degrees. Equal start and end points add nothing.</remarks>
        public void AddArc(PointF start, PointF end, SizeF radius, float rotationAngle, bool isLargeArc, bool clockwise)
        {
            if (start.X == end.X && start.Y == end.Y) return;

            double rx = Math.Abs((double)radius.Width), ry = Math.Abs((double)radius.Height);
            if (!(rx > 0.0) || !(ry > 0.0) || double.IsNaN(rx + ry) || double.IsInfinity(rx + ry))
            {
                AddLine(start, end);
                return;
            }

            double phi = rotationAngle * (Math.PI / 180.0);
            double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);
            double dx2 = ((double)start.X - end.X) / 2.0, dy2 = ((double)start.Y - end.Y) / 2.0;
            double x1p = cosPhi * dx2 + sinPhi * dy2;
            double y1p = -sinPhi * dx2 + cosPhi * dy2;

            double lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
            if (lambda > 1.0)
            {
                double s = Math.Sqrt(lambda);
                rx *= s; ry *= s;
            }

            double rx2 = rx * rx, ry2 = ry * ry;
            double denom = rx2 * y1p * y1p + ry2 * x1p * x1p;
            double coef = denom <= 0.0 ? 0.0 : Math.Sqrt(Math.Max(0.0, (rx2 * ry2 - denom) / denom));
            if (isLargeArc == clockwise) coef = -coef;
            double cxp = coef * rx * y1p / ry;
            double cyp = -coef * ry * x1p / rx;
            double cx = cosPhi * cxp - sinPhi * cyp + ((double)start.X + end.X) / 2.0;
            double cy = sinPhi * cxp + cosPhi * cyp + ((double)start.Y + end.Y) / 2.0;

            double theta1 = Math.Atan2((y1p - cyp) / ry, (x1p - cxp) / rx);
            double theta2 = Math.Atan2((-y1p - cyp) / ry, (-x1p - cxp) / rx);
            double delta = theta2 - theta1;
            if (!clockwise && delta > 0.0) delta -= 2.0 * Math.PI;
            else if (clockwise && delta < 0.0) delta += 2.0 * Math.PI;

            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2.0) - 1e-9));
            double step = delta / n;
            double k = 4.0 / 3.0 * Math.Tan(step / 4.0);

            PointF At(double t) => new PointF(
                (float)(cx + cosPhi * rx * Math.Cos(t) - sinPhi * ry * Math.Sin(t)),
                (float)(cy + sinPhi * rx * Math.Cos(t) + cosPhi * ry * Math.Sin(t)));
            PointF Tangent(double t) => new PointF(
                (float)(-cosPhi * rx * Math.Sin(t) - sinPhi * ry * Math.Cos(t)),
                (float)(-sinPhi * rx * Math.Sin(t) + cosPhi * ry * Math.Cos(t)));

            PointF from = start;
            double a = theta1;
            for (int i = 0; i < n; i++)
            {
                double b = a + step;
                PointF to = i == n - 1 ? end : At(b);
                PointF ta = Tangent(a), tb = Tangent(b);
                PointF pa = i == 0 ? start : At(a);
                PointF pb = At(b);
                var c1 = new PointF(pa.X + (float)k * ta.X, pa.Y + (float)k * ta.Y);
                var c2 = new PointF(pb.X - (float)k * tb.X, pb.Y - (float)k * tb.Y);
                AddBezier(from, c1, c2, to);
                from = to;
                a = b;
            }
        }

        /// <summary>
        /// Adds a quadratic Bézier curve (one control point) to this path, stored as the equivalent cubic curve.
        /// </summary>
        /// <param name="start">The start point of the curve.</param>
        /// <param name="control">The control point.</param>
        /// <param name="end">The end point of the curve.</param>
        public void AddQuadraticBezier(PointF start, PointF control, PointF end)
        {
            const float TwoThirds = 2f / 3f;
            var c1 = new PointF(start.X + TwoThirds * (control.X - start.X), start.Y + TwoThirds * (control.Y - start.Y));
            var c2 = new PointF(end.X + TwoThirds * (control.X - end.X), end.Y + TwoThirds * (control.Y - end.Y));
            AddBezier(start, c1, c2, end);
        }

        // -----------------------------------------------------------------------
        // Path data (the mini-language of SVG and WPF)
        // -----------------------------------------------------------------------

        /// <summary>
        /// Creates a path from path data in the mini-language that SVG and WPF share: <c>M</c> move, <c>L</c> line, <c>H</c> horizontal line, <c>V</c> vertical line,
        /// <c>C</c> cubic Bézier, <c>S</c> smooth cubic Bézier, <c>Q</c> quadratic Bézier, <c>T</c> smooth quadratic Bézier, <c>A</c> elliptical arc and <c>Z</c> close
        /// (lower case takes coordinates relative to the current point), with an optional leading <c>F0</c> (alternate fill) or <c>F1</c> (winding fill) as WPF writes it.
        /// </summary>
        /// <param name="pathData">The path data, for example <c>"F1 M 0,0 L 10,0 10,10 Z"</c>.</param>
        /// <returns>A new path. Every figure starts at an <c>M</c> command, and a <c>Z</c> closes it.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pathData"/> is null.</exception>
        /// <exception cref="FormatException">The data is not valid: it does not start with a move, uses an unknown command, or lacks or misreads a number.</exception>
        /// <remarks>
        /// Numbers use the invariant culture and may be separated by white space or a comma, or by nothing where a sign or a decimal point starts the next number. The flags of an arc are
        /// single characters, <c>0</c> or <c>1</c>. A move that is followed by more coordinates draws lines to them. Empty data gives an empty path.
        /// </remarks>
        public static GraphicsPath Parse(string pathData)
        {
            if (pathData == null) throw new ArgumentNullException(nameof(pathData));
            var path = new GraphicsPath();
            var r = new PathDataReader(pathData);

            r.SkipSeparators();
            if (r.Peek == 'F' || r.Peek == 'f')
            {
                r.Advance();
                char flag = r.Peek;
                if (flag != '0' && flag != '1') throw r.Error("The fill rule must be F0 or F1.");
                r.Advance();
                path._fillMode = flag == '1' ? FillMode.Winding : FillMode.Alternate;
            }

            PointF current = default, figureStart = default, lastControl = default;
            bool haveCurrent = false;
            char command = '\0', previous = '\0';
            r.SkipSeparators();
            while (!r.AtEnd)
            {
                char c = r.Peek;
                bool isCommand = "MmLlHhVvCcSsQqTtAaZz".IndexOf(c) >= 0;
                if (isCommand)
                {
                    command = c;
                    r.Advance();
                    if (!haveCurrent && command != 'M' && command != 'm') throw r.Error("The path data must start with a move (M).");
                }
                else if (command == '\0')
                {
                    throw r.Error("The path data must start with a move (M).");
                }
                else if (command == 'Z' || command == 'z')
                {
                    throw r.Error("A number follows a close command.");
                }
                else if (!(char.IsDigit(c) || c == '+' || c == '-' || c == '.'))
                {
                    throw r.Error("Unknown command '" + c + "'.");
                }

                bool relative = char.IsLower(command);
                float ox = relative ? current.X : 0f, oy = relative ? current.Y : 0f;
                char upper = char.ToUpperInvariant(command);
                switch (upper)
                {
                    case 'M':
                    {
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        path._newFigure = true;
                        current = figureStart = p; haveCurrent = true;
                        command = relative ? 'l' : 'L'; // more coordinates after a move are lines
                        break;
                    }
                    case 'L':
                    {
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        path.AddLine(current, p); current = p;
                        break;
                    }
                    case 'H':
                    {
                        var p = new PointF(r.Number() + ox, current.Y);
                        path.AddLine(current, p); current = p;
                        break;
                    }
                    case 'V':
                    {
                        var p = new PointF(current.X, r.Number() + oy);
                        path.AddLine(current, p); current = p;
                        break;
                    }
                    case 'C':
                    {
                        var c1 = new PointF(r.Number() + ox, r.Number() + oy);
                        var c2 = new PointF(r.Number() + ox, r.Number() + oy);
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        path.AddBezier(current, c1, c2, p); current = p; lastControl = c2;
                        break;
                    }
                    case 'S':
                    {
                        var c2 = new PointF(r.Number() + ox, r.Number() + oy);
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        bool smooth = previous == 'C' || previous == 'S';
                        var c1 = smooth ? new PointF(2f * current.X - lastControl.X, 2f * current.Y - lastControl.Y) : current;
                        path.AddBezier(current, c1, c2, p); current = p; lastControl = c2;
                        break;
                    }
                    case 'Q':
                    {
                        var q = new PointF(r.Number() + ox, r.Number() + oy);
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        path.AddQuadraticBezier(current, q, p); current = p; lastControl = q;
                        break;
                    }
                    case 'T':
                    {
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        bool smooth = previous == 'Q' || previous == 'T';
                        var q = smooth ? new PointF(2f * current.X - lastControl.X, 2f * current.Y - lastControl.Y) : current;
                        path.AddQuadraticBezier(current, q, p); current = p; lastControl = q;
                        break;
                    }
                    case 'A':
                    {
                        float rx = r.Number(), ry = r.Number(), angle = r.Number();
                        bool large = r.Flag(), sweep = r.Flag();
                        var p = new PointF(r.Number() + ox, r.Number() + oy);
                        path.AddArc(current, p, new SizeF(rx, ry), angle, large, sweep); current = p;
                        break;
                    }
                    default: // Z
                        path.CloseFigure();
                        current = figureStart;
                        break;
                }

                previous = upper;
                r.SkipSeparators();
            }

            return path;
        }

        private struct PathDataReader
        {
            private readonly string _s;
            private int _i;

            public PathDataReader(string s) { _s = s; _i = 0; }

            public bool AtEnd => _i >= _s.Length;
            public char Peek => _i < _s.Length ? _s[_i] : '\0';
            public void Advance() => _i++;

            public FormatException Error(string message) => new FormatException(message + " (at position " + _i + " of the path data)");

            public void SkipSeparators()
            {
                while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == ',')) _i++;
            }

            public bool Flag()
            {
                SkipSeparators();
                char c = Peek;
                if (c != '0' && c != '1') throw Error("An arc flag must be 0 or 1.");
                _i++;
                return c == '1';
            }

            public float Number()
            {
                SkipSeparators();
                int start = _i;
                if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                int digits = 0;
                while (_i < _s.Length && char.IsDigit(_s[_i])) { _i++; digits++; }
                if (_i < _s.Length && _s[_i] == '.')
                {
                    _i++;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) { _i++; digits++; }
                }
                if (digits == 0) { _i = start; throw Error("A number is expected."); }
                if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
                {
                    int save = _i;
                    _i++;
                    if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                    int expDigits = 0;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) { _i++; expDigits++; }
                    if (expDigits == 0) _i = save;
                }

                if (!float.TryParse(_s.Substring(start, _i - start), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float value))
                {
                    _i = start;
                    throw Error("A number is expected.");
                }
                return value;
            }
        }

        // -----------------------------------------------------------------------
        // Exact hit tests
        // -----------------------------------------------------------------------

        /// <summary>
        /// Determines whether a point lies inside the filled area of this path, or within 0.25 units of it (the hit radius that WPF uses when a hit test names none).
        /// There is no rounding to a pixel, and a point on the edge counts as inside. Open figures are filled as if closed, and the fill mode of the path decides what is inside.
        /// </summary>
        /// <param name="point">The point to test.</param>
        /// <returns><c>true</c> if the point is inside the filled shape or within 0.25 units of it.</returns>
        /// <remarks><see cref="IsVisible(PointF)"/> keeps its GDI+ meaning: it tests the pixel that is nearest to the point. Pass a tolerance of zero to <see cref="FillContains(PointF, float)"/> for the exact shape.</remarks>
        public bool FillContains(PointF point) => FillContains(point, DefaultHitTolerance);

        /// <summary>
        /// Determines whether a point lies inside the filled area of this path or within a distance of it.
        /// </summary>
        /// <param name="point">The point to test.</param>
        /// <param name="tolerance">The hit radius, in units of the path: a point not further than this from the filled area counts as inside. Zero tests the exact shape; a negative value counts as zero.</param>
        /// <returns><c>true</c> if the point is inside the filled shape or not further from its edge than <paramref name="tolerance"/>.</returns>
        public bool FillContains(PointF point, float tolerance)
        {
            if (_points.Count == 0) return false;
            using (var flat = Clone())
            {
                flat.FlattenExact(null, ExactFlatness);
                return flat.ContainsExact(point, tolerance > 0f ? tolerance : 0f);
            }
        }

        /// <summary>
        /// Determines whether a point lies on the stroke of this path drawn with a pen, or within 0.25 units of it (the hit radius that WPF uses when a hit test names none).
        /// The stroke has the width of the pen (a thin pen is not widened to a pixel), dashes and caps count, and a point on the edge of the stroke counts as inside.
        /// </summary>
        /// <param name="pen">The pen that strokes the path.</param>
        /// <param name="point">The point to test.</param>
        /// <returns><c>true</c> if the point is on the stroke or within 0.25 units of it.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null.</exception>
        /// <remarks><see cref="IsOutlineVisible(PointF, Pen)"/> keeps its GDI+ meaning: it tests the pixel that is nearest to the point.</remarks>
        public bool StrokeContains(Pen pen, PointF point) => StrokeContains(pen, point, DefaultHitTolerance);

        /// <summary>
        /// Determines whether a point lies on the stroke of this path drawn with a pen, or within a distance of it.
        /// </summary>
        /// <param name="pen">The pen that strokes the path.</param>
        /// <param name="point">The point to test.</param>
        /// <param name="tolerance">The hit radius, in units of the path: a point not further than this from the stroke counts as on it. Zero tests the exact stroke; a negative value counts as zero.</param>
        /// <returns><c>true</c> if the point is on the stroke or not further from it than <paramref name="tolerance"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null.</exception>
        public bool StrokeContains(Pen pen, PointF point, float tolerance)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (_points.Count == 0) return false;
            using (var outline = ExactOutline(pen))
                return outline._points.Count != 0 && outline.ContainsExact(point, tolerance > 0f ? tolerance : 0f);
        }

        /// <summary>
        /// Determines whether a point lies inside the filled area of this path or within a distance of it, the distance given as WPF gives it.
        /// </summary>
        /// <param name="point">The point to test.</param>
        /// <param name="tolerance">The hit radius: a distance in units of the path, or a fraction of the larger side of the bounds of the path.</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction (<see cref="ToleranceType.Relative"/>: 0.01 for a path 100 units wide is 1 unit).</param>
        /// <returns><c>true</c> if the point is inside the filled shape or not further from its edge than the radius.</returns>
        public bool FillContains(PointF point, float tolerance, ToleranceType type)
            => FillContains(point, ResolveTolerance(tolerance, type));

        /// <summary>
        /// Determines whether a point lies on the stroke of this path drawn with a pen, or within a distance of it, the distance given as WPF gives it.
        /// </summary>
        /// <param name="pen">The pen that strokes the path.</param>
        /// <param name="point">The point to test.</param>
        /// <param name="tolerance">The hit radius: a distance in units of the path, or a fraction of the larger side of the bounds of the path (not of the stroke).</param>
        /// <param name="type">Whether <paramref name="tolerance"/> is a distance or a fraction of the size of the path.</param>
        /// <returns><c>true</c> if the point is on the stroke or not further from it than the radius.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null.</exception>
        public bool StrokeContains(Pen pen, PointF point, float tolerance, ToleranceType type)
            => StrokeContains(pen, point, ResolveTolerance(tolerance, type));

        // the stroke of the pen around this path, with the exact width of the pen and a fine flattening
        private GraphicsPath ExactOutline(Pen pen)
        {
            using (var flat = Clone())
            {
                flat.FlattenExact(null, ExactFlatness);
                GraphicsPath widened = StrokeExpander.Expand(flat, pen, null, ExactFlatness, 0f);
                widened._fillMode = FillMode.Winding;
                return widened;
            }
        }

        // the path is flat: every figure is a polygon (closed implicitly)
        private bool ContainsExact(PointF point, float tolerance)
        {
            double px = point.X, py = point.Y;
            if (double.IsNaN(px) || double.IsNaN(py)) return false;

            bool winding = _fillMode == FillMode.Winding;
            int windingNumber = 0, crossings = 0;
            double toleranceSq = (double)tolerance * tolerance;
            int figureStart = 0;
            for (int i = 0; i <= _points.Count; i++)
            {
                bool end = i == _points.Count || (i > figureStart && (_types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start);
                if (!end) continue;

                int count = i - figureStart;
                if (count >= 3)
                {
                    for (int j = figureStart; j < i; j++)
                    {
                        PointF a = _points[j], b = _points[j + 1 < i ? j + 1 : figureStart];
                        if (DistanceSquaredToSegment(px, py, a, b) <= toleranceSq) return true;
                        if ((a.Y <= py) == (b.Y <= py)) continue;
                        double ix = a.X + (py - a.Y) * ((double)b.X - a.X) / ((double)b.Y - a.Y);
                        if (ix > px) continue;
                        crossings++;
                        windingNumber += b.Y > a.Y ? 1 : -1;
                    }
                }
                figureStart = i;
            }

            return winding ? windingNumber != 0 : (crossings & 1) != 0;
        }

        private static double DistanceSquaredToSegment(double px, double py, PointF a, PointF b)
        {
            double dx = (double)b.X - a.X, dy = (double)b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            double t = lenSq <= 0.0 ? 0.0 : ((px - a.X) * dx + (py - a.Y) * dy) / lenSq;
            if (t < 0.0) t = 0.0; else if (t > 1.0) t = 1.0;
            double ex = a.X + t * dx - px, ey = a.Y + t * dy - py;
            return ex * ex + ey * ey;
        }

        // -----------------------------------------------------------------------
        // Tight bounds
        // -----------------------------------------------------------------------

        /// <summary>
        /// Gets the smallest rectangle that contains the shape of this path: curves count by the points they pass through, not by their control points.
        /// </summary>
        /// <returns>The tight bounding rectangle; empty for a path without points.</returns>
        /// <remarks><see cref="GetBounds()"/> keeps its GDI+ meaning: the box of all the points of the path, control points included.</remarks>
        public RectangleF GetTightBounds() => GetTightBounds(null);

        /// <summary>
        /// Gets the smallest rectangle that contains the shape of this path after a transformation.
        /// </summary>
        /// <param name="matrix">The transformation to apply first, or <c>null</c>.</param>
        /// <returns>The tight bounding rectangle; empty for a path without points.</returns>
        public RectangleF GetTightBounds(Matrix? matrix)
        {
            if (_points.Count == 0) return RectangleF.Empty;

            PointF[] pts = _points.ToArray();
            if (matrix != null && !matrix.IsIdentity) matrix.TransformPoints(pts);

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            void Include(double x, double y)
            {
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            int i = 0;
            while (i < pts.Length)
            {
                byte kind = (byte)(_types[i] & (byte)PathPointType.PathTypeMask);
                if (kind == (byte)PathPointType.Bezier && i > 0 && i + 2 < pts.Length)
                {
                    PointF p0 = pts[i - 1], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2];
                    Include(p3.X, p3.Y);
                    foreach (double t in CubicExtrema(p0.X, p1.X, p2.X, p3.X)) { Include(Cubic(p0.X, p1.X, p2.X, p3.X, t), Cubic(p0.Y, p1.Y, p2.Y, p3.Y, t)); }
                    foreach (double t in CubicExtrema(p0.Y, p1.Y, p2.Y, p3.Y)) { Include(Cubic(p0.X, p1.X, p2.X, p3.X, t), Cubic(p0.Y, p1.Y, p2.Y, p3.Y, t)); }
                    i += 3;
                }
                else
                {
                    Include(pts[i].X, pts[i].Y);
                    i++;
                }
            }

            return new RectangleF((float)minX, (float)minY, (float)(maxX - minX), (float)(maxY - minY));
        }

        /// <summary>
        /// Gets the smallest rectangle that contains the stroke of this path drawn with a pen: the exact outline, without the allowance that
        /// <see cref="GetBounds(Matrix, Pen)"/> adds for caps, miters and thin pens.
        /// </summary>
        /// <param name="pen">The pen that strokes the path.</param>
        /// <returns>The bounds of the stroke; empty for a path without points.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null.</exception>
        public RectangleF GetRenderBounds(Pen pen)
        {
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (_points.Count == 0) return RectangleF.Empty;
            using (var outline = ExactOutline(pen))
                return outline._points.Count == 0 ? RectangleF.Empty : outline.GetTightBounds();
        }

        private static double Cubic(double p0, double p1, double p2, double p3, double t)
        {
            double m = 1 - t;
            return m * m * m * p0 + 3 * m * m * t * p1 + 3 * m * t * t * p2 + t * t * t * p3;
        }

        // the parameters in (0, 1) where one coordinate of a cubic Bézier curve has an extremum
        private static IEnumerable<double> CubicExtrema(double p0, double p1, double p2, double p3)
        {
            double a = -p0 + 3 * p1 - 3 * p2 + p3;
            double b = 2 * (p0 - 2 * p1 + p2);
            double c = p1 - p0;
            if (Math.Abs(a) < 1e-12)
            {
                if (Math.Abs(b) > 1e-12)
                {
                    double t = -c / b;
                    if (t > 0 && t < 1) yield return t;
                }
                yield break;
            }

            double disc = b * b - 4 * a * c;
            if (disc < 0) yield break;
            double root = Math.Sqrt(disc);
            double t1 = (-b + root) / (2 * a), t2 = (-b - root) / (2 * a);
            if (t1 > 0 && t1 < 1) yield return t1;
            if (t2 > 0 && t2 < 1) yield return t2;
        }
    }
}
