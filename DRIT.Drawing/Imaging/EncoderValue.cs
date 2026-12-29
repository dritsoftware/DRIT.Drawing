namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Values of the encoder parameters, such as the compression of <see cref="Encoder.Compression"/> or the multi-frame
    /// flags of <see cref="Encoder.SaveFlag"/>. The members from <see cref="ColorTypeCMYK"/> to
    /// <see cref="FrameDimensionPage"/> carry the same numbers as their GDI+ counterparts; the members after them are
    /// DRIT.Drawing additions.
    /// </summary>
    public enum EncoderValue
    {
        /// <summary>CMYK colour type.</summary>
        ColorTypeCMYK = 0,
        /// <summary>YCCK colour type.</summary>
        ColorTypeYCCK = 1,
        /// <summary>LZW compression (TIFF).</summary>
        CompressionLZW = 2,
        /// <summary>CCITT Group 3 one-dimensional compression (TIFF); bilevel only.</summary>
        CompressionCCITT3 = 3,
        /// <summary>CCITT Group 4 compression (TIFF); bilevel only.</summary>
        CompressionCCITT4 = 4,
        /// <summary>Run-length compression; for TIFF this is PackBits.</summary>
        CompressionRle = 5,
        /// <summary>No compression.</summary>
        CompressionNone = 6,
        /// <summary>Interlaced scan.</summary>
        ScanMethodInterlaced = 7,
        /// <summary>Non-interlaced scan.</summary>
        ScanMethodNonInterlaced = 8,
        /// <summary>GIF 87a.</summary>
        VersionGif87 = 9,
        /// <summary>GIF 89a.</summary>
        VersionGif89 = 10,
        /// <summary>Progressive rendering.</summary>
        RenderProgressive = 11,
        /// <summary>Non-progressive rendering.</summary>
        RenderNonProgressive = 12,
        /// <summary>Rotate by 90 degrees.</summary>
        TransformRotate90 = 13,
        /// <summary>Rotate by 180 degrees.</summary>
        TransformRotate180 = 14,
        /// <summary>Rotate by 270 degrees.</summary>
        TransformRotate270 = 15,
        /// <summary>Flip horizontally.</summary>
        TransformFlipHorizontal = 16,
        /// <summary>Flip vertically.</summary>
        TransformFlipVertical = 17,
        /// <summary>The save call starts a multi-frame (multi-page) file.</summary>
        MultiFrame = 18,
        /// <summary>The save call adds the last frame and closes the file.</summary>
        LastFrame = 19,
        /// <summary>The save call closes the multi-frame file.</summary>
        Flush = 20,
        /// <summary>Time frame dimension.</summary>
        FrameDimensionTime = 21,
        /// <summary>Resolution frame dimension.</summary>
        FrameDimensionResolution = 22,
        /// <summary>The save call appends a page.</summary>
        FrameDimensionPage = 23,

        /// <summary>Deflate (zlib) compression (TIFF, "Adobe Deflate"). DRIT.Drawing addition.</summary>
        CompressionDeflate = 100,
        /// <summary>PackBits compression (TIFF). DRIT.Drawing addition; <see cref="CompressionRle"/> means the same for TIFF.</summary>
        CompressionPackBits = 101,
        /// <summary>CCITT Group 3 two-dimensional compression (TIFF, T4Options 1). DRIT.Drawing addition; <see cref="CompressionCCITT3"/> is the one-dimensional form.</summary>
        CompressionCCITT3TwoDimensional = 102,
        /// <summary>CCITT modified Huffman compression (TIFF compression 2). DRIT.Drawing addition.</summary>
        CompressionModifiedHuffman = 103,
        /// <summary>JPEG compression (TIFF compression 7); the quality comes from <see cref="Encoder.Quality"/>. DRIT.Drawing addition.</summary>
        CompressionJpeg = 104,
    }
}
