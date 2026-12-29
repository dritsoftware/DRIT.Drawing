using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>Fills the interior of a rectangle with rounded corners.</summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="rect">The rectangle to fill.</param>
        /// <param name="radiusX">The horizontal radius of the corners (limited to half the width); zero gives square corners.</param>
        /// <param name="radiusY">The vertical radius of the corners (limited to half the height); zero gives square corners.</param>
        /// <exception cref="ArgumentNullException"><paramref name="brush"/> is null.</exception>
        /// <seealso cref="GraphicsPath.AddRoundedRectangle(RectangleF, float, float)"/>
        public void FillRoundedRectangle(Brush brush, RectangleF rect, float radiusX, float radiusY)
        {
            ThrowIfDisposed();
            if (brush == null) throw new ArgumentNullException(nameof(brush));
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(rect, radiusX, radiusY);
            FillPath(brush, path);
        }

        /// <summary>Fills the interior of a rectangle with rounded corners.</summary>
        /// <param name="brush">The brush to fill with.</param>
        /// <param name="x">The x-coordinate of the rectangle.</param>
        /// <param name="y">The y-coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <param name="radiusX">The horizontal radius of the corners.</param>
        /// <param name="radiusY">The vertical radius of the corners.</param>
        public void FillRoundedRectangle(Brush brush, float x, float y, float width, float height, float radiusX, float radiusY)
            => FillRoundedRectangle(brush, new RectangleF(x, y, width, height), radiusX, radiusY);

        /// <summary>Draws the outline of a rectangle with rounded corners.</summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="rect">The rectangle to draw.</param>
        /// <param name="radiusX">The horizontal radius of the corners (limited to half the width); zero gives square corners.</param>
        /// <param name="radiusY">The vertical radius of the corners (limited to half the height); zero gives square corners.</param>
        /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null.</exception>
        /// <seealso cref="GraphicsPath.AddRoundedRectangle(RectangleF, float, float)"/>
        public void DrawRoundedRectangle(Pen pen, RectangleF rect, float radiusX, float radiusY)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            using var path = new GraphicsPath();
            path.AddRoundedRectangle(rect, radiusX, radiusY);
            DrawPath(pen, path);
        }

        /// <summary>Draws the outline of a rectangle with rounded corners.</summary>
        /// <param name="pen">The pen to draw with.</param>
        /// <param name="x">The x-coordinate of the rectangle.</param>
        /// <param name="y">The y-coordinate of the rectangle.</param>
        /// <param name="width">The width of the rectangle.</param>
        /// <param name="height">The height of the rectangle.</param>
        /// <param name="radiusX">The horizontal radius of the corners.</param>
        /// <param name="radiusY">The vertical radius of the corners.</param>
        public void DrawRoundedRectangle(Pen pen, float x, float y, float width, float height, float radiusX, float radiusY)
            => DrawRoundedRectangle(pen, new RectangleF(x, y, width, height), radiusX, radiusY);
    }
}
