using DRIT.Drawing.Drawing2D;
using System;

namespace DRIT.Drawing.Pens
{
    /// <summary>
    /// Represents a custom line cap used to draw the ends of lines.
    /// </summary>
    /// <remarks>
    /// A <see cref="CustomLineCap"/> can be used to create custom start and end caps
    /// for lines drawn with a <see cref="Pen"/>. The cap can be filled with a path
    /// and outlined with another path.
    /// </remarks>
    public class CustomLineCap : IDisposable
    {
        private bool _disposed;

        /// <summary>
        /// Initializes a new <see cref="CustomLineCap"/> with the specified fill and stroke paths.
        /// </summary>
        /// <param name="fillPath">The path used to fill the cap.</param>
        /// <param name="strokePath">The path used to outline the cap.</param>
        /// <param name="baseCap">The base cap style.</param>
        /// <param name="baseInset">The inset from the end of the line.</param>
        public CustomLineCap(GraphicsPath? fillPath, GraphicsPath? strokePath,
                             LineCap baseCap = LineCap.Flat, float baseInset = 0f)
        {
            FillPath   = fillPath;
            StrokePath = strokePath;
            BaseCap    = baseCap;
            BaseInset  = baseInset;
        }

        /// <summary>
        /// Gets or sets the path used to fill the cap.
        /// </summary>
        public GraphicsPath? FillPath   { get; set; }

        /// <summary>
        /// Gets or sets the path used to outline the cap.
        /// </summary>
        public GraphicsPath? StrokePath { get; set; }

        /// <summary>
        /// Gets or sets the base cap style.
        /// </summary>
        public LineCap   BaseCap    { get; set; }

        private LineCap _strokeStartCap = LineCap.Flat;
        private LineCap _strokeEndCap = LineCap.Flat;

        /// <summary>
        /// Sets the caps used at the start and end of the lines that make up the stroke of this custom cap.
        /// The values are stored and returned by <see cref="GetStrokeCaps"/>; the cap renderer outlines the stroke path with a thin pen and does not use them.
        /// </summary>
        /// <param name="startCap">The cap at the start of each line: <see cref="LineCap.Flat"/>, <see cref="LineCap.Square"/>, <see cref="LineCap.Round"/> or <see cref="LineCap.Triangle"/>.</param>
        /// <param name="endCap">The cap at the end of each line, from the same four.</param>
        /// <exception cref="ArgumentException">A cap is none of those four.</exception>
        public void SetStrokeCaps(LineCap startCap, LineCap endCap)
        {
            CheckDisposed();
            if (!IsStrokeCap(startCap) || !IsStrokeCap(endCap))
                throw new ArgumentException("Parameter is not valid.");
            _strokeStartCap = startCap;
            _strokeEndCap = endCap;
        }

        /// <summary>
        /// Gets the caps used at the start and end of the lines that make up the stroke of this custom cap (both <see cref="LineCap.Flat"/> by default).
        /// </summary>
        public void GetStrokeCaps(out LineCap startCap, out LineCap endCap)
        {
            CheckDisposed();
            startCap = _strokeStartCap;
            endCap = _strokeEndCap;
        }

        private static bool IsStrokeCap(LineCap cap)
            => cap == LineCap.Flat || cap == LineCap.Square || cap == LineCap.Round || cap == LineCap.Triangle;

        /// <summary>
        /// Gets or sets the stroke join style.
        /// </summary>
        public LineJoin  StrokeJoin { get; set; } = LineJoin.Miter;

        /// <summary>
        /// Gets or sets the inset from the end of the line.
        /// </summary>
        public float     BaseInset  { get; set; }

        /// <summary>
        /// Gets or sets the width scale for the cap.
        /// </summary>
        public float     WidthScale { get; set; } = 1f;

        /// <summary>
        /// Creates an exact copy of this <see cref="CustomLineCap"/>.
        /// </summary>
        /// <returns>A new <see cref="CustomLineCap"/> with the same properties.</returns>
        public virtual CustomLineCap Clone()
        {
            CheckDisposed();
            return new CustomLineCap(
                (GraphicsPath?)FillPath?.Clone(),
                (GraphicsPath?)StrokePath?.Clone(),
                BaseCap, BaseInset)
            {
                StrokeJoin = StrokeJoin,
                WidthScale = WidthScale,
                _strokeStartCap = _strokeStartCap,
                _strokeEndCap = _strokeEndCap,
            };
        }

        /// <summary>
        /// Releases all resources used by this custom line cap.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Releases the unmanaged resources used by the custom line cap and optionally releases the managed resources.
        /// </summary>
        /// <param name="disposing">
        /// <c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.
        /// </param>
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                FillPath?.Dispose();
                StrokePath?.Dispose();
            }
            _disposed = true;
        }

        /// <summary>
        /// Throws an <see cref="ObjectDisposedException"/> if this custom line cap has been disposed.
        /// </summary>
        protected void CheckDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
        }
    }
}
