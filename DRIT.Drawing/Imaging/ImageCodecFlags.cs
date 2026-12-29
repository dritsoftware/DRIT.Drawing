using System;

namespace DRIT.Drawing.Imaging
{
    /// <summary>Provides attributes of an image codec.</summary>
    [Flags]
    public enum ImageCodecFlags
    {
        /// <summary>The codec supports encoding (saving).</summary>
        Encoder = 0x00000001,
        /// <summary>The codec supports decoding (reading).</summary>
        Decoder = 0x00000002,
        /// <summary>The codec supports raster images (bitmaps).</summary>
        SupportBitmap = 0x00000004,
        /// <summary>The codec supports vector images (metafiles).</summary>
        SupportVector = 0x00000008,
        /// <summary>The encoder requires a seekable output stream.</summary>
        SeekableEncode = 0x00000010,
        /// <summary>The decoder has blocking behavior during the decoding process.</summary>
        BlockingDecode = 0x00000020,
        /// <summary>The codec is built into the library.</summary>
        Builtin = 0x00010000,
        /// <summary>Not used.</summary>
        System = 0x00020000,
        /// <summary>Not used.</summary>
        User = 0x00040000,
    }
}
