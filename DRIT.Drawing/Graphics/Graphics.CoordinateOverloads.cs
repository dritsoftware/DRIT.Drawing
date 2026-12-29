using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;

namespace DRIT.Drawing
{
    // The forms of the drawing methods that System.Drawing offers with the coordinates written out (x, y, width, height), with integer rectangles and with
    // arrays of integer points. They convert their arguments and call the form that takes a floating point rectangle or a floating point point array.
    public partial class Graphics
    {
        private static PointF[] ToPointFs(Point[] points, string name)
        {
            if (points == null) throw new ArgumentNullException(name);
            var result = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++) result[i] = new PointF(points[i].X, points[i].Y);
            return result;
        }

        private static RectangleF ToRectangleFs(Rectangle r) => new RectangleF(r.X, r.Y, r.Width, r.Height);

        // ── ellipses, arcs and pies ──

        /// <summary>Draws the outline of an ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void DrawEllipse(Pen pen, float x, float y, float width, float height) => DrawEllipse(pen, new RectangleF(x, y, width, height));

        /// <summary>Draws the outline of an ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void DrawEllipse(Pen pen, int x, int y, int width, int height) => DrawEllipse(pen, new RectangleF(x, y, width, height));

        /// <summary>Fills the interior of an ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="brush">The brush.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void FillEllipse(Brush brush, float x, float y, float width, float height) => FillEllipse(brush, new RectangleF(x, y, width, height));

        /// <summary>Fills the interior of an ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="brush">The brush.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void FillEllipse(Brush brush, int x, int y, int width, int height) => FillEllipse(brush, new RectangleF(x, y, width, height));

        /// <summary>Draws an arc of the ellipse that is specified by a rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="rect">The bounding rectangle.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawArc(Pen pen, Rectangle rect, float startAngle, float sweepAngle) => DrawArc(pen, ToRectangleFs(rect), startAngle, sweepAngle);

        /// <summary>Draws an arc of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawArc(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle)
            => DrawArc(pen, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        /// <summary>Draws an arc of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawArc(Pen pen, int x, int y, int width, int height, int startAngle, int sweepAngle)
            => DrawArc(pen, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        /// <summary>Draws a pie shape of the ellipse that is specified by a rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="rect">The bounding rectangle.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawPie(Pen pen, Rectangle rect, float startAngle, float sweepAngle) => DrawPie(pen, ToRectangleFs(rect), startAngle, sweepAngle);

        /// <summary>Draws a pie shape of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawPie(Pen pen, float x, float y, float width, float height, float startAngle, float sweepAngle)
            => DrawPie(pen, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        /// <summary>Draws a pie shape of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="pen">The pen.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void DrawPie(Pen pen, int x, int y, int width, int height, int startAngle, int sweepAngle)
            => DrawPie(pen, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        /// <summary>Fills a pie section of the ellipse that is specified by a rectangle.</summary>
        /// <param name="brush">The brush.</param><param name="rect">The bounding rectangle.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void FillPie(Brush brush, Rectangle rect, float startAngle, float sweepAngle) => FillPie(brush, ToRectangleFs(rect), startAngle, sweepAngle);

        /// <summary>Fills a pie section of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="brush">The brush.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void FillPie(Brush brush, float x, float y, float width, float height, float startAngle, float sweepAngle)
            => FillPie(brush, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        /// <summary>Fills a pie section of the ellipse that is specified by a bounding rectangle.</summary>
        /// <param name="brush">The brush.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param><param name="startAngle">Start angle in degrees.</param><param name="sweepAngle">Sweep in degrees.</param>
        public void FillPie(Brush brush, int x, int y, int width, int height, int startAngle, int sweepAngle)
            => FillPie(brush, new RectangleF(x, y, width, height), startAngle, sweepAngle);

        // ── curves, lines and polygons ──

        /// <summary>Draws a Bézier spline defined by four points.</summary>
        /// <param name="pen">The pen.</param><param name="x1">X of the start point.</param><param name="y1">Y of the start point.</param><param name="x2">X of the first control point.</param><param name="y2">Y of the first control point.</param><param name="x3">X of the second control point.</param><param name="y3">Y of the second control point.</param><param name="x4">X of the end point.</param><param name="y4">Y of the end point.</param>
        public void DrawBezier(Pen pen, float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4)
            => DrawBezier(pen, new PointF(x1, y1), new PointF(x2, y2), new PointF(x3, y3), new PointF(x4, y4));

        /// <summary>Draws a Bézier spline defined by four points.</summary>
        /// <param name="pen">The pen.</param><param name="pt1">Start point.</param><param name="pt2">First control point.</param><param name="pt3">Second control point.</param><param name="pt4">End point.</param>
        public void DrawBezier(Pen pen, Point pt1, Point pt2, Point pt3, Point pt4)
            => DrawBezier(pen, new PointF(pt1.X, pt1.Y), new PointF(pt2.X, pt2.Y), new PointF(pt3.X, pt3.Y), new PointF(pt4.X, pt4.Y));

        /// <summary>Draws a series of Bézier splines.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points: the start point and three points per spline.</param>
        public void DrawBeziers(Pen pen, Point[] points) => DrawBeziers(pen, ToPointFs(points, nameof(points)));

        /// <summary>Draws a series of connected line segments.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param>
        public void DrawLines(Pen pen, Point[] points) => DrawLines(pen, ToPointFs(points, nameof(points)));

        /// <summary>Draws a polygon.</summary>
        /// <param name="pen">The pen.</param><param name="points">The vertices.</param>
        public void DrawPolygon(Pen pen, Point[] points) => DrawPolygon(pen, ToPointFs(points, nameof(points)));

        /// <summary>Draws a cardinal spline through the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param>
        public void DrawCurve(Pen pen, Point[] points) => DrawCurve(pen, ToPointFs(points, nameof(points)), 0.5f);

        /// <summary>Draws a cardinal spline through the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param><param name="tension">The tension.</param>
        public void DrawCurve(Pen pen, Point[] points, float tension) => DrawCurve(pen, ToPointFs(points, nameof(points)), tension);

        /// <summary>Draws a cardinal spline through a part of the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param><param name="offset">The first point of the spline.</param><param name="numberOfSegments">The number of segments.</param><param name="tension">The tension.</param>
        public void DrawCurve(Pen pen, Point[] points, int offset, int numberOfSegments, float tension)
            => DrawCurve(pen, ToPointFs(points, nameof(points)), offset, numberOfSegments, tension);

        /// <summary>Draws a cardinal spline through a part of the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param><param name="offset">The first point of the spline.</param><param name="numberOfSegments">The number of segments.</param>
        public void DrawCurve(Pen pen, PointF[] points, int offset, int numberOfSegments) => DrawCurve(pen, points, offset, numberOfSegments, 0.5f);

        /// <summary>Draws a cardinal spline through a part of the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param><param name="offset">The first point of the spline.</param><param name="numberOfSegments">The number of segments.</param><param name="tension">The tension.</param>
        public void DrawCurve(Pen pen, PointF[] points, int offset, int numberOfSegments, float tension)
        {
            ThrowIfDisposed();
            if (pen == null) throw new ArgumentNullException(nameof(pen));
            if (points == null) throw new ArgumentNullException(nameof(points));
            using (var path = new GraphicsPath())
            {
                path.AddCurve(points, offset, numberOfSegments, tension);
                DrawPath(pen, path);
            }
        }

        /// <summary>Draws a closed cardinal spline through the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param>
        public void DrawClosedCurve(Pen pen, Point[] points) => DrawClosedCurve(pen, ToPointFs(points, nameof(points)));

        /// <summary>Draws a closed cardinal spline through the points.</summary>
        /// <param name="pen">The pen.</param><param name="points">The points.</param><param name="tension">The tension.</param><param name="fillmode">Ignored for drawing.</param>
        public void DrawClosedCurve(Pen pen, Point[] points, float tension, FillMode fillmode) => DrawClosedCurve(pen, ToPointFs(points, nameof(points)), tension, fillmode);

        /// <summary>Fills the interior of a closed cardinal spline.</summary>
        /// <param name="brush">The brush.</param><param name="points">The points.</param>
        public void FillClosedCurve(Brush brush, Point[] points) => FillClosedCurve(brush, ToPointFs(points, nameof(points)));

        /// <summary>Fills the interior of a closed cardinal spline.</summary>
        /// <param name="brush">The brush.</param><param name="points">The points.</param><param name="fillMode">The fill mode.</param>
        public void FillClosedCurve(Brush brush, Point[] points, FillMode fillMode) => FillClosedCurve(brush, ToPointFs(points, nameof(points)), fillMode);

        /// <summary>Fills the interior of a closed cardinal spline.</summary>
        /// <param name="brush">The brush.</param><param name="points">The points.</param><param name="fillMode">The fill mode.</param><param name="tension">The tension.</param>
        public void FillClosedCurve(Brush brush, Point[] points, FillMode fillMode, float tension) => FillClosedCurve(brush, ToPointFs(points, nameof(points)), fillMode, tension);

        /// <summary>Fills the interior of a polygon.</summary>
        /// <param name="brush">The brush.</param><param name="points">The vertices.</param>
        public void FillPolygon(Brush brush, Point[] points) => FillPolygon(brush, ToPointFs(points, nameof(points)), FillMode.Alternate);

        /// <summary>Fills the interior of a polygon.</summary>
        /// <param name="brush">The brush.</param><param name="points">The vertices.</param><param name="fillMode">The fill mode.</param>
        public void FillPolygon(Brush brush, Point[] points, FillMode fillMode) => FillPolygon(brush, ToPointFs(points, nameof(points)), fillMode);

        /// <summary>Draws a series of rectangles.</summary>
        /// <param name="pen">The pen.</param><param name="rects">The rectangles.</param>
        public void DrawRectangles(Pen pen, Rectangle[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            var f = new RectangleF[rects.Length];
            for (int i = 0; i < f.Length; i++) f[i] = ToRectangleFs(rects[i]);
            DrawRectangles(pen, f);
        }

        /// <summary>Fills the interiors of a series of rectangles.</summary>
        /// <param name="brush">The brush.</param><param name="rects">The rectangles.</param>
        public void FillRectangles(Brush brush, Rectangle[] rects)
        {
            if (rects == null) throw new ArgumentNullException(nameof(rects));
            var f = new RectangleF[rects.Length];
            for (int i = 0; i < f.Length; i++) f[i] = ToRectangleFs(rects[i]);
            FillRectangles(brush, f);
        }

        // ── images ──

        /// <summary>Draws the image at the specified location and size.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void DrawImage(Image image, float x, float y, float width, float height) => DrawImage(image, new RectangleF(x, y, width, height));

        /// <summary>Draws the image at the specified location and size.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Width.</param><param name="height">Height.</param>
        public void DrawImage(Image image, int x, int y, int width, int height) => DrawImage(image, new RectangleF(x, y, width, height));

        /// <summary>Draws a part of the image at the specified location.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge of the destination.</param><param name="y">Top edge of the destination.</param><param name="srcRect">The part of the image to draw.</param><param name="srcUnit">The unit of <paramref name="srcRect"/>.</param>
        public void DrawImage(Image image, float x, float y, RectangleF srcRect, GraphicsUnit srcUnit) => DrawImage(image, new PointF(x, y), srcRect, srcUnit);

        /// <summary>Draws a part of the image at the specified location.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge of the destination.</param><param name="y">Top edge of the destination.</param><param name="srcRect">The part of the image to draw.</param><param name="srcUnit">The unit of <paramref name="srcRect"/>.</param>
        public void DrawImage(Image image, int x, int y, Rectangle srcRect, GraphicsUnit srcUnit) => DrawImage(image, new PointF(x, y), ToRectangleFs(srcRect), srcUnit);

        /// <summary>Draws a part of the image into the parallelogram given by three points.</summary>
        /// <param name="image">The image.</param><param name="destPoints">The upper left, upper right and lower left corners.</param><param name="srcRect">The part of the image to draw.</param><param name="srcUnit">The unit of <paramref name="srcRect"/>.</param>
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit)
            => DrawImage(image, ToPointFs(destPoints, nameof(destPoints)), ToRectangleFs(srcRect), srcUnit);

        /// <summary>Draws a part of the image into the parallelogram given by three points.</summary>
        /// <param name="image">The image.</param><param name="destPoints">The upper left, upper right and lower left corners.</param><param name="srcRect">The part of the image to draw.</param><param name="srcUnit">The unit of <paramref name="srcRect"/>.</param><param name="imageAttr">The image attributes.</param>
        public void DrawImage(Image image, Point[] destPoints, Rectangle srcRect, GraphicsUnit srcUnit, ImageAttributes? imageAttr)
            => DrawImage(image, ToPointFs(destPoints, nameof(destPoints)), ToRectangleFs(srcRect), srcUnit, imageAttr);

        /// <summary>Draws the image at its physical size at the specified location.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge.</param><param name="y">Top edge.</param>
        public void DrawImageUnscaled(Image image, int x, int y) => DrawImageUnscaled(image, new Point(x, y));

        /// <summary>Draws the image at its physical size at the location of the rectangle.</summary>
        /// <param name="image">The image.</param><param name="rect">The rectangle whose upper left corner is the location.</param>
        public void DrawImageUnscaled(Image image, Rectangle rect) => DrawImageUnscaled(image, new Point(rect.X, rect.Y));

        /// <summary>Draws the image at its physical size at the specified location.</summary>
        /// <param name="image">The image.</param><param name="x">Left edge.</param><param name="y">Top edge.</param><param name="width">Ignored.</param><param name="height">Ignored.</param>
        public void DrawImageUnscaled(Image image, int x, int y, int width, int height) => DrawImageUnscaled(image, new Point(x, y));
    }
}
