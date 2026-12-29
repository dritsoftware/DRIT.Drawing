using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// Decodes one page (IFD) of a TIFF into a 32-bit ARGB bitmap.
    /// <list type="bullet">
    /// <item>Compressions: none, CCITT modified Huffman, Group 3 and Group 4 fax, LZW, JPEG, old-style JPEG, Deflate, PackBits.</item>
    /// <item>Colour models: bilevel and grey (WhiteIsZero, BlackIsZero), RGB, palette, CMYK, and YCbCr (subsampled; in JPEG, old-style JPEG or the byte compressions).</item>
    /// <item>Unsigned integer samples of 1 to 16, 24, 32 or 64 bits, signed integers of 8, 16, 32 or 64 bits and floating-point
    /// samples of 16, 32 or 64 bits, in strips or tiles, contiguous or planar, with the horizontal predictor (8 to 64 bits), the
    /// floating-point predictor and alpha. Samples are shown as 8 bits by the rule in <see cref="TiffSamples"/>.</item>
    /// </list>
    /// Old-style JPEG needs the tables in tags 519 to 521; a file that only has the whole stream in tags 513 and 514 is refused.
    /// Anything else is refused with <see cref="NotSupportedException"/>, and a malformed page with
    /// <see cref="InvalidDataException"/>, never decoded as garbage.
    /// </summary>
    internal static partial class TiffPageDecoder
    {
        private const int MaxSegments = 1 << 20;
        private const int MaxJpegTables = 1 << 20;

        private sealed class Page
        {
            public int Width, Height, Compression, Photometric, Planar, SamplesPerPixel, BitsPerSample;
            public int ColorSamples, AlphaIndex = -1, Predictor, FillOrder;
            /// <summary>YCbCr chroma subsampling (YCbCrSubSampling, 530): luma samples per chroma sample across and down.</summary>
            public int SubH = 2, SubV = 2;
            /// <summary>1 unsigned integer, 2 signed integer, 3 floating point.</summary>
            public int SampleFormat = 1;
            public bool AssociatedAlpha;
            public int[]? ColorMap;
            /// <summary>Per sample: the value shown as black and the span to white; a span of 0 means "no range" (signed samples use the sign-bit rule).</summary>
            public double[]? RangeMin, RangeSpan;
        }

        public static Bitmap Decode(byte[] file, TiffDirectory d)
        {
            var p = ReadPage(d);
            var bmp = new Bitmap(p.Width, p.Height, PixelFormat.Format32bppArgb);
            bmp._rawFormat = ImageFormat.Tiff;
            ReadResolution(d, bmp);
            ReadProperties(d, bmp);

            if (p.Compression == 7)
                DecodeJpeg(file, d, p, bmp);
            else if (p.Compression == 6)
                DecodeOldJpeg(file, d, p, bmp);
            else if (p.Photometric == 6)
                DecodeYCbCr(file, d, p, bmp);
            else if (p.Photometric == 32844 || p.Photometric == 32845)
                DecodeLogLuv(file, d, p, bmp);
            else
            {
                var damage = new List<string>();
                ConvertToArgb(DecodePlanes(file, d, p, damage), d.LittleEndian, p, bmp);
                foreach (string message in damage)
                    bmp.AddDecodeWarning("The TIFF is cut short or damaged: " + message + ".");
            }
            return bmp;
        }

        // ── Capabilities ──────────────────────────────────────────────────────────

        private static Page ReadPage(TiffDirectory d)
        {
            var p = new Page();
            long compression = d.Single(259, 1);
            if (!IsKnownCompression(compression))
                throw new NotSupportedException($"TIFF compression {compression} is not supported.");
            p.Compression = (int)compression;

            if (!d.Has(262))
                throw new InvalidDataException("TIFF PhotometricInterpretation is missing.");
            p.Photometric = (int)d.Single(262, 2);

            long planar = d.Single(284, 1);
            if (planar != 1 && planar != 2)
                throw new InvalidDataException($"TIFF PlanarConfiguration {planar} is not defined.");
            p.Planar = (int)planar;

            long spp = d.Single(277, 1);
            if (spp < 1 || spp > 16)
                throw new NotSupportedException($"TIFF with {spp} samples per pixel is not supported.");
            p.SamplesPerPixel = (int)spp;

            long[] bits = d.Values(258, 1);
            if (bits.Length != 1 && bits.Length != spp)
                throw new InvalidDataException("TIFF BitsPerSample count does not match SamplesPerPixel.");
            foreach (long b in bits)
            {
                if (b != bits[0])
                    throw new NotSupportedException("TIFF samples of different sizes are not supported.");
            }
            long[] formats = d.Values(339, 1);
            foreach (long format in formats)
            {
                if (format != formats[0])
                    throw new NotSupportedException("TIFF samples of different formats are not supported.");
            }
            if (formats[0] < 1 || formats[0] > 3)
                throw new NotSupportedException($"TIFF sample format {formats[0]} is not supported.");
            p.SampleFormat = (int)formats[0];

            long depth = bits[0];
            bool supportedDepth = p.SampleFormat == 1 ? depth >= 1 && (depth <= 16 || depth == 24 || depth == 32 || depth == 64)
                : p.SampleFormat == 2 ? depth == 8 || depth == 16 || depth == 32 || depth == 64
                : depth == 16 || depth == 32 || depth == 64;
            if (!supportedDepth)
            {
                string kind = p.SampleFormat == 1 ? "" : p.SampleFormat == 2 ? "signed " : "floating-point ";
                throw new NotSupportedException($"TIFF with {depth}-bit {kind}samples is not supported.");
            }
            p.BitsPerSample = (int)depth;

            long width = d.Require(256, "ImageWidth");
            long height = d.Require(257, "ImageLength");
            if (width > int.MaxValue || height > int.MaxValue)
                throw new InvalidDataException("TIFF dimensions exceed the supported range.");
            p.Width = (int)width;
            p.Height = (int)height;
            CodecValidation.ValidateDimensions(p.Width, p.Height, "TIFF");
            CodecValidation.CheckedBufferLength((long)p.Width * p.Height * 4, "TIFF decoded pixels");

            if (p.Compression == 32809 && (p.BitsPerSample != 4 || p.SamplesPerPixel != 1))
                throw new NotSupportedException("TIFF ThunderScan data is 4-bit grey, one sample per pixel.");

            p.ColorSamples = ColorSamples(d, p);
            if (p.SamplesPerPixel < p.ColorSamples)
                throw new InvalidDataException(
                    $"TIFF photometric interpretation {p.Photometric} needs {p.ColorSamples} samples per pixel; the image has {p.SamplesPerPixel}.");

            if (p.SampleFormat != 1)
                ReadRange(d, p);

            // Alpha: the first extra sample when ExtraSamples says 1 (associated, premultiplied) or 2 (unassociated);
            // 0 or absent means the extra sample is not alpha.
            if (p.SamplesPerPixel > p.ColorSamples)
            {
                long extra = d.Values(338, 0)[0];
                if (extra == 1 || extra == 2)
                {
                    p.AlphaIndex = p.ColorSamples;
                    p.AssociatedAlpha = extra == 1;
                }
            }

            if (p.Compression == 2 || p.Compression == 3 || p.Compression == 4)
            {
                if (p.BitsPerSample != 1 || p.SamplesPerPixel != 1)
                    throw new InvalidDataException("TIFF CCITT compression needs one sample of one bit per pixel.");
            }

            long predictor = d.Single(317, 1);
            if (predictor != 1 && predictor != 2 && predictor != 3)
                throw new InvalidDataException($"TIFF Predictor {predictor} is not defined.");
            if (predictor == 2 && p.BitsPerSample != 8 && p.BitsPerSample != 16 && p.BitsPerSample != 32 && p.BitsPerSample != 64)
                throw new NotSupportedException($"TIFF horizontal predictor with {p.BitsPerSample}-bit samples is not supported.");
            if (predictor == 3 && p.SampleFormat != 3)
                throw new InvalidDataException("TIFF floating-point predictor (3) needs floating-point samples.");
            p.Predictor = (int)predictor;

            long fillOrder = d.Single(266, 1);
            if (fillOrder != 1 && fillOrder != 2)
                throw new InvalidDataException($"TIFF FillOrder {fillOrder} is not defined.");
            p.FillOrder = (int)fillOrder;
            return p;
        }

        /// <summary>SMinSampleValue and SMaxSampleValue (340, 341) per sample; floating-point samples default to 0.0 to 1.0.</summary>
        private static void ReadRange(TiffDirectory d, Page p)
        {
            double[]? mins = d.Doubles(340), maxs = d.Doubles(341);
            int n = p.SamplesPerPixel;
            p.RangeMin = new double[n];
            p.RangeSpan = new double[n];
            for (int s = 0; s < n; s++)
            {
                double min = mins != null && mins.Length > 0 ? mins[mins.Length == n ? s : 0] : double.NaN;
                double max = maxs != null && maxs.Length > 0 ? maxs[maxs.Length == n ? s : 0] : double.NaN;
                if (!double.IsNaN(min) && !double.IsNaN(max) && !double.IsInfinity(min) && !double.IsInfinity(max) && max > min)
                {
                    p.RangeMin[s] = min;
                    p.RangeSpan[s] = max - min;
                }
                else if (p.SampleFormat == 3)
                {
                    p.RangeMin[s] = 0;
                    p.RangeSpan[s] = 1;
                }
            }
        }

        private static bool IsKnownCompression(long c)
            => c == 1 || c == 2 || c == 3 || c == 4 || c == 5 || c == 6 || c == 7 || c == 8 || c == 32946 || c == 32773 || c == 32809 || c == 34676 || c == 34677;

        private static int ColorSamples(TiffDirectory d, Page p)
        {
            switch (p.Photometric)
            {
                case 0: // WhiteIsZero
                case 1: // BlackIsZero
                    return 1;
                case 2: // RGB
                    return 3;
                case 3: // Palette
                    if (p.SampleFormat != 1)
                        throw new NotSupportedException("TIFF palette images with signed or floating-point indices are not supported.");
                    if (p.BitsPerSample > 16)
                        throw new NotSupportedException($"TIFF palette images with {p.BitsPerSample}-bit indices are not supported.");
                    int entries = 1 << p.BitsPerSample;
                    if (!d.Has(320))
                        throw new InvalidDataException("TIFF ColorMap is missing for a palette image.");
                    long[] map = d.Values(320, 0, maxCount: 3 * entries);
                    if (map.Length != 3 * entries)
                        throw new InvalidDataException($"TIFF ColorMap has {map.Length} values; a {p.BitsPerSample}-bit palette needs {3 * entries}.");
                    p.ColorMap = new int[map.Length];
                    for (int i = 0; i < map.Length; i++) p.ColorMap[i] = (int)(map[i] >> 8);
                    return 1;
                case 5: // Separated
                    if (d.Single(332, 1) != 1)
                        throw new NotSupportedException("TIFF separated images other than CMYK (InkSet 1) are not supported.");
                    if (d.Single(334, 4) != 4)
                        throw new NotSupportedException("TIFF separated images with other than four inks are not supported.");
                    return 4;
                case 6: // YCbCr: converted by the JPEG decoder, or, in the other compressions, by DecodeYCbCr
                    ReadYCbCr(d, p);
                    return 3;
                case 32844: // LogL (SGI)
                    ReadLogLuv(p);
                    return 1;
                case 32845: // LogLuv (SGI)
                    ReadLogLuv(p);
                    return 3;
                default:
                    throw new NotSupportedException($"TIFF photometric interpretation {p.Photometric} is not supported.");
            }
        }

        // ── Strips and tiles ──────────────────────────────────────────────────────

        /// <summary>Where each strip or tile goes: a rectangle of the image in one plane.</summary>
        private readonly struct Segment
        {
            public Segment(long offset, long count, int plane, int x, int y, int width, int rows)
            {
                Offset = offset; Count = count; Plane = plane; X = x; Y = y; Width = width; Rows = rows;
            }

            public long Offset { get; }
            public long Count { get; }
            public int Plane { get; }
            public int X { get; }
            public int Y { get; }
            /// <summary>Pixels in a row of the segment's data (the tile width for tiles).</summary>
            public int Width { get; }
            /// <summary>Rows in the segment's data (the tile length for tiles).</summary>
            public int Rows { get; }
        }

        private static Segment[] Segments(TiffDirectory d, Page p)
        {
            int planes = p.Planar == 2 ? p.SamplesPerPixel : 1;
            bool tiled = d.Has(322) || d.Has(323) || d.Has(324) || d.Has(325);
            long[] offsets, counts;
            int segWidth, segRows, across, down;

            if (tiled)
            {
                long tw = d.Require(322, "TileWidth"), tl = d.Require(323, "TileLength");
                // Some writers list the tiles under StripOffsets and StripByteCounts; libtiff reads either pair.
                int offsetsTag = d.Has(324) ? 324 : 273, countsTag = d.Has(325) ? 325 : 279;
                if (!d.Has(offsetsTag) || !d.Has(countsTag))
                    throw new InvalidDataException("TIFF TileOffsets or TileByteCounts is missing.");
                if (tw <= 0 || tl <= 0 || tw > CodecValidation.MaxDimension || tl > CodecValidation.MaxDimension)
                    throw new InvalidDataException("TIFF tile size is outside the supported range.");
                segWidth = (int)tw;
                segRows = (int)tl;
                across = (int)((p.Width + tw - 1) / tw);
                down = (int)((p.Height + tl - 1) / tl);
                offsets = d.Values(offsetsTag, 0, maxCount: MaxSegments);
                counts = d.Values(countsTag, 0, maxCount: MaxSegments);
            }
            else
            {
                if (!d.Has(273) || !d.Has(279))
                    throw new InvalidDataException("TIFF StripOffsets or StripByteCounts is missing.");
                long rps = d.Single(278, p.Height);
                if (rps <= 0 || rps > p.Height) rps = p.Height;
                segWidth = p.Width;
                segRows = (int)rps;
                across = 1;
                down = (int)((p.Height + rps - 1) / rps);
                offsets = d.Values(273, 0, maxCount: MaxSegments);
                counts = d.Values(279, 0, maxCount: MaxSegments);
            }

            long needed = (long)across * down * planes;
            if (needed > MaxSegments)
                throw new InvalidDataException("TIFF has more strips or tiles than the supported range.");
            if (offsets.Length != counts.Length)
                throw new InvalidDataException("TIFF strip offsets and byte counts do not match.");
            if (offsets.Length < needed)
                throw new InvalidDataException($"TIFF has {offsets.Length} strips or tiles; the image needs {needed}.");

            var segments = new Segment[needed];
            int perPlane = across * down;
            for (int i = 0; i < segments.Length; i++)
            {
                int plane = i / perPlane, index = i % perPlane;
                int x = (index % across) * segWidth, y = (index / across) * segRows;
                int rows = tiled ? segRows : Math.Min(segRows, p.Height - y);
                segments[i] = new Segment(offsets[i], counts[i], plane, x, y, segWidth, rows);
            }
            return segments;
        }

        private static byte[] SegmentData(byte[] file, Segment s, bool lenient = false)
        {
            if (lenient && s.Offset >= 0 && s.Offset < file.Length && s.Count > 0 && s.Offset + s.Count > file.Length)
            {
                // A file that ends inside this strip: the bytes that are there.
                var partial = new byte[file.Length - s.Offset];
                Buffer.BlockCopy(file, (int)s.Offset, partial, 0, partial.Length);
                return partial;
            }
            CodecValidation.ValidateRange(s.Offset, s.Count, file.Length, "TIFF strip");
            var data = new byte[s.Count];
            Buffer.BlockCopy(file, (int)s.Offset, data, 0, data.Length);
            return data;
        }

        // ── Samples ───────────────────────────────────────────────────────────────

        /// <summary>Decodes every strip or tile into planes of packed sample rows (one plane, or one per sample when planar).</summary>
        private static byte[][] DecodePlanes(byte[] file, TiffDirectory d, Page p, List<string>? damage = null)
        {
            int planes = p.Planar == 2 ? p.SamplesPerPixel : 1;
            int samplesInPlane = p.Planar == 2 ? 1 : p.SamplesPerPixel;
            int planeRowBytes = CodecValidation.CheckedBufferLength(((long)p.Width * samplesInPlane * p.BitsPerSample + 7) / 8, "TIFF row");
            int planeBytes = CodecValidation.CheckedBufferLength((long)planeRowBytes * p.Height, "TIFF pixel data");
            CodecValidation.CheckedBufferLength((long)planeBytes * planes, "TIFF pixel data");

            var result = new byte[planes][];
            for (int i = 0; i < planes; i++) result[i] = new byte[planeBytes];

            bool lenient = !DecodePolicy.Strict;
            int total = 0, failed = 0, partial = 0;
            InvalidDataException? firstFailure = null;
            foreach (Segment s in Segments(d, p))
            {
                total++;
                try
                {
                    long segRowBits = (long)s.Width * samplesInPlane * p.BitsPerSample;
                    int segRowBytes = CodecValidation.CheckedBufferLength((segRowBits + 7) / 8, "TIFF strip row");
                    int expected = CodecValidation.CheckedBufferLength((long)segRowBytes * s.Rows, "TIFF strip");
                    byte[] data = SegmentData(file, s, lenient);
                    if (p.FillOrder == 2 && (p.Compression == 1 || p.Compression == 2 || p.Compression == 3 || p.Compression == 4 || p.Compression == 32773))
                        ReverseBits(data);

                    byte[] decoded = Decompress(d, p, data, expected, s, lenient, out bool endsEarly);
                    if (endsEarly)
                        partial++;
                    if (p.Predictor == 2)
                        UndoHorizontalPredictor(decoded, segRowBytes, s.Rows, s.Width, samplesInPlane, p.BitsPerSample, d.LittleEndian);
                    else if (p.Predictor == 3)
                        UndoFloatingPointPredictor(decoded, segRowBytes, s.Rows, s.Width, samplesInPlane, p.BitsPerSample, d.LittleEndian);

                    byte[] plane = result[s.Plane];
                    if (s.X == 0 && segRowBytes == planeRowBytes)
                    {
                        int rows = Math.Min(s.Rows, p.Height - s.Y);
                        Buffer.BlockCopy(decoded, 0, plane, s.Y * planeRowBytes, rows * planeRowBytes);
                    }
                    else
                    {
                        long x0Bits = (long)s.X * samplesInPlane * p.BitsPerSample;
                        if (x0Bits % 8 != 0)
                            throw new NotSupportedException("TIFF tiles whose width is not a whole number of bytes are not supported.");
                        int x0Bytes = (int)(x0Bits / 8);
                        int copy = Math.Min(segRowBytes, planeRowBytes - x0Bytes);
                        for (int r = 0; r < s.Rows && s.Y + r < p.Height; r++)
                            Buffer.BlockCopy(decoded, r * segRowBytes, plane, (s.Y + r) * planeRowBytes + x0Bytes, copy);
                    }
                }
                catch (InvalidDataException ex) when (lenient)
                {
                    // This strip or tile cannot be read; the rest of the picture still can. Its area stays black (zero samples).
                    failed++;
                    firstFailure ??= ex;
                }
            }

            if (failed == total && firstFailure != null)
                throw firstFailure;
            if (failed > 0)
                damage?.Add($"{failed} of {total} strips or tiles could not be read ({firstFailure!.Message.TrimEnd('.')}); their area is black");
            if (partial > 0)
                damage?.Add($"{partial} of {total} strips or tiles end early; the rows that are missing are black");
            return result;
        }

        private static byte[] Decompress(TiffDirectory d, Page p, byte[] data, int expected, Segment s)
            => Decompress(d, p, data, expected, s, lenient: false, out _);

        /// <summary>Decompresses a strip or tile. When <paramref name="lenient"/> data that ends early gives the rows it holds (the rest is zero) and <paramref name="endsEarly"/> is true.</summary>
        private static byte[] Decompress(TiffDirectory d, Page p, byte[] data, int expected, Segment s, bool lenient, out bool endsEarly)
        {
            endsEarly = false;
            byte[] decoded;
            int produced;
            switch (p.Compression)
            {
                case 1:
                    if (data.Length < expected)
                    {
                        if (!lenient || data.Length == 0)
                            throw new InvalidDataException("TIFF strips hold fewer bytes than the image needs.");
                        endsEarly = true;
                        decoded = new byte[expected];
                        Buffer.BlockCopy(data, 0, decoded, 0, data.Length);
                        return decoded;
                    }
                    if (data.Length == expected) return data;
                    decoded = new byte[expected];
                    Buffer.BlockCopy(data, 0, decoded, 0, expected);
                    return decoded;

                case 2:
                case 3:
                case 4:
                    return DecodeCcitt(d, p, data, s);

                case 5:
                    decoded = TiffDecompression.Lzw(data, expected, out produced);
                    break;

                case 8:
                case 32946:
                    decoded = TiffDecompression.Deflate(data, expected, out produced);
                    break;

                case 32773:
                    decoded = TiffDecompression.PackBits(data, expected, out produced);
                    break;

                case 32809:
                    decoded = TiffDecompression.ThunderScan(data, s.Width, s.Rows, expected, out produced);
                    break;

                default:
                    throw new NotSupportedException($"TIFF compression {p.Compression} is not supported.");
            }

            if (produced < expected)
            {
                if (!lenient || produced == 0)
                    throw new InvalidDataException($"TIFF compressed strip holds {produced} bytes; the image needs {expected}.");
                endsEarly = true;
            }
            return decoded;
        }

        /// <summary>
        /// CCITT data codes "white" and "black" runs. As libtiff does, a white run is 0 bits and a black run 1 bits whatever
        /// the photometric interpretation, which then says how 0 and 1 are shown (with BlackIsZero a white run shows black).
        /// Rows the data does not reach are 0 bits, as libtiff leaves them.
        /// </summary>
        private static byte[] DecodeCcitt(TiffDirectory d, Page p, byte[] data, Segment s)
        {
            var parameters = new CcittFaxParameters
            {
                Columns = s.Width,
                Rows = s.Rows,
                BlackIs1 = true,
            };
            if (p.Compression == 2)
            {
                parameters.ModifiedHuffman = true;
            }
            else if (p.Compression == 3)
            {
                long options = d.Single(292, 0);
                if ((options & 2) != 0)
                    throw new NotSupportedException("TIFF Group 3 uncompressed mode is not supported.");
                parameters.K = (options & 1) != 0 ? 1 : 0;
            }
            else
            {
                long options = d.Single(293, 0);
                if ((options & 2) != 0)
                    throw new NotSupportedException("TIFF Group 4 uncompressed mode is not supported.");
                parameters.K = -1;
            }

            byte[]? rows = CcittFaxDecoder.Decode(data, parameters, out _);
            if (rows == null)
                throw new InvalidDataException("TIFF CCITT strip holds no row that can be read.");
            return rows;
        }

        private static void UndoHorizontalPredictor(byte[] data, int rowBytes, int rows, int width, int samples, int bits, bool littleEndian)
        {
            int count = width * samples;
            for (int r = 0; r < rows; r++)
            {
                int row = r * rowBytes;
                if (bits == 8)
                {
                    for (int i = samples; i < count; i++)
                        data[row + i] = (byte)(data[row + i] + data[row + i - samples]);
                }
                else if (bits == 16)
                {
                    for (int i = samples; i < count; i++)
                    {
                        int at = row + 2 * i, before = row + 2 * (i - samples);
                        int value = Read16(data, at, littleEndian) + Read16(data, before, littleEndian);
                        if (littleEndian) { data[at] = (byte)value; data[at + 1] = (byte)(value >> 8); }
                        else { data[at] = (byte)(value >> 8); data[at + 1] = (byte)value; }
                    }
                }
                else
                {
                    // 32 and 64 bits: the words are added as integers, whatever they hold (floating-point samples included).
                    int bytes = bits / 8;
                    for (int i = samples; i < count; i++)
                    {
                        int at = row + bytes * i, before = row + bytes * (i - samples);
                        WriteWord(data, at, bytes, littleEndian, ReadWord(data, at, bytes, littleEndian) + ReadWord(data, before, bytes, littleEndian));
                    }
                }
            }
        }

        /// <summary>
        /// The floating-point predictor (3, Adobe Technical Note 3), as libtiff undoes it: each row is first accumulated byte by byte
        /// with the distance of one pixel (every byte adds the byte one pixel before it), which leaves the row as byte planes — all
        /// most significant bytes, then the next byte of every word, and so on — that are then interleaved back into words in the
        /// file's byte order.
        /// </summary>
        private static void UndoFloatingPointPredictor(byte[] data, int rowBytes, int rows, int width, int samples, int bits, bool littleEndian)
        {
            int bytes = bits / 8, words = width * samples, length = words * bytes;
            var planes = new byte[length];
            for (int r = 0; r < rows; r++)
            {
                int row = r * rowBytes;
                for (int i = samples; i < length; i++)
                    data[row + i] = (byte)(data[row + i] + data[row + i - samples]);
                Buffer.BlockCopy(data, row, planes, 0, length);
                for (int w = 0; w < words; w++)
                {
                    for (int b = 0; b < bytes; b++)
                        data[row + bytes * w + b] = planes[(littleEndian ? bytes - 1 - b : b) * words + w];
                }
            }
        }

        private static ulong ReadWord(byte[] data, int at, int bytes, bool littleEndian)
        {
            ulong value = 0;
            for (int i = 0; i < bytes; i++)
                value |= (ulong)data[at + (littleEndian ? i : bytes - 1 - i)] << (8 * i);
            return value;
        }

        private static void WriteWord(byte[] data, int at, int bytes, bool littleEndian, ulong value)
        {
            for (int i = 0; i < bytes; i++)
                data[at + (littleEndian ? i : bytes - 1 - i)] = (byte)(value >> (8 * i));
        }

        private static int Read16(byte[] data, int at, bool littleEndian)
            => littleEndian ? data[at] | (data[at + 1] << 8) : (data[at] << 8) | data[at + 1];

        private static void ReverseBits(byte[] data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                int b = data[i];
                b = ((b & 0xF0) >> 4) | ((b & 0x0F) << 4);
                b = ((b & 0xCC) >> 2) | ((b & 0x33) << 2);
                b = ((b & 0xAA) >> 1) | ((b & 0x55) << 1);
                data[i] = (byte)b;
            }
        }

        // ── Pixels ────────────────────────────────────────────────────────────────

        private static void ConvertToArgb(byte[][] planes, bool littleEndian, Page p, Bitmap bmp)
        {
            int planar = p.Planar, spp = p.SamplesPerPixel, bps = p.BitsPerSample;
            int samplesInPlane = planar == 2 ? 1 : spp;
            int planeRowBytes = (int)(((long)p.Width * samplesInPlane * bps + 7) / 8);
            int max = bps <= 16 ? (1 << bps) - 1 : 0;
            byte[] pixels = bmp._pixels;

            for (int y = 0; y < p.Height; y++)
            {
                int rowStart = y * planeRowBytes;
                int dst = y * bmp._stride;
                for (int x = 0; x < p.Width; x++, dst += 4)
                {
                    int r, g, b, a = 255;
                    switch (p.Photometric)
                    {
                        case 0:
                            r = g = b = 255 - Level(0);
                            break;
                        case 1:
                            r = g = b = Level(0);
                            break;
                        case 3:
                            int index = Raw(0), entries = 1 << bps;
                            r = p.ColorMap![index];
                            g = p.ColorMap[entries + index];
                            b = p.ColorMap[2 * entries + index];
                            break;
                        case 5:
                            int k = Level(3);
                            r = Jpeg.ColorConverter.CmykChannelToRgb(Level(0), k);
                            g = Jpeg.ColorConverter.CmykChannelToRgb(Level(1), k);
                            b = Jpeg.ColorConverter.CmykChannelToRgb(Level(2), k);
                            break;
                        default:
                            r = Level(0);
                            g = Level(1);
                            b = Level(2);
                            break;
                    }

                    if (p.AlphaIndex >= 0)
                    {
                        a = Level(p.AlphaIndex);
                        if (p.AssociatedAlpha)
                        {
                            // Associated alpha is premultiplied; the bitmap stores straight alpha.
                            if (a == 0) { r = g = b = 0; }
                            else
                            {
                                r = Math.Min(255, (r * 255 + a / 2) / a);
                                g = Math.Min(255, (g * 255 + a / 2) / a);
                                b = Math.Min(255, (b * 255 + a / 2) / a);
                            }
                        }
                    }

                    pixels[dst] = (byte)b;
                    pixels[dst + 1] = (byte)g;
                    pixels[dst + 2] = (byte)r;
                    pixels[dst + 3] = (byte)a;

                    // Sample s of this pixel scaled to 0-255: samples under 8 bits are stretched, deeper samples keep their
                    // most significant 8 bits (the high byte of a 16-bit sample, as libtiff shows it).
                    int Level(int s)
                    {
                        byte[] plane = planar == 2 ? planes[s] : planes[0];
                        int i = planar == 2 ? x : x * spp + s;
                        if (p.SampleFormat != 1)
                            return SignedOrFloatLevel(p, plane, rowStart + (bps / 8) * i, s, littleEndian);
                        switch (bps)
                        {
                            case 8: return plane[rowStart + i];
                            case 16: return plane[rowStart + 2 * i + (littleEndian ? 1 : 0)];
                            case 24: return plane[rowStart + 3 * i + (littleEndian ? 2 : 0)];
                            case 32: return plane[rowStart + 4 * i + (littleEndian ? 3 : 0)];
                            case 64: return plane[rowStart + 8 * i + (littleEndian ? 7 : 0)];
                            default:
                                int value = PackedSample(plane, rowStart, i, bps);
                                return bps < 8 ? value * 255 / max : value >> (bps - 8);
                        }
                    }

                    // The unscaled value of sample s (a palette index: at most 16 bits).
                    int Raw(int s)
                    {
                        byte[] plane = planar == 2 ? planes[s] : planes[0];
                        int i = planar == 2 ? x : x * spp + s;
                        switch (bps)
                        {
                            case 8: return plane[rowStart + i];
                            case 16: return Read16(plane, rowStart + 2 * i, littleEndian);
                            default: return PackedSample(plane, rowStart, i, bps);
                        }
                    }
                }
            }
        }

        /// <summary>Sample <paramref name="s"/> (a signed integer or a floating-point value at <paramref name="at"/>) shown as 0-255; see <see cref="TiffSamples"/>.</summary>
        private static int SignedOrFloatLevel(Page p, byte[] plane, int at, int s, bool littleEndian)
        {
            int bps = p.BitsPerSample;
            ulong word = ReadWord(plane, at, bps / 8, littleEndian);
            if (p.SampleFormat == 2)
            {
                if (p.RangeSpan == null || p.RangeSpan[s] <= 0)
                    return (int)((word ^ (1UL << (bps - 1))) >> (bps - 8));   // offset-binary: flip the sign bit
                long value = bps == 8 ? (sbyte)word : bps == 16 ? (short)word : bps == 32 ? (int)word : (long)word;
                return TiffSamples.Level(value, p.RangeMin![s], p.RangeSpan[s]);
            }

            double x = bps == 16 ? TiffSamples.Half((uint)word) : bps == 32 ? TiffSamples.Single((uint)word) : BitConverter.Int64BitsToDouble((long)word);
            return TiffSamples.Level(x, p.RangeMin![s], p.RangeSpan![s]);
        }

        /// <summary>
        /// Sample <paramref name="index"/> of a row whose samples are packed as one stream of bits, most significant bit first
        /// whatever the byte order (TIFF 6.0 section 2): any width up to 16 bits that is not a whole number of bytes.
        /// </summary>
        private static int PackedSample(byte[] plane, int rowStart, int index, int bits)
        {
            long bit = (long)index * bits;
            int at = rowStart + (int)(bit >> 3);
            int window = 0;
            for (int i = 0; i < 3; i++)
                window = (window << 8) | (at + i < plane.Length ? plane[at + i] : 0);
            return (window >> (24 - (int)(bit & 7) - bits)) & ((1 << bits) - 1);
        }

        // ── JPEG ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Compression 7: every strip or tile is a JPEG stream; JPEGTables, when present, holds the tables the streams leave
        /// out. The JPEG decoder converts YCbCr, greyscale, RGB and CMYK data to colour itself.
        /// </summary>
        private static void DecodeJpeg(byte[] file, TiffDirectory d, Page p, Bitmap bmp)
        {
            if (p.Planar != 1)
                throw new NotSupportedException("TIFF planar JPEG images are not supported.");
            byte[]? tables = d.Bytes(347, MaxJpegTables);

            foreach (Segment s in Segments(d, p))
            {
                byte[] data = SegmentData(file, s);
                byte[] stream = tables == null ? data : MergeTables(tables, data);
                Bitmap part;
                try
                {
                    using var ms = new MemoryStream(stream, writable: false);
                    part = new Jpeg.JpegDecoder { FollowsTablesOnlyStream = tables != null }.Decode(ms);
                }
                catch (Exception ex) when (ex is not InvalidDataException && ex is not NotSupportedException && ex is not OutOfMemoryException)
                {
                    throw new InvalidDataException("TIFF JPEG strip cannot be decoded.", ex);
                }

                using (part)
                {
                    int width = Math.Min(s.Width, p.Width - s.X);
                    int rows = Math.Min(s.Rows, p.Height - s.Y);
                    if (part._width < width || part._height < rows)
                        throw new InvalidDataException("TIFF JPEG strip is smaller than the part of the image it covers.");
                    for (int r = 0; r < rows; r++)
                        Buffer.BlockCopy(part._pixels, r * part._stride, bmp._pixels, (s.Y + r) * bmp._stride + s.X * 4, width * 4);
                }
            }
        }

        /// <summary>The tables stream (SOI, tables, EOI) and an abbreviated strip stream (SOI, image, EOI) as one stream.</summary>
        private static byte[] MergeTables(byte[] tables, byte[] data)
        {
            int tablesLength = tables.Length;
            if (tablesLength >= 2 && tables[tablesLength - 2] == 0xFF && tables[tablesLength - 1] == 0xD9)
                tablesLength -= 2;
            int dataStart = data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8 ? 2 : 0;
            var merged = new byte[tablesLength + data.Length - dataStart];
            Buffer.BlockCopy(tables, 0, merged, 0, tablesLength);
            Buffer.BlockCopy(data, dataStart, merged, tablesLength, data.Length - dataStart);
            return merged;
        }

        // ── Resolution ────────────────────────────────────────────────────────────

        /// <summary>
        /// Descriptive tags as property items (the property ID is the tag number). The orientation is only reported: pixels stay as
        /// stored (see <see cref="Bitmap.GetPropertyItem"/>). A damaged tag is skipped; it never makes the page unreadable.
        /// </summary>
        private static void ReadProperties(TiffDirectory d, Bitmap bmp)
        {
            foreach (int tag in ImageMetadata.DescriptiveTags)
            {
                if (!d.Has(tag))
                    continue;
                try
                {
                    if (tag == ImageMetadata.Orientation)
                    {
                        long value = d.Single(tag, 0);
                        if (value >= 1 && value <= 8)
                            ImageMetadata.Add(bmp, ImageMetadata.OrientationItem((int)value));
                    }
                    else
                    {
                        byte[]? text = d.Text(tag, 64 * 1024);
                        text = text == null ? null : ImageMetadata.TextValue(text);
                        if (text != null)
                            ImageMetadata.Add(bmp, ImageMetadata.Item(tag, ImageMetadata.TypeAscii, text));
                    }
                }
                catch (InvalidDataException)
                {
                }
            }

            ExifTags.Read(d.File, 0, bmp, tiffFile: true, ifdOffset: d.Offset);

            try
            {
                bmp._metadata = MetadataReader.FromTiff(d.File, d.LittleEndian, d.BigTiff, d.Offset);
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException || ex is InvalidDataException)
            {
                // metadata never decides whether the picture can be read
            }

            ReadBlock(d, bmp, ImageMetadata.Xmp, ImageMetadata.TypeByte);
            ReadBlock(d, bmp, ImageMetadata.Iptc, ImageMetadata.TypeUndefined);

            if (d.Has(ImageMetadata.IccProfile))
            {
                try
                {
                    byte[]? profile = d.Bytes(ImageMetadata.IccProfile, 16 * 1024 * 1024);
                    if (profile != null && profile.Length >= 128)
                        ImageMetadata.Add(bmp, ImageMetadata.Item(ImageMetadata.IccProfile, ImageMetadata.TypeUndefined, profile));
                }
                catch (InvalidDataException)
                {
                }
            }
        }

        /// <summary>An XMP packet or an IPTC block as a property item; a damaged tag is skipped.</summary>
        private static void ReadBlock(TiffDirectory d, Bitmap bmp, int tag, short type)
        {
            if (!d.Has(tag))
                return;
            try
            {
                byte[]? value = d.Block(tag, 16 * 1024 * 1024);
                if (value != null && value.Length > 0)
                    ImageMetadata.Add(bmp, ImageMetadata.Item(tag, type, value));
            }
            catch (InvalidDataException)
            {
            }
        }

        private static void ReadResolution(TiffDirectory d, Bitmap bmp)
        {
            if (!d.Has(282) || !d.Has(283))
                return;
            long unit = d.Single(296, 2);
            if (unit != 2 && unit != 3)
                return;
            double scale = unit == 3 ? 2.54 : 1.0;
            double x = d.Rational(282), y = d.Rational(283);
            if (x > 0 && y > 0 && x < 1e6 && y < 1e6)
            {
                bmp._dpiX = (float)(x * scale);
                bmp._dpiY = (float)(y * scale);
            }
        }
    }
}
