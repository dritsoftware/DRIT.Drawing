using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Imaging
{
    /// <summary>Callback used by GetThumbnailImage.</summary>
    public delegate bool GetThumbnailImageAbort();

    /// <summary>
    /// Abstract base class for raster and vector images.
    /// Full save/load codecs are added in later batches; BMP I/O is available in Batch 6.
    /// </summary>
    public abstract class Image : IDisposable
    {
        /// <summary>
        /// Initializes an empty <see cref="Image"/> instance.
        /// </summary>
        protected Image()
        {
        }

        // Resolution (pixels per inch); subclasses may override.
        internal float _dpiX = 96f;
        internal float _dpiY = 96f;

        // ── Dimensions ───────────────────────────────────────────────────────────

        /// <summary>
        /// Gets the width of this image in pixels.
        /// </summary>
        public abstract int Width  { get; }

        /// <summary>
        /// Gets the height of this image in pixels.
        /// </summary>
        public abstract int Height { get; }

        /// <summary>
        /// Gets the size of this image in pixels.
        /// </summary>
        public Size  Size             => new Size(Width, Height);

        /// <summary>
        /// Gets the physical size of this image in pixels.
        /// </summary>
        public SizeF PhysicalDimension => new SizeF(Width, Height);

        // ── Format / flags ───────────────────────────────────────────────────────

        /// <summary>
        /// Gets the pixel format of this image.
        /// </summary>
        public abstract PixelFormat PixelFormat { get; }

        /// <summary>
        /// Gets the format of this image.
        /// </summary>
        public abstract ImageFormat RawFormat   { get; }

        /// <summary>
        /// Gets the flags for this image.
        /// </summary>
        public virtual  int         Flags       => (int)ImageFlags.ColorSpaceRgb;

        // ── Resolution ───────────────────────────────────────────────────────────

        /// <summary>
        /// Gets the horizontal resolution in pixels per inch.
        /// </summary>
        public virtual float HorizontalResolution => _dpiX;

        /// <summary>
        /// Gets the vertical resolution in pixels per inch.
        /// </summary>
        public virtual float VerticalResolution   => _dpiY;

        // ── Coordinate bounds ────────────────────────────────────────────────────

        /// <summary>
        /// Gets the bounds of this image in the specified unit.
        /// </summary>
        /// <param name="pageUnit">The unit to use for the bounds.</param>
        /// <returns>The bounds of the image.</returns>
        public RectangleF GetBounds(ref GraphicsUnit pageUnit)
        {
            pageUnit = GraphicsUnit.Pixel;
            return new RectangleF(0, 0, Width, Height);
        }

        // ── Clone ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Creates an exact copy of this image.
        /// </summary>
        /// <returns>A new <see cref="Image"/> with the same content.</returns>
        public abstract Image Clone();

        // ── Frame access (single-frame for Bitmap) ───────────────────────────────

        /// <summary>
        /// Gets the number of frames in the specified dimension.
        /// </summary>
        /// <param name="dimension">The dimension to count frames in.</param>
        /// <returns>The number of frames.</returns>
        public virtual int GetFrameCount(FrameDimension dimension)              => 1;

        /// <summary>
        /// Selects the frame in the specified dimension.
        /// </summary>
        /// <param name="dimension">The dimension to select the frame in.</param>
        /// <param name="idx">The index of the frame to select.</param>
        /// <returns>The index of the previously selected frame.</returns>
        public virtual int SelectActiveFrame(FrameDimension dimension, int idx) => 0;

        // ── Tag, palette, frame dimensions ───────────────────────────────────────

        /// <summary>
        /// Gets or sets an object that provides additional data about the image. It is not copied by <see cref="Clone"/>.
        /// </summary>
        public object? Tag { get; set; }

        private ColorPalette? _palette;

        /// <summary>
        /// Gets or sets the color palette used for this image. An image without an indexed pixel format has an empty
        /// palette, and assigning one is an error. Pixels of an indexed bitmap are palette indexes: <c>GetPixel</c> returns the entry
        /// an index names, and saving writes those colors. The pixels of a decoded image are always direct colors, so a palette
        /// read from a file is kept with the image but is not needed to show it.
        /// </summary>
        /// <exception cref="ArgumentException">The value is set on an image whose pixel format is not indexed, or is longer than the format allows.</exception>
        /// <exception cref="ArgumentNullException">The value is null.</exception>
        public ColorPalette Palette
        {
            get => _palette ?? (_palette = DefaultPalettes.Create(PixelFormat));
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                int capacity = PixelFormat == PixelFormat.Format8bppIndexed ? 256
                             : PixelFormat == PixelFormat.Format4bppIndexed ? 16
                             : PixelFormat == PixelFormat.Format1bppIndexed ? 2 : 0;
                if (capacity == 0 || value.Entries.Length > capacity)
                    throw new ArgumentException("Parameter is not valid.", nameof(value));
                _palette = new ColorPalette(value.Flags, (Colors.Color[])value.Entries.Clone());
            }
        }

        /// <summary>
        /// Gets the GUIDs of the frame dimensions of this image: <see cref="FrameDimension.Page"/> for a single image
        /// or pages, <see cref="FrameDimension.Time"/> for an animation.
        /// </summary>
        public virtual Guid[] FrameDimensionsList => new[] { FrameDimension.Page.Guid };

        /// <summary>
        /// Gets the IDs of the property items stored in this image.
        /// </summary>
        public int[] PropertyIdList => GetPropertyIdList();

        /// <summary>Returns the number of bits used to store one pixel of the format.</summary>
        public static int GetPixelFormatSize(PixelFormat pixfmt) => ((int)pixfmt >> 8) & 0xFF;

        /// <summary>Returns whether the format has alpha information.</summary>
        public static bool IsAlphaPixelFormat(PixelFormat pixfmt) => ((int)pixfmt & 0x00040000) != 0;

        /// <summary>Returns whether the format is 32 or 64 bits per pixel with a non-premultiplied alpha channel (the canonical formats).</summary>
        public static bool IsCanonicalPixelFormat(PixelFormat pixfmt) => ((int)pixfmt & 0x00200000) != 0;

        /// <summary>Returns whether the format is extended (more than 8 bits per channel, or gray scale).</summary>
        public static bool IsExtendedPixelFormat(PixelFormat pixfmt) => ((int)pixfmt & 0x00100000) != 0;

        // ── EXIF property items ──────────────────────────────────────────────────

        /// <summary>
        /// Gets the property item for the specified property ID.
        /// </summary>
        /// <param name="propid">The property ID.</param>
        /// <returns>The property item, or <c>null</c> if not found.</returns>
        public virtual PropertyItem?  GetPropertyItem(int propid)           => null;

        /// <summary>
        /// Gets the property IDs for all property items.
        /// </summary>
        /// <returns>An array of property IDs.</returns>
        public virtual int[]          GetPropertyIdList()                    => Array.Empty<int>();

        /// <summary>
        /// Gets all property items.
        /// </summary>
        /// <returns>An array of property items.</returns>
        public virtual PropertyItem[] PropertyItems                          => Array.Empty<PropertyItem>();

        /// <summary>
        /// Sets a property item, replacing the one with the same <see cref="PropertyItem.Id"/>. The item is copied.
        /// </summary>
        /// <param name="propitem">The property item to store.</param>
        /// <exception cref="NotSupportedException">This image does not keep property items.</exception>
        public virtual void SetPropertyItem(PropertyItem propitem)
            => throw new NotSupportedException("This image does not keep property items.");

        /// <summary>
        /// Removes the property item with the specified ID; nothing happens when there is none.
        /// </summary>
        /// <param name="propid">The property ID.</param>
        public virtual void RemovePropertyItem(int propid)
        {
        }

        // ── Encoder parameter info (stub) ────────────────────────────────────────

        /// <summary>
        /// Gets the encoder parameters for the specified encoder.
        /// </summary>
        /// <param name="encoderClsid">The encoder CLSID.</param>
        /// <returns>The encoder parameters.</returns>
        public virtual EncoderParameters GetEncoderParameterList(Guid encoderClsid)
            => new EncoderParameters();

        // ── Save ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// Saves this image to the specified file.
        /// </summary>
        /// <param name="filename">The file name to save to.</param>
        public abstract void Save(string filename);

        /// <summary>
        /// Saves this image to the specified file in the specified format.
        /// </summary>
        /// <param name="filename">The file name to save to.</param>
        /// <param name="format">The format to save in.</param>
        public abstract void Save(string filename, ImageFormat format);

        /// <summary>
        /// Saves this image to the specified stream in the specified format.
        /// </summary>
        /// <param name="stream">The stream to save to.</param>
        /// <param name="format">The format to save in.</param>
        public abstract void Save(Stream stream, ImageFormat format);

        /// <summary>
        /// Saves this image to the specified stream in the specified format with encoder parameters.
        /// </summary>
        /// <param name="stream">The stream to save to.</param>
        /// <param name="format">The format to save in.</param>
        /// <param name="encoderParams">The encoder parameters.</param>
        public virtual void Save(Stream stream, ImageFormat format, EncoderParameters? encoderParams)
            => Save(stream, format);

        /// <summary>
        /// Saves this image to the specified stream with the specified encoder and encoder parameters.
        /// </summary>
        /// <param name="stream">The stream to save to.</param>
        /// <param name="encoder">The codec to encode with, from <see cref="ImageCodecInfo.GetImageEncoders"/>.</param>
        /// <param name="encoderParams">The encoder parameters, or <c>null</c>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="stream"/> or <paramref name="encoder"/> is null.</exception>
        /// <exception cref="NotSupportedException">The codec has no encoder in DRIT.Drawing.</exception>
        public void Save(Stream stream, ImageCodecInfo encoder, EncoderParameters? encoderParams)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (encoder == null) throw new ArgumentNullException(nameof(encoder));
            Save(stream, new ImageFormat(encoder.FormatID), encoderParams);
        }

        /// <summary>
        /// Saves this image to the specified file with the specified encoder and encoder parameters.
        /// </summary>
        /// <param name="filename">The file name to save to.</param>
        /// <param name="encoder">The codec to encode with, from <see cref="ImageCodecInfo.GetImageEncoders"/>.</param>
        /// <param name="encoderParams">The encoder parameters, or <c>null</c>. With the <see cref="EncoderValue.MultiFrame"/> flag the file stays open until
        /// <see cref="SaveAdd(EncoderParameters)"/> completes it with <see cref="EncoderValue.LastFrame"/> or <see cref="EncoderValue.Flush"/>, or the image is disposed.</param>
        /// <exception cref="ArgumentNullException"><paramref name="filename"/> or <paramref name="encoder"/> is null.</exception>
        /// <exception cref="NotSupportedException">The codec has no encoder in DRIT.Drawing.</exception>
        public void Save(string filename, ImageCodecInfo encoder, EncoderParameters? encoderParams)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (encoder == null) throw new ArgumentNullException(nameof(encoder));
            ImageFormat format = new ImageFormat(encoder.FormatID);
            // A multi-frame save keeps the file open for SaveAdd and closes it with the last frame (or when the image is disposed).
            var fs = File.Open(filename, FileMode.Create, FileAccess.Write);
            bool kept = false;
            try
            {
                Save(fs, format, encoderParams);
                kept = this is Bitmap bitmap && bitmap.HoldSessionFile(fs);
            }
            finally
            {
                if (!kept) fs.Dispose();
            }
        }

        /// <summary>
        /// Adds this image as the next frame of the multi-frame file started with <see cref="Save(Stream, ImageFormat, EncoderParameters)"/>
        /// and the <see cref="EncoderValue.MultiFrame"/> flag; or, with <see cref="EncoderValue.LastFrame"/> or
        /// <see cref="EncoderValue.Flush"/>, completes it without adding a frame.
        /// </summary>
        /// <param name="encoderParams">An <see cref="Encoder.SaveFlag"/> parameter and, as for a normal save, the encoder settings of the frame.</param>
        public virtual void SaveAdd(EncoderParameters encoderParams)
            => throw new NotSupportedException("This image does not support multi-frame saving.");

        /// <summary>
        /// Adds <paramref name="newImage"/> as the next frame of the multi-frame file that was started by saving this image
        /// with the <see cref="EncoderValue.MultiFrame"/> flag.
        /// </summary>
        /// <param name="newImage">The image to add; its active frame is written.</param>
        /// <param name="encoderParams">An <see cref="Encoder.SaveFlag"/> parameter (<see cref="EncoderValue.FrameDimensionPage"/> to add and continue,
        /// <see cref="EncoderValue.LastFrame"/> to add and complete) and the encoder settings of the frame.</param>
        public virtual void SaveAdd(Image newImage, EncoderParameters encoderParams)
            => throw new NotSupportedException("This image does not support multi-frame saving.");

        // ── Metadata by query ────────────────────────────────────────────────────

        /// <summary>
        /// The Exif, GPS, XMP and IPTC values of the image (and the text of PNG and GIF files), readable and writable by path
        /// (<see cref="BitmapMetadata.GetQuery"/>, <see cref="BitmapMetadata.SetQuery"/>), or <c>null</c> when it has none. The object is alive: a query set on it
        /// changes the <see cref="PropertyItems">property items</see> that the encoders write, and a property item that is set changes what its queries return. Assign a
        /// <c>new BitmapMetadata("jpg")</c> to start one; assigning copies the metadata into the image and replaces what it had, and <c>null</c> removes it. WPF:
        /// <c>BitmapFrame.Metadata</c>.
        /// </summary>
        public virtual BitmapMetadata? Metadata
        {
            get => null;
            set => throw new NotSupportedException("This image does not keep metadata.");
        }

        // ── Colour profile ───────────────────────────────────────────────────────

        /// <summary>
        /// The ICC profile embedded in the file the image was decoded from (TIFF, JPEG and PNG), or <c>null</c> when there is none or it is unreadable. The pixels are
        /// stored as the file has them, in the colour space of this profile; <see cref="ConvertToSrgb()"/> brings them to sRGB. WPF: <c>ColorContext</c>.
        /// </summary>
        public ColorProfile? ColorProfile
        {
            get
            {
                PropertyItem? item = GetPropertyItem(0x8773);
                if (item?.Value == null || item.Value.Length < 132) return null;
                try { return ColorProfile.FromBytes(item.Value); }
                catch (System.IO.InvalidDataException) { return null; }
            }
        }

        /// <summary>
        /// A copy of the image with its pixels converted from the embedded profile to sRGB (see <see cref="ColorProfile.ConvertToSrgb(Bitmap)"/>), as a 32-bit bitmap without
        /// a profile. An image without a profile, or with an sRGB one, is returned as a plain 32-bit copy. WPF: <c>ColorConvertedBitmap</c> to the sRGB context.
        /// </summary>
        /// <returns>A new bitmap.</returns>
        /// <exception cref="NotSupportedException">The embedded profile cannot be converted; see <see cref="ColorProfile.CanConvertToSrgb"/>.</exception>
        public Bitmap ConvertToSrgb() => ConvertToSrgb(RenderingIntent.RelativeColorimetric);

        /// <summary>
        /// A copy of the image with its pixels converted from the embedded profile to sRGB with the given rendering intent (see <see cref="ColorProfile.ConvertToSrgb(Bitmap, RenderingIntent)"/>).
        /// </summary>
        /// <param name="intent">The rendering intent.</param>
        /// <returns>A new bitmap.</returns>
        /// <exception cref="NotSupportedException">The embedded profile cannot be converted; see <see cref="ColorProfile.CanConvertToSrgb"/>.</exception>
        public Bitmap ConvertToSrgb(RenderingIntent intent)
        {
            if (!(this is Bitmap bitmap))
                throw new NotSupportedException("Only a bitmap has pixels to convert.");
            ColorProfile? profile = ColorProfile;
            if (profile == null)
                return new Bitmap(bitmap);
            return profile.ConvertToSrgb(bitmap, intent);
        }

        // ── Frames as a sequence ─────────────────────────────────────────────────

        /// <summary>
        /// The frames of this image as independent bitmaps, one after the other: the pages of a multi-page file
        /// (<see cref="FrameDimension.Page"/>) or the frames of an animation (<see cref="FrameDimension.Time"/>); an image with neither
        /// yields one copy of itself. Each bitmap is a copy that the caller disposes. The frame that is active in this image is selected
        /// again when the enumeration ends (or is abandoned). This replaces the loop over <see cref="GetFrameCount"/> and
        /// <see cref="SelectActiveFrame"/> with a clone per frame.
        /// </summary>
        /// <returns>The frames in order.</returns>
        public IEnumerable<Bitmap> GetFrames()
            => GetFrames(GetFrameCount(FrameDimension.Page) > 1 ? FrameDimension.Page
                : GetFrameCount(FrameDimension.Time) > 1 ? FrameDimension.Time
                : FrameDimension.Page);

        /// <summary>The frames of this image in one dimension as independent bitmaps; see <see cref="GetFrames()"/>.</summary>
        /// <param name="dimension">The dimension: <see cref="FrameDimension.Page"/> or <see cref="FrameDimension.Time"/>.</param>
        /// <returns>The frames in order.</returns>
        public IEnumerable<Bitmap> GetFrames(FrameDimension dimension)
        {
            if (dimension == null) throw new ArgumentNullException(nameof(dimension));
            int count = GetFrameCount(dimension);
            int original = ActiveFrameIndex(dimension);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (count > 1)
                        SelectActiveFrame(dimension, i);
                    yield return CloneFrame();
                }
            }
            finally
            {
                if (count > 1 && original >= 0 && original < count)
                    SelectActiveFrame(dimension, original);
            }
        }

        /// <summary>A copy of what is shown now, as a single-frame bitmap.</summary>
        internal virtual Bitmap CloneFrame() => (Bitmap)Clone();

        /// <summary>The index of the active frame in a dimension; 0 when the image has no such dimension.</summary>
        internal virtual int ActiveFrameIndex(FrameDimension dimension) => 0;

        /// <summary>
        /// Writes several images as the frames of one file: a multi-page TIFF (the <c>SaveFlag</c> sequence of <see cref="Save(Stream, ImageFormat, EncoderParameters)"/>
        /// and <see cref="SaveAdd(Image, EncoderParameters)"/> in one call). One image is saved as an ordinary file in any format; more than one needs
        /// <see cref="ImageFormat.Tiff"/>, the only format with pages, and anything else throws <see cref="NotSupportedException"/>.
        /// The active frame of each image is written, so <see cref="GetFrames()"/> of a multi-page file can be passed back in.
        /// </summary>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="format">The file format.</param>
        /// <param name="frames">The images, in page order; at least one. A lazy sequence is enumerated once.</param>
        /// <param name="encoderParams">Settings for every frame (compression, colour depth, ...); a <c>SaveFlag</c> in it is replaced.</param>
        public static void SaveFrames(Stream stream, ImageFormat format, IEnumerable<Image> frames, EncoderParameters? encoderParams = null)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));
            if (frames == null) throw new ArgumentNullException(nameof(frames));

            using (IEnumerator<Image> e = frames.GetEnumerator())
            {
                if (!e.MoveNext())
                    throw new ArgumentException("There must be at least one frame.", nameof(frames));
                Image first = e.Current ?? throw new ArgumentException("A frame is null.", nameof(frames));
                if (!e.MoveNext())
                {
                    first.Save(stream, format, WithoutSaveFlag(encoderParams, null));
                    return;
                }
                if (!format.Equals(ImageFormat.Tiff))
                    throw new NotSupportedException("Only TIFF can hold more than one frame.");

                first.Save(stream, format, WithoutSaveFlag(encoderParams, EncoderValue.MultiFrame));
                Image next = e.Current ?? throw new ArgumentException("A frame is null.", nameof(frames));
                while (true)
                {
                    bool more = e.MoveNext();
                    first.SaveAdd(next, WithoutSaveFlag(encoderParams, more ? EncoderValue.FrameDimensionPage : EncoderValue.LastFrame)!);
                    if (!more)
                        return;
                    next = e.Current ?? throw new ArgumentException("A frame is null.", nameof(frames));
                }
            }
        }

        private static EncoderParameters? WithoutSaveFlag(EncoderParameters? source, EncoderValue? flag)
        {
            var list = new List<EncoderParameter>();
            if (source != null)
                foreach (EncoderParameter p in source.Param)
                    if (p != null && p.Encoder != Encoder.SaveFlag.Guid)
                        list.Add(p);
            if (flag.HasValue)
                list.Add(new EncoderParameter(Encoder.SaveFlag, (long)flag.Value));
            if (list.Count == 0)
                return null;
            return new EncoderParameters { Param = list.ToArray() };
        }

        // ── Rotate/flip ──────────────────────────────────────────────────────────

        /// <summary>
        /// Rotates and flips the image.
        /// </summary>
        /// <param name="rotateFlipType">The rotation and flip type.</param>
        public abstract void RotateFlip(RotateFlipType rotateFlipType);

        // ── Thumbnail ────────────────────────────────────────────────────────────

        /// <summary>
        /// Returns a thumbnail image of the specified size: the whole image scaled to it with smoothing, as a 32 bit premultiplied bitmap at 96 dpi.
        /// A width and a height of 0 give the default size of 120 by 120. An embedded thumbnail of the file is not used.
        /// </summary>
        /// <param name="thumbWidth">The width of the thumbnail.</param>
        /// <param name="thumbHeight">The height of the thumbnail.</param>
        /// <param name="callback">The callback for aborting the operation; it is not called, as the scaling is not interrupted.</param>
        /// <param name="callbackData">Callback data.</param>
        /// <returns>The thumbnail image.</returns>
        /// <exception cref="ArgumentOutOfRangeException">One of the sizes is negative, or only one of them is 0 (System.Drawing fails with an out-of-memory error there).</exception>
        public virtual Image GetThumbnailImage(
            int thumbWidth, int thumbHeight,
            GetThumbnailImageAbort? callback, IntPtr callbackData)
        {
            if (thumbWidth == 0 && thumbHeight == 0)
                thumbWidth = thumbHeight = 120;
            if (thumbWidth <= 0)
                throw new ArgumentOutOfRangeException(nameof(thumbWidth), "The width of a thumbnail must be greater than 0 (or both sizes 0 for the default size).");
            if (thumbHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(thumbHeight), "The height of a thumbnail must be greater than 0 (or both sizes 0 for the default size).");

            var thumbnail = new Bitmap(thumbWidth, thumbHeight, PixelFormat.Format32bppPArgb);

            // a picture that is made much smaller is averaged over the area each thumbnail pixel stands for: sampling one point would show noise
            if (this is Bitmap source && thumbWidth <= source.Width && thumbHeight <= source.Height)
            {
                AverageInto(source, thumbnail);
                return thumbnail;
            }

            using (var g = Graphics.FromImage(thumbnail))
            {
                g.InterpolationMode = DRIT.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(this, new Rectangle(0, 0, thumbWidth, thumbHeight));
            }
            return thumbnail;
        }

        /// <summary>Every pixel of <paramref name="target"/> is the average of the area of <paramref name="source"/> it covers (partly covered pixels count in part, colours weighted by their alpha).</summary>
        private static void AverageInto(Bitmap source, Bitmap target)
        {
            int width = source.Width, height = source.Height, tw = target.Width, th = target.Height;
            double stepX = (double)width / tw, stepY = (double)height / th;
            for (int ty = 0; ty < th; ty++)
            {
                double y0 = ty * stepY, y1 = (ty + 1) * stepY;
                int iy0 = (int)Math.Floor(y0), iy1 = Math.Min(height, (int)Math.Ceiling(y1));
                for (int tx = 0; tx < tw; tx++)
                {
                    double x0 = tx * stepX, x1 = (tx + 1) * stepX;
                    int ix0 = (int)Math.Floor(x0), ix1 = Math.Min(width, (int)Math.Ceiling(x1));
                    double weight = 0, alpha = 0, red = 0, green = 0, blue = 0;
                    for (int iy = iy0; iy < iy1; iy++)
                    {
                        double wy = Math.Min(iy + 1, y1) - Math.Max(iy, y0);
                        for (int ix = ix0; ix < ix1; ix++)
                        {
                            double w = (Math.Min(ix + 1, x1) - Math.Max(ix, x0)) * wy;
                            var c = source.GetPixel(ix, iy);
                            double a = w * c.A / 255.0;
                            weight += w;
                            alpha += a;
                            red += a * c.R;
                            green += a * c.G;
                            blue += a * c.B;
                        }
                    }

                    if (weight <= 0) continue;
                    int outAlpha = (int)Math.Round(255.0 * alpha / weight);
                    target.SetPixel(tx, ty, alpha <= 0
                        ? DRIT.Drawing.Colors.Color.FromArgb(0, 0, 0, 0)
                        : DRIT.Drawing.Colors.Color.FromArgb(outAlpha, (int)Math.Round(red / alpha), (int)Math.Round(green / alpha), (int)Math.Round(blue / alpha)));
                }
            }
        }

        // ── Static factory ───────────────────────────────────────────────────────

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified file.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromFile(string filename)   => Bitmap.FromFile(filename);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified file. Colour management is not applied, so <paramref name="useEmbeddedColorManagement"/> has no effect.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <param name="useEmbeddedColorManagement">Ignored.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromFile(string filename, bool useEmbeddedColorManagement) => Bitmap.FromFile(filename);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified stream. Colour management is not applied.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="useEmbeddedColorManagement">Ignored.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromStream(Stream stream, bool useEmbeddedColorManagement) => Bitmap.FromStream(stream);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified stream. Colour management and the validation of the image data are not separate steps here.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="useEmbeddedColorManagement">Ignored.</param>
        /// <param name="validateImageData">Ignored: the data is always validated.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromStream(Stream stream, bool useEmbeddedColorManagement, bool validateImageData) => Bitmap.FromStream(stream);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified file, enforcing <paramref name="limits"/> instead of
        /// <see cref="ImageDecodeLimits.Default"/>.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromFile(string filename, ImageDecodeLimits limits) => Bitmap.FromFile(filename, limits);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified stream.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromStream(Stream stream)   => Bitmap.FromStream(stream);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified stream, enforcing <paramref name="limits"/> instead of
        /// <see cref="ImageDecodeLimits.Default"/>.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromStream(Stream stream, ImageDecodeLimits limits) => Bitmap.FromStream(stream, limits);

        /// <summary>
        /// Creates an <see cref="Image"/> from the specified stream with the given <see cref="ImageLoadOptions"/>: the cache option
        /// (when the stream may be closed), the limits, and a pixel size to decode to.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="options">How to load.</param>
        /// <returns>The loaded image.</returns>
        public static Image FromStream(Stream stream, ImageLoadOptions options) => Bitmap.FromStream(stream, options);

        // ── IDisposable ──────────────────────────────────────────────────────────

        private bool _disposed;

        /// <summary>
        /// Releases the unmanaged resources used by this image and optionally releases the managed resources.
        /// </summary>
        /// <param name="disposing">
        /// <c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.
        /// </param>
        protected virtual void Dispose(bool disposing) { _disposed = true; }

        /// <summary>
        /// Releases all resources used by this image.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
    }
}
