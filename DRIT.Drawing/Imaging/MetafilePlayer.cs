using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Rendering.Gdi;
using DRIT.Drawing.Vector;

namespace DRIT.Drawing.Imaging
{
    /// <summary>How a metafile is played: what Windows does, or what Microsoft Office does with a picture.</summary>
    public enum MetafilePlaybackProfile
    {
        /// <summary>The behaviour of the Windows player (the default): a pen of no width is one pixel of the output.</summary>
        Gdi = 0,

        /// <summary>
        /// What PowerPoint was measured to do when it draws a picture: no pen is thinner than 0.14 pt of the picture at its own size (a pen of no width included),
        /// an EMF with EMF+ records draws a pen of no width one device pixel wide, a pixel record is a square of 0.70866 pt, and a placeable header that
        /// is a placeholder (less than two points across) is ignored in favour of the window that the records state.
        /// </summary>
        Office = 1,
    }

    /// <summary>The limits that stop a hostile or broken metafile from using up a machine.</summary>
    public sealed class MetafilePlaybackLimits
    {
        /// <summary>The most bytes read from a stream. The default is 256 MiB.</summary>
        public long MaxInputBytes { get; set; } = 256L * 1024 * 1024;

        /// <summary>The most records played; the rest is cut off and the diagnostics say so. The default is 5,000,000.</summary>
        public int MaxRecords { get; set; } = 5_000_000;

        /// <summary>The most nested SAVEDC levels; deeper ones are ignored and noted. The default is 1,024.</summary>
        public int MaxSavedLevels { get; set; } = 1024;
    }

    /// <summary>Options of <see cref="MetafilePlayer"/>.</summary>
    public sealed class MetafilePlaybackOptions
    {
        /// <summary>The behaviour to follow; <see cref="MetafilePlaybackProfile.Gdi"/> by default.</summary>
        public MetafilePlaybackProfile Profile { get; set; } = MetafilePlaybackProfile.Gdi;

        /// <summary>The width of the scene in pixels (96 to the inch); 0 takes the size of the picture at its own size. With only one of the two set, the aspect ratio is kept.</summary>
        public double TargetWidth { get; set; }

        /// <summary>The height of the scene in pixels (96 to the inch); 0 takes the size of the picture at its own size.</summary>
        public double TargetHeight { get; set; }

        /// <summary>
        /// The width, in pixels of the scene, of a pen of no width (and the least a pen is drawn with). Null takes the profile's own: one pixel for
        /// <see cref="MetafilePlaybackProfile.Gdi"/>, 0.14 pt of the picture at its own size for <see cref="MetafilePlaybackProfile.Office"/>.
        /// </summary>
        public double? HairlineWidth { get; set; }

        /// <summary>The limits; the defaults are safe for input of unknown origin.</summary>
        public MetafilePlaybackLimits Limits { get; set; } = new MetafilePlaybackLimits();
    }

    /// <summary>One thing that a player did not play exactly, with how often.</summary>
    public sealed class MetafileDiagnostic
    {
        internal MetafileDiagnostic(string code, int count, string description)
        {
            Code = code;
            Count = count;
            Description = description;
        }

        /// <summary>A stable name, such as <c>RasterOperationApproximated</c>.</summary>
        public string Code { get; }

        /// <summary>How many records it was noted for.</summary>
        public int Count { get; }

        /// <summary>What it means.</summary>
        public string Description { get; }
    }

    /// <summary>The scene that a metafile played into, and what the player could not play exactly.</summary>
    public sealed class MetafilePlaybackResult
    {
        internal MetafilePlaybackResult(VectorScene scene, SizeF nativeSize, IReadOnlyList<MetafileDiagnostic> diagnostics)
        {
            Scene = scene;
            NativeSize = nativeSize;
            Diagnostics = diagnostics;
        }

        /// <summary>The recorded drawing: paths, strings and images in the pixels of the scene. Text arrives as <c>DrawStringCommand</c>, not as glyphs.</summary>
        public VectorScene Scene { get; }

        /// <summary>The size of the picture at its own size, in pixels of 96 to the inch.</summary>
        public SizeF NativeSize { get; }

        /// <summary>What was approximated or not played, in the order it was first met; empty when everything was played as the records say.</summary>
        public IReadOnlyList<MetafileDiagnostic> Diagnostics { get; }
    }

    /// <summary>
    /// Plays a Windows metafile (EMF, or WMF with or without a placeable header) into a <see cref="VectorScene"/>: the records of a device context
    /// (map modes, window and viewport, world transform, objects, clips) become paths, strings and images that any writer of the library can take.
    /// </summary>
    /// <remarks>
    /// Experimental: the surface may change before it is declared stable. The EMF+ records of a dual file are played when every record and object is understood, else its EMF records are. A raster operation that
    /// needs the destination, a mask blit, and flood fills are approximated or left out, and the diagnostics say which.
    /// </remarks>
    public static class MetafilePlayer
    {
        private static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>
        {
            ["BitmapNotDecoded"] = "A bitmap of the metafile could not be decoded and was left out.",
            ["ConstantAlphaIgnored"] = "An alpha blend with a constant alpha below 255 was drawn opaque.",
            ["DeviceBitmapNotPlayed"] = "A bitmap that is a handle to a device bitmap (not a DIB) cannot be played.",
            ["CompositingModeApproximated"] = "A source-copy compositing mode was drawn as a blend (source over).",
            ["CustomLineCapNotPlayed"] = "A custom line cap (an arrow or other shape on the end of a line) was not drawn.",
            ["EmfPlusFallbackToEmf"] = "The EMF+ records could not all be played, so the picture was drawn from the EMF records of the same file (an EMF+ dual file).",
            ["EmfPlusNestingLimitReached"] = "A metafile inside a metafile inside a metafile ... was cut off at the nesting limit.",
            ["EmfPlusNotPlayed"] = "The EMF+ records of the file could not be played.",
            ["EmfPlusObjectDamaged"] = "An EMF+ object (brush, pen, path, image, ...) could not be read; what uses it was not drawn.",
            ["EmfPlusObjectNotPlayed"] = "An EMF+ object of a kind that is not played was ignored.",
            ["EmfPlusRecordInvalid"] = "An EMF+ record is damaged (its size or a count does not fit its data) and was skipped.",
            ["EmfPlusRecordNotPlayed"] = "An EMF+ record of a kind that is not played (terminal-services records, multi-format sections, serializable objects) was ignored.",
            ["FloodFillNotPlayed"] = "A flood fill needs the pixels of the surface and was not played.",
            ["GlyphIndexTextNotPlayed"] = "Text given as glyph indices of a font was not played.",
            ["GradientApproximatedByAverageColor"] = "A gradient fill was drawn in the average colour of its vertices.",
            ["MaskedBitmapNotPlayed"] = "A masked or parallelogram bitmap blit was not played.",
            ["NestedMetafileApproximated"] = "A metafile drawn into a parallelogram (three points) was drawn into the box of the points.",
            ["PatternBrushApproximated"] = "A pattern brush that is not a monochrome bitmap was drawn in grey.",
            ["RasterOperationApproximated"] = "A raster operation that depends on the destination was approximated.",
            ["RecordLimitReached"] = "The metafile has more records than the limit; the rest was not played.",
            ["VerticalTextApproximated"] = "Vertical text (a driver string with the vertical option) was drawn horizontally.",
            ["RightToLeftLayoutIgnored"] = "A right-to-left layout (mirroring) was ignored.",
            ["SaveDepthLimitReached"] = "More nested SAVEDC levels than the limit were ignored.",
            ["WidenPathNotPlayed"] = "A path was not widened by the pen.",
        };

        /// <summary>Plays the metafile in the bytes.</summary>
        /// <exception cref="InvalidDataException">The bytes are not a metafile or exceed <see cref="MetafilePlaybackLimits.MaxInputBytes"/>.</exception>
        public static MetafilePlaybackResult Play(byte[] metafile, MetafilePlaybackOptions? options = null)
        {
            if (metafile == null) throw new ArgumentNullException(nameof(metafile));
            options ??= new MetafilePlaybackOptions();
            if (metafile.LongLength > options.Limits.MaxInputBytes) throw new InvalidDataException("The metafile is larger than the limit of the playback options.");
            Metafile picture;
            try
            {
                picture = new Metafile(new MemoryStream(metafile, writable: false));
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException || ex is OverflowException)
            {
                throw new InvalidDataException("The bytes are not a metafile that can be read.", ex);
            }

            using (picture) return Play(picture, options);
        }

        /// <summary>Plays the metafile in the stream (read to its end, up to <see cref="MetafilePlaybackLimits.MaxInputBytes"/>).</summary>
        public static MetafilePlaybackResult Play(Stream metafile, MetafilePlaybackOptions? options = null)
        {
            if (metafile == null) throw new ArgumentNullException(nameof(metafile));
            options ??= new MetafilePlaybackOptions();
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = metafile.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > options.Limits.MaxInputBytes) throw new InvalidDataException("The metafile is larger than the limit of the playback options.");
                buffer.Write(chunk, 0, read);
            }

            return Play(buffer.ToArray(), options);
        }

        /// <summary>Plays a loaded metafile.</summary>
        public static MetafilePlaybackResult Play(Metafile metafile, MetafilePlaybackOptions? options = null)
        {
            if (metafile == null) throw new ArgumentNullException(nameof(metafile));
            options ??= new MetafilePlaybackOptions();

            Rectangle bounds = metafile.PictureBounds(options.Profile == MetafilePlaybackProfile.Office);
            SizeF native = metafile.NativeSize(bounds);
            float nativeW = Math.Max(1f, native.Width), nativeH = Math.Max(1f, native.Height);

            double width = options.TargetWidth, height = options.TargetHeight;
            if (width <= 0 && height <= 0) { width = nativeW; height = nativeH; }
            else if (width <= 0) width = height * nativeW / nativeH;
            else if (height <= 0) height = width * nativeH / nativeW;
            if (width > 65536 || height > 65536 || double.IsNaN(width) || double.IsNaN(height)) throw new ArgumentOutOfRangeException(nameof(options), "The target size must be at most 65,536 pixels.");
            width = Math.Max(1, width); height = Math.Max(1, height);

            var log = new PlaybackLog();
            var scene = new VectorScene { Width = (int)Math.Ceiling(width), Height = (int)Math.Ceiling(height) };
            using (var surface = new RecordingGraphics(scene, scene.Width, scene.Height))
                metafile.PlayInto(surface, new RectangleF(0, 0, (float)width, (float)height), PlaybackFor(options, width / nativeW, height / nativeH), log, bounds);

            var diagnostics = new List<MetafileDiagnostic>();
            foreach (string code in log.Codes)
                diagnostics.Add(new MetafileDiagnostic(code, log.Count(code), Descriptions.TryGetValue(code, out string? text) ? text : code));
            return new MetafilePlaybackResult(scene, new SizeF(nativeW, nativeH), diagnostics);
        }

        private static PlaybackOptions PlaybackFor(MetafilePlaybackOptions options, double scaleX, double scaleY)
        {
            var limits = options.Limits ?? new MetafilePlaybackLimits();
            var result = new PlaybackOptions { MaxRecords = Math.Max(1, limits.MaxRecords), MaxSavedLevels = Math.Max(0, limits.MaxSavedLevels) };
            double scale = (scaleX + scaleY) / 2;
            if (options.Profile == MetafilePlaybackProfile.Office)
            {
                const double pxPerPoint = 96.0 / 72.0;
                result.HairlineOutputPixels = options.HairlineWidth ?? 0.14 * pxPerPoint * scale;
                result.SetPixelOutputPixels = 0.70866 * pxPerPoint * scale;
                result.EmfPlusMinPenOutputPixels = result.HairlineOutputPixels;
                result.UnitPensAreCosmetic = false;
                result.EmfPlusHairlineIsDevicePixel = options.HairlineWidth == null;
            }
            else
            {
                result.HairlineOutputPixels = options.HairlineWidth ?? 1.0;
            }

            return result;
        }
    }
}
