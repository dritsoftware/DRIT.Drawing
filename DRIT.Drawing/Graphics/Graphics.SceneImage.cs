using System;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Vector;
using DRIT.Drawing.Vector.Commands;

namespace DRIT.Drawing
{
    public partial class Graphics
    {
        /// <summary>Draws a recorded scene into a rectangle: the part <paramref name="srcPixels"/> of the scene is scaled to <paramref name="dest"/>.</summary>
        private void DrawSceneImage(SvgImage image, RectangleF dest, RectangleF srcPixels)
        {
            if (!(srcPixels.Width > 0f) || !(srcPixels.Height > 0f) || !(dest.Width != 0f) || !(dest.Height != 0f))
                return;

            float sx = dest.Width / srcPixels.Width, sy = dest.Height / srcPixels.Height;
            using (var map = new Matrix())
            {
                map.Translate(-srcPixels.X, -srcPixels.Y);
                map.Scale(sx, sy, MatrixOrder.Append);
                map.Translate(dest.X, dest.Y, MatrixOrder.Append);
                DrawSceneImage(image, map, srcPixels);
            }
        }

        /// <summary>Draws a recorded scene into a parallelogram (upper-left, upper-right and lower-left corners of <paramref name="srcPixels"/>).</summary>
        private void DrawSceneImage(SvgImage image, PointF[] dest, RectangleF srcPixels)
        {
            if (!(srcPixels.Width > 0f) || !(srcPixels.Height > 0f))
                return;

            float m11 = (dest[1].X - dest[0].X) / srcPixels.Width, m12 = (dest[1].Y - dest[0].Y) / srcPixels.Width;
            float m21 = (dest[2].X - dest[0].X) / srcPixels.Height, m22 = (dest[2].Y - dest[0].Y) / srcPixels.Height;
            float dx = dest[0].X - srcPixels.X * m11 - srcPixels.Y * m21;
            float dy = dest[0].Y - srcPixels.X * m12 - srcPixels.Y * m22;
            using (var map = new Matrix(m11, m12, m21, m22, dx, dy))
                DrawSceneImage(image, map, srcPixels);
        }

        /// <summary>
        /// Replays the commands of a scene with <paramref name="sceneToWorld"/> applied on top of the current transformation, inside the part of the scene's area that
        /// <paramref name="srcPixels"/> selects. Because the commands go through this object's own methods, a raster surface draws them at its own resolution and
        /// a recording surface keeps them as vector commands.
        /// </summary>
        private void DrawSceneImage(SvgImage image, Matrix sceneToWorld, RectangleF srcPixels)
        {
            VectorScene scene = image.Scene;
            RectangleF visible = RectangleF.Intersect(srcPixels, new RectangleF(0f, 0f, scene.Width, scene.Height));
            if (visible.Width <= 0f || visible.Height <= 0f)
                return;

            Matrix host = Transform; // the transformation that the caller has set
            using (var area = new GraphicsPath())
            {
                var corners = new[]
                {
                    new PointF(visible.Left, visible.Top), new PointF(visible.Right, visible.Top),
                    new PointF(visible.Right, visible.Bottom), new PointF(visible.Left, visible.Bottom),
                };
                sceneToWorld.TransformPoints(corners);
                area.AddPolygon(corners);

                void IntersectArea()
                {
                    Matrix current = Transform;
                    Transform = host;
                    SetClip(area, CombineMode.Intersect);
                    Transform = current;
                }

                GraphicsState saved = Save();
                try
                {
                    IntersectArea();
                    MultiplyTransform(sceneToWorld, MatrixOrder.Prepend);

                    var state = new ReplayState();
                    foreach (DrawingCommand command in scene.Commands)
                    {
                        switch (command)
                        {
                            case ResetTransformCommand _:
                            {
                                // the scene's own origin, not the caller's
                                Matrix origin = sceneToWorld.Clone();
                                origin.Multiply(host, MatrixOrder.Append);
                                Transform = origin;
                                break;
                            }

                            case SetTransformCommand set:
                            {
                                Matrix absolute = set.Transform.Clone();
                                absolute.Multiply(sceneToWorld, MatrixOrder.Append);
                                absolute.Multiply(host, MatrixOrder.Append);
                                Transform = absolute;
                                break;
                            }

                            case ClearCommand clear:
                                // a clear fills the scene, not the surface that the scene is drawn on
                                if (clear.Color.A > 0)
                                    using (var brush = new SolidBrush(clear.Color))
                                        FillRectangle(brush, 0f, 0f, scene.Width, scene.Height);
                                break;

                            case ResetClipCommand _:
                                ResetClip();
                                IntersectArea();
                                break;

                            case SetClipCommand setClip:
                                command.Replay(this, state);
                                if (setClip.Mode == CombineMode.Replace)
                                    IntersectArea();
                                break;

                            default:
                                command.Replay(this, state);
                                break;
                        }
                    }
                }
                finally
                {
                    Restore(saved);
                }
            }
        }
    }
}
