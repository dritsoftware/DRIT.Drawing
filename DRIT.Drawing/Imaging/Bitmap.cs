using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Raster image stored as a managed byte array (top-down, BGRA / BGR layout).
    /// BMP file I/O is supported natively; other formats throw NotSupportedException.
    /// </summary>
    public sealed class Bitmap : Image
    {
        internal byte[]      _pixels;   // length = _height * _stride
        internal int         _width, _height, _stride;
        internal PixelFormat _format;
        internal ImageFormat _rawFormat = ImageFormat.MemoryBmp;

        /// <summary>Property items (metadata) of the active page; null when there are none.</summary>
        internal List<PropertyItem>? _properties;
        private List<string>? _decodeWarnings;
        private List<string>? _encodeWarnings;
        private BitmapMetadata? _metadataObject;

        /// <summary>The queries of the image; the object changes this bitmap's property items, so it belongs to one bitmap only.</summary>
        internal BitmapMetadata? _metadata
        {
            get => _metadataObject;
            set
            {
                _metadataObject = value;
                if (value != null)
                    value.Owner = this;
            }
        }

        /// <summary>
        /// The clipping mask that drawing on this bitmap is subject to, set by the <see cref="Graphics"/> that draws on it when its clip is not a plain rectangle
        /// (<c>null</c> otherwise). Every pixel the compositor writes is checked against it.
        /// </summary>
        internal Rendering.ClipMask? ActiveClip { get; set; }

        /// <summary>Set by the <see cref="Graphics"/> that draws on this bitmap when its compositing quality is <c>HighQuality</c> or <c>GammaCorrected</c>: blended colours are mixed as linear light.</summary>
        internal bool BlendInLinearLight { get; set; }

        // LockBits support
        private GCHandle _lockHandle;
        private bool     _locked;
        private byte[]?  _convertedLock;        // converted copy handed out by a lock in a different format
        private Rectangle _convertedLockRect;
        private PixelFormat _convertedLockFormat;
        private bool     _convertedLockWritable;
        private int      _convertedLockStride;

        // Multi-frame (animation) support â€” APNG, animated GIF.
        private List<AnimationFrame>? _frames;
        private FrameAnimator?        _animator;
        private byte[]?               _defaultPixels;
        private int                   _activeFrame = -1;
        private int                   _loopCount;

        // Pages of a multi-page file (TIFF), decoded when selected
        private IPagedImageSource?    _pages;
        private int                   _activePage;

        // A multi-frame TIFF started by Save with the MultiFrame flag and not yet completed
        internal Codecs.Tiff.TiffWriteSession? _tiffSession;
        private Stream? _sessionFile; // the file a multi-frame save to a path writes to, kept open until the last frame

        internal void EndTiffSession()
        {
            _tiffSession = null;
            Stream? file = _sessionFile;
            _sessionFile = null;
            file?.Dispose();
        }

        /// <summary>Takes over a file stream that a multi-frame save is writing to; false when no such save is in progress.</summary>
        internal bool HoldSessionFile(Stream file)
        {
            if (_tiffSession == null) return false;
            _sessionFile = file;
            return true;
        }

        // â”€â”€ Constructors â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> with the specified width and height.
        /// </summary>
        /// <param name="width">The width of the bitmap.</param>
        /// <param name="height">The height of the bitmap.</param>
        public Bitmap(int width, int height)
            : this(width, height, PixelFormat.Format32bppArgb) { }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> with the specified width, height, and pixel format.
        /// </summary>
        /// <param name="width">The width of the bitmap.</param>
        /// <param name="height">The height of the bitmap.</param>
        /// <param name="format">The pixel format of the bitmap.</param>
        public Bitmap(int width, int height, PixelFormat format)
        {
            if (width  <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            _width  = width;
            _height = height;
            _format = format;
            _stride = CalcStride(width, format);
            _pixels = new byte[PixelBufferLength(height, _stride)];
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from an external pixel buffer.
        /// </summary>
        /// <param name="width">The width of the bitmap.</param>
        /// <param name="height">The height of the bitmap.</param>
        /// <param name="stride">The stride (bytes per row) of the pixel buffer.</param>
        /// <param name="format">The pixel format of the bitmap.</param>
        /// <param name="scan0">A pointer to the pixel buffer.</param>
        public Bitmap(int width, int height, int stride, PixelFormat format, IntPtr scan0)
        {
            if (width  <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            _width  = width;
            _height = height;
            _stride = stride;
            _format = format;
            _pixels = new byte[PixelBufferLength(height, Math.Abs(stride))];
            Marshal.Copy(scan0, _pixels, 0, _pixels.Length);
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from the specified file.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <exception cref="ArgumentException">
        /// The file is not a decodable image (unknown format, empty or malformed data), as in System.Drawing.
        /// The original exception is available as <see cref="Exception.InnerException"/>.
        /// </exception>
        public Bitmap(string filename)
        {
            using (var fs = File.OpenRead(filename))
            {
                var loaded = DecodeLikeSystemDrawing(fs);
                CopyLoaded(loaded);
            }
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from the specified stream.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <exception cref="ArgumentException">
        /// The stream is not a decodable image (unknown format, empty or malformed data), as in System.Drawing.
        /// The original exception is available as <see cref="Exception.InnerException"/>.
        /// Use the <see cref="ImageDecodeLimits"/> overload to receive the codec exceptions
        /// (<see cref="InvalidDataException"/>, <see cref="NotSupportedException"/>) unchanged.
        /// </exception>
        public Bitmap(Stream stream)
        {
            var loaded = DecodeLikeSystemDrawing(stream);
            CopyLoaded(loaded);
        }

        /// <summary>
        /// Decodes <paramref name="stream"/> and reports undecodable input as <see cref="ArgumentException"/>,
        /// which is what <c>System.Drawing.Bitmap</c> throws, so existing <c>catch (ArgumentException)</c>
        /// handlers keep working. A null stream stays an <see cref="ArgumentNullException"/>.
        /// </summary>
        private static Bitmap DecodeLikeSystemDrawing(Stream stream)
        {
            try
            {
                return Codecs.CodecRegistry.Decode(stream);
            }
            catch (InvalidDataException ex)
            {
                throw new ArgumentException("Parameter is not valid. " + ex.Message, ex);
            }
            catch (NotSupportedException ex)
            {
                throw new ArgumentException("Parameter is not valid. " + ex.Message, ex);
            }
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from the specified stream, enforcing
        /// <paramref name="limits"/> instead of <see cref="ImageDecodeLimits.Default"/>.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        public Bitmap(Stream stream, ImageDecodeLimits limits)
        {
            if (limits == null) throw new ArgumentNullException(nameof(limits));
            var loaded = Codecs.CodecRegistry.Decode(stream, limits);
            CopyLoaded(loaded);
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from the specified stream with the given <see cref="ImageLoadOptions"/>: whether the
        /// stream may be closed at once (<see cref="ImageCacheOption.OnLoad"/>, the rule of every other constructor) or is read again
        /// for later pages of a multi-page file (<see cref="ImageCacheOption.OnDemand"/>), the limits of this load, and a size to decode to.
        /// Undecodable input throws the codec exceptions (<see cref="InvalidDataException"/>, <see cref="NotSupportedException"/>) unchanged, as
        /// in the <see cref="ImageDecodeLimits"/> overload.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="options">How to load.</param>
        public Bitmap(Stream stream, ImageLoadOptions options)
        {
            var loaded = ImageLoader.Load(stream, options);
            CopyLoaded(loaded);
        }

        internal IPagedImageSource? PagedSource => _pages;

        internal bool HasAnimationFrames => _frames != null;

        /// <summary>Takes the property items (Exif, XMP, IPTC, ICC profile, ...) and queries of another bitmap, nothing else: not its format, resolution or decode warnings.</summary>
        internal void CopyPropertiesFrom(Bitmap source)
        {
            _properties = CopyOf(source._properties);
            _metadata = source._metadata?.CloneFor(this);
        }

        internal void CopyMetadataFrom(Bitmap source)
        {
            _dpiX = source._dpiX;
            _dpiY = source._dpiY;
            _rawFormat = source._rawFormat;
            _properties = CopyOf(source._properties);
            _metadata = source._metadata?.CloneFor(this);
            _decodeWarnings = source._decodeWarnings == null ? null : new List<string>(source._decodeWarnings);
        }

        /// <summary>
        /// What the decoder noticed and decoded past: a progressive JPEG that ends before its last scan, for example, which
        /// shows as a coarser picture without any error. Empty for a file that was read without such a problem and for a
        /// bitmap that was not loaded from a file. <see cref="ImageLoadOptions.Strict"/> turns these cases into exceptions.
        /// </summary>
        public IReadOnlyList<string> DecodeWarnings => (IReadOnlyList<string>?)_decodeWarnings ?? Array.Empty<string>();

        /// <summary>
        /// What the last <c>Save</c> of this bitmap left out of its metadata because it does not fit the format: Exif items that would take
        /// a JPEG Exif segment past 65,533 bytes, an XMP packet that cannot be split into segments, an ICC profile of more than 255
        /// segments, an IPTC block of more than 65,507 bytes. A save never fails for metadata, so this is where the omission shows. Empty
        /// when nothing was left out and before the first save; every save replaces it.
        /// </summary>
        public IReadOnlyList<string> EncodeWarnings => (IReadOnlyList<string>?)_encodeWarnings ?? Array.Empty<string>();

        internal void SetEncodeWarnings(IEnumerable<string>? warnings)
        {
            _encodeWarnings = warnings == null ? null : new List<string>(warnings);
            if (_encodeWarnings != null && _encodeWarnings.Count == 0)
                _encodeWarnings = null;
        }

        internal void AddDecodeWarning(string warning)
        {
            _decodeWarnings ??= new List<string>();
            if (!_decodeWarnings.Contains(warning))
                _decodeWarnings.Add(warning);
        }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> from the specified file, enforcing
        /// <paramref name="limits"/> instead of <see cref="ImageDecodeLimits.Default"/>.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        public Bitmap(string filename, ImageDecodeLimits limits)
        {
            if (limits == null) throw new ArgumentNullException(nameof(limits));
            using (var fs = File.OpenRead(filename))
            {
                var loaded = Codecs.CodecRegistry.Decode(fs, limits);
                CopyLoaded(loaded);
            }
        }

        /// <summary>
        /// Initializes a new 32bpp ARGB <see cref="Bitmap"/> of the given size and draws an image into it, scaled to fill it, as System.Drawing does.
        /// </summary>
        /// <param name="original">The image to draw.</param>
        /// <param name="width">The width of the new bitmap in pixels.</param>
        /// <param name="height">The height of the new bitmap in pixels.</param>
        /// <remarks>
        /// The picture is drawn with the default interpolation of <see cref="Graphics"/>, onto a transparent background. The new bitmap has the
        /// default resolution of 96 dpi and no property items (no Exif, ICC profile or orientation); <see cref="ImageTools.ImageOps.Resize"/>
        /// keeps both and has a choice of interpolation.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="original"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive.</exception>
        public Bitmap(Image original, int width, int height)
            : this(width, height, PixelFormat.Format32bppArgb)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            using (var g = Graphics.FromImage(this))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(original, 0, 0, width, height);
            }
        }

        /// <summary>Initializes a new 32bpp ARGB <see cref="Bitmap"/> of the given size and draws an image into it; see <see cref="Bitmap(Image, int, int)"/>.</summary>
        /// <param name="original">The image to draw.</param>
        /// <param name="newSize">The size of the new bitmap in pixels.</param>
        public Bitmap(Image original, Size newSize)
            : this(original, newSize.Width, newSize.Height) { }

        /// <summary>
        /// Initializes a new <see cref="Bitmap"/> as a copy of an existing image.
        /// </summary>
        /// <param name="original">The image to copy from.</param>
        public Bitmap(Image original)
        {
            if (original == null) throw new ArgumentNullException(nameof(original));
            _width  = original.Width;
            _height = original.Height;
            _format = PixelFormat.Format32bppArgb;
            _stride = CalcStride(_width, _format);
            _pixels = new byte[PixelBufferLength(_height, _stride)];
            _dpiX   = original.HorizontalResolution;
            _dpiY   = original.VerticalResolution;

            if (original is Bitmap src)
            {
                CopyFrom(src);
            }
            else if (original is Metafile metafile)
            {
                using var rendered = metafile.RenderToBitmap(_width, _height);
                CopyFrom(rendered);
            }
        }

        // Private constructor used by Clone/Load helpers
        private Bitmap() { _pixels = Array.Empty<byte>(); }

        // â”€â”€ Properties â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Gets the width of this bitmap in pixels.
        /// </summary>
        public override int         Width       => _width;

        /// <summary>
        /// Gets the height of this bitmap in pixels.
        /// </summary>
        public override int         Height      => _height;

        /// <summary>
        /// Gets the pixel format of this bitmap.
        /// </summary>
        public override PixelFormat PixelFormat => _format;

        /// <summary>
        /// Gets the format of this bitmap.
        /// </summary>
        public override ImageFormat RawFormat   => _rawFormat;

        /// <summary>
        /// Gets the flags for this bitmap.
        /// </summary>
        public override int         Flags
            => (int)(ImageFlags.ColorSpaceRgb | ImageFlags.HasRealDpi | ImageFlags.HasRealPixelSize);

        // â”€â”€ Multi-frame (animation) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        internal void SetAnimationFrames(List<AnimationFrame> frames, int loopCount)
        {
            _frames = frames;
            _loopCount = loopCount;
            _animator = new FrameAnimator(_width, _height, frames);
            _defaultPixels = (byte[])_pixels.Clone();
            _activeFrame = -1;
        }

        internal List<AnimationFrame>? GetAnimationFrames() => _frames;

        // Property items

        /// <summary>
        /// Gets the property item with the specified ID, or null. The result is a copy. Files keep their pixels as stored, so
        /// the Exif/TIFF orientation (ID 0x0112, a SHORT from 1 to 8) is exposed here and never applied on decode: 1 is upright,
        /// 2 needs <see cref="RotateFlipType.RotateNoneFlipX"/>, 3 <see cref="RotateFlipType.Rotate180FlipNone"/>, 4 <see cref="RotateFlipType.Rotate180FlipX"/>,
        /// 5 <see cref="RotateFlipType.Rotate90FlipX"/>, 6 <see cref="RotateFlipType.Rotate90FlipNone"/>, 7 <see cref="RotateFlipType.Rotate270FlipX"/>
        /// and 8 <see cref="RotateFlipType.Rotate270FlipNone"/> to be shown upright; afterwards set the item to 1 or remove it before saving.
        /// <see cref="ImageTools.ImageOps.AutoOrient"/> does all of this and returns the upright copy.
        /// An animation (a GIF or APNG with several frames) has the items 0x5100 (the frame delays: a LONG for each frame, in hundredths of a
        /// second) and 0x5101 (the loop count: a SHORT, 0 for endless, 1 when the file has no loop extension), made from its frames as GDI+ makes
        /// them for a GIF. They are read only: whatever is set under these IDs is not used.
        /// </summary>
        public override PropertyItem? GetPropertyItem(int propid)
        {
            if (_frames != null && (propid == PropertyTagFrameDelay || propid == PropertyTagLoopCount))
                return propid == PropertyTagFrameDelay ? FrameDelayItem() : LoopCountItem();
            if (_properties != null)
                foreach (PropertyItem item in _properties)
                    if (item.Id == propid)
                        return CopyOf(item);
            return null;
        }

        /// <inheritdoc/>
        public override BitmapMetadata? Metadata
        {
            get
            {
                if (_metadata == null && _properties != null && _properties.Exists(p => BitmapMetadata.IsMetadataItem(p.Id)))
                {
                    var made = new BitmapMetadata(FormatName(_rawFormat));
                    _metadata = made;
                    MetadataEditor.Populate(made);
                }

                return _metadata;
            }
            set
            {
                // the items of the new metadata are taken before those of the old are removed (it may be the same object)
                List<PropertyItem> items = value == null ? new List<PropertyItem>() : value.Items();
                _properties?.RemoveAll(p => BitmapMetadata.IsMetadataItem(p.Id));
                if (_properties != null && _properties.Count == 0)
                    _properties = null;
                if (value == null)
                {
                    _metadata = null;
                    return;
                }

                BitmapMetadata copy = value.CloneFor(this);
                foreach (PropertyItem item in items)
                    ImageMetadata.Add(this, CopyOf(item));
                _metadata = copy;
            }
        }

        private static string FormatName(ImageFormat format)
            => format.Equals(ImageFormat.Png) ? "png" : format.Equals(ImageFormat.Tiff) ? "tiff" : format.Equals(ImageFormat.Gif) ? "gif" : "jpg";

        /// <summary>Gets the IDs of all property items.</summary>
        public override int[] GetPropertyIdList()
        {
            var ids = new List<int>();
            if (_properties != null)
                foreach (PropertyItem item in _properties)
                    if (_frames == null || (item.Id != PropertyTagFrameDelay && item.Id != PropertyTagLoopCount))
                        ids.Add(item.Id);
            if (_frames != null)
            {
                ids.Add(PropertyTagFrameDelay);
                ids.Add(PropertyTagLoopCount);
            }
            return ids.ToArray();
        }

        /// <summary>Gets copies of all property items.</summary>
        public override PropertyItem[] PropertyItems
        {
            get
            {
                var items = new List<PropertyItem>();
                if (_properties != null)
                    foreach (PropertyItem item in _properties)
                        if (_frames == null || (item.Id != PropertyTagFrameDelay && item.Id != PropertyTagLoopCount))
                            items.Add(CopyOf(item));
                if (_frames != null)
                {
                    items.Add(FrameDelayItem());
                    items.Add(LoopCountItem());
                }
                return items.ToArray();
            }
        }

        /// <summary>The property tag of the frame delays of an animation (type LONG, one value per frame, in hundredths of a second), as in GDI+.</summary>
        private const int PropertyTagFrameDelay = 0x5100;

        /// <summary>The property tag of the loop count of an animation (type SHORT; 0 is endless), as in GDI+.</summary>
        private const int PropertyTagLoopCount = 0x5101;

        // The delays and the loop count of an animation are read from the frames, whatever was set under these IDs.
        private PropertyItem FrameDelayItem()
        {
            var value = new byte[_frames!.Count * 4];
            for (int i = 0; i < _frames.Count; i++)
            {
                int centiseconds = (int)Math.Round(_frames[i].DelayMilliseconds / 10.0, MidpointRounding.AwayFromZero);
                value[i * 4] = (byte)centiseconds; value[i * 4 + 1] = (byte)(centiseconds >> 8);
                value[i * 4 + 2] = (byte)(centiseconds >> 16); value[i * 4 + 3] = (byte)(centiseconds >> 24);
            }
            return new PropertyItem { Id = PropertyTagFrameDelay, Type = 4, Len = value.Length, Value = value };
        }

        private PropertyItem LoopCountItem()
        {
            int loops = Math.Max(0, Math.Min(65535, _loopCount));
            var value = new[] { (byte)loops, (byte)(loops >> 8) };
            return new PropertyItem { Id = PropertyTagLoopCount, Type = 3, Len = 2, Value = value };
        }

        /// <summary>
        /// Sets a property item, replacing the one with the same ID. The JPEG, PNG and TIFF encoders write the tags of the first Exif
        /// directory (description, make, model, orientation, software, dates, artist, copyright and the others that are not structural), of
        /// the Exif directory (IDs 0x829A, 0x829D, 0x8822 to 0x8835, 0x9000 to 0x9292 and 0xA000 to 0xA500) and of the GPS directory (IDs 0 to
        /// 0x1F), the ICC profile 0x8773, the XMP packet 0x02BC and the IPTC block 0x83BB. JPEG holds Exif, XMP and IPTC in APP segments (Exif
        /// as one APP1 segment, XMP as APP1 segments, with extended XMP above 65,504 bytes, IPTC in an APP13 Photoshop resource); PNG writes
        /// <c>eXIf</c>, <c>iCCP</c>, an <c>iTXt</c> chunk with the keyword <c>XML:com.adobe.xmp</c> and IPTC as a <c>zTXt</c> raw profile
        /// (ImageMagick's convention); GIF writes XMP only; BMP writes none. The structural tags (size, compression, strips), the pointers
        /// to other directories and the MakerNote are not written. An item of the wrong type or with an unusable value (XMP that is not
        /// well-formed XML, an IPTC block that is not a sequence of datasets, a piece that does not fit its segment) is left out when
        /// the image is saved; <see cref="PropertyItem.FromText"/>,
        /// <see cref="PropertyItem.FromXmp"/> and <see cref="PropertyItem.FromIptc"/> make items that are written. A file that is
        /// decoded keeps these items, so that saving it writes them again.
        /// </summary>
        public override void SetPropertyItem(PropertyItem propitem)
        {
            if (propitem == null)
                throw new ArgumentNullException(nameof(propitem));
            if (propitem.Id < 0 || propitem.Id > 0xFFFF)
                throw new ArgumentOutOfRangeException(nameof(propitem), "A property ID is a 16-bit tag number.");
            if (propitem.Value == null || propitem.Len != propitem.Value.Length)
                throw new ArgumentException("The property length must equal the length of its value.", nameof(propitem));

            PropertyItem copy = CopyOf(propitem);
            _properties ??= new List<PropertyItem>();
            int at = _properties.FindIndex(p => p.Id == copy.Id);
            if (at >= 0)
                _properties[at] = copy;
            else
                _properties.Add(copy);
            if (_metadata != null)
                MetadataEditor.Sync(_metadata, copy.Id);
        }

        /// <summary>Removes the property item with the specified ID; nothing happens when there is none.</summary>
        public override void RemovePropertyItem(int propid)
        {
            _properties?.RemoveAll(p => p.Id == propid);
            if (_properties != null && _properties.Count == 0)
                _properties = null;
            if (_metadata != null)
                MetadataEditor.Sync(_metadata, propid);
        }

        private static PropertyItem CopyOf(PropertyItem item)
            => new PropertyItem { Id = item.Id, Len = item.Len, Type = item.Type, Value = (byte[])item.Value.Clone() };

        private static List<PropertyItem>? CopyOf(List<PropertyItem>? items)
        {
            if (items == null)
                return null;
            var copy = new List<PropertyItem>(items.Count);
            foreach (PropertyItem item in items)
                copy.Add(CopyOf(item));
            return copy;
        }

        /// <summary>
        /// Decodes page <paramref name="idx"/> of a multi-page file into this bitmap: its size, pixels and resolution become
        /// the page's. A page that cannot be decoded throws and leaves the current page as it was.
        /// </summary>
        private int SelectPage(int idx)
        {
            if (idx < 0 || idx >= _pages!.PageCount)
                throw new ArgumentOutOfRangeException(nameof(idx));
            if (idx == _activePage)
                return 0;
            if (_locked)
                throw new InvalidOperationException("A page cannot be selected while the bitmap is locked.");

            Bitmap page = _pages.DecodePage(idx);
            _width = page._width;
            _height = page._height;
            _stride = page._stride;
            _format = page._format;
            _pixels = page._pixels;
            _dpiX = page._dpiX;
            _dpiY = page._dpiY;
            _properties = page._properties;
            _metadata = page._metadata;
            _activePage = idx;
            return 0;
        }

        internal int GetAnimationLoopCount() => _loopCount;

        /// <summary>Gets the display time of an animation frame in milliseconds, or 0 when the image has no animation frames.</summary>
        internal int GetAnimationFrameDelay(int index)
            => _frames != null && index >= 0 && index < _frames.Count ? _frames[index].DelayMilliseconds : 0;

        internal override Bitmap CloneFrame()
        {
            var copy = (Bitmap)Clone();
            copy._pages = null;
            copy._activePage = 0;
            copy._frames = null;
            copy._animator = null;
            copy._defaultPixels = null;
            copy._activeFrame = -1;
            return copy;
        }

        internal override int ActiveFrameIndex(FrameDimension dimension)
        {
            if (dimension != null && dimension.Equals(FrameDimension.Page) && _pages != null)
                return _activePage;
            if (dimension != null && dimension.Equals(FrameDimension.Time) && _frames != null)
                return Math.Max(0, _activeFrame);
            return 0;
        }

        internal void AttachPages(IPagedImageSource pages)
        {
            _pages = pages;
            _activePage = 0;
        }

        /// <inheritdoc/>
        public override Guid[] FrameDimensionsList
            => new[] { (_frames != null ? FrameDimension.Time : FrameDimension.Page).Guid };

        /// <summary>
        /// Returns the number of frames available in the specified animation dimension.
        /// </summary>
        public override int GetFrameCount(FrameDimension dimension)
        {
            if (dimension != null && dimension.Equals(FrameDimension.Page) && _pages != null)
                return _pages.PageCount;
            if (dimension != null && dimension.Equals(FrameDimension.Time) && _frames != null)
                return _frames.Count;
            return 1;
        }
/// <summary>
/// Selects the active frame in the specified animation dimension.
/// </summary>
/// <param name="dimension">The dimension of this image that holds the frames: <see cref="FrameDimension.Page"/> for the pages of a TIFF, <see cref="FrameDimension.Time"/> for the frames of an animation. A single-frame image has frame 0 in every dimension.</param>
/// <param name="idx">The index of the frame.</param>
/// <exception cref="ArgumentNullException"><paramref name="dimension"/> is null.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="idx"/> is not a frame of the image in that dimension (also for a single-frame image and any index but 0).</exception>
/// <exception cref="ArgumentException">The image has several frames, but not in <paramref name="dimension"/>.</exception>

        public override int SelectActiveFrame(FrameDimension dimension, int idx)
        {
            if (dimension == null)
                throw new ArgumentNullException(nameof(dimension));
            if (dimension.Equals(FrameDimension.Page) && _pages != null)
                return SelectPage(idx);

            if (!dimension.Equals(FrameDimension.Time) || _frames == null)
            {
                // The image has no frames in this dimension. Like GDI+, treat a single-frame image as having frame 0 in every
                // dimension; any other index, or an image with several frames in another dimension, is an error.
                if (idx != 0)
                    throw new ArgumentOutOfRangeException(nameof(idx), idx, "The image has no frame with this index in this dimension.");
                if ((_frames != null ? _frames.Count : _pages != null ? _pages.PageCount : 1) > 1)
                    throw new ArgumentException("The image has no frames in this dimension; see FrameDimensionsList.", nameof(dimension));
                return 0;
            }

            if (idx < 0 || idx >= _frames.Count)
                throw new ArgumentOutOfRangeException(nameof(idx));

            int previous = _activeFrame;

            if (_defaultPixels == null)
                _defaultPixels = (byte[])_pixels.Clone();

            if (idx == _activeFrame)
                return previous;

            byte[] composed = _animator!.Compose(idx);
            Buffer.BlockCopy(composed, 0, _pixels, 0, Math.Min(composed.Length, _pixels.Length));
            _activeFrame = idx;

            return previous < 0 ? 0 : previous;
        }

        // â”€â”€ Pixel access â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Gets the color of the pixel at the specified coordinates.
        /// </summary>
        /// <param name="x">The x-coordinate of the pixel.</param>
        /// <param name="y">The y-coordinate of the pixel.</param>
        /// <returns>The color of the pixel.</returns>
        public Color GetPixel(int x, int y)
        {
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
                throw new ArgumentOutOfRangeException();

            // An indexed pixel is a palette index (1, 4 or 8 bits, the leftmost pixel in the high bits of its byte).
            if (_format == PixelFormat.Format1bppIndexed || _format == PixelFormat.Format4bppIndexed || _format == PixelFormat.Format8bppIndexed)
            {
                int index = GetPaletteIndex(x, y);
                Colors.Color[] entries = Palette.Entries;
                return index < entries.Length ? entries[index] : Color.FromArgb(255, 0, 0, 0);
            }

            int bpp = GetBytesPerPixel(_format);
            int off = y * _stride + x * bpp;

            switch (_format)
            {
                case PixelFormat.Format32bppArgb:
                case PixelFormat.Format32bppRgb:
                {
                    byte b = _pixels[off],   g = _pixels[off + 1],
                         r = _pixels[off + 2], a = _pixels[off + 3];
                    return Color.FromArgb(a, r, g, b);
                }
                case PixelFormat.Format32bppPArgb:
                {
                    byte pb = _pixels[off], pg = _pixels[off + 1],
                         pr = _pixels[off + 2], a = _pixels[off + 3];
                    if (a == 0) return Color.FromArgb(0, 0, 0, 0);
                    int r = Math.Min(255, (pb * 255) / a);
                    int g = Math.Min(255, (pg * 255) / a);
                    int bl = Math.Min(255, (pr * 255) / a);
                    return Color.FromArgb(a, bl, g, r);
                }
                case PixelFormat.Format24bppRgb:
                {
                    byte b = _pixels[off], g = _pixels[off + 1], r = _pixels[off + 2];
                    return Color.FromArgb(255, r, g, b);
                }
                case PixelFormat.Format16bppRgb565:
                {
                    // The missing low bits repeat the high bits, as GDI+ widens them: 31 -> 255, 63 -> 255.
                    int v = _pixels[off] | (_pixels[off + 1] << 8);
                    int r5 = (v >> 11) & 0x1F, g6 = (v >> 5) & 0x3F, b5 = v & 0x1F;
                    return Color.FromArgb(255, (r5 << 3) | (r5 >> 2), (g6 << 2) | (g6 >> 4), (b5 << 3) | (b5 >> 2));
                }
                case PixelFormat.Format16bppRgb555:
                {
                    int v = _pixels[off] | (_pixels[off + 1] << 8);
                    int r5 = (v >> 10) & 0x1F, g5 = (v >> 5) & 0x1F, b5 = v & 0x1F;
                    return Color.FromArgb(255, (r5 << 3) | (r5 >> 2), (g5 << 3) | (g5 >> 2), (b5 << 3) | (b5 >> 2));
                }
                default:
                    throw new NotSupportedException($"GetPixel not supported for {_format}.");
            }
        }

        /// <summary>
        /// Sets the color of the pixel at the specified coordinates.
        /// </summary>
        /// <param name="x">The x-coordinate of the pixel.</param>
        /// <param name="y">The y-coordinate of the pixel.</param>
        /// <param name="color">The color to set.</param>
        public void SetPixel(int x, int y, Color color)
        {
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
                throw new ArgumentOutOfRangeException();

            int bpp = GetBytesPerPixel(_format);
            int off = y * _stride + x * bpp;

            switch (_format)
            {
                case PixelFormat.Format32bppArgb:
                case PixelFormat.Format32bppRgb:
                    _pixels[off]     = color.B;
                    _pixels[off + 1] = color.G;
                    _pixels[off + 2] = color.R;
                    _pixels[off + 3] = color.A;
                    break;

                case PixelFormat.Format32bppPArgb:
                {
                    byte a = color.A;
                    _pixels[off]     = (byte)(color.B * a / 255);
                    _pixels[off + 1] = (byte)(color.G * a / 255);
                    _pixels[off + 2] = (byte)(color.R * a / 255);
                    _pixels[off + 3] = a;
                    break;
                }

                case PixelFormat.Format24bppRgb:
                    _pixels[off]     = color.B;
                    _pixels[off + 1] = color.G;
                    _pixels[off + 2] = color.R;
                    break;

                case PixelFormat.Format16bppRgb565:
                {
                    // The low bits of each channel are cut off, as GDI+ does (alpha is ignored).
                    int v = ((color.R >> 3) << 11) | ((color.G >> 2) << 5) | (color.B >> 3);
                    _pixels[off] = (byte)v;
                    _pixels[off + 1] = (byte)(v >> 8);
                    break;
                }

                case PixelFormat.Format16bppRgb555:
                {
                    int v = ((color.R >> 3) << 10) | ((color.G >> 3) << 5) | (color.B >> 3);
                    _pixels[off] = (byte)v;
                    _pixels[off + 1] = (byte)(v >> 8);
                    break;
                }

                case PixelFormat.Format1bppIndexed:
                case PixelFormat.Format4bppIndexed:
                case PixelFormat.Format8bppIndexed:
                    // Like GDI+: a pixel of an indexed bitmap holds a palette index, not a colour. Clone(rect, format)
                    // converts a picture to an indexed format, and LockBits writes the indices.
                    throw new NotSupportedException($"SetPixel is not supported for {_format}: a pixel of an indexed bitmap is a palette index. To get an indexed bitmap from a picture use Clone(rectangle, {_format}) or ImageOps.ConvertFormat; to write indices use LockBits.");

                default:
                    throw new NotSupportedException($"SetPixel not supported for {_format}.");
            }
        }

        // â”€â”€ LockBits / UnlockBits â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Locks a rectangular region of the bitmap for pixel access.
        /// </summary>
        /// <param name="rect">The region to lock.</param>
        /// <param name="flags">The lock mode flags.</param>
        /// <param name="format">The pixel format to use for the locked data.</param>
        /// <returns>The locked bitmap data.</returns>
        public BitmapData LockBits(Rectangle rect, ImageLockMode flags, PixelFormat format)
        {
            if (_locked) throw new InvalidOperationException("Bitmap is already locked.");
            ValidateRect(rect);

            // For same-format lock we pin the original buffer directly.
            // For format-converting lock we create a temporary converted buffer.
            byte[] buffer;
            int    stride;

            if (format == _format)
            {
                buffer = _pixels;
                stride = _stride;
            }
            else
            {
                // Convert to requested format
                buffer = ConvertRegion(rect, format, out stride);
                _convertedLock = buffer;
                _convertedLockRect = rect;
                _convertedLockFormat = format;
                _convertedLockWritable = ((int)flags & (int)ImageLockMode.WriteOnly) != 0;
                _convertedLockStride = stride;
            }

            _lockHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            _locked     = true;

            int bpp = GetBytesPerPixel(format);
            IntPtr scan0;

            if (format == _format)
            {
                // Offset within the main buffer
                scan0 = IntPtr.Add(_lockHandle.AddrOfPinnedObject(),
                                   rect.Y * _stride + rect.X * bpp);
            }
            else
            {
                scan0 = _lockHandle.AddrOfPinnedObject();
            }

            return new BitmapData
            {
                Width       = rect.Width,
                Height      = rect.Height,
                Stride      = stride,
                PixelFormat = format,
                Scan0       = scan0,
                Reserved    = (format != _format) ? 1 : 0, // flag: converted
            };
        }

        /// <summary>
        /// Unlocks a previously locked region of the bitmap.
        /// </summary>
        /// <param name="bitmapData">The locked bitmap data to unlock.</param>
        public void UnlockBits(BitmapData bitmapData)
        {
            if (!_locked) return;
            if (_lockHandle.IsAllocated)
                _lockHandle.Free();
            _locked = false;

            // A lock in another format worked on a converted copy; for write access the changes go back now.
            byte[]? converted = _convertedLock;
            _convertedLock = null;
            if (converted != null && _convertedLockWritable)
                WriteBackConvertedRegion(converted);
        }

        // â”€â”€ Transparency â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Makes the default color transparent for this bitmap.
        /// </summary>
        public void MakeTransparent()
        {
            // Use the bottom-left pixel color as the transparent color
            if (_width == 0 || _height == 0) return;
            MakeTransparent(GetPixel(0, _height - 1));
        }

        /// <summary>
        /// Makes the specified color transparent for this bitmap.
        /// </summary>
        /// <param name="transparentColor">The color to make transparent.</param>
        public void MakeTransparent(Color transparentColor)
        {
            EnsureAlpha();
            uint target = unchecked((uint)transparentColor.ToArgb()) | 0xFF000000u; // ignore source alpha
            int bpp = GetBytesPerPixel(_format);
            for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width;  x++)
            {
                int off  = y * _stride + x * bpp;
                uint pix = ((uint)_pixels[off + 3] << 24) | ((uint)_pixels[off + 2] << 16)
                          | ((uint)_pixels[off + 1] <<  8) |  _pixels[off];
                uint cmp = pix | 0xFF000000u;
                if (cmp == target)
                    Array.Clear(_pixels, off, bpp); // GDI+ clears the whole pixel, not only the alpha channel
            }
        }

        // â”€â”€ Clone â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Creates an exact copy of this <see cref="Bitmap"/>.
        /// </summary>
        /// <returns>A new <see cref="Bitmap"/> with the same pixel data.</returns>
        public override Image Clone()
        {
            // A full clone is an exact copy: pixel format, raw format, resolution and animation included.
            var copy = new Bitmap
            {
                _width = _width,
                _height = _height,
                _stride = _stride,
                _format = _format,
                _pixels = (byte[])_pixels.Clone(),
                _rawFormat = _rawFormat,
                _dpiX = _dpiX,
                _dpiY = _dpiY,
                _properties = CopyOf(_properties),
            };
            // the palette of an indexed bitmap is part of what its pixels mean
            if (PixelFormat is PixelFormat.Format8bppIndexed or PixelFormat.Format4bppIndexed or PixelFormat.Format1bppIndexed)
                copy.Palette = Palette;
            copy._metadata = _metadata?.CloneFor(copy);
            copy._decodeWarnings = _decodeWarnings == null ? null : new List<string>(_decodeWarnings);
            if (_frames != null && _animator != null)
            {
                copy._frames = _frames;
                copy._loopCount = _loopCount;
                copy._animator = new FrameAnimator(_width, _height, _frames);
                copy._defaultPixels = _defaultPixels == null ? null : (byte[])_defaultPixels.Clone();
                copy._activeFrame = _activeFrame;
            }
            copy._pages = _pages;
            copy._activePage = _activePage;
            return copy;
        }

        /// <summary>
        /// Creates a copy of the specified region of this <see cref="Bitmap"/> in the specified format.
        /// </summary>
        /// <param name="rect">The region to clone.</param>
        /// <param name="format">The pixel format for the cloned bitmap.</param>
        /// <returns>The cloned bitmap.</returns>
        public Bitmap Clone(RectangleF rect, PixelFormat format)
            => Clone(Rectangle.Round(rect), format);

        /// <summary>
        /// Creates a copy of a section of this bitmap with the specified pixel format.
        /// </summary>
        /// <param name="rect">The region to clone.</param>
        /// <param name="format">The pixel format for the cloned bitmap.</param>
        /// <returns>The cloned bitmap.</returns>
        public Bitmap Clone(Rectangle rect, PixelFormat format)
        {
            ValidateRect(rect);
            RequireDirectPixels("Clone(Rectangle, PixelFormat)");
            if (IsIndexed(format))
                return CloneToIndexed(rect, format);
            if (IsDeep(format))
                throw new NotSupportedException($"Clone(Rectangle, PixelFormat) to {format} is not supported; the samples of such a bitmap are written through LockBits.");
            var dst = new Bitmap(rect.Width, rect.Height, format);
            dst._dpiX = _dpiX;
            dst._dpiY = _dpiY;
            dst._rawFormat = _rawFormat;
            dst._properties = CopyOf(_properties);
            int srcBpp = GetBytesPerPixel(_format);
            int dstBpp = GetBytesPerPixel(format);
            for (int y = 0; y < rect.Height; y++)
            for (int x = 0; x < rect.Width;  x++)
            {
                var c = GetPixel(rect.X + x, rect.Y + y);
                dst.SetPixel(x, y, c);
            }
            return dst;
        }

        // â”€â”€ RotateFlip â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Rotates and flips the bitmap.
        /// </summary>
        /// <param name="rft">The rotation and flip type.</param>
        public override void RotateFlip(RotateFlipType rft)
        {
            int rotations = (int)rft & 3;   // 0â€“3 Ă— 90Â° CW
            bool flipX   = ((int)rft & 4) != 0;

            for (int i = 0; i < rotations; i++)
                Rotate90CW();
            if (flipX)
                FlipHorizontal();
        }

        // â”€â”€ Save â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Sets the resolution of this bitmap, which is stored when it is saved in a format with a resolution field
        /// (BMP, PNG, JPEG and TIFF; GIF has none).
        /// </summary>
        /// <param name="xDpi">The horizontal resolution in dots per inch.</param>
        /// <param name="yDpi">The vertical resolution in dots per inch.</param>
        /// <exception cref="ArgumentException">A value is zero, negative or not a number.</exception>
        public void SetResolution(float xDpi, float yDpi)
        {
            if (!(xDpi > 0f) || !(yDpi > 0f))
                throw new ArgumentException("Parameter is not valid.");
            _dpiX = xDpi;
            _dpiY = yDpi;
        }

        /// <summary>
        /// Saves this bitmap to the specified file; the format comes from the extension of the file name.
        /// </summary>
        /// <param name="filename">The file name to save to: <c>.png</c>, <c>.jpg</c>, <c>.jpeg</c>, <c>.jpe</c>, <c>.jfif</c>,
        /// <c>.gif</c>, <c>.bmp</c>, <c>.dib</c>, <c>.tif</c> or <c>.tiff</c>, in any case.</param>
        /// <exception cref="ArgumentNullException"><paramref name="filename"/> is <see langword="null"/>.</exception>
        /// <exception cref="NotSupportedException">The extension is missing or is not one of those. Nothing is written; use
        /// <see cref="Save(string, ImageFormat)"/> to choose the format yourself. (System.Drawing ignores the extension and writes
        /// the format the image was loaded in; this method does not guess.)</exception>
        public override void Save(string filename)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            string ext = Path.GetExtension(filename).ToLowerInvariant();
            ImageFormat fmt;
            switch (ext)
            {
                case ".png":            fmt = ImageFormat.Png;  break;
                case ".jpg":
                case ".jpeg":
                case ".jpe":
                case ".jfif":           fmt = ImageFormat.Jpeg; break;
                case ".gif":            fmt = ImageFormat.Gif;  break;
                case ".tiff":
                case ".tif":            fmt = ImageFormat.Tiff; break;
                case ".bmp":
                case ".dib":            fmt = ImageFormat.Bmp;  break;
                default:
                    throw new NotSupportedException(ext.Length == 0
                        ? $"The file name '{filename}' has no extension, so the format cannot be told; use Save(filename, ImageFormat) or add .png, .jpg, .gif, .bmp or .tif."
                        : $"Cannot tell the format from the extension '{ext}'; use .png, .jpg, .gif, .bmp or .tif, or call Save(filename, ImageFormat).");
            }
            Save(filename, fmt);
        }

        /// <summary>
        /// Saves this bitmap to the specified file in the specified format.
        /// </summary>
        /// <param name="filename">The file name to save to.</param>
        /// <param name="format">The format to save in.</param>
        public override void Save(string filename, ImageFormat format)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (format == null) throw new ArgumentNullException(nameof(format));
            using (var fs = File.Open(filename, FileMode.Create, FileAccess.Write))
                Save(fs, format);
        }

        /// <summary>
        /// Saves this bitmap to the specified stream in the specified format.
        /// </summary>
        /// <param name="stream">The stream to save to.</param>
        /// <param name="format">The format to save in.</param>
        public override void Save(Stream stream, ImageFormat format)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));
            Codecs.CodecRegistry.Encode(this, stream, format, null);
        }

        /// <summary>
        /// Saves this bitmap to the specified stream in the specified format with encoder parameters.
        /// </summary>
        /// <param name="stream">The stream to save to.</param>
        /// <param name="format">The format to save in.</param>
        /// <param name="encoderParams">The encoder parameters.</param>
        public override void Save(Stream stream, ImageFormat format, EncoderParameters? encoderParams)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (format == null) throw new ArgumentNullException(nameof(format));
            Codecs.CodecRegistry.Encode(this, stream, format, encoderParams);
        }

        /// <inheritdoc/>
        public override void SaveAdd(EncoderParameters encoderParams)
            => AddFrame(null, encoderParams);

        /// <inheritdoc/>
        public override void SaveAdd(Image newImage, EncoderParameters encoderParams)
        {
            if (newImage == null) throw new ArgumentNullException(nameof(newImage));
            if (!(newImage is Bitmap frame))
                throw new ArgumentException("Only a Bitmap can be added as a frame.", nameof(newImage));
            AddFrame(frame, encoderParams);
        }

        private void AddFrame(Bitmap? frame, EncoderParameters? encoderParams)
        {
            Codecs.Tiff.TiffWriteSession session = _tiffSession
                ?? throw new InvalidOperationException("No multi-frame save is in progress; save this image with the EncoderValue.MultiFrame flag first.");
            if (encoderParams == null) throw new ArgumentNullException(nameof(encoderParams));
            var options = Codecs.Tiff.TiffEncodeOptions.Parse(encoderParams);
            switch (options.SaveFlag)
            {
                case (int)EncoderValue.FrameDimensionPage:
                    session.AddPage(frame ?? this, options);
                    break;
                case (int)EncoderValue.LastFrame:
                case (int)EncoderValue.Flush:
                    if (frame != null)
                        session.AddPage(frame, options);
                    session.Finish();
                    EndTiffSession();
                    break;
                default:
                    throw new ArgumentException("The SaveFlag parameter must be FrameDimensionPage, LastFrame or Flush.", nameof(encoderParams));
            }
        }

        // â”€â”€ GetHbitmap â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Returns a handle to this bitmap.
        /// </summary>
        /// <returns>A handle to the bitmap.</returns>
        /// <exception cref="PlatformNotSupportedException">This method is not supported on this platform.</exception>
        public IntPtr GetHbitmap()
            => throw new PlatformNotSupportedException("GDI HBITMAP is not supported on this platform.");

        /// <summary>
        /// Returns a handle to this bitmap with the specified background color.
        /// </summary>
        /// <param name="background">The background color.</param>
        /// <returns>A handle to the bitmap.</returns>
        /// <exception cref="PlatformNotSupportedException">This method is not supported on this platform.</exception>
        public IntPtr GetHbitmap(Color background)
            => GetHbitmap();

        // â”€â”€ Static factory â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Creates a <see cref="Bitmap"/> from the specified file.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <returns>The loaded bitmap.</returns>
        public static new Bitmap FromFile(string filename)
            => new Bitmap(filename);

        /// <summary>
        /// Creates a <see cref="Bitmap"/> from the specified stream.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <returns>The loaded bitmap.</returns>
        public static new Bitmap FromStream(Stream stream)
            => new Bitmap(stream);

        /// <summary>
        /// Creates a <see cref="Bitmap"/> from the specified file, enforcing <paramref name="limits"/>.
        /// </summary>
        /// <param name="filename">The file to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        /// <returns>The loaded bitmap.</returns>
        public static new Bitmap FromFile(string filename, ImageDecodeLimits limits)
            => new Bitmap(filename, limits);

        /// <summary>
        /// Creates a <see cref="Bitmap"/> from the specified stream, enforcing <paramref name="limits"/>.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="limits">The resource limits for this decode.</param>
        /// <returns>The loaded bitmap.</returns>
        public static new Bitmap FromStream(Stream stream, ImageDecodeLimits limits)
            => new Bitmap(stream, limits);

        /// <summary>
        /// Creates a <see cref="Bitmap"/> from the specified stream with the given <see cref="ImageLoadOptions"/>.
        /// </summary>
        /// <param name="stream">The stream to load from.</param>
        /// <param name="options">How to load: stream lifetime, limits and decode size.</param>
        /// <returns>The loaded bitmap.</returns>
        public static new Bitmap FromStream(Stream stream, ImageLoadOptions options)
            => new Bitmap(stream, options);

        // â”€â”€ IDisposable â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Releases the unmanaged resources used by this bitmap and optionally releases the managed resources.
        /// </summary>
        /// <param name="disposing">
        /// <c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.
        /// </param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && _locked && _lockHandle.IsAllocated)
                _lockHandle.Free();
            if (disposing)
                EndTiffSession();
            base.Dispose(disposing);
        }

        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•
        // Private helpers
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•

        internal static int CalcStride(int width, PixelFormat format)
        {
            int bits = GetBitsPerPixel(format);
            long stride = (((long)width * bits + 31) / 32) * 4;
            if (stride > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(width), "The bitmap is too wide.");
            return (int)stride;
        }

        /// <summary>Size of a pixel buffer, refusing bitmaps that would not fit in one managed array.</summary>
        private static int PixelBufferLength(int height, int stride)
        {
            long length = (long)height * stride;
            if (length > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(height), "The bitmap would exceed the maximum buffer size.");
            return (int)length;
        }

        private void CopyLoaded(Bitmap loaded)
        {
            _width     = loaded._width;
            _height    = loaded._height;
            _stride    = loaded._stride;
            _format    = loaded._format;
            _pixels    = loaded._pixels;
            _dpiX      = loaded._dpiX;
            _dpiY      = loaded._dpiY;
            _rawFormat = loaded._rawFormat;
            _properties = loaded._properties;
            _metadata   = loaded._metadata;
            _decodeWarnings = loaded._decodeWarnings;

            if (loaded._frames != null)
            {
                _frames        = loaded._frames;
                _animator      = loaded._animator;
                _loopCount     = loaded._loopCount;
                _defaultPixels = loaded._defaultPixels;
                _activeFrame   = loaded._activeFrame;
            }

            _pages      = loaded._pages;
            _activePage = loaded._activePage;
        }

        internal static int GetBitsPerPixel(PixelFormat format)
        {
            switch (format)
            {
                case PixelFormat.Format1bppIndexed:                    return  1;
                case PixelFormat.Format4bppIndexed:                    return  4;
                case PixelFormat.Format8bppIndexed:                    return  8;
                case PixelFormat.Format16bppRgb555:
                case PixelFormat.Format16bppRgb565:
                case PixelFormat.Format16bppArgb1555:
                case PixelFormat.Format16bppGrayScale:                 return 16;
                case PixelFormat.Format24bppRgb:                       return 24;
                case PixelFormat.Format32bppRgb:
                case PixelFormat.Format32bppArgb:
                case PixelFormat.Format32bppPArgb:                     return 32;
                case PixelFormat.Format48bppRgb:                       return 48;
                case PixelFormat.Format64bppArgb:
                case PixelFormat.Format64bppPArgb:                     return 64;
                default:                                               return 32;
            }
        }

        internal static int GetBytesPerPixel(PixelFormat format)
        {
            int bits = GetBitsPerPixel(format);
            return Math.Max(1, (bits + 7) / 8);
        }

        private void ValidateRect(Rectangle rect)
        {
            if (rect.X < 0 || rect.Y < 0
                || rect.Right  > _width
                || rect.Bottom > _height)
                throw new ArgumentOutOfRangeException(nameof(rect));
        }

        private void EnsureAlpha()
        {
            if (_format != PixelFormat.Format32bppArgb &&
                _format != PixelFormat.Format32bppPArgb)
            {
                // Convert to 32bppArgb
                int newStride = CalcStride(_width, PixelFormat.Format32bppArgb);
                var newPixels = new byte[_height * newStride];
                for (int y = 0; y < _height; y++)
                for (int x = 0; x < _width;  x++)
                {
                    var c = GetPixel(x, y);
                    int off = y * newStride + x * 4;
                    newPixels[off]     = c.B;
                    newPixels[off + 1] = c.G;
                    newPixels[off + 2] = c.R;
                    newPixels[off + 3] = c.A;
                }
                _pixels = newPixels;
                _stride = newStride;
                _format = PixelFormat.Format32bppArgb;
            }
        }

        // The deep formats (16 bits a channel and more) are read and written as they are by Clone() and Save, but not pixel by pixel.
        private static bool IsIndexed(PixelFormat format)
            => format == PixelFormat.Format1bppIndexed || format == PixelFormat.Format4bppIndexed || format == PixelFormat.Format8bppIndexed;

        // The palette index of a pixel of an indexed bitmap (1, 4 or 8 bits, the leftmost pixel in the high bits of its byte).
        private int GetPaletteIndex(int x, int y)
        {
            int bits = GetBitsPerPixel(_format);
            int at = y * _stride + (x * bits >> 3);
            return bits == 8 ? _pixels[at] : (_pixels[at] >> (8 - bits - ((x * bits) & 7))) & ((1 << bits) - 1);
        }

        /// <summary>
        /// Clone(rect, indexed format): the same indexed format keeps the indices and the palette; any other picture
        /// takes the default palette of the format (black and white, the 16 standard colours, or the 256-colour
        /// halftone palette) and every pixel the nearest opaque entry by distance in RGB, without dithering and
        /// without looking at alpha, as GDI+ does.
        /// </summary>
        private Bitmap CloneToIndexed(Rectangle rect, PixelFormat format)
        {
            var dst = new Bitmap(rect.Width, rect.Height, format);
            dst._dpiX = _dpiX;
            dst._dpiY = _dpiY;
            dst._rawFormat = _rawFormat;
            dst._properties = CopyOf(_properties);

            int bits = GetBitsPerPixel(format);
            bool sameFormat = _format == format;
            if (sameFormat)
                dst.Palette = Palette;
            Colors.Color[] entries = dst.Palette.Entries;
            var usable = new List<int>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
                if (entries[i].A == 255)
                    usable.Add(i);
            if (usable.Count == 0)
                usable.Add(0);

            var cache = new Dictionary<int, int>();
            for (int y = 0; y < rect.Height; y++)
            for (int x = 0; x < rect.Width; x++)
            {
                int index;
                if (sameFormat)
                    index = GetPaletteIndex(rect.X + x, rect.Y + y);
                else
                {
                    Color c = GetPixel(rect.X + x, rect.Y + y);
                    int key = (c.R << 16) | (c.G << 8) | c.B;
                    if (!cache.TryGetValue(key, out index))
                    {
                        int best = int.MaxValue;
                        foreach (int i in usable)
                        {
                            int dr = c.R - entries[i].R, dg = c.G - entries[i].G, db = c.B - entries[i].B;
                            int d = dr * dr + dg * dg + db * db;
                            if (d < best) { best = d; index = i; if (d == 0) break; }
                        }
                        cache[key] = index;
                    }
                }
                int at = y * dst._stride + (x * bits >> 3);
                if (bits == 8)
                    dst._pixels[at] = (byte)index;
                else
                    dst._pixels[at] |= (byte)(index << (8 - bits - ((x * bits) & 7)));
            }
            return dst;
        }

        private static bool IsDeep(PixelFormat format)
            => format == PixelFormat.Format16bppGrayScale || format == PixelFormat.Format48bppRgb
                || format == PixelFormat.Format64bppArgb || format == PixelFormat.Format64bppPArgb;

        private void RequireDirectPixels(string operation)
        {
            if (IsDeep(_format))
                throw new NotSupportedException($"{operation} is not supported for a {_format} bitmap; Clone() copies it as it is, and Save writes it with all its bits.");
        }

        private void CopyFrom(Bitmap src)
        {
            src.RequireDirectPixels("new Bitmap(Image)");
            for (int y = 0; y < Math.Min(_height, src._height); y++)
            for (int x = 0; x < Math.Min(_width,  src._width);  x++)
                SetPixel(x, y, src.GetPixel(x, y));
        }

        private byte[] ConvertRegion(Rectangle rect, PixelFormat format, out int stride)
        {
            // Only formats that GetPixel/SetPixel can round-trip are offered; anything else used to hand back a
            // silently zeroed buffer.
            if (format != PixelFormat.Format32bppArgb && format != PixelFormat.Format32bppRgb
                && format != PixelFormat.Format32bppPArgb && format != PixelFormat.Format24bppRgb)
                throw new NotSupportedException($"Locking a {_format} bitmap as {format} is not supported.");

            stride = CalcStride(rect.Width, format);
            var buf = new byte[PixelBufferLength(rect.Height, stride)];
            int dstBpp = GetBytesPerPixel(format);
            for (int y = 0; y < rect.Height; y++)
            for (int x = 0; x < rect.Width;  x++)
            {
                var c = GetPixel(rect.X + x, rect.Y + y);
                int off = y * stride + x * dstBpp;
                switch (format)
                {
                    case PixelFormat.Format32bppArgb:
                        buf[off] = c.B; buf[off + 1] = c.G; buf[off + 2] = c.R; buf[off + 3] = c.A;
                        break;
                    case PixelFormat.Format32bppRgb:
                        buf[off] = c.B; buf[off + 1] = c.G; buf[off + 2] = c.R; buf[off + 3] = 255;
                        break;
                    case PixelFormat.Format32bppPArgb:
                        buf[off]     = (byte)((c.B * c.A + 127) / 255);
                        buf[off + 1] = (byte)((c.G * c.A + 127) / 255);
                        buf[off + 2] = (byte)((c.R * c.A + 127) / 255);
                        buf[off + 3] = c.A;
                        break;
                    default:
                        buf[off] = c.B; buf[off + 1] = c.G; buf[off + 2] = c.R;
                        break;
                }
            }
            return buf;
        }

        // Copies a converted lock buffer back into the bitmap (the inverse of ConvertRegion).
        private void WriteBackConvertedRegion(byte[] buf)
        {
            Rectangle rect = _convertedLockRect;
            PixelFormat format = _convertedLockFormat;
            int stride = _convertedLockStride;
            int bpp = GetBytesPerPixel(format);
            for (int y = 0; y < rect.Height; y++)
            for (int x = 0; x < rect.Width;  x++)
            {
                int off = y * stride + x * bpp;
                int b = buf[off], g = buf[off + 1], r = buf[off + 2], a = 255;
                if (format == PixelFormat.Format32bppArgb)
                {
                    a = buf[off + 3];
                }
                else if (format == PixelFormat.Format32bppPArgb)
                {
                    a = buf[off + 3];
                    if (a == 0) { r = g = b = 0; }
                    else
                    {
                        r = Math.Min(255, (r * 255 + a / 2) / a);
                        g = Math.Min(255, (g * 255 + a / 2) / a);
                        b = Math.Min(255, (b * 255 + a / 2) / a);
                    }
                }
                SetPixel(rect.X + x, rect.Y + y, Color.FromArgb(a, r, g, b));
            }
        }

        // â”€â”€ Rotate 90Â° clockwise â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        private void Rotate90CW()
        {
            // new(nx, ny) = old(H-1-ny, nx)  where newW=H, newH=W
            int newW = _height, newH = _width;
            int newStride = CalcStride(newW, _format);
            var newPixels = new byte[newH * newStride];
            int bpp = GetBytesPerPixel(_format);

            for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width;  x++)
            {
                int nx = _height - 1 - y;   // new x
                int ny = x;                  // new y
                int srcOff = y * _stride   + x  * bpp;
                int dstOff = ny * newStride + nx * bpp;
                for (int b = 0; b < bpp; b++)
                    newPixels[dstOff + b] = _pixels[srcOff + b];
            }

            _pixels = newPixels;
            _stride = newStride;
            (_width, _height) = (newW, newH);
        }

        // â”€â”€ Flip horizontally (mirror left-right) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        private void FlipHorizontal()
        {
            int bpp = GetBytesPerPixel(_format);
            for (int y = 0; y < _height; y++)
            for (int x = 0; x < _width / 2; x++)
            {
                int x2     = _width - 1 - x;
                int srcOff = y * _stride + x  * bpp;
                int dstOff = y * _stride + x2 * bpp;
                for (int b = 0; b < bpp; b++)
                {
                    byte tmp          = _pixels[srcOff + b];
                    _pixels[srcOff + b] = _pixels[dstOff + b];
                    _pixels[dstOff + b] = tmp;
                }
            }
        }
    }
}
