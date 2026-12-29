using System;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    internal static partial class TiffPageDecoder
    {
        // ── SGI LogLuv and LogL (TIFF compressions 34676 and 34677) ──────────────
        //
        // The pixels are CIE XYZ: a log-encoded luminance (LogL, photometric 32844) or luminance and a (u', v') chromaticity
        // (LogLuv, photometric 32845), in 16 bits (LogL), 32 bits (compression 34676) or 24 bits (34677). They are shown the way
        // libtiff's RGBA interface shows them (SGILOGDATAFMT_8BIT): XYZ to linear Rec. 709 RGB, then a gamma of 2.0 by a square root.

        private const double UvScale = 410.0;
        private const double UNeutral = 0.210526316, VNeutral = 0.473684211;

        /// <summary>Checks what a LogL / LogLuv page needs; libtiff refuses everything else.</summary>
        private static void ReadLogLuv(Page p)
        {
            bool grey = p.Photometric == 32844;
            if (p.Compression != 34676 && p.Compression != 34677)
                throw new NotSupportedException($"TIFF photometric interpretation {p.Photometric} (LogL/LogLuv) needs SGILog compression (34676 or 34677); compression {p.Compression} is not supported with it.");
            if (grey && p.Compression != 34676)
                throw new InvalidDataException("TIFF LogL images use the 16-bit SGILog compression (34676).");
            if (p.BitsPerSample != 16)
                throw new NotSupportedException($"TIFF LogLuv images with {p.BitsPerSample}-bit samples are not supported (16 bits per sample).");
            if (p.SamplesPerPixel != (grey ? 1 : 3))
                throw new NotSupportedException($"TIFF {(grey ? "LogL" : "LogLuv")} images with {p.SamplesPerPixel} samples per pixel are not supported.");
            if (p.Planar != 1)
                throw new NotSupportedException("TIFF SGILog compression cannot handle planar data.");
        }

        private static void DecodeLogLuv(byte[] file, TiffDirectory d, Page p, Bitmap bmp)
        {
            bool grey = p.Photometric == 32844;
            foreach (Segment s in Segments(d, p))
            {
                byte[] data = SegmentData(file, s);
                int width = Math.Min(s.Width, p.Width - s.X), rows = Math.Min(s.Rows, p.Height - s.Y);
                var pixels = new uint[s.Width];
                int at = 0; // read position in the segment's data

                for (int r = 0; r < rows; r++)
                {
                    if (p.Compression == 34677)
                    {
                        if (data.Length - at < 3L * s.Width)
                            throw new InvalidDataException("TIFF SGILog24 strip ends before the last row.");
                        for (int x = 0; x < s.Width; x++, at += 3)
                            pixels[x] = (uint)((data[at] << 16) | (data[at + 1] << 8) | data[at + 2]);
                    }
                    else
                    {
                        ReadRunLengthRow(data, ref at, pixels, s.Width, grey ? 2 : 4);
                    }

                    int target = (s.Y + r) * bmp._stride + s.X * 4;
                    for (int x = 0; x < width; x++, target += 4)
                    {
                        byte red, green, blue;
                        if (grey)
                            red = green = blue = GreyLevel(LogL16ToY((int)(pixels[x] & 0xFFFF)));
                        else
                            ToRgb(p.Compression == 34677 ? Luv24ToXyz(pixels[x]) : Luv32ToXyz(pixels[x]), out red, out green, out blue);
                        bmp._pixels[target] = blue;
                        bmp._pixels[target + 1] = green;
                        bmp._pixels[target + 2] = red;
                        bmp._pixels[target + 3] = 255;
                    }
                }
            }
        }

        /// <summary>
        /// One row of SGILog 16/32: the high byte of every pixel first, then the next, as separate run-length strings (a byte of 128
        /// or more is a run of 2 to 129 copies of the following byte, anything less that many literal bytes). A row whose strings
        /// do not fill it is damaged.
        /// </summary>
        private static void ReadRunLengthRow(byte[] data, ref int at, uint[] pixels, int width, int bytesPerPixel)
        {
            Array.Clear(pixels, 0, pixels.Length);
            for (int plane = bytesPerPixel - 1; plane >= 0; plane--)
            {
                int shift = plane * 8, i = 0;
                while (i < width)
                {
                    if (at >= data.Length)
                        throw new InvalidDataException("TIFF SGILog strip ends before the last row.");
                    int control = data[at++];
                    if (control >= 128)
                    {
                        int run = control - 126;
                        if (at >= data.Length)
                            throw new InvalidDataException("TIFF SGILog strip ends inside a run.");
                        uint value = (uint)data[at++] << shift;
                        for (; run > 0 && i < width; run--)
                            pixels[i++] |= value;
                    }
                    else
                    {
                        // A count of zero is a no-op.
                        for (; control > 0 && i < width; control--)
                        {
                            if (at >= data.Length)
                                throw new InvalidDataException("TIFF SGILog strip ends inside a literal string.");
                            pixels[i++] |= (uint)data[at++] << shift;
                        }
                    }
                }
            }
        }

        /// <summary>Luminance from a 16-bit log value: a sign bit and 15 bits of 2^((L + 0.5) / 256 - 64).</summary>
        private static double LogL16ToY(int p16)
        {
            int e = p16 & 0x7FFF;
            if (e == 0)
                return 0;
            double y = Math.Exp(Math.Log(2) / 256 * (e + 0.5) - Math.Log(2) * 64);
            return (p16 & 0x8000) == 0 ? y : -y;
        }

        /// <summary>Luminance from a 10-bit log value (SGILog24).</summary>
        private static double LogL10ToY(int p10)
            => p10 == 0 ? 0 : Math.Exp(Math.Log(2) / 64 * (p10 + 0.5) - Math.Log(2) * 12);

        private static (float X, float Y, float Z) Luv32ToXyz(uint p)
        {
            double l = LogL16ToY((int)(p >> 16));
            if (l <= 0)
                return (0, 0, 0);
            double u = 1 / UvScale * (((p >> 8) & 0xFF) + 0.5), v = 1 / UvScale * ((p & 0xFF) + 0.5);
            return Xyz(l, u, v);
        }

        private static (float X, float Y, float Z) Luv24ToXyz(uint p)
        {
            double l = LogL10ToY((int)((p >> 14) & 0x3FF));
            if (l <= 0)
                return (0, 0, 0);
            if (!LogLuvTables.TryDecode((int)(p & 0x3FFF), out double u, out double v))
            {
                u = UNeutral;
                v = VNeutral;
            }

            return Xyz(l, u, v);
        }

        private static (float X, float Y, float Z) Xyz(double l, double u, double v)
        {
            double s = 1 / (6 * u - 16 * v + 12);
            double x = 9 * u * s, y = 4 * v * s;
            return ((float)(x / y * l), (float)l, (float)((1 - x - y) / y * l));
        }

        /// <summary>Rec. 709 primaries, gamma 2.0 (a square root), as libtiff's XYZtoRGB24.</summary>
        private static void ToRgb((float X, float Y, float Z) xyz, out byte red, out byte green, out byte blue)
        {
            double r = 2.690 * xyz.X + -1.276 * xyz.Y + -0.414 * xyz.Z;
            double g = -1.022 * xyz.X + 1.978 * xyz.Y + 0.044 * xyz.Z;
            double b = 0.061 * xyz.X + -0.224 * xyz.Y + 1.163 * xyz.Z;
            red = GreyLevel(r);
            green = GreyLevel(g);
            blue = GreyLevel(b);
        }

        private static byte GreyLevel(double linear)
            => (byte)(linear <= 0 ? 0 : linear >= 1 ? 255 : (int)(256 * Math.Sqrt(linear)));
    }
}
