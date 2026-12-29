using DRIT.Drawing.Brushes;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>A <c>&lt;pattern&gt;</c> whose content is drawn shapes, text and images: a brush that tiles a scene.</summary>
    internal sealed class SvgScenePatternDef
    {
        internal SvgScenePatternDef(Imaging.SvgImage scene, RectangleF viewbox, Matrix transform)
        {
            Scene = scene;
            Viewbox = viewbox;
            Transform = transform;
        }

        internal Imaging.SvgImage Scene { get; }

        /// <summary>The tile, in the coordinates of the recorded scene.</summary>
        internal RectangleF Viewbox { get; }

        /// <summary>The pattern transform, with the tile origin of the pattern (<c>x</c> and <c>y</c>) in it.</summary>
        internal Matrix Transform { get; }

        internal Brush ToBrush()
        {
            var brush = TextureBrush.FromScene(Scene, Viewbox, WrapMode.Tile);
            brush.Transform = Transform.Clone();
            return brush;
        }
    }

    /// <summary>A <c>&lt;pattern&gt;</c> whose content is one image: the image (placed in the tile), the size of the tile and the pattern transform.</summary>
    internal sealed class SvgPatternDef
    {
        internal SvgPatternDef(Image image, RectangleF imageRect, float tileWidth, float tileHeight, Matrix transform)
        {
            Image = image;
            ImageRect = imageRect;
            TileWidth = tileWidth;
            TileHeight = tileHeight;
            Transform = transform;
        }

        internal Image Image { get; }

        internal RectangleF ImageRect { get; }

        internal float TileWidth { get; }

        internal float TileHeight { get; }

        internal Matrix Transform { get; }

        /// <summary>
        /// A repeating texture brush, or <see langword="null"/> when the image does not fill the tile (a texture brush has no padding around its image). The texture's pixel is the image's
        /// pixel scaled to the rectangle that the image has in the tile, then the pattern transform.
        /// </summary>
        internal Brush? ToBrush()
        {
            const float Tolerance = 0.01f;
            var rect = ImageRect;
            bool fills = System.Math.Abs(rect.X) < Tolerance && System.Math.Abs(rect.Y) < Tolerance
                && System.Math.Abs(rect.Width - TileWidth) < Tolerance && System.Math.Abs(rect.Height - TileHeight) < Tolerance;
            if (!fills || !(rect.Width > 0) || !(rect.Height > 0))
            {
                return null;
            }

            var brush = new TextureBrush(Image, WrapMode.Tile);
            var matrix = new Matrix();
            matrix.Scale(rect.Width / Image.Width, rect.Height / Image.Height);
            matrix.Multiply(Transform, MatrixOrder.Append);
            brush.Transform = matrix;
            return brush;
        }
    }
}
