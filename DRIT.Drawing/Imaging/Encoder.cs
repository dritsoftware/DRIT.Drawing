using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Identifies an image encoder parameter category.
    /// </summary>
    public sealed class Encoder
    {
        /// <summary>
        /// Gets the GUID of this encoder.
        /// </summary>
        public Guid Guid { get; }

        /// <summary>Initializes an encoder for the given parameter category GUID.</summary>
        /// <param name="guid">The GUID that identifies the category.</param>
        public Encoder(Guid guid) { Guid = guid; }

        private Encoder(string guid) { Guid = new Guid(guid); }

        /// <summary>
        /// Gets the compression encoder.
        /// </summary>
        public static readonly Encoder Compression      = new Encoder("e09d739d-ccd4-44ee-8eba-3fbf8be4fc58");

        /// <summary>
        /// Gets the color depth encoder.
        /// </summary>
        public static readonly Encoder ColorDepth       = new Encoder("66087055-ad66-4c7c-9a18-38a2310b8337");

        /// <summary>
        /// Gets the scan method encoder.
        /// </summary>
        public static readonly Encoder ScanMethod       = new Encoder("3a4e2661-3109-4e56-8536-42c156e7dcfa");

        /// <summary>
        /// Gets the version encoder.
        /// </summary>
        public static readonly Encoder Version          = new Encoder("24d18c76-814a-41a4-bf53-1c219cccf797");

        /// <summary>
        /// Gets the render method encoder.
        /// </summary>
        public static readonly Encoder RenderMethod     = new Encoder("6d42c53a-229a-4825-8bb7-5c99e2b9a8b8");

        /// <summary>
        /// Gets the quality encoder.
        /// </summary>
        public static readonly Encoder Quality          = new Encoder("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb");

        /// <summary>
        /// Gets the transformation encoder: a <see cref="EncoderValue"/> of <c>TransformRotate90</c>, <c>TransformRotate180</c>, <c>TransformRotate270</c>,
        /// <c>TransformFlipHorizontal</c> or <c>TransformFlipVertical</c> turns the pixels of the picture before it is written, in every format. The turn is made on the
        /// pixels and the file is encoded afresh, so a JPEG is not rotated losslessly as GDI+ does it; the Exif orientation item is left as it is.
        /// </summary>
        public static readonly Encoder Transformation   = new Encoder("8d0eb2d1-a58e-4ea8-aa14-108074b7b6f9");

        /// <summary>
        /// Gets the luminance table encoder.
        /// </summary>
        public static readonly Encoder LuminanceTable   = new Encoder("edb33bce-0266-4a77-b904-27216099e717");

        /// <summary>
        /// Gets the chrominance table encoder.
        /// </summary>
        public static readonly Encoder ChrominanceTable = new Encoder("f2e455dc-09b3-4316-8260-676ada32481c");

        /// <summary>
        /// Gets the save flag encoder.
        /// </summary>
        public static readonly Encoder SaveFlag         = new Encoder("292266fc-ac40-47bf-8cfc-a85b89a655de");

        /// <summary>Gets an encoder for the colour space parameter.</summary>
        public static readonly Encoder ColorSpace       = new Encoder("ae7a62a0-ee2c-49d8-9d07-1ba8a927596e");

        /// <summary>Gets an encoder for the image items parameter.</summary>
        public static readonly Encoder ImageItems       = new Encoder("63875e13-1f1d-45ab-9195-a29b6066a650");

        /// <summary>Gets an encoder for the save-as-CMYK parameter.</summary>
        public static readonly Encoder SaveAsCmyk       = new Encoder("a219bbc9-0a9d-4005-a3ee-3a421b8bb06c");

        /// <summary>
        /// Gets the tile size encoder (DRIT.Drawing addition, TIFF): the edge of the square tiles in pixels, a multiple of 16
        /// from 16 to 32768. Without it, TIFF pages are written in strips. An edge tile that reaches past the picture is padded with zero bytes (a JPEG tile repeats the edge pixels).
        /// </summary>
        public static readonly Encoder TileSize         = new Encoder("d6f5b1e4-3c0a-4b6e-9c52-7a8f1e2d4b90");

        /// <summary>
        /// Gets the background colour encoder (DRIT.Drawing addition, JPEG): the colour, as an ARGB value of
        /// <see cref="Colors.Color.ToArgb"/> (its own alpha is ignored), that a picture with transparent or translucent
        /// pixels is composited onto before it is written, because a JPEG has no alpha channel. Without it the alpha channel
        /// is dropped and the colour of every pixel is written as it is, which is what System.Drawing does.
        /// </summary>
        public static readonly Encoder Background       = new Encoder("5b1e3c7a-8f24-4d6b-a0c9-3e72d8b14f65");

        /// <summary>
        /// Gets the rows-per-strip encoder (DRIT.Drawing addition, TIFF): the number of rows in each strip, 1 or more (a value
        /// above the height of the picture gives one strip). Without it an uncompressed page is one strip and a compressed page
        /// is cut into strips of about 8 KB before compression (libtiff's default), which makes flat pictures larger than they
        /// need to be; a taller strip compresses better and costs the reader more memory per strip. A JPEG page needs a multiple of
        /// 8. It cannot be combined with <see cref="TileSize"/>.
        /// </summary>
        public static readonly Encoder RowsPerStrip     = new Encoder("8a3c5e17-2b94-4d60-b7f1-c4e09a6d3258");

        /// <summary>
        /// Gets the predictor encoder (DRIT.Drawing addition, TIFF): 1 writes the samples as they are, 2 writes each sample as its
        /// difference from the one to its left before LZW or Deflate compression (the horizontal predictor, tag 317). Without it
        /// the predictor is used for LZW and Deflate pages of grey, RGB, RGBA and 16-bit data, and not for palette and bilevel
        /// pages; it helps photographs and gradients and costs a little on flat colour. Value 2 needs LZW or Deflate and a
        /// page that is not bilevel.
        /// </summary>
        public static readonly Encoder Predictor        = new Encoder("e2b7d4a9-61f3-4c85-8a0e-5d19f7c32b64");

        /// <summary>
        /// Gets the compression level encoder (DRIT.Drawing addition, PNG and TIFF Deflate): a value from 0 (the deflate data is stored) through 1
        /// (fastest) and 6 (zlib's default) to 9 (smallest, slowest). Without it a picture of up to about a million pixels is
        /// tried in more than one way and its best candidate is deflated at 9, and a larger picture is deflated at 6. The bytes
        /// are the same on every .NET runtime for the same level. For a TIFF page with Deflate compression the default is 6 and the level
        /// has the same meaning; other TIFF compressions ignore it.
        /// </summary>
        public static readonly Encoder CompressionLevel = new Encoder("c47a9e12-5d83-4f0b-b6a1-2e9d70c85f13");
    }
}
