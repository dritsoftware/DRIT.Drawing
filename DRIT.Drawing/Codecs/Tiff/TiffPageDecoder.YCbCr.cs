using System;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    internal static partial class TiffPageDecoder
    {
        // ── YCbCr stored in the byte compressions (TIFF 6.0 section 21) ──────────

        /// <summary>
        /// Checks what a YCbCr page needs. With JPEG compression the JPEG decoder converts the colours; in the other
        /// compressions the samples are stored as units of h x v luma samples followed by one Cb and one Cr, which
        /// <see cref="DecodeYCbCr"/> expands and converts as libtiff does.
        /// </summary>
        private static void ReadYCbCr(TiffDirectory d, Page p)
        {
            long[] sub = d.Values(530, 2);
            if (sub.Length >= 2)
            {
                p.SubH = (int)Math.Min(sub[0], 1000);
                p.SubV = (int)Math.Min(sub[1], 1000);
            }

            if (p.Compression == 6 || p.Compression == 7)
                return; // the JPEG data carries its own sampling; the tags only describe it

            if ((p.SubH != 1 && p.SubH != 2 && p.SubH != 4) || (p.SubV != 1 && p.SubV != 2 && p.SubV != 4))
                throw new InvalidDataException($"TIFF YCbCrSubSampling {p.SubH},{p.SubV} is not defined (1, 2 or 4).");
            if (p.Compression == 2 || p.Compression == 3 || p.Compression == 4)
                throw new InvalidDataException("TIFF CCITT compression needs one sample of one bit per pixel.");
            if (p.BitsPerSample != 8 || p.SampleFormat != 1)
                throw new NotSupportedException("TIFF YCbCr images with other than 8-bit samples are not supported.");
            if (p.SamplesPerPixel != 3)
                throw new NotSupportedException("TIFF YCbCr images with extra samples are not supported.");
            if (p.Planar != 1)
                throw new NotSupportedException("TIFF planar YCbCr images are not supported.");
            if (d.Single(317, 1) != 1)
                throw new NotSupportedException("TIFF YCbCr images with a predictor are not supported.");
        }

        private static void DecodeYCbCr(byte[] file, TiffDirectory d, Page p, Bitmap bmp)
        {
            int h = p.SubH, v = p.SubV, unitBytes = h * v + 2;
            var converter = new YCbCrToRgb(d);

            foreach (Segment s in Segments(d, p))
            {
                int unitsAcross = (s.Width + h - 1) / h, unitRows = (s.Rows + v - 1) / v;
                int expected = CodecValidation.CheckedBufferLength((long)unitsAcross * unitRows * unitBytes, "TIFF YCbCr strip");
                byte[] data = SegmentData(file, s);
                if (p.FillOrder == 2 && (p.Compression == 1 || p.Compression == 32773))
                    ReverseBits(data);
                byte[] decoded = Decompress(d, p, data, expected, s);

                int width = Math.Min(s.Width, p.Width - s.X), rows = Math.Min(s.Rows, p.Height - s.Y);
                for (int r = 0; r < rows; r++)
                {
                    int target = (s.Y + r) * bmp._stride + s.X * 4;
                    for (int x = 0; x < width; x++, target += 4)
                    {
                        int unit = ((r / v) * unitsAcross + x / h) * unitBytes;
                        converter.Convert(decoded[unit + (r % v) * h + x % h], decoded[unit + h * v], decoded[unit + h * v + 1],
                            out byte red, out byte green, out byte blue);
                        bmp._pixels[target] = blue;
                        bmp._pixels[target + 1] = green;
                        bmp._pixels[target + 2] = red;
                        bmp._pixels[target + 3] = 255;
                    }
                }
            }
        }

        /// <summary>
        /// YCbCr to RGB as libtiff's TIFFYCbCrToRGB does it (tables in 16.16 fixed point, so the results match libtiff's own
        /// conversion exactly): YCbCrCoefficients (529) give the luma weights, ReferenceBlackWhite (532) the code ranges.
        /// </summary>
        private sealed class YCbCrToRgb
        {
            private const int Shift = 16;
            private const int OneHalf = 1 << (Shift - 1);
            private readonly int[] _crToR = new int[256], _cbToB = new int[256], _crToG = new int[256], _cbToG = new int[256], _y = new int[256];

            public YCbCrToRgb(TiffDirectory d)
            {
                float lumaRed = 0.299f, lumaGreen = 0.587f, lumaBlue = 0.114f;
                double[]? luma = d.Doubles(529);
                if (luma != null && luma.Length == 3 && luma[1] > 0 && luma[0] > 0 && luma[2] > 0 && luma[0] < 1 && luma[2] < 1)
                {
                    lumaRed = (float)luma[0];
                    lumaGreen = (float)luma[1];
                    lumaBlue = (float)luma[2];
                }

                float[] reference = { 0, 255, 128, 255, 128, 255 };
                double[]? given = d.Doubles(532);
                if (given != null && given.Length == 6)
                {
                    bool usable = true;
                    foreach (double value in given)
                        usable &= !double.IsNaN(value) && !double.IsInfinity(value) && Math.Abs(value) < 1e6;
                    if (usable)
                        for (int i = 0; i < 6; i++) reference[i] = (float)given[i];
                }

                int d1 = Fix(2 - 2 * lumaRed);
                int d2 = -Fix(2 * lumaRed * (1 - lumaRed) / lumaGreen);
                int d3 = Fix(2 - 2 * lumaBlue);
                int d4 = -Fix(2 * lumaBlue * (1 - lumaBlue) / lumaGreen);
                for (int i = 0, x = -128; i < 256; i++, x++)
                {
                    int cr = Code2V(x, reference[4] - 128f, reference[5] - 128f, 127);
                    int cb = Code2V(x, reference[2] - 128f, reference[3] - 128f, 127);
                    _crToR[i] = (d1 * cr + OneHalf) >> Shift;
                    _cbToB[i] = (d3 * cb + OneHalf) >> Shift;
                    _crToG[i] = d2 * cr;
                    _cbToG[i] = d4 * cb + OneHalf;
                    _y[i] = Code2V(x + 128, reference[0], reference[1], 255);
                }
            }

            private static int Fix(float value) => (int)(value * (1 << Shift) + 0.5f);

            private static int Code2V(int code, float black, float white, int range)
            {
                float span = white - black;
                return (int)((code - (int)black) * (float)range / (span != 0 ? span : 1));
            }

            private static byte Clamp(int value) => (byte)(value < 0 ? 0 : value > 255 ? 255 : value);

            public void Convert(int y, int cb, int cr, out byte red, out byte green, out byte blue)
            {
                int luma = _y[y];
                red = Clamp(luma + _crToR[cr]);
                green = Clamp(luma + ((_cbToG[cb] + _crToG[cr]) >> Shift));
                blue = Clamp(luma + _cbToB[cb]);
            }
        }
    }
}
