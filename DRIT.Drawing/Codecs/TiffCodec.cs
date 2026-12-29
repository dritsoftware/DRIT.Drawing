using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs.Tiff;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// TIFF codec. Decodes classic TIFF and BigTIFF (either byte order) with every page (<see cref="FrameDimension.Page"/>), the usual
    /// compressions (none, CCITT modified Huffman, Group 3, Group 4, LZW, JPEG, Deflate, PackBits) and colour models
    /// (bilevel, grey, RGB, palette, CMYK, YCbCr in JPEG) and sample types (unsigned and signed integers, floating point, shown as
    /// 8-bit levels); see <see cref="TiffPageDecoder"/> and <see cref="TiffSamples"/>. Layouts it cannot interpret
    /// are reported with <see cref="NotSupportedException"/> instead of being misread. Encodes little-endian TIFF: RGB, RGBA,
    /// grey, bilevel or palette (and 16 bits a channel when the bitmap has them), uncompressed or LZW / Deflate / PackBits, and
    /// CCITT Group 3 / Group 4 for bilevel pages and JPEG for colour, in strips or tiles, one page or several.
    /// </summary>
    internal sealed class TiffCodec : IImageCodec
    {
        public bool CanDecode(byte[] header)
            => header.Length >= 4
            && ((header[0] == 0x49 && header[1] == 0x49 && (header[2] == 0x2A || header[2] == 0x2B) && header[3] == 0x00) // LE: 42 TIFF, 43 BigTIFF
             || (header[0] == 0x4D && header[1] == 0x4D && header[2] == 0x00 && (header[3] == 0x2A || header[3] == 0x2B))); // BE

        // ─── Decode ──────────────────────────────────────────────────────────────

        /// <summary>Decodes the first page; the others are decoded when selected.</summary>
        public Bitmap Decode(Stream stream)
        {
            byte[] file = CodecValidation.ReadAll(stream, "TIFF");
            TiffDocument document = TiffDocument.Open(file);
            Bitmap first = document.DecodePage(0);
            if (document.PageCount > 1)
                first.AttachPages(document);
            return first;
        }

        // ─── Encode ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Writes the bitmap's active frame. Without parameters the result is uncompressed little-endian RGB (RGBA when the
        /// bitmap has alpha). <see cref="Encoder.Compression"/>, <see cref="Encoder.ColorDepth"/> and, for several pages,
        /// <see cref="Encoder.SaveFlag"/> select the rest; see <see cref="TiffEncoder"/>.
        /// </summary>
        public void Encode(Bitmap bmp, Stream stream, EncoderParameters? parameters)
        {
            TiffEncodeOptions options = TiffEncodeOptions.Parse(parameters);
            bool multiPage = options.SaveFlag == (int)EncoderValue.MultiFrame;
            var session = new TiffWriteSession(stream, multiPage);
            session.AddPage(bmp, options);
            if (multiPage)
                bmp._tiffSession = session;
            else
                bmp._tiffSession = null;
        }
    }
}
