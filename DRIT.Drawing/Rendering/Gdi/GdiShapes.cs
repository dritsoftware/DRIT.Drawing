using System;
using System.Collections.Generic;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>The shapes and bitmap operations the two metafile players share: rectangles, rounded rectangles, arcs, regions and raster-operation fills.</summary>
    internal static class GdiShapes
    {
        internal enum ArcKind { Arc, Pie, Chord }

        internal static PointF[] RectPoints(double l, double t, double r, double b)
            => new[] { new PointF((float)l, (float)t), new PointF((float)r, (float)t), new PointF((float)r, (float)b), new PointF((float)l, (float)b) };

        internal static RectangleF Normalized(double l, double t, double r, double b)
            => new RectangleF((float)Math.Min(l, r), (float)Math.Min(t, b), (float)Math.Abs(r - l), (float)Math.Abs(b - t));

        internal static GraphicsPath RoundRectangle(double l, double t, double r, double b, double ew, double eh)
        {
            var rect = Normalized(l, t, r, b);
            float w = Math.Min((float)ew, rect.Width), h = Math.Min((float)eh, rect.Height);
            var path = new GraphicsPath();
            if (w <= 0 || h <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }

            path.AddArc(rect.Right - w, rect.Top, w, h, 270, 90);
            path.AddArc(rect.Right - w, rect.Bottom - h, w, h, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - h, w, h, 90, 90);
            path.AddArc(rect.Left, rect.Top, w, h, 180, 90);
            path.CloseFigure();
            return path;
        }

        internal static void PaintArc(GdiPainter painter, GdiDeviceContext dc, Affine l2o, double l, double t, double r, double b,
            double xStart, double yStart, double xEnd, double yEnd, ArcKind kind)
        {
            if (!l2o.IsInvertible) return;
            // the angles are taken where the arc is seen, in output pixels (the arc runs counter-clockwise on the screen)
            var box = l2o.MapRect(l, t, r, b);
            if (box.Width <= 0 || box.Height <= 0) return;
            var c = new PointF(box.X + box.Width / 2, box.Y + box.Height / 2);
            var s = l2o.Apply(xStart, yStart);
            var e = l2o.Apply(xEnd, yEnd);
            double a1 = Math.Atan2((s.Y - c.Y) / (box.Height / 2), (s.X - c.X) / (box.Width / 2)) * 180 / Math.PI;
            double a2 = Math.Atan2((e.Y - c.Y) / (box.Height / 2), (e.X - c.X) / (box.Width / 2)) * 180 / Math.PI;
            double sweep = a2 - a1;
            if (sweep > 0) sweep -= 360;
            if (Math.Abs(sweep) < 1e-6) sweep = -360;
            using var path = new GraphicsPath();
            if (kind == ArcKind.Pie)
            {
                path.AddPie(box.X, box.Y, box.Width, box.Height, (float)a1, (float)sweep);
            }
            else
            {
                path.AddArc(box.X, box.Y, box.Width, box.Height, (float)a1, (float)sweep);
                if (kind == ArcKind.Chord) path.CloseFigure();
            }

            painter.PaintOutput(dc, l2o, path, kind != ArcKind.Arc, true);
        }

        internal static void PaintRegion(GdiPainter painter, GdiDeviceContext dc, Affine l2o, GdiRegion region, bool fill, bool stroke)
        {
            using var path = new GraphicsPath();
            foreach (var rc in region.Rectangles)
            {
                path.StartFigure();
                path.AddPolygon(RectPoints(rc.Left, rc.Top, rc.Right, rc.Bottom));
            }

            painter.Paint(dc, l2o, path, fill, stroke);
        }

        internal static void RopFill(GdiPainter painter, GdiDeviceContext dc, Affine l2o, double x, double y, double w, double h, uint rop)
        {
            using var path = new GraphicsPath();
            path.AddPolygon(RectPoints(x, y, x + w, y + h));
            switch (rop)
            {
                case GdiPainter.PATCOPY:
                    painter.Paint(dc, l2o, path, true, false);
                    break;
                case GdiPainter.BLACKNESS:
                case GdiPainter.WHITENESS:
                {
                    var keep = dc.Brush;
                    dc.Brush = new GdiBrush { Color = rop == GdiPainter.BLACKNESS ? Color.Black : Color.White };
                    painter.Paint(dc, l2o, path, true, false);
                    dc.Brush = keep;
                    break;
                }
                default:
                    painter.Log.Note("RasterOperationApproximated");
                    break;
            }
        }

        internal static void DrawDib(GdiPainter painter, GdiDeviceContext dc, Affine l2o, Bitmap? bitmap, double xDest, double yDest, double wDest, double hDest,
            double xSrc, double ySrc, double wSrc, double hSrc, uint rop, PlaybackLog log, bool bottomUp = false)
        {
            if (bitmap == null) { log.Note("BitmapNotDecoded"); return; }
            // a DIB is bottom-up: its source rectangle counts from the bottom row
            double top = bottomUp ? bitmap.Height - ySrc - hSrc : ySrc;
            var source = new RectangleF((float)xSrc, (float)top, (float)wSrc, (float)hSrc);
            if (source.X < 0 || source.Y < 0 || source.Right > bitmap.Width || source.Bottom > bitmap.Height)
            {
                float x1 = Math.Max(0, source.X), y1 = Math.Max(0, source.Y);
                float x2 = Math.Min(bitmap.Width, source.Right), y2 = Math.Min(bitmap.Height, source.Bottom);
                if (x2 <= x1 || y2 <= y1) { bitmap.Dispose(); return; }
                source = new RectangleF(x1, y1, x2 - x1, y2 - y1);
            }

            try
            {
                painter.DrawBitmap(dc, l2o, bitmap, xDest, yDest, wDest, hDest, source, rop);
            }
            finally
            {
                bitmap.Dispose();
            }
        }
    }
}
