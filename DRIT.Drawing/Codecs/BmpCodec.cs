using System;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>BMP / DIB codec (native, no third-party library).</summary>
    internal sealed class BmpCodec : IImageCodec
    {
        public bool CanDecode(byte[] header)
            => header.Length >= 2 && header[0] == (byte)'B' && header[1] == (byte)'M';

        public Bitmap Decode(Stream stream)
        {
            byte[] file = ReadAll(stream);
            if (file.Length < 14)
                throw new InvalidDataException("BMP file header is truncated.");
            if (file[0] != (byte)'B' || file[1] != (byte)'M')
                throw new InvalidDataException("BMP signature is invalid.");

            uint declaredFileSize = ReadUInt32(file, 2, "file size");
            uint pixelOffsetValue = ReadUInt32(file, 10, "pixel offset");
            int pixelOffset = CheckedInt(pixelOffsetValue, "pixel offset");
            uint headerSize = ReadUInt32(file, 14, "DIB header size");
            // 12: the OS/2 1.x core header (16-bit sizes, three-byte palette entries); 16 and 64: the OS/2 2.x headers; 40 and larger: Windows.
            bool core = headerSize == 12;
            if (headerSize != 12 && headerSize != 16 && headerSize < 40)
                throw new InvalidDataException($"Unsupported BMP DIB header size {headerSize}.");
            // The sizes that exist are 12, 16, 40, 52, 56, 64, 108 and 124. Readers accept any larger size (the extra bytes are
            // skipped), so only strict conformance refuses the others.
            if (DecodePolicy.Strict && headerSize != 12 && headerSize != 16 && headerSize != 40 && headerSize != 52 && headerSize != 56
                && headerSize != 64 && headerSize != 108 && headerSize != 124)
                throw new InvalidDataException($"BMP DIB header size {headerSize} is not one of the sizes that the format defines.");

            long headerEnd = 14L + headerSize;
            if (headerEnd > file.Length || headerEnd > pixelOffset)
                throw new InvalidDataException("BMP DIB header exceeds the file or pixel offset.");

            int width, signedHeight;
            ushort planes, bpp;
            uint compression = 0, clrUsed = 0;
            int xPPM = 0, yPPM = 0;
            if (core)
            {
                width = ReadUInt16(file, 18, "width");
                signedHeight = ReadUInt16(file, 20, "height");
                planes = ReadUInt16(file, 22, "planes");
                bpp = ReadUInt16(file, 24, "bits per pixel");
            }
            else
            {
                width = ReadInt32(file, 18, "width");
                signedHeight = ReadInt32(file, 22, "height");
                planes = ReadUInt16(file, 26, "planes");
                bpp = ReadUInt16(file, 28, "bits per pixel");
                if (headerSize >= 40)
                {
                    compression = ReadUInt32(file, 30, "compression");
                    xPPM = ReadInt32(file, 38, "horizontal resolution");
                    yPPM = ReadInt32(file, 42, "vertical resolution");
                    clrUsed = ReadUInt32(file, 46, "colours used");
                }
            }

            if (width <= 0 || signedHeight == 0 || signedHeight == int.MinValue)
                throw new InvalidDataException("BMP dimensions are invalid.");

            bool topDown = signedHeight < 0;
            int height = topDown ? -signedHeight : signedHeight;
            CodecValidation.ValidateDimensions(width, height, "BMP");

            if (planes != 1)
                throw new InvalidDataException("BMP must contain exactly one color plane.");
            bool rle8 = compression == 1, rle4 = compression == 2;
            // BI_BITFIELDS (3) and BI_ALPHABITFIELDS (6) only name the channels of the pixel word; they are read for 16 and 32-bit pixels.
            bool bitfields = compression == 3 || compression == 6;
            if (compression == 4 || compression == 5)
                throw new NotSupportedException($"BMP compression {compression} (JPEG or PNG data inside a BMP) is not supported.");
            if (compression != 0 && !rle8 && !rle4 && !bitfields)
                throw new NotSupportedException($"BMP compression {compression} is not supported.");
            if (bitfields && bpp == 1)
                throw new NotSupportedException("OS/2 Huffman 1D compressed BMP files are not supported.");
            if (rle8 || rle4)
            {
                if (topDown)
                    throw new InvalidDataException("Compressed top-down BMPs are invalid.");
                if ((rle8 && bpp != 8) || (rle4 && bpp != 4))
                    throw new InvalidDataException($"BMP run-length coding does not apply to {bpp}-bit pixels.");
            }
            bool indexed = bpp == 1 || bpp == 2 || bpp == 4 || bpp == 8;
            if (!indexed && bpp != 16 && bpp != 24 && bpp != 32)
                throw new NotSupportedException($"BMP {bpp}-bit pixels are not supported.");
            if (core && bpp != 1 && bpp != 4 && bpp != 8 && bpp != 24)
                throw new InvalidDataException($"OS/2 BMP files do not hold {bpp}-bit pixels.");
            if (bitfields && bpp != 16 && bpp != 32)
                throw new NotSupportedException($"BMP bitfield masks are supported for 16 and 32-bit pixels only, not {bpp}-bit.");
            if (pixelOffset < headerEnd || pixelOffset > file.Length)
                throw new InvalidDataException("BMP pixel offset is outside the file.");

            uint redMask = bpp == 16 ? 0x7C00u : 0x00FF0000, greenMask = bpp == 16 ? 0x03E0u : 0x0000FF00, blueMask = bpp == 16 ? 0x001Fu : 0x000000FF, alphaMask = 0;
            if (bitfields)
                ReadMasks(file, headerSize, compression, pixelOffset, out redMask, out greenMask, out blueMask, out alphaMask);

            int paletteEntries = 0;
            byte[]? palette = indexed ? ReadPalette(file, headerEnd, pixelOffset, bpp, core, clrUsed, out paletteEntries) : null;
            if (indexed && DecodePolicy.Strict && !core && clrUsed > (1u << bpp))
                throw new InvalidDataException($"BMP says that it uses {clrUsed} colours, more than a {bpp}-bit palette holds.");

            long bitsPerRow = checked((long)width * bpp);
            long sourceStride = checked(((bitsPerRow + 31) / 32) * 4);
            long sourceBytes = checked(sourceStride * height);
            long pixelEnd = checked((long)pixelOffset + sourceBytes);
            CodecValidation.CheckedBufferLength(checked((long)width * height * 4), "BMP decoded pixels");
            int rowsAvailable = height;
            if (!rle8 && !rle4)
            {
                // A file that is cut short is decoded as far as it goes (the rows that are there), unless strict conformance is asked for.
                if (!DecodePolicy.Strict && pixelEnd > file.Length && sourceStride > 0)
                    rowsAvailable = (int)Math.Max(0, Math.Min(height, (file.Length - (long)pixelOffset) / sourceStride));
                if (rowsAvailable == height)
                    CodecValidation.ValidateRange(pixelOffset, sourceBytes, file.Length, "BMP pixel data");
                else if (rowsAvailable == 0)
                    throw new InvalidDataException("BMP pixel data is outside the input range.");
                // The size field is redundant (the pixel range was validated against the real length above)
                // and several writers get it wrong, so it is only enforced when strict conformance is requested.
                if (DecodePolicy.Strict && declaredFileSize != 0 && (declaredFileSize < pixelEnd || declaredFileSize > file.Length))
                    throw new InvalidDataException("BMP declared file size is inconsistent with the input.");
            }

            float dpiX = xPPM > 0 ? xPPM * 0.0254f : 96f;
            float dpiY = yPPM > 0 ? yPPM * 0.0254f : 96f;
            var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb)
            {
                _dpiX = dpiX,
                _dpiY = dpiY,
                _rawFormat = ImageFormat.Bmp
            };

            if (rle8 || rle4)
            {
                DecodeRunLength(file, pixelOffset, rle4, width, height, palette!, bmp);
                return bmp;
            }

            int sourceStrideInt = CheckedInt(sourceStride, "row stride");
            bool anyAlpha = false;
            bool standardMasks = !bitfields || (bpp == 32 && redMask == 0x00FF0000 && greenMask == 0x0000FF00 && blueMask == 0x000000FF
                                                && (alphaMask == 0xFF000000 || alphaMask == 0));
            var red = new Channel(redMask); var green = new Channel(greenMask); var blue = new Channel(blueMask); var alpha = new Channel(alphaMask);
            for (int sourceY = 0; sourceY < rowsAvailable; sourceY++)
            {
                int destinationY = topDown ? sourceY : height - 1 - sourceY;
                int sourceBase = checked(pixelOffset + sourceY * sourceStrideInt);
                int destinationBase = checked(destinationY * bmp._stride);
                if (indexed)
                {
                    int mask = (1 << bpp) - 1;
                    for (int x = 0; x < width; x++)
                    {
                        int bit = x * bpp;
                        int index = (file[sourceBase + (bit >> 3)] >> (8 - bpp - (bit & 7))) & mask;
                        if (index >= paletteEntries && DecodePolicy.Strict)
                            throw new InvalidDataException($"BMP pixel uses palette index {index}, but the palette has {paletteEntries} entries.");
                        int destination = destinationBase + x * 4;
                        Buffer.BlockCopy(palette!, index * 4, bmp._pixels, destination, 4);
                    }
                    continue;
                }

                int sourceBytesPerPixel = bpp / 8;
                for (int x = 0; x < width; x++)
                {
                    int source = checked(sourceBase + x * sourceBytesPerPixel);
                    int destination = checked(destinationBase + x * 4);
                    if (standardMasks && bpp >= 24)
                    {
                        bmp._pixels[destination] = file[source];
                        bmp._pixels[destination + 1] = file[source + 1];
                        bmp._pixels[destination + 2] = file[source + 2];
                        // Bitfields without an alpha mask have no alpha, whatever the fourth byte holds.
                        bmp._pixels[destination + 3] = bitfields && alphaMask == 0 ? (byte)255
                            : sourceBytesPerPixel == 4 ? file[source + 3] : (byte)255;
                        if (sourceBytesPerPixel == 4 && file[source + 3] != 0)
                            anyAlpha = true;
                    }
                    else
                    {
                        uint word = bpp == 16
                            ? (uint)(file[source] | (file[source + 1] << 8))
                            : (uint)(file[source] | (file[source + 1] << 8) | (file[source + 2] << 16) | (file[source + 3] << 24));
                        bmp._pixels[destination] = blue.Extract(word);
                        bmp._pixels[destination + 1] = green.Extract(word);
                        bmp._pixels[destination + 2] = red.Extract(word);
                        bmp._pixels[destination + 3] = alphaMask != 0 ? alpha.Extract(word) : (byte)255;
                    }
                }
            }

            // Most 32-bit BI_RGB writers leave the fourth byte at zero (X8R8G8B8) and GDI+ ignores it; reading it as
            // alpha would make such images invisible. A bitmap whose fourth byte is zero everywhere is opaque. A file with
            // an alpha mask says that it has alpha, so an alpha of zero everywhere is a transparent image there.
            if (!bitfields && bpp == 32 && !anyAlpha)
            {
                for (int sourceY = 0; sourceY < rowsAvailable; sourceY++)
                {
                    int rowStart = (topDown ? sourceY : height - 1 - sourceY) * bmp._stride;
                    for (int i = rowStart + 3; i < rowStart + width * 4; i += 4)
                        bmp._pixels[i] = 255;
                }
            }

            if (rowsAvailable < height)
                bmp.AddDecodeWarning($"The BMP is cut short ({rowsAvailable} of {height} rows are in the file); the missing rows are transparent.");

            return bmp;
        }

        /// <summary>
        /// The colour table as BGRA entries, 1 &lt;&lt; bpp of them: the entries the file holds (<c>clrUsed</c> of them, or all, as far as the space
        /// between the header and the pixels goes); an index beyond them is opaque black, and a one-bit file without a table is black and white.
        /// </summary>
        private static byte[] ReadPalette(byte[] file, long headerEnd, int pixelOffset, int bpp, bool core, uint clrUsed, out int entryCount)
        {
            int size = 1 << bpp;
            var palette = new byte[size * 4];
            int entrySize = core ? 3 : 4;
            long entries = !core && clrUsed != 0 ? Math.Min(clrUsed, size) : size;
            entries = Math.Min(entries, (pixelOffset - headerEnd) / entrySize);
            for (int i = 0; i < size; i++)
                palette[i * 4 + 3] = 255;
            for (int i = 0; i < entries; i++)
            {
                int source = (int)headerEnd + i * entrySize;
                palette[i * 4] = file[source];
                palette[i * 4 + 1] = file[source + 1];
                palette[i * 4 + 2] = file[source + 2];
            }
            if (entries == 0 && bpp == 1)
            {
                palette[4] = palette[5] = palette[6] = 255;
                entries = size;   // a one-bit file without a table is black and white: both indices exist
            }
            entryCount = (int)entries;
            return palette;
        }

        /// <summary>
        /// Decodes BI_RLE8 and BI_RLE4 data. The picture is stored bottom-up. A pixel the data never paints (a skip with the delta code, or
        /// the end of a line that came early) stays transparent. A run that leaves the picture is cut at its edge; when strict conformance is
        /// asked for it, and data that ends before the end-of-bitmap code, are errors.
        /// </summary>
        private static void DecodeRunLength(byte[] file, int start, bool rle4, int width, int height, byte[] palette, Bitmap bmp)
        {
            bool strict = DecodePolicy.Strict;
            int position = start, end = file.Length;
            int x = 0, y = 0; // y counts from the bottom row
            bool sawEnd = false, cutShort = false;

            void Paint(int index)
            {
                if (x >= width || y >= height)
                {
                    if (strict)
                        throw new InvalidDataException("BMP run-length data paints outside the picture.");
                    x++;
                    return;
                }
                int destination = (height - 1 - y) * bmp._stride + x * 4;
                Buffer.BlockCopy(palette, index * 4, bmp._pixels, destination, 4);
                x++;
            }

            while (position < end)
            {
                if (position + 1 >= end)
                {
                    cutShort = true;
                    break;
                }
                int count = file[position++];
                int value = file[position++];
                if (count > 0)
                {
                    if (rle4)
                    {
                        // A row of odd width ends in a pair of nibbles whose second one is outside the picture: that is how a writer
                        // fills the last byte, and it is not an error even when strict conformance is asked for.
                        bool padsRow = x < width && x + count == width + 1;
                        for (int i = 0; i < count; i++)
                        {
                            if (padsRow && i == count - 1)
                            {
                                x++;
                                break;
                            }
                            Paint((i & 1) == 0 ? value >> 4 : value & 15);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < count; i++)
                            Paint(value);
                    }
                    continue;
                }

                if (value == 0)
                {
                    x = 0;
                    y++;
                }
                else if (value == 1)
                {
                    sawEnd = true;
                    break;
                }
                else if (value == 2)
                {
                    if (position + 1 >= end)
                    {
                        cutShort = true;
                        break;
                    }
                    x += file[position++];
                    y += file[position++];
                }
                else
                {
                    int bytes = rle4 ? (value + 1) / 2 : value;
                    int padded = bytes + (bytes & 1);
                    if (position + bytes > end)
                    {
                        // the run of literal pixels is cut: paint those that are there
                        int available = end - position;
                        for (int i = 0; i < (rle4 ? Math.Min(value, available * 2) : available); i++)
                            Paint(rle4 ? ((i & 1) == 0 ? file[position + i / 2] >> 4 : file[position + i / 2] & 15) : file[position + i]);
                        cutShort = true;
                        break;
                    }
                    for (int i = 0; i < value; i++)
                        Paint(rle4 ? ((i & 1) == 0 ? file[position + i / 2] >> 4 : file[position + i / 2] & 15) : file[position + i]);
                    position += Math.Min(padded, end - position);
                }
            }

            if (strict && (!sawEnd || cutShort))
                throw new InvalidDataException("BMP run-length data ends before its end-of-bitmap code.");
            if (!sawEnd && y < height - 1 || cutShort)
                bmp.AddDecodeWarning($"The BMP run-length data ends early (it reached row {Math.Min(y + 1, height)} of {height} counted from the bottom); the pixels it did not paint are transparent.");
        }

        /// <summary>
        /// Reads the channel masks of a BI_BITFIELDS or BI_ALPHABITFIELDS bitmap: three or four words after a 40-byte header, or inside
        /// a larger header (52 and 56 bytes, V4 108 bytes, V5 124 bytes), which holds them at the same place.
        /// </summary>
        private static void ReadMasks(byte[] file, uint headerSize, uint compression, int pixelOffset,
            out uint red, out uint green, out uint blue, out uint alpha)
        {
            const int maskOffset = 14 + 40;
            bool inHeader = headerSize >= 52;
            int count = inHeader ? (headerSize >= 56 ? 4 : 3) : (compression == 6 ? 4 : 3);
            if (maskOffset + 4L * count > pixelOffset)
                throw new InvalidDataException("BMP channel masks are outside the header.");
            red = ReadUInt32(file, maskOffset, "red mask");
            green = ReadUInt32(file, maskOffset + 4, "green mask");
            blue = ReadUInt32(file, maskOffset + 8, "blue mask");
            alpha = count == 4 ? ReadUInt32(file, maskOffset + 12, "alpha mask") : 0;
            if (!Channel.IsValid(red) || !Channel.IsValid(green) || !Channel.IsValid(blue) || (alpha != 0 && !Channel.IsValid(alpha)))
                throw new NotSupportedException("BMP channel masks must be one run of bits each.");
        }

        /// <summary>One channel of a bitfield pixel: its mask, its position and its width in bits.</summary>
        private readonly struct Channel
        {
            private readonly uint _mask;
            private readonly int _shift;
            private readonly int _bits;

            public Channel(uint mask)
            {
                _mask = mask;
                _shift = 0;
                _bits = 0;
                if (mask == 0)
                    return;
                while (((mask >> _shift) & 1) == 0) _shift++;
                while (_shift + _bits < 32 && ((mask >> (_shift + _bits)) & 1) == 1) _bits++;
            }

            /// <summary>True for a non-zero mask whose bits are in one run (a gap would make the channel ambiguous).</summary>
            public static bool IsValid(uint mask)
            {
                if (mask == 0) return false;
                uint run = mask;
                while ((run & 1) == 0) run >>= 1;
                return (run & (run + 1)) == 0;
            }

            /// <summary>The channel of <paramref name="word"/> widened to 0..255.</summary>
            public byte Extract(uint word)
            {
                if (_bits == 0) return 0;
                uint value = (word & _mask) >> _shift;
                if (_bits == 8) return (byte)value;
                if (_bits > 8) return (byte)(value >> (_bits - 8));
                // Fewer than eight bits: repeat the bits downwards (31 -> 255, 16 -> 132), the way GDI+ widens them.
                uint widened = value << (8 - _bits);
                for (int filled = _bits; filled < 8; filled *= 2)
                    widened |= widened >> filled;
                return (byte)widened;
            }
        }

        private static byte[] ReadAll(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            return CodecValidation.ReadAll(stream, "BMP");
        }

        private static ushort ReadUInt16(byte[] file, int offset, string field)
        {
            EnsureRange(file, offset, 2, field);
            return (ushort)(file[offset] | (file[offset + 1] << 8));
        }

        private static uint ReadUInt32(byte[] file, int offset, string field)
        {
            EnsureRange(file, offset, 4, field);
            return (uint)(file[offset]
                | (file[offset + 1] << 8)
                | (file[offset + 2] << 16)
                | (file[offset + 3] << 24));
        }

        private static int ReadInt32(byte[] file, int offset, string field)
            => unchecked((int)ReadUInt32(file, offset, field));

        private static int CheckedInt(long value, string field)
        {
            if (value < 0 || value > int.MaxValue)
                throw new InvalidDataException($"BMP {field} is outside the supported range.");
            return (int)value;
        }

        private static void EnsureRange(byte[] file, int offset, int length, string field)
        {
            if (offset < 0 || length < 0 || offset > file.Length - length)
                throw new InvalidDataException($"BMP {field} is truncated.");
        }

        public void Encode(Bitmap bmp, Stream stream, EncoderParameters? parameters)
        {
            // 32-bit output for formats with a fourth byte, 24-bit for everything else.
            bool wide = PixelExport.HasAlpha(bmp) || bmp._format == PixelFormat.Format32bppRgb;
            int bpp = wide ? 32 : 24;
            long rowBytesLong = (((long)bmp._width * bpp + 31) / 32) * 4;
            long dataSizeLong = rowBytesLong * bmp._height;

            byte[] bgra = PixelExport.ToStraightBgra(bmp);

            // A plain 32-bit BI_RGB file has no place for alpha that readers agree on: its fourth byte is padding to GDI+,
            // and a reader that cannot tell cannot show a picture whose alpha is zero everywhere. A bitmap with any
            // translucent pixel is written with a BITMAPV4HEADER that names the alpha channel (BI_BITFIELDS with an alpha mask).
            // A bitmap that is opaque everywhere keeps the 40-byte header, which every reader accepts.
            bool alphaChannel = false;
            if (PixelExport.HasAlpha(bmp))
                for (int i = 3; i < bgra.Length; i += 4)
                    if (bgra[i] != 255) { alphaChannel = true; break; }
            int dibHeaderSize = alphaChannel ? 108 : 40;
            uint pixelOffset = (uint)(14 + dibHeaderSize);

            if (pixelOffset + dataSizeLong > uint.MaxValue)
                throw new ArgumentException("The bitmap is too large for the BMP format.", nameof(bmp));
            int rowBytes = (int)rowBytesLong;
            uint dataSize = (uint)dataSizeLong;

            using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);

            // File header (14 bytes)
            bw.Write((byte)'B'); bw.Write((byte)'M');
            bw.Write(pixelOffset + dataSize);
            bw.Write((ushort)0); bw.Write((ushort)0);
            bw.Write(pixelOffset);

            // DIB header: BITMAPINFOHEADER (40 bytes), extended to BITMAPV4HEADER (108 bytes) for a bitmap with alpha
            bw.Write((uint)dibHeaderSize);
            bw.Write((int)bmp._width);
            bw.Write((int)bmp._height);  // positive = bottom-up
            bw.Write((ushort)1);          // color planes
            bw.Write((ushort)bpp);
            bw.Write(alphaChannel ? 3u : 0u);        // BI_BITFIELDS or BI_RGB
            bw.Write(alphaChannel ? dataSize : 0u);  // image size (0 is allowed for BI_RGB only)
            bw.Write((int)Math.Round(bmp._dpiX / 0.0254));
            bw.Write((int)Math.Round(bmp._dpiY / 0.0254));
            bw.Write((uint)0);
            bw.Write((uint)0);
            if (alphaChannel)
            {
                bw.Write(0x00FF0000u);       // red mask
                bw.Write(0x0000FF00u);       // green mask
                bw.Write(0x000000FFu);       // blue mask
                bw.Write(0xFF000000u);       // alpha mask
                bw.Write(0x73524742u);       // colour space type: LCS_sRGB ('sRGB')
                bw.Write(new byte[36 + 12]); // CIE endpoints and gamma, unused with a named colour space
            }

            // Pixel data – BMP stores rows bottom-up
            int dstBpp = bpp / 8;
            var rowBuf = new byte[rowBytes];

            for (int yi = bmp._height - 1; yi >= 0; yi--)
            {
                for (int x = 0; x < bmp._width; x++)
                {
                    int src = (yi * bmp._width + x) * 4;
                    int dst = x * dstBpp;
                    rowBuf[dst] = bgra[src];
                    rowBuf[dst + 1] = bgra[src + 1];
                    rowBuf[dst + 2] = bgra[src + 2];
                    if (dstBpp == 4)
                        rowBuf[dst + 3] = bgra[src + 3];
                }
                for (int p = bmp._width * dstBpp; p < rowBytes; p++) rowBuf[p] = 0;
                bw.Write(rowBuf, 0, rowBytes);
            }
        }
    }
}
