using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Metafile.Wmf.Objects;

namespace DRIT.Drawing.Rendering.Gdi
{
    /// <summary>
    /// Turns a device independent bitmap (a BITMAPINFO and its bits, as a metafile holds them) into a <see cref="Bitmap"/>: 1, 4, 8, 16, 24 and 32 bits per pixel,
    /// RLE4 and RLE8, bit fields, the old core header, and JPEG and PNG data. Top-down and bottom-up. Nothing is trusted: sizes are checked before anything is allocated.
    /// </summary>
    internal static class DibDecoder
    {
        private const long MaxPixels = 64L * 1024 * 1024;

        /// <summary>The pixels of a DIB made of its info block (header, masks, palette) and its bits.</summary>
        public static Bitmap? Decode(byte[]? info, byte[]? bits, bool premultipliedAlpha = false)
        {
            if (info == null || info.Length < 12 || bits == null) return null;
            try
            {
                uint headerSize = BitConverter.ToUInt32(info, 0);
                int width, height, bpp, planes;
                uint compression = 0, colorUsed = 0;
                int paletteOffset, paletteEntry;
                if (headerSize == 12)
                {
                    width = BitConverter.ToUInt16(info, 4);
                    height = BitConverter.ToUInt16(info, 6);
                    planes = BitConverter.ToUInt16(info, 8);
                    bpp = BitConverter.ToUInt16(info, 10);
                    paletteOffset = 12;
                    paletteEntry = 3;
                }
                else
                {
                    if (info.Length < 40 || headerSize < 40) return null;
                    width = BitConverter.ToInt32(info, 4);
                    height = BitConverter.ToInt32(info, 8);
                    planes = BitConverter.ToUInt16(info, 12);
                    bpp = BitConverter.ToUInt16(info, 14);
                    compression = BitConverter.ToUInt32(info, 16);
                    colorUsed = BitConverter.ToUInt32(info, 32);
                    paletteOffset = (int)Math.Min(headerSize, (uint)info.Length);
                    paletteEntry = 4;
                }

                if (width <= 0 || height == 0 || width > 65536 || Math.Abs((long)height) > 65536) return null;
                if ((long)width * Math.Abs((long)height) > MaxPixels) return null;
                bool topDown = height < 0;
                int h = Math.Abs(height);

                if (compression == 4 || compression == 5) // BI_JPEG, BI_PNG: the bits are the image file
                {
                    using var ms = new MemoryStream(bits);
                    return new Bitmap(ms);
                }

                // masks for the bit fields: in the header from version 2 on, after a plain header when the compression is BI_BITFIELDS
                uint redMask = 0, greenMask = 0, blueMask = 0, alphaMask = 0;
                if (headerSize >= 52 && info.Length >= 52 && (compression == 3 || headerSize >= 108))
                {
                    redMask = BitConverter.ToUInt32(info, 40);
                    greenMask = BitConverter.ToUInt32(info, 44);
                    blueMask = BitConverter.ToUInt32(info, 48);
                    if (headerSize >= 56 && info.Length >= 56) alphaMask = BitConverter.ToUInt32(info, 52);
                }
                else if (headerSize == 40 && compression == 3 && info.Length >= 52)
                {
                    redMask = BitConverter.ToUInt32(info, 40);
                    greenMask = BitConverter.ToUInt32(info, 44);
                    blueMask = BitConverter.ToUInt32(info, 48);
                    paletteOffset = 52;
                }

                uint[]? palette = null;
                if (bpp <= 8)
                {
                    int count = colorUsed != 0 ? (int)Math.Min(colorUsed, 256) : 1 << bpp;
                    count = Math.Min(count, Math.Max(0, (info.Length - paletteOffset) / paletteEntry));
                    palette = new uint[1 << bpp];
                    for (int i = 0; i < palette.Length; i++)
                    {
                        if (i < count)
                        {
                            int o = paletteOffset + i * paletteEntry;
                            palette[i] = 0xFF000000u | (uint)(info[o + 2] << 16) | (uint)(info[o + 1] << 8) | info[o];
                        }
                        else
                        {
                            palette[i] = 0xFF000000u;
                        }
                    }
                }

                var bmp = new Bitmap(width, h, PixelFormat.Format32bppArgb);
                int stride = Bitmap.CalcStride(width, PixelFormat.Format32bppArgb);
                var dst = bmp._pixels;

                if (compression == 1 || compression == 2)
                {
                    DecodeRle(bits, palette!, compression == 2, width, h, dst, stride, topDown);
                    return bmp;
                }

                int srcStride = ((width * bpp + 31) / 32) * 4;
                for (int y = 0; y < h; y++)
                {
                    int srcRow = topDown ? y : h - 1 - y;
                    long rowStart = (long)srcRow * srcStride;
                    if (rowStart + 1 > bits.Length) break;
                    int d = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        uint argb;
                        switch (bpp)
                        {
                            case 1:
                            {
                                int o = (int)rowStart + (x >> 3);
                                if (o >= bits.Length) { argb = 0xFF000000u; break; }
                                argb = palette![(bits[o] >> (7 - (x & 7))) & 1];
                                break;
                            }
                            case 4:
                            {
                                int o = (int)rowStart + (x >> 1);
                                if (o >= bits.Length) { argb = 0xFF000000u; break; }
                                argb = palette![(x & 1) == 0 ? bits[o] >> 4 : bits[o] & 15];
                                break;
                            }
                            case 8:
                            {
                                int o = (int)rowStart + x;
                                argb = o < bits.Length ? palette![bits[o]] : 0xFF000000u;
                                break;
                            }
                            case 16:
                            {
                                int o = (int)rowStart + x * 2;
                                if (o + 1 >= bits.Length) { argb = 0xFF000000u; break; }
                                uint v = (uint)(bits[o] | (bits[o + 1] << 8));
                                if (redMask != 0)
                                    argb = FromMasks(v, redMask, greenMask, blueMask, 0);
                                else
                                    argb = 0xFF000000u | Expand((v >> 10) & 31, 5) << 16 | Expand((v >> 5) & 31, 5) << 8 | Expand(v & 31, 5);
                                break;
                            }
                            case 24:
                            {
                                int o = (int)rowStart + x * 3;
                                argb = o + 2 < bits.Length ? 0xFF000000u | (uint)(bits[o + 2] << 16) | (uint)(bits[o + 1] << 8) | bits[o] : 0xFF000000u;
                                break;
                            }
                            case 32:
                            {
                                int o = (int)rowStart + x * 4;
                                if (o + 3 >= bits.Length) { argb = 0xFF000000u; break; }
                                uint v = BitConverter.ToUInt32(bits, o);
                                if (compression == 3 && redMask != 0)
                                    argb = FromMasks(v, redMask, greenMask, blueMask, alphaMask);
                                else if (premultipliedAlpha || alphaMask != 0)
                                    argb = v; // the alpha channel is real
                                else
                                    argb = 0xFF000000u | (v & 0x00FFFFFFu);
                                break;
                            }
                            default:
                                return null;
                        }

                        if (premultipliedAlpha && bpp == 32)
                        {
                            uint a = argb >> 24;
                            if (a > 0 && a < 255)
                            {
                                uint r = Math.Min(255u, (((argb >> 16) & 255) * 255 + a / 2) / a);
                                uint g = Math.Min(255u, (((argb >> 8) & 255) * 255 + a / 2) / a);
                                uint b = Math.Min(255u, ((argb & 255) * 255 + a / 2) / a);
                                argb = a << 24 | r << 16 | g << 8 | b;
                            }
                        }

                        int p = d + x * 4;
                        dst[p] = (byte)argb;
                        dst[p + 1] = (byte)(argb >> 8);
                        dst[p + 2] = (byte)(argb >> 16);
                        dst[p + 3] = (byte)(argb >> 24);
                    }
                }

                return bmp;
            }
            catch (Exception e) when (e is ArgumentException || e is IndexOutOfRangeException || e is InvalidDataException || e is OverflowException || e is NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>A packed DIB: the info block and the bits one after the other (the form of the pattern brush records and of the bytes of a WMF record).</summary>
        public static Bitmap? DecodePacked(byte[]? packed)
        {
            if (packed == null || packed.Length < 12) return null;
            uint headerSize = BitConverter.ToUInt32(packed, 0);
            int offset;
            if (headerSize == 12)
            {
                int bpp = BitConverter.ToUInt16(packed, 10);
                offset = 12 + (bpp <= 8 ? (1 << bpp) * 3 : 0);
            }
            else
            {
                if (packed.Length < 40 || headerSize < 40 || headerSize > packed.Length) return null;
                int bpp = BitConverter.ToUInt16(packed, 14);
                uint compression = BitConverter.ToUInt32(packed, 16);
                uint used = BitConverter.ToUInt32(packed, 32);
                offset = (int)headerSize;
                if (compression == 3 && headerSize == 40) offset += 12;
                if (bpp <= 8) offset += (int)(used != 0 ? Math.Min(used, 256u) : 1u << bpp) * 4;
            }

            if (offset > packed.Length) return null;
            var info = new byte[offset];
            Buffer.BlockCopy(packed, 0, info, 0, offset);
            var bits = new byte[packed.Length - offset];
            Buffer.BlockCopy(packed, offset, bits, 0, bits.Length);
            return Decode(info, bits);
        }

        /// <summary>The DIB object of a WMF record.</summary>
        public static Bitmap? Decode(DeviceIndependentBitmap? dib)
        {
            if (dib == null || dib.aData == null) return null;
            byte[] info;
            if (dib.BitmapInfoHeader != null)
            {
                var h = dib.BitmapInfoHeader.Value;
                var colors = dib.Colors ?? Array.Empty<RGBQuad>();
                info = new byte[40 + colors.Length * 4];
                BitConverter.GetBytes(40u).CopyTo(info, 0);
                BitConverter.GetBytes(h.Width).CopyTo(info, 4);
                BitConverter.GetBytes(h.Height).CopyTo(info, 8);
                BitConverter.GetBytes(h.Planes).CopyTo(info, 12);
                BitConverter.GetBytes((ushort)h.BitCount).CopyTo(info, 14);
                BitConverter.GetBytes((uint)h.Compression).CopyTo(info, 16);
                BitConverter.GetBytes(h.ColorUsed).CopyTo(info, 32);
                for (int i = 0; i < colors.Length; i++)
                {
                    info[40 + i * 4] = colors[i].Blue;
                    info[41 + i * 4] = colors[i].Green;
                    info[42 + i * 4] = colors[i].Red;
                }
            }
            else if (dib.BitmapCoreHeader != null)
            {
                var h = dib.BitmapCoreHeader.Value;
                var colors = dib.Colors ?? Array.Empty<RGBQuad>();
                info = new byte[12 + colors.Length * 3];
                BitConverter.GetBytes(12u).CopyTo(info, 0);
                BitConverter.GetBytes(h.Width).CopyTo(info, 4);
                BitConverter.GetBytes(h.Height).CopyTo(info, 6);
                BitConverter.GetBytes(h.Planes).CopyTo(info, 8);
                BitConverter.GetBytes((ushort)h.BitCount).CopyTo(info, 10);
                for (int i = 0; i < colors.Length; i++)
                {
                    info[12 + i * 3] = colors[i].Blue;
                    info[13 + i * 3] = colors[i].Green;
                    info[14 + i * 3] = colors[i].Red;
                }
            }
            else
            {
                return null;
            }

            return Decode(info, dib.aData);
        }

        private static uint Expand(uint value, int bits) => bits >= 8 ? value : (value * 255 + ((1u << bits) - 1) / 2) / ((1u << bits) - 1);

        private static uint Channel(uint v, uint mask)
        {
            if (mask == 0) return 0;
            int shift = 0;
            while (((mask >> shift) & 1) == 0) shift++;
            int bits = 0;
            while (shift + bits < 32 && ((mask >> (shift + bits)) & 1) == 1) bits++;
            return Expand((v & mask) >> shift, Math.Min(bits, 8));
        }

        private static uint FromMasks(uint v, uint red, uint green, uint blue, uint alpha)
            => (alpha != 0 ? Channel(v, alpha) << 24 : 0xFF000000u) | Channel(v, red) << 16 | Channel(v, green) << 8 | Channel(v, blue);

        private static void DecodeRle(byte[] bits, uint[] palette, bool four, int width, int height, byte[] dst, int stride, bool topDown)
        {
            // transparent until drawn: pixels an RLE bitmap skips are not painted
            int x = 0, y = 0, i = 0;
            void Put(int px, int py, int index)
            {
                if (px < 0 || px >= width || py < 0 || py >= height) return;
                int row = topDown ? py : height - 1 - py;
                uint argb = palette[index & (palette.Length - 1)];
                int p = row * stride + px * 4;
                dst[p] = (byte)argb; dst[p + 1] = (byte)(argb >> 8); dst[p + 2] = (byte)(argb >> 16); dst[p + 3] = 255;
            }

            while (i + 1 < bits.Length && y < height)
            {
                int count = bits[i++];
                int value = bits[i++];
                if (count > 0)
                {
                    for (int k = 0; k < count; k++)
                    {
                        Put(x++, y, four ? ((k & 1) == 0 ? value >> 4 : value & 15) : value);
                    }
                }
                else if (value == 0) { x = 0; y++; }
                else if (value == 1) break;
                else if (value == 2)
                {
                    if (i + 1 >= bits.Length) break;
                    x += bits[i++]; y += bits[i++];
                }
                else
                {
                    int n = value;
                    int bytes = four ? (n + 1) / 2 : n;
                    for (int k = 0; k < n && i + (four ? k / 2 : k) < bits.Length; k++)
                    {
                        int b = bits[i + (four ? k / 2 : k)];
                        Put(x++, y, four ? ((k & 1) == 0 ? b >> 4 : b & 15) : b);
                    }

                    i += bytes + (bytes & 1);
                }
            }
        }
    }
}
