using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Jpeg
{
    internal sealed class JpegEncoder
    {
        public void Encode(Bitmap bmp, Stream stream, EncoderParameters? parameters)
        {
            if (bmp == null) throw new ArgumentNullException(nameof(bmp));
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            int quality = GetQuality(parameters);
            int width = bmp._width;
            int height = bmp._height;

            double[] yPlane = new double[width * height];
            double[] cbPlane = new double[width * height];
            double[] crPlane = new double[width * height];
            int? background = GetBackground(parameters);
            if (background.HasValue && PixelExport.HasAlpha(bmp))
                BuildYCbCrPlanes(PixelExport.ToStraightBgra(bmp), background.Value, width, height, yPlane, cbPlane, crPlane);
            else if (bmp._format == PixelFormat.Format16bppGrayScale || bmp._format == PixelFormat.Format48bppRgb
                     || bmp._format == PixelFormat.Format64bppArgb || bmp._format == PixelFormat.Format64bppPArgb)
            {
                // pixels with 16-bit samples cannot be read one by one: the colours are taken at 8 bits and the alpha, as for any other format, is dropped
                byte[] opaque = PixelExport.ToStraightBgra(bmp);
                for (int i = 3; i < opaque.Length; i += 4) opaque[i] = 255;
                BuildYCbCrPlanes(opaque, 0, width, height, yPlane, cbPlane, crPlane);
            }
            else
                BuildYCbCrPlanes(bmp, yPlane, cbPlane, crPlane);

            Quantizer quantizer = Quantizer.Create(quality);
            var writer = new JpegWriter(stream);
            // a picture of grey pixels that carries a grey ICC profile is written with one channel, so the profile still fits the file
            bool grayscale = !(background.HasValue && PixelExport.HasAlpha(bmp)) && ImageMetadata.IsGrayWithGrayProfile(bmp);
            var omitted = new List<string>();
            writer.WriteHeaders(width, height, quantizer, ImageMetadata.JpegSegments(bmp, grayscale, omitted), bmp._dpiX, bmp._dpiY, grayscale);
            bmp.SetEncodeWarnings(omitted);

            var huffman = new HuffmanEncoder(stream);
            int blocksX = (width + 7) / 8;
            int blocksY = (height + 7) / 8;

            var samples = new double[64];
            var dct = new double[64];
            var quantized = new int[64];
            int previousY = 0;
            int previousCb = 0;
            int previousCr = 0;

            for (int blockY = 0; blockY < blocksY; blockY++)
            {
                for (int blockX = 0; blockX < blocksX; blockX++)
                {
                    EncodeBlock(yPlane, width, height, blockX, blockY, quantizer.LuminanceNatural, huffman, ref previousY, false, samples, dct, quantized);
                    if (grayscale) continue;
                    EncodeBlock(cbPlane, width, height, blockX, blockY, quantizer.ChrominanceNatural, huffman, ref previousCb, true, samples, dct, quantized);
                    EncodeBlock(crPlane, width, height, blockX, blockY, quantizer.ChrominanceNatural, huffman, ref previousCr, true, samples, dct, quantized);
                }
            }

            huffman.Flush();
            writer.WriteEndOfImage();
        }

        private static int GetQuality(EncoderParameters? parameters)
        {
            int quality = 75;
            if (parameters == null)
                return quality;

            foreach (EncoderParameter p in parameters.Param)
            {
                if (p.Encoder == Encoder.Quality.Guid)
                {
                    quality = (int)Math.Max(1, Math.Min(100, p._valueLong));
                    break;
                }
            }

            return quality;
        }

        private static int? GetBackground(EncoderParameters? parameters)
        {
            if (parameters?.Param == null)
                return null;
            foreach (EncoderParameter p in parameters.Param)
                if (p != null && p.Encoder == Encoder.Background.Guid)
                    return (int)p._valueLong;
            return null;
        }

        /// <summary>Planes of a picture with alpha, composited onto <paramref name="background"/> in sRGB values as browsers do.</summary>
        private static void BuildYCbCrPlanes(byte[] bgra, int background, int width, int height, double[] yPlane, double[] cbPlane, double[] crPlane)
        {
            int backR = (background >> 16) & 0xFF, backG = (background >> 8) & 0xFF, backB = background & 0xFF;
            for (int i = 0; i < width * height; i++)
            {
                int a = bgra[i * 4 + 3];
                double b = (bgra[i * 4] * a + backB * (255 - a) + 127) / 255;
                double g = (bgra[i * 4 + 1] * a + backG * (255 - a) + 127) / 255;
                double r = (bgra[i * 4 + 2] * a + backR * (255 - a) + 127) / 255;

                yPlane[i] = Clamp(0.299 * r + 0.587 * g + 0.114 * b, 0.0, 255.0);
                cbPlane[i] = Clamp(-0.168736 * r - 0.331264 * g + 0.5 * b + 128.0, 0.0, 255.0);
                crPlane[i] = Clamp(0.5 * r - 0.418688 * g - 0.081312 * b + 128.0, 0.0, 255.0);
            }
        }

        private static void BuildYCbCrPlanes(Bitmap bmp, double[] yPlane, double[] cbPlane, double[] crPlane)
        {
            int width = bmp._width;
            int height = bmp._height;

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    Color color = bmp.GetPixel(x, y);
                    double r = color.R;
                    double g = color.G;
                    double b = color.B;

                    double yy = 0.299 * r + 0.587 * g + 0.114 * b;
                    double cb = -0.168736 * r - 0.331264 * g + 0.5 * b + 128.0;
                    double cr = 0.5 * r - 0.418688 * g - 0.081312 * b + 128.0;

                    int index = row + x;
                    yPlane[index] = Clamp(yy, 0.0, 255.0);
                    cbPlane[index] = Clamp(cb, 0.0, 255.0);
                    crPlane[index] = Clamp(cr, 0.0, 255.0);
                }
            }
        }

        private static void EncodeBlock(
            double[] plane,
            int width,
            int height,
            int blockX,
            int blockY,
            ushort[] quantTable,
            HuffmanEncoder huffman,
            ref int previousDc,
            bool chroma,
            double[] samples,
            double[] dct,
            int[] quantized)
        {
            int baseX = blockX * 8;
            int baseY = blockY * 8;

            for (int y = 0; y < 8; y++)
            {
                int srcY = Math.Min(height - 1, baseY + y);
                int srcRow = srcY * width;
                int dstRow = y * 8;

                for (int x = 0; x < 8; x++)
                {
                    int srcX = Math.Min(width - 1, baseX + x);
                    samples[dstRow + x] = plane[srcRow + srcX] - 128.0;
                }
            }

            ForwardDct.TransformBlock(samples, dct);

            for (int i = 0; i < 64; i++)
                quantized[i] = (int)Math.Round(dct[i] / quantTable[i]);

            huffman.EncodeBlock(quantized, ref previousDc, chroma);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
