using System;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Brushes
{
    public sealed partial class TextureBrush
    {
        // A brush whose tile is a recorded scene (WPF's DrawingBrush). The scene is not turned into a bitmap when the brush is made: a raster surface draws it at the
        // resolution it is used at (ToDeviceBrush) and the SVG writer writes it as the content of a <pattern>, so it stays vector.
        private SvgImage? _scene;
        private RectangleF _viewbox;

        private readonly object _tileLock = new object();
        private Bitmap? _tile;
        private int _tileWidth, _tileHeight, _tileVersion;
        private bool _tileBorder;

        [ThreadStatic]
        private static int s_renderDepth;

        // A tile is never drawn larger than this, so a scene that is scaled up a lot is drawn at a lower resolution instead of exhausting memory.
        private const int MaxTileSide = 8192;
        private const long MaxTilePixels = 16L * 1000 * 1000;

        private TextureBrush(SvgImage scene, RectangleF viewbox, WrapMode wrapMode)
        {
            _scene = scene;
            _viewbox = viewbox;
            _wrapMode = wrapMode;
            _transform = new Matrix();
        }

        /// <summary>
        /// Creates a brush that fills with a recorded scene, repeated like a tile: the equivalent of WPF's <c>DrawingBrush</c>. The whole scene is the tile.
        /// </summary>
        /// <param name="scene">The recorded scene (an <see cref="SvgImage"/> that was drawn into with <see cref="SvgImage.CreateGraphics"/>, or read from SVG).</param>
        /// <returns>A brush with <see cref="WrapMode.Tile"/>.</returns>
        /// <remarks>See <see cref="FromScene(SvgImage, RectangleF, WrapMode)"/> for how the tile is placed and how it is drawn.</remarks>
        public static TextureBrush FromScene(SvgImage scene)
            => FromScene(scene, WrapMode.Tile);

        /// <summary>Creates a brush that fills with a recorded scene; the whole scene is the tile.</summary>
        /// <param name="scene">The recorded scene.</param>
        /// <param name="wrapMode">How the tile is repeated.</param>
        public static TextureBrush FromScene(SvgImage scene, WrapMode wrapMode)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            return FromScene(scene, new RectangleF(0f, 0f, scene.Width, scene.Height), wrapMode);
        }

        /// <summary>
        /// Creates a brush that fills with a part of a recorded scene, repeated like a tile.
        /// </summary>
        /// <param name="scene">The recorded scene.</param>
        /// <param name="viewbox">The part of the scene, in scene units, that is one tile (WPF's <c>Viewbox</c>). A part outside the scene is transparent.</param>
        /// <param name="wrapMode">How the tile is repeated: <see cref="WrapMode.Tile"/>, the three flip modes, or <see cref="WrapMode.Clamp"/> for one tile and nothing around it.</param>
        /// <returns>The brush.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="scene"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="viewbox"/> is empty or not finite.</exception>
        /// <remarks>
        /// <para>The brush space is the scene's: the upper-left corner of <paramref name="viewbox"/> is the brush origin and one tile is <c>viewbox.Width</c> by
        /// <c>viewbox.Height</c>, so <see cref="Transform"/> and its helpers move and scale the tile like they do the image of a texture brush. WPF's <c>Viewport</c> is
        /// <c>TranslateTransform(viewport.X, viewport.Y)</c> and <c>ScaleTransform(viewport.Width / viewbox.Width, viewport.Height / viewbox.Height)</c>; a <c>Stretch</c> of
        /// <c>Uniform</c> is the smaller of the two factors for both axes.</para>
        /// <para>A raster surface draws the scene at the resolution of the surface: a brush that is scaled up stays sharp. An SVG output keeps the scene as the content of a
        /// <c>pattern</c> (with <see cref="WrapMode.Clamp"/> an SVG pattern still repeats, as it does for an image). An EMF gets the scene as an image at one pixel per scene
        /// unit (see <see cref="Image"/>), and so does an opacity mask of a layer that is written to SVG; a WMF is drawn with the scene at the resolution of its bitmap parts.</para>
        /// <para>The brush keeps the scene, not a copy: draw into the scene before the brush is used. A scene that contains a brush made from itself throws
        /// <see cref="InvalidOperationException"/> when it is drawn.</para>
        /// </remarks>
        public static TextureBrush FromScene(SvgImage scene, RectangleF viewbox, WrapMode wrapMode)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (!(viewbox.Width > 0f) || !(viewbox.Height > 0f)
                || float.IsInfinity(viewbox.Width) || float.IsInfinity(viewbox.Height)
                || float.IsNaN(viewbox.X) || float.IsNaN(viewbox.Y) || float.IsInfinity(viewbox.X) || float.IsInfinity(viewbox.Y))
                throw new ArgumentException("The viewbox must have a positive, finite width and height.", nameof(viewbox));
            return new TextureBrush(scene, viewbox, wrapMode);
        }

        /// <summary>Gets the recorded scene of a brush made by <see cref="FromScene(SvgImage)"/>, or <see langword="null"/> for a brush that holds an image.</summary>
        public SvgImage? Scene => _scene;

        /// <summary>Gets the part of the scene that is one tile, in scene units; empty for a brush that holds an image.</summary>
        public RectangleF SceneViewbox => _scene != null ? _viewbox : RectangleF.Empty;

        /// <summary>The scene's size and number of commands: a tile that was drawn for another state of the scene is stale.</summary>
        internal int SceneVersion => _scene == null ? 0 : _scene.Scene.Commands.Count;

        private static int TileSide(double length)
        {
            if (double.IsNaN(length) || length < 1.0) return 1;
            return length > MaxTileSide ? MaxTileSide : (int)Math.Round(length);
        }

        /// <summary>The scene drawn at one pixel per scene unit over the viewbox.</summary>
        private Bitmap SceneDefaultTile()
        {
            int width = TileSide(_viewbox.Width), height = TileSide(_viewbox.Height);
            LimitPixels(ref width, ref height);
            return RenderTile(width, height, false);
        }

        private static void LimitPixels(ref int width, ref int height)
        {
            while ((long)width * height > MaxTilePixels)
            {
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
        }

        /// <summary>Draws the viewbox of the scene into a bitmap of the given size; a clamped brush gets a transparent border of one pixel so that the edge is not repeated.</summary>
        private Bitmap RenderTile(int width, int height, bool border)
        {
            lock (_tileLock)
            {
                int version = SceneVersion;
                if (_tile != null && _tileWidth == width && _tileHeight == height && _tileBorder == border && _tileVersion == version)
                    return _tile;

                if (s_renderDepth >= 4)
                    throw new InvalidOperationException("A scene brush is used inside the scene it was made from.");

                s_renderDepth++;
                try
                {
                    int pad = border ? 1 : 0;
                    var bitmap = new Bitmap(width + 2 * pad, height + 2 * pad);
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        g.AntiAliasAtCorners = true;
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawImage(_scene!, new RectangleF(pad, pad, width, height), _viewbox, GraphicsUnit.Pixel);
                    }

                    _tile = bitmap;
                    _tileWidth = width;
                    _tileHeight = height;
                    _tileBorder = border;
                    _tileVersion = version;
                    return bitmap;
                }
                finally
                {
                    s_renderDepth--;
                }
            }
        }

        /// <summary>
        /// The brush as a plain texture brush for a surface whose coordinates are <paramref name="toDevice"/> applied to the coordinates of this brush: the tile is drawn at
        /// the size it has on the surface, so it is as sharp as the surface allows, and the returned brush maps its pixels to the surface.
        /// </summary>
        internal TextureBrush ToDeviceBrush(Matrix? toDevice)
        {
            Matrix full = _transform.Clone();
            if (toDevice != null)
                full.Multiply(toDevice, MatrixOrder.Append);

            float[] e = full.Elements;
            double lx = Math.Sqrt((double)e[0] * e[0] + (double)e[1] * e[1]) * _viewbox.Width;
            double ly = Math.Sqrt((double)e[2] * e[2] + (double)e[3] * e[3]) * _viewbox.Height;
            if (double.IsNaN(lx) || double.IsNaN(ly) || double.IsInfinity(lx) || double.IsInfinity(ly) || !full.IsInvertible)
                return Nothing();

            int width = TileSide(lx), height = TileSide(ly);
            LimitPixels(ref width, ref height);
            bool clamp = _wrapMode == WrapMode.Clamp;
            Bitmap tile = RenderTile(width, height, clamp);

            // The sampler takes whole numbers for the centres of pixels: pixel (i, j) is at the scene position ((i + 0.5) * w / pixels, ...), less the border.
            float shift = 0.5f - (clamp ? 1f : 0f);
            var map = new Matrix();
            map.Translate(shift, shift);
            map.Scale(_viewbox.Width / width, _viewbox.Height / height, MatrixOrder.Append);
            map.Multiply(full, MatrixOrder.Append);

            var brush = new TextureBrush(tile, _wrapMode) { _transform = map };
            return brush;
        }

        private static TextureBrush Nothing()
            => new TextureBrush(new Bitmap(1, 1), WrapMode.Clamp);
    }
}
