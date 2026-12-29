using System;
using System.Collections.Generic;
using System.Linq;

namespace DRIT.Drawing.Imaging
{
    /// <summary>
    /// Describes an image codec: the format it handles, its MIME type, file name extensions and signature.
    /// Used to pick the encoder for <c>Image.Save(stream, ImageCodecInfo, EncoderParameters)</c>-style code, as in System.Drawing.
    /// </summary>
    /// <remarks>
    /// <see cref="GetImageEncoders"/> and <see cref="GetImageDecoders"/> list the codecs DRIT.Drawing really has:
    /// the eight decoders of System.Drawing (BMP, JPEG, GIF, EMF, WMF, TIFF, PNG, ICO, in that order) and, after them, the
    /// decoder that DRIT.Drawing adds (JPEG XR), and five encoders (BMP, JPEG, GIF, TIFF, PNG). The class identifiers
    /// (<see cref="Clsid"/>) are those of the GDI+ built-in codecs; JPEG XR, which GDI+ does not have, has one of its own.
    /// The ICO decoder cannot be used to save: <see cref="Icon.Save(System.IO.Stream)"/> writes an icon.
    /// </remarks>
    public sealed class ImageCodecInfo
    {
        /// <summary>Gets or sets a <see cref="Guid"/> that identifies the codec.</summary>
        public Guid Clsid { get; set; }

        /// <summary>Gets or sets a <see cref="Guid"/> that identifies the codec's format (see <see cref="ImageFormat.Guid"/>).</summary>
        public Guid FormatID { get; set; }

        /// <summary>Gets or sets a string that contains the codec's name.</summary>
        public string? CodecName { get; set; }

        /// <summary>Gets or sets a string that contains the path of the codec's DLL; always <c>null</c> for the built-in codecs.</summary>
        public string? DllName { get; set; }

        /// <summary>Gets or sets a string that describes the codec's format.</summary>
        public string? FormatDescription { get; set; }

        /// <summary>Gets or sets a string that contains the file name extensions used with the codec, separated by semicolons (for example <c>*.JPG;*.JPEG</c>).</summary>
        public string? FilenameExtension { get; set; }

        /// <summary>Gets or sets a string that contains the codec's multipurpose Internet mail extension (MIME) type.</summary>
        public string? MimeType { get; set; }

        /// <summary>Gets or sets flags that describe the codec's capabilities.</summary>
        public ImageCodecFlags Flags { get; set; }

        /// <summary>Gets or sets the version number of the codec.</summary>
        public int Version { get; set; }

        /// <summary>Gets or sets the signature byte patterns that identify a file of the codec's format.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819:Properties should not return arrays")]
        public byte[][]? SignaturePatterns { get; set; }

        /// <summary>Gets or sets the masks that are applied (bitwise AND) to the file's bytes before they are compared with <see cref="SignaturePatterns"/>.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819:Properties should not return arrays")]
        public byte[][]? SignatureMasks { get; set; }

        /// <summary>Returns the codecs that can save images.</summary>
        /// <returns>A new array on every call.</returns>
        public static ImageCodecInfo[] GetImageEncoders()
            => Build(encoders: true).ToArray();

        /// <summary>Returns the codecs that can read images.</summary>
        /// <returns>A new array on every call.</returns>
        public static ImageCodecInfo[] GetImageDecoders()
            => Build(encoders: false).ToArray();

        private const ImageCodecFlags Raster = ImageCodecFlags.Encoder | ImageCodecFlags.Decoder | ImageCodecFlags.SupportBitmap | ImageCodecFlags.Builtin;
        private const ImageCodecFlags DecodeOnly = ImageCodecFlags.Decoder | ImageCodecFlags.SupportBitmap | ImageCodecFlags.Builtin;

        private static IEnumerable<ImageCodecInfo> Build(bool encoders)
        {
            yield return Make("557cf400-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Bmp, "Built-in BMP Codec", "BMP", "*.BMP;*.DIB;*.RLE", "image/bmp", Raster,
                new[] { new byte[] { 0x42, 0x4D } }, new[] { new byte[] { 0xFF, 0xFF } });
            yield return Make("557cf401-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Jpeg, "Built-in JPEG Codec", "JPEG", "*.JPG;*.JPEG;*.JPE;*.JFIF", "image/jpeg", Raster,
                new[] { new byte[] { 0xFF, 0xD8 } }, new[] { new byte[] { 0xFF, 0xFF } });
            yield return Make("557cf402-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Gif, "Built-in GIF Codec", "GIF", "*.GIF", "image/gif", Raster,
                new[] { new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, new byte[] { 0x47, 0x49, 0x46, 0x38, 0x37, 0x61 } },
                new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF } });
            if (!encoders)
            {
                var emfPattern = new byte[44];
                emfPattern[40] = 0x20; emfPattern[41] = 0x45; emfPattern[42] = 0x4D; emfPattern[43] = 0x46;
                var emfMask = new byte[44];
                emfMask[40] = emfMask[41] = emfMask[42] = emfMask[43] = 0xFF;
                yield return Make("557cf403-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Emf, "Built-in EMF Codec", "EMF", "*.EMF", "image/x-emf", DecodeOnly,
                    new[] { emfPattern }, new[] { emfMask });
                yield return Make("557cf404-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Wmf, "Built-in WMF Codec", "WMF", "*.WMF", "image/x-wmf", DecodeOnly,
                    new[] { new byte[] { 0xD7, 0xCD, 0xC6, 0x9A } }, new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF } });
            }
            yield return Make("557cf405-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Tiff, "Built-in TIFF Codec", "TIFF", "*.TIF;*.TIFF", "image/tiff", Raster,
                new[] { new byte[] { 0x49, 0x49 }, new byte[] { 0x4D, 0x4D } }, new[] { new byte[] { 0xFF, 0xFF }, new byte[] { 0xFF, 0xFF } });
            yield return Make("557cf406-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Png, "Built-in PNG Codec", "PNG", "*.PNG", "image/png", Raster,
                new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } }, new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF } });
            if (!encoders)
            {
                yield return Make("557cf407-1a04-11d3-9a73-0000f81ef32e", ImageFormat.Icon, "Built-in ICO Codec", "ICO", "*.ICO", "image/x-icon", DecodeOnly,
                    new[] { new byte[] { 0x00, 0x00, 0x01, 0x00 } }, new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF } });
                // not in System.Drawing: HD Photo / JPEG XR files start with "II", 0xBC and a version byte of 0 or 1
                yield return Make("b4a6f8c2-7d31-4c52-9e0a-5d2c7f1a3b64", ImageFormat.JpegXr, "Built-in JPEG XR Codec", "JPEG XR", "*.JXR;*.WDP;*.HDP", "image/vnd.ms-photo", DecodeOnly,
                    new[] { new byte[] { 0x49, 0x49, 0xBC, 0x00 }, new byte[] { 0x49, 0x49, 0xBC, 0x01 } },
                    new[] { new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF } });
            }
        }

        private static ImageCodecInfo Make(string clsid, ImageFormat format, string codecName, string description, string extensions,
            string mime, ImageCodecFlags flags, byte[][] patterns, byte[][] masks)
            => new ImageCodecInfo
            {
                Clsid = new Guid(clsid),
                FormatID = format.Guid,
                CodecName = codecName,
                DllName = null,
                FormatDescription = description,
                FilenameExtension = extensions,
                MimeType = mime,
                Flags = flags,
                Version = 1,
                SignaturePatterns = patterns,
                SignatureMasks = masks,
            };
    }
}
