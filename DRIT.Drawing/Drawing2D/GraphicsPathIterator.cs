using System;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Drawing2D
{
    /// <summary>
    /// Walks through the figures, marker sections and runs of equal segment type of a <see cref="GraphicsPath"/>,
    /// like <c>System.Drawing.Drawing2D.GraphicsPathIterator</c>.
    /// </summary>
    /// <remarks>
    /// The iterator works on a copy of the path made when it is created; later changes to the path are not seen.
    /// <see cref="NextPathType(out byte, out int, out int)"/> walks the runs of the figure that the last call of
    /// <see cref="NextSubpath(out int, out int, out bool)"/> returned, and returns 0 before any figure was fetched.
    /// </remarks>
    public sealed class GraphicsPathIterator : IDisposable
    {
        private PointF[] _points;
        private byte[] _types;
        private bool _disposed;

        private int _subpathPosition;
        private int _markerPosition;
        private int _figureStart;
        private int _figureEnd = -1;
        private int _runPosition;

        /// <summary>Initializes an iterator over a copy of <paramref name="path"/>; null gives an empty iterator.</summary>
        /// <param name="path">The path to walk through.</param>
        public GraphicsPathIterator(GraphicsPath? path)
        {
            _points = path != null ? path.PathPoints : Array.Empty<PointF>();
            _types = path != null ? path.PathTypes : Array.Empty<byte>();
        }

        /// <summary>Gets the number of points in the path.</summary>
        public int Count { get { Check(); return _points.Length; } }

        /// <summary>Gets the number of figures (points of type <see cref="PathPointType.Start"/>) in the path.</summary>
        public int SubpathCount
        {
            get
            {
                Check();
                int n = 0;
                for (int i = 0; i < _types.Length; i++)
                    if ((_types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Start) n++;
                return n;
            }
        }

        /// <summary>Gets whether the path contains a curve (a Bézier segment).</summary>
        public bool HasCurve()
        {
            Check();
            for (int i = 0; i < _types.Length; i++)
                if ((_types[i] & (byte)PathPointType.PathTypeMask) == (byte)PathPointType.Bezier) return true;
            return false;
        }

        /// <summary>Starts the walk over again at the first figure and the first marker section.</summary>
        public void Rewind()
        {
            Check();
            _subpathPosition = 0;
            _markerPosition = 0;
            _figureStart = 0;
            _figureEnd = -1;
            _runPosition = 0;
        }

        /// <summary>Gets the next figure.</summary>
        /// <param name="startIndex">The index of the first point of the figure.</param>
        /// <param name="endIndex">The index of its last point.</param>
        /// <param name="isClosed">Whether the figure is closed.</param>
        /// <returns>The number of points of the figure; 0 when there is no figure left.</returns>
        public int NextSubpath(out int startIndex, out int endIndex, out bool isClosed)
        {
            Check();
            if (_subpathPosition >= _types.Length)
            {
                startIndex = 0; endIndex = 0; isClosed = true;
                return 0;
            }

            int start = _subpathPosition;
            int end = start;
            while (end + 1 < _types.Length && (_types[end + 1] & (byte)PathPointType.PathTypeMask) != (byte)PathPointType.Start)
                end++;

            _subpathPosition = end + 1;
            _figureStart = start;
            _figureEnd = end;
            _runPosition = start;
            startIndex = start;
            endIndex = end;
            isClosed = (_types[end] & (byte)PathPointType.CloseSubpath) != 0;
            return end - start + 1;
        }

        /// <summary>Gets the next figure into <paramref name="path"/>, replacing what the path held.</summary>
        /// <param name="path">The path that receives the figure.</param>
        /// <param name="isClosed">Whether the figure is closed.</param>
        /// <returns>The number of points of the figure; 0 when there is no figure left (the path is then not changed).</returns>
        public int NextSubpath(GraphicsPath? path, out bool isClosed)
        {
            int count = NextSubpath(out int start, out int end, out isClosed);
            if (count > 0 && path != null)
                Fill(path, start, end);
            return count;
        }

        /// <summary>
        /// Gets the next run of points with the same segment type in the figure last returned by
        /// <see cref="NextSubpath(out int, out int, out bool)"/>. A run after the first starts at the last point of the run before it.
        /// </summary>
        /// <param name="pathType">The type of the run: <see cref="PathPointType.Line"/> or <see cref="PathPointType.Bezier"/>, without the flags.</param>
        /// <param name="startIndex">The index of the first point of the run.</param>
        /// <param name="endIndex">The index of its last point.</param>
        /// <returns>The number of points in the run; 0 when there is none left.</returns>
        public int NextPathType(out byte pathType, out int startIndex, out int endIndex)
        {
            Check();
            pathType = 0; startIndex = 0; endIndex = 0;
            if (_figureEnd < 0 || _runPosition >= _figureEnd)
            {
                if (_figureEnd >= 0)
                {
                    pathType = (byte)(_types[_figureEnd] & (byte)PathPointType.PathTypeMask);
                    startIndex = _runStart;
                    endIndex = _figureEnd;
                }
                return 0;
            }

            int start = _runPosition;
            byte type = (byte)(_types[start + 1] & (byte)PathPointType.PathTypeMask);
            int end = start + 1;
            while (end + 1 <= _figureEnd && (_types[end + 1] & (byte)PathPointType.PathTypeMask) == type)
                end++;

            _runStart = start;
            _runPosition = end;
            pathType = type;
            startIndex = start;
            endIndex = end;
            return end - start + 1;
        }

        private int _runStart;

        /// <summary>
        /// Gets the next marker section: the points up to and including the next point marked by
        /// <see cref="GraphicsPath.SetMarkers"/>, or up to the end of the path for the last section.
        /// </summary>
        /// <returns>The number of points of the section; 0 when there is none left.</returns>
        public int NextMarker(out int startIndex, out int endIndex)
        {
            Check();
            if (_markerPosition >= _types.Length)
            {
                startIndex = 0; endIndex = 0;
                return 0;
            }

            int start = _markerPosition;
            int end = start + 1;
            while (end < _types.Length && (_types[end] & (byte)PathPointType.PathMarker) == 0)
                end++;
            if (end >= _types.Length)
                end = _types.Length - 1;

            _markerPosition = end + 1;
            startIndex = start;
            endIndex = end;
            return end - start + 1;
        }

        /// <summary>Gets the next marker section into <paramref name="path"/>, replacing what the path held.</summary>
        /// <returns>The number of points of the section; 0 when there is none left (the path is then not changed).</returns>
        public int NextMarker(GraphicsPath? path)
        {
            int count = NextMarker(out int start, out int end);
            if (count > 0 && path != null)
                Fill(path, start, end);
            return count;
        }

        /// <summary>Copies the points and types of the whole path into the arrays.</summary>
        /// <param name="points">Receives the points; must be as long as <paramref name="types"/>.</param>
        /// <param name="types">Receives the point types.</param>
        /// <returns>The number of points copied: the smaller of the path's point count and the array length.</returns>
        /// <exception cref="ArgumentException">The arrays differ in length.</exception>
        public int Enumerate(ref PointF[] points, ref byte[] types)
        {
            Check();
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (types == null) throw new ArgumentNullException(nameof(types));
            if (points.Length != types.Length) throw new ArgumentException("Parameter is not valid.");
            int n = Math.Min(points.Length, _points.Length);
            Array.Copy(_points, points, n);
            Array.Copy(_types, types, n);
            return n;
        }

        /// <summary>Copies the points <paramref name="startIndex"/> to <paramref name="endIndex"/> (inclusive) and their types to the start of the arrays.</summary>
        /// <returns>The number of points copied; 0 when <paramref name="endIndex"/> is before <paramref name="startIndex"/> or the range is outside the path.</returns>
        /// <exception cref="ArgumentException">The arrays differ in length or are too short for the range.</exception>
        public int CopyData(ref PointF[] points, ref byte[] types, int startIndex, int endIndex)
        {
            Check();
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (types == null) throw new ArgumentNullException(nameof(types));
            if (points.Length != types.Length) throw new ArgumentException("Parameter is not valid.");
            if (endIndex < startIndex) return 0;
            long count = (long)endIndex - startIndex + 1;
            if (count > points.Length) throw new ArgumentException("Parameter is not valid.");
            if (startIndex < 0 || endIndex >= _points.Length) return 0;
            Array.Copy(_points, startIndex, points, 0, (int)count);
            Array.Copy(_types, startIndex, types, 0, (int)count);
            return (int)count;
        }

        /// <summary>Releases the copy of the path. Using the iterator afterwards throws; disposing twice is allowed.</summary>
        public void Dispose()
        {
            _disposed = true;
            _points = Array.Empty<PointF>();
            _types = Array.Empty<byte>();
        }

        private void Check()
        {
            if (_disposed) throw new ArgumentException("Parameter is not valid.");
        }

        private void Fill(GraphicsPath path, int start, int end)
        {
            var pts = new PointF[end - start + 1];
            var types = new byte[pts.Length];
            Array.Copy(_points, start, pts, 0, pts.Length);
            Array.Copy(_types, start, types, 0, pts.Length);
            path.Reset();
            path.AppendPath(new GraphicsPath(pts, types), false);
        }
    }
}
