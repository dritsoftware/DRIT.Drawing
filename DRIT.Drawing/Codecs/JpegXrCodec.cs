using System;
using System.IO;
using DRIT.Drawing.Codecs.JpegXr;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// JPEG XR (ITU-T T.832, HD Photo, <c>.jxr</c>, <c>.wdp</c>, <c>.hdp</c>) reader. The decoder follows the specification:
    /// lossless and lossy coding, the three overlap modes, tiles, 4:4:4, 4:2:2, 4:2:0, grey, CMYK and N-component
    /// colour formats, 8, 16, signed 16/32 bit, half and single float samples, windowing, and alpha (interleaved or as a second
    /// codestream). Every sample is shown with 8 bits, like in the other readers; the orientation of the file is
    /// reported as the Exif orientation property and not applied. The file is read completely before it is decoded.
    /// </summary>
    internal sealed class JpegXrCodec : IImageCodec
    {
        public bool CanDecode(byte[] header) => JxrContainer.HasSignature(header);

        public Bitmap Decode(Stream stream)
        {
            byte[] file = CodecValidation.ReadAll(stream, "JPEG XR");
            Bitmap? bmp = null;
            JxrImage image = JxrImageDecoder.Decode(file, (width, height) =>
            {
                // the decoder writes the pixels where the bitmap keeps them
                bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                return bmp._stride == width * 4 ? bmp._pixels : null;
            });
            if (bmp == null || bmp.Width != image.Width || bmp.Height != image.Height)
                throw new InvalidDataException("The JPEG XR image does not match its bitmap.");
            if (!ReferenceEquals(image.Bgra, bmp._pixels))
                Buffer.BlockCopy(image.Bgra, 0, bmp._pixels, 0, Math.Min(image.Bgra.Length, bmp._pixels.Length));
            bmp._rawFormat = ImageFormat.JpegXr;
            if (image.DpiX > 0 && image.DpiY > 0 && image.DpiX < 1e6 && image.DpiY < 1e6)
            {
                bmp._dpiX = image.DpiX;
                bmp._dpiY = image.DpiY;
            }
            ReadProperties(file, image.Container, bmp);
            return bmp;
        }

        public void Encode(Bitmap bmp, Stream stream, EncoderParameters? parameters)
            => throw new NotSupportedException("JPEG XR images can be read but not saved.");

        /// <summary>The orientation, the ICC profile, XMP and IPTC blocks and the Exif data of the file; damaged items are skipped.</summary>
        private static void ReadProperties(byte[] file, JxrContainer container, Bitmap bmp)
        {
            int orientation = container.SpatialTransform;
            // SPATIAL_XFRM 0..7 correspond to the TIFF/Exif orientations 1, 4, 2, 3, 6, 7, 5 and 8
            int[] exif = { 1, 4, 2, 3, 6, 7, 5, 8 };
            if (orientation > 0 && orientation < 8)
                ImageMetadata.Add(bmp, ImageMetadata.OrientationItem(exif[orientation]));

            uint ifdOffset = (uint)(file[4] | (file[5] << 8) | (file[6] << 16) | (file[7] << 24));
            try
            {
                ExifTags.Read(file, 0, bmp, tiffFile: true, ifdOffset: (int)ifdOffset);
                bmp._metadata = MetadataReader.FromTiff(file, true, false, ifdOffset);
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException || ex is InvalidDataException)
            {
                // metadata never decides whether the picture can be read
            }

            Add(container, bmp, ImageMetadata.IccProfile, ImageMetadata.TypeUndefined, 128);
            Add(container, bmp, ImageMetadata.Xmp, ImageMetadata.TypeByte, 1);
            Add(container, bmp, ImageMetadata.Iptc, ImageMetadata.TypeUndefined, 1);
        }

        private static void Add(JxrContainer container, Bitmap bmp, int tag, short type, int minLength)
        {
            if (!container.Entries.TryGetValue((ushort)tag, out JxrContainer.Entry entry))
                return;
            byte[]? value = container.GetBytes(entry);
            if (value != null && value.Length >= minLength && value.Length <= 16 * 1024 * 1024)
                ImageMetadata.Add(bmp, ImageMetadata.Item(tag, type, value));
        }
    }
}
