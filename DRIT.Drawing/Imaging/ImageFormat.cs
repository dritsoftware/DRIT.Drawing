using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Identifies an image codec (format).
    /// </summary>
    public sealed class ImageFormat
    {
        /// <summary>
        /// Gets the GUID of this image format.
        /// </summary>
        public Guid Guid { get; }

        /// <summary>
        /// Gets the name of this image format.
        /// </summary>
        public string Name { get; }

        private ImageFormat(string name, string guid)
        {
            Name = name;
            Guid = new Guid(guid);
        }

        /// <summary>
        /// Initializes a new <see cref="ImageFormat"/> with the specified GUID. A GUID of one of the known formats
        /// gives an object that is equal to that format.
        /// </summary>
        /// <param name="guid">The GUID that specifies the format.</param>
        public ImageFormat(Guid guid)
        {
            Guid = guid;
            Name = NameOf(guid) ?? guid.ToString();
        }

        private static string? NameOf(Guid guid)
        {
            foreach (ImageFormat known in new[] { Bmp, Emf, Exif, Gif, Heif, Icon, Jpeg, JpegXr, MemoryBmp, Png, Tiff, Webp, Wmf, Svg })
            {
                if (known.Guid == guid)
                    return known.Name;
            }
            return null;
        }

        // ── Known formats ────────────────────────────────────────────────────────

        /// <summary>
        /// Gets the Windows Bitmap (BMP) image format.
        /// </summary>
        public static ImageFormat Bmp { get; } = new ImageFormat("Bmp", "b96b3cab-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Windows Enhanced Metafile (EMF) image format.
        /// </summary>
        public static ImageFormat Emf { get; } = new ImageFormat("Emf", "b96b3cac-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Windows Metafile (WMF) image format.
        /// </summary>
        public static ImageFormat Wmf { get; } = new ImageFormat("Wmf", "b96b3cad-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Joint Photographic Experts Group (JPEG) image format.
        /// </summary>
        public static ImageFormat Jpeg { get; } = new ImageFormat("Jpeg", "b96b3cae-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Portable Network Graphics (PNG) image format.
        /// </summary>
        public static ImageFormat Png { get; } = new ImageFormat("Png", "b96b3caf-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Graphics Interchange Format (GIF) image format.
        /// </summary>
        public static ImageFormat Gif { get; } = new ImageFormat("Gif", "b96b3cb0-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Tagged Image File Format (TIFF) image format.
        /// </summary>
        public static ImageFormat Tiff { get; } = new ImageFormat("Tiff", "b96b3cb1-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Windows Icon (ICO) image format.
        /// </summary>
        public static ImageFormat Icon { get; } = new ImageFormat("Icon", "b96b3cb5-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the Scalable Vector Graphics (SVG) image format.
        /// </summary>
        public static ImageFormat Svg { get; } = new ImageFormat("Svg", "a6b1c000-0000-0000-0000-0000000000a6");

        /// <summary>
        /// Gets the Exchangeable Image File (Exif) format. Images cannot be saved in it.
        /// </summary>
        public static ImageFormat Exif { get; } = new ImageFormat("Exif", "b96b3cb2-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the High Efficiency Image File (HEIF) format. Images can be neither read nor saved in it.
        /// </summary>
        public static ImageFormat Heif { get; } = new ImageFormat("Heif", "b96b3cb6-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the WebP format. Images can be neither read nor saved in it.
        /// </summary>
        public static ImageFormat Webp { get; } = new ImageFormat("Webp", "b96b3cb7-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Gets the JPEG XR (ITU-T T.832, HD Photo) format. Images can be read but not saved in it.
        /// </summary>
        public static ImageFormat JpegXr { get; } = new ImageFormat("JpegXr", "57a37caa-367a-4540-916b-f183c5093a4b");

        /// <summary>
        /// Gets the memory bitmap image format.
        /// </summary>
        public static ImageFormat MemoryBmp { get; } = new ImageFormat("MemoryBMP", "b96b3caa-0728-11d3-9d7b-0000f81ef32e");

        /// <summary>
        /// Returns a string representation of this image format.
        /// </summary>
        /// <returns>The name of a known format such as "Png" ("MemoryBMP" for the memory bitmap); otherwise <c>[ImageFormat: guid]</c>.</returns>
        public override string ToString() => NameOf(Guid) ?? $"[ImageFormat: {Guid}]";

        /// <summary>
        /// Determines whether this image format is equal to another object.
        /// </summary>
        /// <param name="obj">The object to compare.</param>
        /// <returns><c>true</c> if the formats are equal; otherwise, <c>false</c>.</returns>
        public override bool   Equals(object? obj) => obj is ImageFormat f && f.Guid == Guid;

        /// <summary>
        /// Returns the hash code for this image format.
        /// </summary>
        /// <returns>The hash code.</returns>
        public override int    GetHashCode() => Guid.GetHashCode();
    }
}
