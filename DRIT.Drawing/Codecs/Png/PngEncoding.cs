using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// The pixels of a bitmap as the PNG encoder writes them: the smallest lossless colour type that holds the
    /// picture, with the samples as unfiltered scanlines (8-bit samples, or 16-bit big-endian words).
    /// </summary>
    internal sealed class PngEncoding
    {
        /// <summary>PNG colour type: 0 grey, 2 RGB, 3 palette, 4 grey with alpha, 6 RGBA.</summary>
        public int ColorType;

        /// <summary>1, 2 or 4 for a palette or grey picture with few entries or levels, 8, or 16.</summary>
        public int BitDepth = 8;

        /// <summary>Bytes of one pixel in <see cref="Rows"/>; the filters work on this distance (1 below a bit depth of 8).</summary>
        public int BytesPerPixel;

        /// <summary>Width times <see cref="BytesPerPixel"/>, or the bytes of a row of packed samples (rounded up) below a bit depth of 8.</summary>
        public int RowBytes;

        /// <summary>Height rows of <see cref="RowBytes"/> bytes, without filter bytes.</summary>
        public byte[] Rows = Array.Empty<byte>();

        /// <summary>The PLTE entries (R, G, B) of a palette image.</summary>
        public byte[]? Palette;

        /// <summary>The tRNS alpha values of a palette image, as many as the entries that are not opaque, or null.</summary>
        public byte[]? PaletteAlpha;

        /// <summary>Filtering by the minimum-sum heuristic helps grey and colour pictures, and not indices or samples packed several to a byte (libpng leaves both unfiltered).</summary>
        public bool AdaptiveFilter => ColorType != 3 && BitDepth >= 8;

        /// <summary>The bytes of a row of <paramref name="width"/> pixels in this encoding.</summary>
        public int RowBytesFor(int width) => BitDepth < 8 ? (width * BitDepth + 7) / 8 : width * BytesPerPixel;

        public static PngEncoding Create(Bitmap bmp, bool allowPalette = true)
        {
            // a grey picture with a grey ICC profile stays grey (a palette would be RGB), so the profile still describes the file
            bool keepGrey = ImageMetadata.HasIccProfileOf(bmp, "GRAY");
            // an RGB profile describes colour pixels (a PNG of colour type 0 or 4 takes a grey profile only), so grey pixels that carry one are written as RGB
            bool keepColour = !keepGrey && ImageMetadata.HasIccProfileOf(bmp, "RGB ");
            switch (bmp._format)
            {
                case PixelFormat.Format16bppGrayScale:
                case PixelFormat.Format48bppRgb:
                case PixelFormat.Format64bppArgb:
                case PixelFormat.Format64bppPArgb:
                    return SixteenBit(bmp);
                default:
                    return EightBit(bmp, allowPalette, keepGrey, keepColour);
            }
        }

        private static PngEncoding EightBit(Bitmap bmp, bool allowPalette, bool keepGrey, bool keepColour)
        {
            int width = bmp._width, height = bmp._height;
            byte[] bgra = PixelExport.ToStraightBgra(bmp);

            bool transparent = false, grey = true;
            var colours = new Dictionary<uint, int>();
            bool tooMany = false;
            for (int i = 0; i < bgra.Length; i += 4)
            {
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = bgra[i + 3];
                if (a != 255) transparent = true;
                if (b != g || g != r) grey = false;
                if (!tooMany)
                {
                    uint key = (uint)(b | (g << 8) | (r << 16) | (a << 24));
                    if (!colours.ContainsKey(key))
                    {
                        if (colours.Count == 256)
                            tooMany = true;
                        else
                            colours.Add(key, 0);
                    }
                }
            }

            var result = new PngEncoding();
            int pixels = width * height;

            if (keepColour)
                grey = false;

            if (!transparent && grey)
            {
                result.ColorType = 0;
                result.BytesPerPixel = 1;
                result.RowBytes = width;
                result.Rows = new byte[pixels];
                for (int i = 0; i < pixels; i++)
                    result.Rows[i] = bgra[i * 4];
                PackGrey(result, width, height);
            }
            else if (!tooMany && allowPalette && !(keepGrey && grey))
            {
                BuildPalette(result, bgra, width, pixels, colours);
                PackIndices(result, width, height, result.Palette!.Length / 3);
            }
            else if (transparent && grey)
            {
                result.ColorType = 4;
                result.BytesPerPixel = 2;
                result.RowBytes = width * 2;
                result.Rows = new byte[pixels * 2];
                for (int i = 0; i < pixels; i++)
                {
                    result.Rows[i * 2] = bgra[i * 4];
                    result.Rows[i * 2 + 1] = bgra[i * 4 + 3];
                }
            }
            else if (transparent)
            {
                result.ColorType = 6;
                result.BytesPerPixel = 4;
                result.RowBytes = width * 4;
                result.Rows = new byte[pixels * 4];
                for (int i = 0; i < pixels; i++)
                {
                    result.Rows[i * 4] = bgra[i * 4 + 2];
                    result.Rows[i * 4 + 1] = bgra[i * 4 + 1];
                    result.Rows[i * 4 + 2] = bgra[i * 4];
                    result.Rows[i * 4 + 3] = bgra[i * 4 + 3];
                }
            }
            else
            {
                result.ColorType = 2;
                result.BytesPerPixel = 3;
                result.RowBytes = width * 3;
                result.Rows = new byte[pixels * 3];
                for (int i = 0; i < pixels; i++)
                {
                    result.Rows[i * 3] = bgra[i * 4 + 2];
                    result.Rows[i * 3 + 1] = bgra[i * 4 + 1];
                    result.Rows[i * 3 + 2] = bgra[i * 4];
                }
            }

            return result;
        }

        /// <summary>
        /// A grey picture whose levels are all multiples of 255, 85 or 17 needs 1, 2 or 4 bits a sample (the level is the sample
        /// scaled by 255 / (2^depth - 1), which is what a decoder undoes); 8 bits stay for any other.
        /// </summary>
        private static void PackGrey(PngEncoding result, int width, int height)
        {
            bool one = true, two = true, four = true;
            foreach (byte level in result.Rows)
            {
                if (level != 0 && level != 255) one = false;
                if (level % 85 != 0) two = false;
                if (level % 17 != 0) { four = false; break; }
            }
            int depth = one ? 1 : two ? 2 : four ? 4 : 8;
            if (depth == 8)
                return;
            int scale = 255 / ((1 << depth) - 1);
            var samples = result.Rows;
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (byte)(samples[i] / scale);
            Pack(result, samples, width, height, depth);
        }

        /// <summary>The indices of a palette of at most 2, 4 or 16 entries take 1, 2 or 4 bits each.</summary>
        private static void PackIndices(PngEncoding result, int width, int height, int entries)
        {
            int depth = entries <= 2 ? 1 : entries <= 4 ? 2 : entries <= 16 ? 4 : 8;
            if (depth < 8)
                Pack(result, result.Rows, width, height, depth);
        }

        /// <summary>Packs one sample per byte into rows of <paramref name="depth"/>-bit samples, the leftmost in the high bits, each row padded to a whole byte.</summary>
        private static void Pack(PngEncoding result, byte[] samples, int width, int height, int depth)
        {
            int rowBytes = (width * depth + 7) / 8;
            var packed = new byte[rowBytes * height];
            int perByte = 8 / depth;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    packed[y * rowBytes + x / perByte] |= (byte)(samples[y * width + x] << (8 - depth * (x % perByte + 1)));
            result.Rows = packed;
            result.RowBytes = rowBytes;
            result.BitDepth = depth;
        }

        private static void BuildPalette(PngEncoding result, byte[] bgra, int width, int pixels, Dictionary<uint, int> colours)
        {
            // Entries that are not opaque come first, so that the tRNS chunk is as short as it can be.
            var keys = new List<uint>(colours.Keys);
            var ordered = new List<uint>(keys.Count);
            foreach (uint key in keys)
                if ((key >> 24) != 255)
                    ordered.Add(key);
            int translucent = ordered.Count;
            foreach (uint key in keys)
                if ((key >> 24) == 255)
                    ordered.Add(key);

            result.ColorType = 3;
            result.BytesPerPixel = 1;
            result.Palette = new byte[ordered.Count * 3];
            if (translucent > 0)
                result.PaletteAlpha = new byte[translucent];
            for (int i = 0; i < ordered.Count; i++)
            {
                uint key = ordered[i];
                colours[key] = i;
                result.Palette[i * 3] = (byte)(key >> 16);
                result.Palette[i * 3 + 1] = (byte)(key >> 8);
                result.Palette[i * 3 + 2] = (byte)key;
                if (i < translucent)
                    result.PaletteAlpha![i] = (byte)(key >> 24);
            }

            result.RowBytes = width;
            result.Rows = new byte[pixels];
            for (int i = 0; i < pixels; i++)
            {
                uint key = (uint)(bgra[i * 4] | (bgra[i * 4 + 1] << 8) | (bgra[i * 4 + 2] << 16) | (bgra[i * 4 + 3] << 24));
                result.Rows[i] = (byte)colours[key];
            }
        }

        private static PngEncoding SixteenBit(Bitmap bmp)
        {
            int width = bmp._width, height = bmp._height;
            byte[] source = bmp._pixels;
            int stride = bmp._stride;
            var result = new PngEncoding { BitDepth = 16 };

            if (bmp._format == PixelFormat.Format16bppGrayScale)
            {
                result.ColorType = 0;
                result.BytesPerPixel = 2;
                result.RowBytes = width * 2;
                result.Rows = new byte[height * result.RowBytes];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int src = y * stride + x * 2, dst = y * result.RowBytes + x * 2;
                        result.Rows[dst] = source[src + 1];
                        result.Rows[dst + 1] = source[src];
                    }
                return result;
            }

            bool withAlpha = false;
            if (bmp._format != PixelFormat.Format48bppRgb)
            {
                for (int y = 0; y < height && !withAlpha; y++)
                    for (int x = 0; x < width; x++)
                        if (source[y * stride + x * 8 + 6] != 255 || source[y * stride + x * 8 + 7] != 255)
                        {
                            withAlpha = true;
                            break;
                        }
            }

            int channels = withAlpha ? 4 : 3;
            result.ColorType = withAlpha ? 6 : 2;
            result.BytesPerPixel = channels * 2;
            result.RowBytes = width * result.BytesPerPixel;
            result.Rows = new byte[height * result.RowBytes];
            bool premultiplied = bmp._format == PixelFormat.Format64bppPArgb;
            int pixelSize = bmp._format == PixelFormat.Format48bppRgb ? 6 : 8;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int src = y * stride + x * pixelSize, dst = y * result.RowBytes + x * result.BytesPerPixel;
                    int alpha = pixelSize == 8 ? source[src + 6] | (source[src + 7] << 8) : 65535;
                    for (int c = 0; c < 3; c++)
                    {
                        // the words are stored blue, green, red; PNG wants red, green, blue
                        int at = src + 2 * (2 - c);
                        int word = source[at] | (source[at + 1] << 8);
                        if (premultiplied)
                            word = alpha == 0 ? 0 : (int)Math.Min(65535L, ((long)word * 65535 + alpha / 2) / alpha);
                        result.Rows[dst + 2 * c] = (byte)(word >> 8);
                        result.Rows[dst + 2 * c + 1] = (byte)word;
                    }
                    if (withAlpha)
                    {
                        result.Rows[dst + 6] = (byte)(alpha >> 8);
                        result.Rows[dst + 7] = (byte)alpha;
                    }
                }
            return result;
        }

        /// <summary>The pixels of one Adam7 pass as scanlines, or null for a pass without pixels.</summary>
        public byte[]? ExtractPass(int width, int height, int[] pass, out int passWidth, out int passHeight)
        {
            passWidth = (width - pass[0] + pass[2] - 1) / pass[2];
            passHeight = (height - pass[1] + pass[3] - 1) / pass[3];
            if (passWidth <= 0 || passHeight <= 0)
                return null;
            if (BitDepth < 8)
            {
                // samples packed several to a byte: each pixel of the pass is taken out of its byte and the pass row is packed again
                int depth = BitDepth, perByte = 8 / depth, mask = (1 << depth) - 1;
                int passRowBytes = (passWidth * depth + 7) / 8;
                var packedRows = new byte[passRowBytes * passHeight];
                for (int py = 0; py < passHeight; py++)
                {
                    int y = pass[1] + py * pass[3];
                    for (int px = 0; px < passWidth; px++)
                    {
                        int x = pass[0] + px * pass[2];
                        int sample = (Rows[y * RowBytes + x / perByte] >> (8 - depth * (x % perByte + 1))) & mask;
                        packedRows[py * passRowBytes + px / perByte] |= (byte)(sample << (8 - depth * (px % perByte + 1)));
                    }
                }
                return packedRows;
            }

            int bpp = BytesPerPixel;
            var rows = new byte[passWidth * passHeight * bpp];
            for (int py = 0; py < passHeight; py++)
            {
                int y = pass[1] + py * pass[3];
                for (int px = 0; px < passWidth; px++)
                {
                    int x = pass[0] + px * pass[2];
                    Buffer.BlockCopy(Rows, y * RowBytes + x * bpp, rows, (py * passWidth + px) * bpp, bpp);
                }
            }
            return rows;
        }
    }

    /// <summary>
    /// The PNG scanline filters, chosen per row by the heuristic libpng uses: the filter whose output, read as signed
    /// bytes, has the smallest sum of magnitudes. Rows of a palette image are not filtered, as in libpng.
    /// </summary>
    internal static class PngFilter
    {
        /// <summary>Appends <paramref name="rowCount"/> filtered scanlines, each with its filter byte, to <paramref name="output"/>.</summary>
        public static void Append(byte[] rows, int rowBytes, int rowCount, int bytesPerPixel, bool adaptive, Stream output)
        {
            var none = new byte[rowBytes + 1];
            var candidates = new byte[5][];
            for (int f = 1; f < 5; f++)
                candidates[f] = new byte[rowBytes + 1];
            var zero = new byte[rowBytes];

            for (int y = 0; y < rowCount; y++)
            {
                int at = y * rowBytes;
                if (!adaptive)
                {
                    none[0] = 0;
                    Buffer.BlockCopy(rows, at, none, 1, rowBytes);
                    output.Write(none, 0, none.Length);
                    continue;
                }

                byte[] previous = y == 0 ? zero : rows;
                int previousAt = y == 0 ? 0 : at - rowBytes;

                long best = 0;
                for (int i = 0; i < rowBytes; i++)
                    best += Magnitude(rows[at + i]);
                byte[] bestRow = none;
                none[0] = 0;
                Buffer.BlockCopy(rows, at, none, 1, rowBytes);

                for (int filter = 1; filter < 5; filter++)
                {
                    byte[] candidate = candidates[filter];
                    candidate[0] = (byte)filter;
                    long sum = Filter(filter, rows, at, previous, previousAt, rowBytes, bytesPerPixel, candidate, best);
                    if (sum < best)
                    {
                        best = sum;
                        bestRow = candidate;
                    }
                }

                output.Write(bestRow, 0, bestRow.Length);
            }
        }

        private static int Magnitude(byte value) => value < 128 ? value : 256 - value;

        /// <summary>Filters one row into <paramref name="target"/> (from index 1) and returns the sum, or a value above <paramref name="limit"/> when it gives up early.</summary>
        private static long Filter(int filter, byte[] row, int at, byte[] previous, int previousAt, int length, int bpp, byte[] target, long limit)
        {
            long sum = 0;
            for (int i = 0; i < length; i++)
            {
                int x = row[at + i];
                int left = i >= bpp ? row[at + i - bpp] : 0;
                int up = previous[previousAt + i];
                int result;
                switch (filter)
                {
                    case 1: result = x - left; break;
                    case 2: result = x - up; break;
                    case 3: result = x - ((left + up) >> 1); break;
                    default:
                        int upLeft = i >= bpp ? previous[previousAt + i - bpp] : 0;
                        result = x - Paeth(left, up, upLeft);
                        break;
                }
                byte b = (byte)result;
                target[i + 1] = b;
                sum += b < 128 ? b : 256 - b;
                if (sum >= limit)
                    return sum;     // no better than the best so far: the rest of this candidate is not needed
            }
            return sum;
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            return pb <= pc ? b : c;
        }
    }
}
