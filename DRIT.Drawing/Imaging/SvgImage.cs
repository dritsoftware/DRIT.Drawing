using System;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Metafile;
using DRIT.Drawing.Vector;
using DRIT.Drawing.Vector.Emf;
using DRIT.Drawing.Vector.Svg;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// A vector image backed by a <see cref="VectorScene"/>, loadable from and
    /// savable to SVG, EMF, WMF, and raster formats. Mirrors <see cref="Metafile"/>.
    /// </summary>
    public sealed class SvgImage : Image
    {
        private readonly VectorScene _scene;

        /// <summary>
        /// Initializes a new empty <see cref="SvgImage"/> with the specified
        /// dimensions.
        /// </summary>
        /// <param name="width">The canvas width in pixels.</param>
        /// <param name="height">The canvas height in pixels.</param>
        public SvgImage(int width, int height)
        {
            _scene = new VectorScene { Width = width, Height = height };
        }

        /// <summary>
        /// Initializes a new empty <see cref="SvgImage"/> with the specified
        /// dimensions and resolution.
        /// </summary>
        /// <param name="width">The canvas width in pixels.</param>
        /// <param name="height">The canvas height in pixels.</param>
        /// <param name="dpiX">The horizontal resolution in dots per inch.</param>
        /// <param name="dpiY">The vertical resolution in dots per inch.</param>
        public SvgImage(int width, int height, float dpiX, float dpiY)
        {
            _scene = new VectorScene
            {
                Width = width,
                Height = height,
                DpiX = dpiX > 0 ? dpiX : 96f,
                DpiY = dpiY > 0 ? dpiY : 96f,
            };
        }

        /// <summary>
        /// Initializes a new <see cref="SvgImage"/> by loading an SVG document
        /// from the specified file.
        /// </summary>
        /// <param name="filename">The SVG file to load.</param>
        public SvgImage(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename))
                throw new ArgumentException("Filename cannot be null or whitespace.", nameof(filename));
            using var stream = File.OpenRead(filename);
            _scene = LoadScene(stream);
        }

        /// <summary>
        /// Initializes a new <see cref="SvgImage"/> by loading an SVG document
        /// from the specified stream.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        public SvgImage(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            _scene = LoadScene(stream);
        }

        /// <summary>An image over a scene that was read, which the image owns from now on.</summary>
        internal SvgImage(VectorScene scene)
        {
            _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        }

        /// <summary>
        /// Gets the underlying <see cref="VectorScene"/>.
        /// </summary>
        internal VectorScene Scene => _scene;

        /// <summary>
        /// Gets or sets whether EMF output uses Excel-compatible logical path
        /// coordinates: path points are written at sixteen times their effective
        /// coordinates and bracketed by a 1/16 world transform.
        /// </summary>
        public bool UseExcelCompatibleEmfCoordinates { get; set; }

        /// <summary>
        /// Gets or sets the EMF output mode used when saving this image as EMF.
        /// The Excel-compatible coordinate option always enables dual mode.
        /// </summary>
        public EmfOutputMode EmfOutputMode { get; set; } = EmfOutputMode.Classic;

        /// <summary>
        /// Gets or sets whether EMF output omits EMF+ comments and uses only
        /// the classic EMF fallback records.
        /// </summary>
        public bool UseClassicEmfOutput { get; set; }

        /// <summary>
        /// The resolution, in pixels per inch (the 96 dpi page of the image is 1:1), at which a layer is rasterized (and, for a WMF, what cannot be written as vector: translucency, gradients, text) when the image is saved as EMF or WMF: a classic or EMF+
        /// metafile has no group opacity and no mask, so a layer that changes something (<see cref="DRIT.Drawing.Drawing2D.LayerOptions"/> with an opacity below 1 or a
        /// mask) is drawn into a bitmap and written as one image, while a layer that changes nothing stays vector. The default is 150; a layer that would need more than
        /// 64 million pixels is rasterized at a lower resolution. Not used for SVG, which keeps layers as groups and masks.
        /// </summary>
        public float LayerRasterizeDpi { get; set; } = 150f;

        /// <summary>
        /// After the image has been saved as WMF: how many parts of it were written as bitmaps because a WMF cannot hold them (translucent colours, gradient and pattern brushes, images with
        /// alpha or under a rotation, text, layers). Each is drawn over the page as it is so far, so the result is right; what is a bitmap is not vector.
        /// </summary>
        public int WmfRasterizedParts { get; private set; }

        /// <inheritdoc/>
        public override int Width => _scene.Width;

        /// <inheritdoc/>
        public override int Height => _scene.Height;

        /// <inheritdoc/>
        public override float HorizontalResolution => _scene.DpiX;

        /// <inheritdoc/>
        public override float VerticalResolution => _scene.DpiY;

        /// <inheritdoc/>
        public override PixelFormat PixelFormat => PixelFormat.Format32bppArgb;

        /// <inheritdoc/>
        public override ImageFormat RawFormat => ImageFormat.Svg;

        /// <inheritdoc/>
        public override int Flags
            => (int)(ImageFlags.Scalable | ImageFlags.ColorSpaceRgb | ImageFlags.HasRealDpi);

        /// <summary>
        /// Creates a <see cref="Graphics"/> surface for drawing onto this SVG
        /// image. Drawing operations are recorded as vector commands; no
        /// rasterization occurs until <c>RenderToBitmap</c> is called.
        /// </summary>
        /// <returns>A <see cref="Graphics"/> backed by a <see cref="RecordingGraphics"/>.</returns>
        public Graphics CreateGraphics()
        {
            return new RecordingGraphics(_scene, _scene.Width, _scene.Height);
        }

        /// <summary>
        /// Renders this SVG image to a <see cref="Bitmap"/> by replaying the
        /// recorded commands onto a raster <see cref="Graphics"/> surface.
        /// </summary>
        /// <returns>The rendered bitmap.</returns>
        public Bitmap RenderToBitmap()
            => RenderToBitmap(Width, Height);

        /// <summary>
        /// Renders this SVG image to a <see cref="Bitmap"/> of the specified
        /// size by replaying the recorded commands onto a scaled raster surface.
        /// </summary>
        /// <param name="width">The output bitmap width.</param>
        /// <param name="height">The output bitmap height.</param>
        /// <returns>The rendered bitmap.</returns>
        public Bitmap RenderToBitmap(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);

            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bitmap._dpiX = _scene.DpiX;
            bitmap._dpiY = _scene.DpiY;
            using var g = Graphics.FromImage(bitmap);
            g.AntiAliasAtCorners = true;

            // If scaled, apply a scale transform
            if (width != _scene.Width || height != _scene.Height)
            {
                float sx = (float)width / _scene.Width;
                float sy = (float)height / _scene.Height;
                g.ScaleTransform(sx, sy);
            }

            VectorScenePlayer.Play(_scene, g);
            return bitmap;
        }

        /// <inheritdoc/>
        public override void Save(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename))
                throw new ArgumentException("Filename cannot be null or whitespace.", nameof(filename));
            using var stream = File.Open(filename, FileMode.Create, FileAccess.Write);
            Save(stream, ImageFormat.Svg);
        }

        /// <summary>Saves this SVG using the specified SVG encoder parameters.</summary>
        public void Save(string filename, SvgEncoderParameters parameters)
        {
            if (string.IsNullOrWhiteSpace(filename))
                throw new ArgumentException("Filename cannot be null or whitespace.", nameof(filename));
            using var stream = File.Open(filename, FileMode.Create, FileAccess.Write);
            Save(stream, parameters);
        }

        /// <summary>Saves this SVG using the specified SVG encoder parameters.</summary>
        public void Save(Stream stream, SvgEncoderParameters parameters)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            SvgWriter.Write(stream, _scene, parameters);
        }

        /// <inheritdoc/>
        public override void Save(string filename, ImageFormat format)
        {
            if (string.IsNullOrWhiteSpace(filename))
                throw new ArgumentException("Filename cannot be null or whitespace.", nameof(filename));
            using var stream = File.Open(filename, FileMode.Create, FileAccess.Write);
            Save(stream, format);
        }

        /// <inheritdoc/>
        public override void Save(Stream stream, ImageFormat format)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));

            if (format.Equals(ImageFormat.Svg))
            {
                SvgWriter.Write(stream, _scene, SvgEncoderParameters.Default);
                return;
            }

            if (format.Equals(ImageFormat.Emf))
            {
                var outputMode = UseClassicEmfOutput
                    ? EmfOutputMode.Classic
                    : UseExcelCompatibleEmfCoordinates
                    ? EmfOutputMode.EmfPlusDual
                    : EmfOutputMode;
                using var context = new EmfDrawingContext(Width, Height, _scene.DpiX, _scene.DpiY,
                    UseExcelCompatibleEmfCoordinates ? 16f : 1f, outputMode);
                // an EMF has no group opacity and no mask: layers are rasterized into images on the way
                using (var layered = new LayerRasterizer(context, LayerRasterizeDpi))
                {
                    VectorScenePlayer.Play(_scene, layered);
                }

                new MetafileWriter().Write(context.ToDocument(), stream);
                return;
            }

            if (format.Equals(ImageFormat.Wmf))
            {
                // a placeable WMF: opaque polygons, rectangle and region clips, 24 bit images; what a WMF cannot hold (alpha, gradients, text, layers) is a bitmap drawn over
                // the page as it is so far, which is why the context is told which command is being replayed
                using var context = new DRIT.Drawing.Vector.Wmf.WmfDrawingContext(Width, Height, _scene.DpiX, _scene.DpiY)
                {
                    BackdropScene = _scene,
                    RasterScale = LayerRasterizeDpi / 96f,
                };
                using (var layered = new LayerRasterizer(context, LayerRasterizeDpi))
                {
                    var state = new ReplayState();
                    for (int i = 0; i < _scene.Commands.Count; i++)
                    {
                        context.Position = i;
                        _scene.Commands[i].Replay(layered, state);
                    }
                }

                WmfRasterizedParts = context.RasterizedParts;
                var bytes = context.ToArray();
                stream.Write(bytes, 0, bytes.Length);
                return;
            }

            // Raster formats: render to bitmap then save
            if (format.Equals(ImageFormat.Png) || format.Equals(ImageFormat.Bmp) ||
                format.Equals(ImageFormat.Jpeg) || format.Equals(ImageFormat.Gif) ||
                format.Equals(ImageFormat.Tiff))
            {
                using var bmp = RenderToBitmap();
                bmp.Save(stream, format);
                return;
            }

            throw new NotSupportedException($"SvgImage does not support saving to format '{format.Name}'.");
        }

        /// <inheritdoc/>
        public override void Save(Stream stream, ImageFormat format, EncoderParameters? encoderParams)
            => Save(stream, format);

        /// <inheritdoc/>
        public override Image Clone()
        {
            var clone = new SvgImage(_scene.Width, _scene.Height);
            // Deep-copy commands
            foreach (var cmd in _scene.Commands)
                clone._scene.Commands.Add(cmd.Clone());
            clone._scene.DpiX = _scene.DpiX;
            clone._scene.DpiY = _scene.DpiY;
            clone.UseExcelCompatibleEmfCoordinates = UseExcelCompatibleEmfCoordinates;
            clone.EmfOutputMode = EmfOutputMode;
            clone.UseClassicEmfOutput = UseClassicEmfOutput;
            clone.LayerRasterizeDpi = LayerRasterizeDpi;
            return clone;
        }

        /// <inheritdoc/>
        public override void RotateFlip(RotateFlipType rotateFlipType)
        {
            // For v1, apply the transform to the scene by wrapping commands
            // in a transform group. A full implementation would transform
            // each command's coordinates.
            // For now, throw as vector rotation is non-trivial.
            if (rotateFlipType == RotateFlipType.RotateNoneFlipNone) return;
            throw new NotSupportedException("RotateFlip is not supported for SvgImage in this version.");
        }

        // ── SVG loading ───────────────────────────────────────────────────────

        private static VectorScene LoadScene(Stream stream)
        {
            return SvgReader.Read(stream);
        }
    }
}
