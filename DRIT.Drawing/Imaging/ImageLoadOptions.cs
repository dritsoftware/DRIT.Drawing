using System;
using System.IO;
using DRIT.Drawing.Codecs;

namespace DRIT.Drawing.Imaging
{
    /// <summary>When the bytes of a stream are read, and so how long the stream has to stay open.</summary>
    public enum ImageCacheOption
    {
        /// <summary>
        /// The stream is read to the end while the image loads and is not used afterwards: the caller may close it as soon as the
        /// constructor returns. This is what every load did before <see cref="ImageLoadOptions"/> and it is the default
        /// (WPF: <c>BitmapCacheOption.OnLoad</c>).
        /// </summary>
        OnLoad = 0,

        /// <summary>
        /// The stream is used again when a later page of a multi-page file (TIFF) is selected, so it must stay open and seekable
        /// until the last page that is needed has been selected; the library does not keep the file bytes in memory in between.
        /// Selecting a page after the stream was closed throws <see cref="ObjectDisposedException"/>, as in WPF
        /// (<c>BitmapCacheOption.OnDemand</c>). A single-frame image is decoded at once, so the option changes nothing for it.
        /// </summary>
        OnDemand = 1,
    }

    /// <summary>
    /// Options for loading an image from a stream: who owns the stream afterwards, the resource limits, and the size to decode to.
    /// </summary>
    public sealed class ImageLoadOptions
    {
        private int _decodePixelWidth;
        private int _decodePixelHeight;

        /// <summary>When the stream is read; see <see cref="ImageCacheOption"/>. The default is <see cref="ImageCacheOption.OnLoad"/>.</summary>
        public ImageCacheOption CacheOption { get; set; } = ImageCacheOption.OnLoad;

        /// <summary>
        /// When true, a file that other decoders still show, but that is not as the format says, is refused with an exception
        /// instead of being decoded as far as it goes: a progressive JPEG that is cut short (which otherwise shows the coarser
        /// picture of the scans that arrived), data after the end of an image, wrong checksums of ancillary PNG chunks, declared
        /// sizes that do not match, and so on. The default, false, is what browsers do. The decode of one picture is the only
        /// thing affected, unlike the process-wide <c>DRIT.Drawing.StrictConformance</c> <see cref="AppContext"/> switch, which
        /// has the same effect for every load. Safety limits are enforced either way.
        /// </summary>
        public bool Strict { get; set; }

        /// <summary>The resource limits of this load, or <c>null</c> for <see cref="ImageDecodeLimits.Default"/>.</summary>
        public ImageDecodeLimits? Limits { get; set; }

        /// <summary>
        /// The width in pixels to decode to, or 0 to keep the size of the file. With only the width set, the height keeps the aspect
        /// ratio (rounded, at least 1); with both set the image is stretched to exactly that size (WPF: <c>DecodePixelWidth</c>).
        /// A JPEG is decoded straight to a reduced size where the file allows it (a factor of 2, 4 or 8 in the transform, so the full
        /// image is never held in memory), then resized to the exact size; the other formats are decoded in full and resized.
        /// A progressive JPEG, which has to be held as coefficients until its last scan, keeps only the coefficients that reach the
        /// smaller picture: at an eighth the DC coefficient alone (its AC scans are not even read), at a quarter 25 of 64 and at a half 49.
        /// Every page of a multi-page file is brought to the size; an animation cannot be resized and is refused with
        /// <see cref="NotSupportedException"/>.
        /// </summary>
        public int DecodePixelWidth
        {
            get => _decodePixelWidth;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _decodePixelWidth = value;
            }
        }

        /// <summary>The height in pixels to decode to, or 0 to keep the size of the file; see <see cref="DecodePixelWidth"/>.</summary>
        public int DecodePixelHeight
        {
            get => _decodePixelHeight;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _decodePixelHeight = value;
            }
        }

        internal bool HasDecodeSize => _decodePixelWidth > 0 || _decodePixelHeight > 0;

        /// <summary>The size an image of <paramref name="width"/> by <paramref name="height"/> is decoded to.</summary>
        internal (int Width, int Height) TargetFor(int width, int height)
        {
            if (!HasDecodeSize)
                return (width, height);
            if (_decodePixelWidth > 0 && _decodePixelHeight > 0)
                return (_decodePixelWidth, _decodePixelHeight);
            if (_decodePixelWidth > 0)
                return (_decodePixelWidth, Math.Max(1, (int)Math.Round((double)height * _decodePixelWidth / width)));
            return (Math.Max(1, (int)Math.Round((double)width * _decodePixelHeight / height)), _decodePixelHeight);
        }
    }

    /// <summary>Loads a bitmap according to <see cref="ImageLoadOptions"/>.</summary>
    internal static class ImageLoader
    {
        public static Bitmap Load(Stream stream, ImageLoadOptions options)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (options == null) throw new ArgumentNullException(nameof(options));

            bool onDemand = options.CacheOption == ImageCacheOption.OnDemand;
            if (onDemand && !stream.CanSeek)
                throw new ArgumentException("ImageCacheOption.OnDemand needs a seekable stream.", nameof(stream));
            long start = onDemand ? stream.Position : 0;

            Bitmap loaded;
            ReducedDecode? reduced;
            using (Codecs.DecodePolicy.Enter(options.Strict))
                loaded = Codecs.CodecRegistry.Decode(stream, options.Limits, options, out reduced);

            // a GIF or APNG of one frame is a picture like any other; a reduced size is refused only for an animation of several
            int frameCount = loaded.GetAnimationFrames()?.Count ?? 0;
            if (options.HasDecodeSize && frameCount > 1)
            {
                loaded.Dispose();
                throw new NotSupportedException("An animated image of " + frameCount + " frames cannot be decoded to a reduced size.");
            }

            IPagedImageSource? pages = loaded.PagedSource;
            if (pages != null)
            {
                if (onDemand)
                    pages = new StreamPagedSource(stream, start, pages.PageCount, options);
                if (options.HasDecodeSize)
                    pages = new ResizingPagedSource(pages, options);
            }

            Bitmap result = options.HasDecodeSize ? Resized(loaded, options, reduced) : loaded;
            if (pages != null)
                result.AttachPages(pages);
            return result;
        }

        internal static Bitmap Resized(Bitmap source, ImageLoadOptions options, ReducedDecode? reduced = null)
        {
            // a codec that decoded at a fraction of the size says what the full size was: the aspect ratio comes from that
            bool wasReduced = reduced != null && reduced.Scale > 1;
            var (w, h) = options.TargetFor(wasReduced ? reduced!.FullWidth : source.Width, wasReduced ? reduced!.FullHeight : source.Height);
            if (w == source.Width && h == source.Height)
                return source;
            Bitmap resized = ImageTools.ImageOps.Resize(source, w, h);
            resized.CopyMetadataFrom(source);
            source.Dispose();
            return resized;
        }

        /// <summary>The pages of a TIFF read from the caller's stream again for every page that is selected.</summary>
        private sealed class StreamPagedSource : IPagedImageSource
        {
            private readonly Stream _stream;
            private readonly long _start;
            private readonly ImageLoadOptions _options;
            private readonly object _gate = new object();

            public StreamPagedSource(Stream stream, long start, int pageCount, ImageLoadOptions options)
            {
                _stream = stream;
                _start = start;
                PageCount = pageCount;
                _options = options;
            }

            public int PageCount { get; }

            public Bitmap DecodePage(int index)
            {
                lock (_gate)
                {
                    _stream.Position = _start; // ObjectDisposedException once the caller closed the stream
                    using (CodecValidation.Scope(_options.Limits))
                    using (Codecs.DecodePolicy.Enter(_options.Strict))
                    {
                        byte[] file = CodecValidation.ReadAll(_stream, "TIFF");
                        return Codecs.Tiff.TiffDocument.Open(file).DecodePage(index);
                    }
                }
            }
        }

        /// <summary>Brings every page to the decode size.</summary>
        private sealed class ResizingPagedSource : IPagedImageSource
        {
            private readonly IPagedImageSource _inner;
            private readonly ImageLoadOptions _options;

            public ResizingPagedSource(IPagedImageSource inner, ImageLoadOptions options)
            {
                _inner = inner;
                _options = options;
            }

            public int PageCount => _inner.PageCount;

            public Bitmap DecodePage(int index) => Resized(_inner.DecodePage(index), _options);
        }
    }
}
