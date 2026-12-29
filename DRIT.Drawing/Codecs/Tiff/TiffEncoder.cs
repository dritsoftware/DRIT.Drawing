using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>The compression tag value (259) a page is written with.</summary>
    internal enum TiffWriteCompression
    {
        None = 1,
        ModifiedHuffman = 2,
        Group3 = 3,
        Group4 = 4,
        Lzw = 5,
        Jpeg = 7,
        Deflate = 8,
        PackBits = 32773,
    }

    /// <summary>What the encoder parameters of one save call ask for.</summary>
    internal sealed class TiffEncodeOptions
    {
        public TiffWriteCompression Compression = TiffWriteCompression.None;

        /// <summary>Group 3 with two-dimensional rows (T4Options 1).</summary>
        public bool TwoDimensional;

        /// <summary>The requested bits per pixel (1, 8, 16, 24, 32, 48 or 64), or 0 for "as the bitmap is".</summary>
        public int ColorDepth;

        /// <summary>The SaveFlag value, or -1 when the parameter is absent.</summary>
        public int SaveFlag = -1;

        /// <summary>JPEG quality, 1 to 100.</summary>
        public int Quality = 75;

        /// <summary>The edge of square tiles in pixels, or 0 for strips.</summary>
        public int TileSize;

        /// <summary>Rows in each strip, or 0 for the default (one strip when uncompressed, about 8 KB of rows when compressed).</summary>
        public int RowsPerStrip;

        /// <summary>The predictor asked for: 1 none, 2 horizontal, or 0 for "as the compression and pixels call for".</summary>
        public int Predictor;

        /// <summary>The deflate level (0 to 9) of a Deflate page.</summary>
        public int DeflateLevel = 6;

        public bool IsCcitt => Compression == TiffWriteCompression.ModifiedHuffman || Compression == TiffWriteCompression.Group3
                               || Compression == TiffWriteCompression.Group4;

        public static TiffEncodeOptions Parse(EncoderParameters? parameters)
        {
            var options = new TiffEncodeOptions();
            if (parameters?.Param == null)
                return options;

            foreach (EncoderParameter parameter in parameters.Param)
            {
                if (parameter == null)
                    continue;
                if (parameter.Encoder == Encoder.Compression.Guid)
                    options.ReadCompression(parameter._valueLong);
                else if (parameter.Encoder == Encoder.ColorDepth.Guid)
                    options.ColorDepth = ReadColorDepth(parameter._valueLong);
                else if (parameter.Encoder == Encoder.SaveFlag.Guid)
                    options.SaveFlag = (int)Math.Max(-1, Math.Min(int.MaxValue, parameter._valueLong));
                else if (parameter.Encoder == Encoder.Quality.Guid)
                    options.Quality = (int)Math.Max(1, Math.Min(100, parameter._valueLong));
                else if (parameter.Encoder == Encoder.TileSize.Guid)
                    options.TileSize = ReadTileSize(parameter._valueLong);
                else if (parameter.Encoder == Encoder.RowsPerStrip.Guid)
                    options.RowsPerStrip = ReadRowsPerStrip(parameter._valueLong);
                else if (parameter.Encoder == Encoder.Predictor.Guid)
                    options.Predictor = ReadPredictor(parameter._valueLong);
                else if (parameter.Encoder == Encoder.CompressionLevel.Guid)
                    options.DeflateLevel = ReadDeflateLevel(parameter._valueLong);
            }

            if (options.RowsPerStrip > 0 && options.TileSize > 0)
                throw new ArgumentException("RowsPerStrip and TileSize cannot be combined: a page is written in strips or in tiles.");

            return options;
        }

        private void ReadCompression(long value)
        {
            TwoDimensional = false;
            switch ((EncoderValue)value)
            {
                case EncoderValue.CompressionNone: Compression = TiffWriteCompression.None; break;
                case EncoderValue.CompressionLZW: Compression = TiffWriteCompression.Lzw; break;
                case EncoderValue.CompressionDeflate: Compression = TiffWriteCompression.Deflate; break;
                case EncoderValue.CompressionRle:
                case EncoderValue.CompressionPackBits: Compression = TiffWriteCompression.PackBits; break;
                case EncoderValue.CompressionCCITT3: Compression = TiffWriteCompression.Group3; break;
                case EncoderValue.CompressionCCITT3TwoDimensional: Compression = TiffWriteCompression.Group3; TwoDimensional = true; break;
                case EncoderValue.CompressionCCITT4: Compression = TiffWriteCompression.Group4; break;
                case EncoderValue.CompressionModifiedHuffman: Compression = TiffWriteCompression.ModifiedHuffman; break;
                case EncoderValue.CompressionJpeg: Compression = TiffWriteCompression.Jpeg; break;
                default:
                    throw new NotSupportedException("The TIFF encoder does not know the compression value " + value + ".");
            }
        }

        private static int ReadColorDepth(long value)
        {
            if (value == 1 || value == 8 || value == 16 || value == 24 || value == 32 || value == 48 || value == 64)
                return (int)value;
            throw new NotSupportedException("The TIFF encoder writes 1, 8, 16, 24, 32, 48 or 64 bits per pixel; " + value + " is not supported.");
        }

        private static int ReadRowsPerStrip(long value)
        {
            if (value < 1 || value > int.MaxValue)
                throw new ArgumentException("The TIFF rows per strip must be 1 or more; " + value + " is not.");
            return (int)value;
        }

        private static int ReadPredictor(long value)
        {
            if (value != 1 && value != 2)
                throw new NotSupportedException("The TIFF encoder writes predictor 1 (none) or 2 (horizontal); " + value + " is not supported.");
            return (int)value;
        }

        private static int ReadDeflateLevel(long value)
        {
            if (value < 0 || value > 9)
                throw new ArgumentException("The compression level is 0 to 9.");
            return (int)value;
        }

        private static int ReadTileSize(long value)
        {
            if (value < 16 || value > 32768 || value % 16 != 0)
                throw new ArgumentException("The TIFF tile size must be a multiple of 16 from 16 to 32768; " + value + " is not.");
            return (int)value;
        }
    }

    /// <summary>
    /// Writes one bitmap as one TIFF page: little-endian classic TIFF; RGB, RGBA (unassociated alpha), grey, bilevel or
    /// palette in 8 bits, RGB, RGBA or grey in 16 bits; uncompressed, LZW, Deflate, PackBits, CCITT (bilevel) or JPEG (RGB),
    /// in strips or square tiles.
    /// </summary>
    /// <remarks>
    /// With no parameters the layout is the one this encoder always wrote, byte for byte:
    /// <c>[IFD][BitsPerSample][XResolution][YResolution][pixels]</c> as one uncompressed strip.
    /// </remarks>
    internal static class TiffEncoder
    {
        // The resolution as a rational: whole dots per inch as n/1 (the bytes of earlier versions), a fraction in thousandths.
        private static void WriteResolution(BinaryWriter writer, float dpi)
        {
            double value = Math.Min(Math.Max(dpi, 1.0), 1000000.0);
            double whole = Math.Round(value);
            if (Math.Abs(value - whole) < 0.0005)
            {
                writer.Write((uint)whole);
                writer.Write(1u);
            }
            else
            {
                writer.Write((uint)Math.Round(value * 1000));
                writer.Write(1000u);
            }
        }

        private const ushort Short = 3;
        private const ushort Long = 4;
        private const ushort Rational = 5;

        // Compressed pages are cut into strips of about this many uncompressed bytes (libtiff's default); JPEG strips are larger
        // because every one carries its own tables.
        private const int TargetStripBytes = 8192;
        private const int TargetJpegStripBytes = 65536;
        private const int MaxSegments = 1 << 20;

        private enum Kind { Rgb, Rgba, Grey, Bilevel, Palette, Rgb16, Rgba16, Grey16 }

        /// <summary>A page ready to be written: the bytes up to the strip data, then the strips or tiles.</summary>
        internal sealed class Page
        {
            public Page(byte[] head, byte[][] strips, int nextPointer)
            {
                Head = head;
                Strips = strips;
                NextPointer = nextPointer;
            }

            public byte[] Head { get; }
            public byte[][] Strips { get; }

            /// <summary>Where, in <see cref="Head"/>, the "next directory" field is.</summary>
            public int NextPointer { get; }

            public long Length
            {
                get
                {
                    long length = Head.Length;
                    foreach (byte[] strip in Strips) length += strip.Length;
                    return length;
                }
            }
        }

        /// <summary>
        /// Builds the page whose directory starts at <paramref name="ifdOffset"/> (file offsets are absolute, so the page
        /// can be written anywhere); <see cref="Page.NextPointer"/> is where the "next directory" field is, for
        /// chaining a following page.
        /// </summary>
        public static Page BuildPage(Bitmap bitmap, TiffEncodeOptions options, long ifdOffset)
        {
            int width = bitmap._width, height = bitmap._height;
            Kind kind = ChooseKind(bitmap, options, out byte[]? bgra, out byte[]? palette);
            CheckCompression(kind, options);

            int samples = kind == Kind.Rgb || kind == Kind.Rgb16 ? 3 : kind == Kind.Rgba || kind == Kind.Rgba16 ? 4 : 1;
            int bits = kind == Kind.Bilevel ? 1 : kind == Kind.Rgb16 || kind == Kind.Rgba16 || kind == Kind.Grey16 ? 16 : 8;
            int rowBytes = (width * samples * bits + 7) / 8;

            long pixelSizeLong = (long)rowBytes * height;
            if (pixelSizeLong > int.MaxValue - 4096)
                throw new ArgumentException("The bitmap is too large for a TIFF with 32-bit offsets.", nameof(bitmap));

            TiffWriteCompression compression = options.Compression;
            bool jpeg = compression == TiffWriteCompression.Jpeg;
            bool ccitt = options.IsCcitt;
            bool takesPredictor = compression == TiffWriteCompression.Lzw || compression == TiffWriteCompression.Deflate;
            if (options.Predictor == 2 && !takesPredictor)
                throw new NotSupportedException("The horizontal predictor (Encoder.Predictor 2) goes with LZW or Deflate compression.");
            if (options.Predictor == 2 && kind == Kind.Bilevel)
                throw new NotSupportedException("The horizontal predictor (Encoder.Predictor 2) is not written for bilevel pages.");
            bool predictor = takesPredictor && kind != Kind.Bilevel
                && (options.Predictor == 2 || (options.Predictor == 0 && kind != Kind.Palette));

            // Raw rows: not needed for JPEG, which is cut from the 8-bit pixels.
            byte[]? raw = jpeg ? null : kind >= Kind.Rgb16 ? Pack16(bitmap, kind, rowBytes) : Pack(kind, bgra!, width, height, rowBytes, samples, palette, ccitt);

            // ── Segments: tiles, or strips ───────────────────────────────────────
            bool tiled = options.TileSize > 0;
            int segmentWidth, segmentRows, across, down;
            if (tiled)
            {
                segmentWidth = segmentRows = options.TileSize;
                across = (width + segmentWidth - 1) / segmentWidth;
                down = (height + segmentRows - 1) / segmentRows;
                if ((long)across * down > MaxSegments)
                    throw new ArgumentException("The tile size is too small for this bitmap (more than a million tiles).");
            }
            else
            {
                segmentWidth = width;
                across = 1;
                int pixelBytes = Math.Max(1, jpeg ? width * 3 : rowBytes);
                if (options.RowsPerStrip > 0)
                {
                    segmentRows = Math.Min(height, options.RowsPerStrip);
                    if (jpeg && segmentRows < height && segmentRows % 8 != 0)
                        throw new ArgumentException("The rows per strip of a JPEG page must be a multiple of 8 (or at least the height of the picture); " + options.RowsPerStrip + " is not.");
                }
                else
                {
                    segmentRows = compression == TiffWriteCompression.None
                        ? height
                        : Math.Max(1, Math.Min(height, (jpeg ? TargetJpegStripBytes : TargetStripBytes) / pixelBytes));
                    if (jpeg)
                        segmentRows = Math.Max(8, segmentRows / 8 * 8); // JPEG rows per strip are a multiple of the 8-row block
                }
                down = (height + segmentRows - 1) / Math.Max(1, segmentRows);
                if (down < 1) down = 1;
            }

            int segmentCount = across * down;
            int segmentRowBytes = tiled ? (segmentWidth * samples * bits + 7) / 8 : rowBytes;
            if ((long)segmentRowBytes * segmentRows > int.MaxValue - 4096)
                throw new ArgumentException("The tile size is too large.");

            var segments = new byte[segmentCount][];
            for (int s = 0; s < segmentCount; s++)
            {
                int x0 = tiled ? (s % across) * segmentWidth : 0, y0 = (s / across) * segmentRows;
                int rows = tiled ? segmentRows : Math.Min(segmentRows, height - y0);

                if (jpeg)
                {
                    segments[s] = JpegSegment(bgra!, width, height, x0, y0, segmentWidth, rows, options.Quality, tiled);
                    continue;
                }

                byte[] data;
                if (!tiled && segmentCount == 1)
                {
                    data = raw!; // the whole page is one strip: no copy
                }
                else
                {
                    data = new byte[(long)segmentRowBytes * rows];
                    int x0Bytes = x0 * samples * bits / 8;
                    int copy = Math.Min(segmentRowBytes, rowBytes - x0Bytes);
                    for (int r = 0; r < rows && y0 + r < height; r++)
                        Buffer.BlockCopy(raw!, (y0 + r) * rowBytes + x0Bytes, data, r * segmentRowBytes, copy);
                }

                if (predictor)
                    ApplyHorizontalPredictor(data, segmentRowBytes, rows, samples, bits / 8);

                switch (compression)
                {
                    case TiffWriteCompression.Lzw: data = TiffCompression.Lzw(data, 0, data.Length); break;
                    case TiffWriteCompression.Deflate: data = TiffCompression.Deflate(data, 0, data.Length, options.DeflateLevel); break;
                    case TiffWriteCompression.PackBits: data = TiffCompression.PackBits(data, 0, data.Length, segmentRowBytes); break;
                    case TiffWriteCompression.ModifiedHuffman:
                        data = CcittFaxEncoder.Encode(data, segmentRowBytes, segmentWidth, rows, CcittFaxEncoder.Mode.ModifiedHuffman);
                        break;
                    case TiffWriteCompression.Group3:
                        data = CcittFaxEncoder.Encode(data, segmentRowBytes, segmentWidth, rows,
                            options.TwoDimensional ? CcittFaxEncoder.Mode.Group3TwoDimensional : CcittFaxEncoder.Mode.Group3OneDimensional);
                        break;
                    case TiffWriteCompression.Group4:
                        data = CcittFaxEncoder.Encode(data, segmentRowBytes, segmentWidth, rows, CcittFaxEncoder.Mode.Group4);
                        break;
                }

                segments[s] = data;
            }

            // ── Layout ───────────────────────────────────────────────────────────
            bool alpha = kind == Kind.Rgba || kind == Kind.Rgba16;
            // Descriptive property items (description, orientation, software, ICC profile, ...) become tags of their own.
            // A grey page takes a grey profile (or the RGB profile of the picture it was made from); an RGB, RGBA or palette page an RGB one.
            string[] iccSpaces = kind == Kind.Grey || kind == Kind.Grey16 || kind == Kind.Bilevel ? new[] { "GRAY", "RGB " } : ImageMetadata.RgbColorSpaces;
            List<PropertyItem> properties = ImageMetadata.Writable(bitmap, includeIccProfile: true, includeXmpAndIptc: true, iccColorSpaces: iccSpaces);
            // The Exif and GPS tags go to directories of their own, which the first directory points to.
            ExifSet exifSet = ExifTags.Collect(bitmap, forTiff: true);
            List<ExifTags.Entry> exifEntries = ExifTags.ExifEntries(exifSet), gpsEntries = ExifTags.GpsEntries(exifSet);
            int tagCount = (tiled ? 13 : 12) + (ccitt && compression == TiffWriteCompression.Group3 ? 1 : 0) + (predictor ? 1 : 0)
                           + (palette != null ? 1 : 0) + (alpha ? 1 : 0) + (jpeg ? 1 : 0) + properties.Count
                           + (exifEntries.Count > 0 ? 1 : 0) + (gpsEntries.Count > 0 ? 1 : 0);
            long cursor = ifdOffset + 2 + 12 * tagCount + 4;

            long bitsPerSampleOffset = 0;
            if (samples > 1)
            {
                bitsPerSampleOffset = cursor;
                cursor += samples * 2;
            }

            long xResolutionOffset = cursor;
            long yResolutionOffset = cursor + 8;
            cursor += 16;

            long colorMapOffset = 0;
            if (palette != null)
            {
                colorMapOffset = cursor;
                cursor += 768 * 2;
            }

            long offsetsOffset = 0, countsOffset = 0;
            if (segmentCount > 1)
            {
                offsetsOffset = cursor;
                countsOffset = cursor + 4L * segmentCount;
                cursor += 8L * segmentCount;
            }

            // Property values longer than the four bytes of a tag entry go here, each on a word boundary.
            var propertyOffsets = new long[properties.Count];
            for (int i = 0; i < properties.Count; i++)
            {
                if (properties[i].Value.Length <= 4)
                    continue;
                cursor += cursor & 1;
                propertyOffsets[i] = cursor;
                cursor += properties[i].Value.Length;
            }

            byte[]? exifBlock = null, gpsBlock = null;
            long exifOffset = 0, gpsOffset = 0;
            if (exifEntries.Count > 0)
            {
                cursor += cursor & 1;
                exifOffset = cursor;
                exifBlock = ExifTags.BuildDirectory(exifEntries, exifOffset);
                cursor += exifBlock.Length;
            }

            if (gpsEntries.Count > 0)
            {
                cursor += cursor & 1;
                gpsOffset = cursor;
                gpsBlock = ExifTags.BuildDirectory(gpsEntries, gpsOffset);
                cursor += gpsBlock.Length;
            }

            long dataOffset = cursor;
            long end = dataOffset;
            foreach (byte[] segment in segments)
                end += segment.Length;
            if (end > uint.MaxValue)
                throw new ArgumentException("The bitmap does not fit in a TIFF with 32-bit offsets.", nameof(bitmap));

            // ── Directory ────────────────────────────────────────────────────────
            // Everything before the strip data is built here; the strips are written as they are, never copied again.
            var body = new MemoryStream((int)Math.Min(int.MaxValue - 64, dataOffset - ifdOffset));
            var writer = new BinaryWriter(body);

            ushort photometric = kind == Kind.Palette ? (ushort)3
                : jpeg ? (ushort)6
                : kind == Kind.Bilevel ? (ccitt ? (ushort)0 : (ushort)1)
                : kind == Kind.Grey || kind == Kind.Grey16 ? (ushort)1 : (ushort)2;
            writer.Write((ushort)tagCount);
            var entries = new List<(ushort Tag, ushort Type, uint Count, uint Value)>();
            void Entry(ushort tag, ushort type, uint count, uint value) => entries.Add((tag, type, count, value));

            Entry(256, Long, 1, (uint)width);
            Entry(257, Long, 1, (uint)height);
            Entry(258, Short, (uint)samples, samples > 1 ? (uint)bitsPerSampleOffset : (uint)bits);
            Entry(259, Short, 1, (uint)compression);
            Entry(262, Short, 1, photometric);
            if (!tiled)
                Entry(273, Long, (uint)segmentCount, segmentCount > 1 ? (uint)offsetsOffset : (uint)dataOffset);
            Entry(277, Short, 1, (uint)samples);
            if (!tiled)
            {
                Entry(278, Long, 1, (uint)segmentRows);
                Entry(279, Long, (uint)segmentCount, segmentCount > 1 ? (uint)countsOffset : (uint)segments[0].Length);
            }

            Entry(282, Rational, 1, (uint)xResolutionOffset);
            Entry(283, Rational, 1, (uint)yResolutionOffset);
            if (compression == TiffWriteCompression.Group3)
                Entry(292, Long, 1, options.TwoDimensional ? 1u : 0u); // T4Options: bit 0 = two-dimensional rows
            Entry(296, Short, 1, 2); // ResolutionUnit = inch
            if (predictor)
                Entry(317, Short, 1, 2); // Predictor = horizontal differencing
            if (palette != null)
                Entry(320, Short, 768, (uint)colorMapOffset);
            if (tiled)
            {
                Entry(322, Long, 1, (uint)segmentWidth);
                Entry(323, Long, 1, (uint)segmentRows);
                Entry(324, Long, (uint)segmentCount, segmentCount > 1 ? (uint)offsetsOffset : (uint)dataOffset);
                Entry(325, Long, (uint)segmentCount, segmentCount > 1 ? (uint)countsOffset : (uint)segments[0].Length);
            }

            if (alpha)
                Entry(338, Short, 1, 2); // ExtraSamples = 2: unassociated (straight) alpha
            if (jpeg)
                Entry(530, Short, 2, 1 | (1u << 16)); // YCbCrSubSampling 1,1: the JPEG streams are not subsampled
            if (exifBlock != null)
                Entry(ExifTags.ExifPointer, Long, 1, (uint)exifOffset);
            if (gpsBlock != null)
                Entry(ExifTags.GpsPointer, Long, 1, (uint)gpsOffset);

            for (int i = 0; i < properties.Count; i++)
            {
                PropertyItem item = properties[i];
                bool shorts = item.Type == ImageMetadata.TypeShort;
                uint count = (uint)(shorts ? item.Value.Length / 2 : item.Value.Length);
                if (item.Value.Length <= 4)
                {
                    var inline = new byte[4];
                    Buffer.BlockCopy(item.Value, 0, inline, 0, item.Value.Length);
                    Entry((ushort)item.Id, (ushort)item.Type, count, BitConverter.ToUInt32(inline, 0));
                }
                else
                {
                    Entry((ushort)item.Id, (ushort)item.Type, count, (uint)propertyOffsets[i]);
                }
            }

            // Directory entries must be in ascending tag order.
            entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
            foreach (var entry in entries)
            {
                writer.Write(entry.Tag);
                writer.Write(entry.Type);
                writer.Write(entry.Count);
                writer.Write(entry.Value);
            }

            int nextPointer = (int)body.Position;
            writer.Write(0u);

            if (samples > 1)
                for (int i = 0; i < samples; i++)
                    writer.Write((ushort)bits);

            WriteResolution(writer, bitmap._dpiX);
            WriteResolution(writer, bitmap._dpiY);

            if (palette != null)
            {
                // ColorMap: all 256 reds, then greens, then blues, as 16-bit values (8-bit value * 257).
                for (int channel = 0; channel < 3; channel++)
                    for (int i = 0; i < 256; i++)
                        writer.Write((ushort)(i * 3 + channel < palette.Length ? palette[i * 3 + channel] * 257 : 0));
            }

            if (segmentCount > 1)
            {
                long offset = dataOffset;
                foreach (byte[] segment in segments)
                {
                    writer.Write((uint)offset);
                    offset += segment.Length;
                }

                foreach (byte[] segment in segments)
                    writer.Write((uint)segment.Length);
            }

            for (int i = 0; i < properties.Count; i++)
            {
                if (properties[i].Value.Length <= 4)
                    continue;
                while (ifdOffset + body.Position < propertyOffsets[i])
                    writer.Write((byte)0);
                writer.Write(properties[i].Value);
            }

            foreach ((byte[]? block, long at) in new[] { (exifBlock, exifOffset), (gpsBlock, gpsOffset) })
            {
                if (block == null)
                    continue;
                while (ifdOffset + body.Position < at)
                    writer.Write((byte)0);
                writer.Write(block);
            }

            writer.Flush();
            return new Page(body.ToArray(), segments, nextPointer);
        }

        // ── Colour model ─────────────────────────────────────────────────────────

        private static bool IsDeep(PixelFormat format)
            => format == PixelFormat.Format16bppGrayScale || format == PixelFormat.Format48bppRgb
               || format == PixelFormat.Format64bppArgb || format == PixelFormat.Format64bppPArgb;

        private static int NaturalDepth(PixelFormat format)
            => format == PixelFormat.Format16bppGrayScale ? 16 : format == PixelFormat.Format48bppRgb ? 48 : 64;

        private static bool IsOpaque(byte[] bgra)
        {
            for (int i = 3; i < bgra.Length; i += 4)
                if (bgra[i] != 255) return false;
            return true;
        }

        private static Kind ChooseKind(Bitmap bitmap, TiffEncodeOptions options, out byte[]? bgra, out byte[]? palette)
        {
            palette = null;
            bgra = null;
            int depth = options.ColorDepth;
            bool deep = IsDeep(bitmap._format);

            if (depth == 16 || depth == 48 || depth == 64)
            {
                if (!deep || NaturalDepth(bitmap._format) != depth)
                    throw new NotSupportedException("ColorDepth " + depth + " needs a bitmap with exactly that many bits per pixel and 16 bits per sample (Format16bppGrayScale, Format48bppRgb or Format64bppArgb); this bitmap is " + bitmap._format + ".");
            }

            if (deep && (depth == 0 || depth == NaturalDepth(bitmap._format)) && !options.IsCcitt)
                return bitmap._format == PixelFormat.Format16bppGrayScale ? Kind.Grey16
                    : bitmap._format == PixelFormat.Format48bppRgb ? Kind.Rgb16 : Kind.Rgba16;

            bgra = PixelExport.ToStraightBgra(bitmap);
            if (depth == 0 && options.IsCcitt)
                return Kind.Bilevel; // CCITT data is bilevel
            if (depth == 0 && bitmap._format == PixelFormat.Format1bppIndexed)
                return Kind.Bilevel; // a bitmap of one bit a pixel is written as a bilevel page, as System.Drawing does
            if (depth == 0 && (bitmap._format == PixelFormat.Format4bppIndexed || bitmap._format == PixelFormat.Format8bppIndexed))
                depth = 8;           // grey or palette, with the colours the bitmap has
            switch (depth)
            {
                case 0:
                    // grey, opaque pixels with a grey profile are written as one grey channel, so the profile still describes the page
                    if (ImageMetadata.IsGrayWithGrayProfile(bitmap) && IsOpaque(bgra))
                        return Kind.Grey;
                    return PixelExport.HasAlpha(bitmap) ? Kind.Rgba : Kind.Rgb;
                case 24:
                case 48:
                    return Kind.Rgb;
                case 32:
                case 64:
                    return Kind.Rgba;
                case 1:
                    return Kind.Bilevel;
            }

            // 8 bits per pixel: a grey image is stored as grey; otherwise as a palette image with exactly the colours it has.
            bool grey = true;
            for (int i = 0; i < bgra.Length && grey; i += 4)
                grey = bgra[i] == bgra[i + 1] && bgra[i] == bgra[i + 2];
            if (grey)
                return Kind.Grey;

            var colours = new Dictionary<int, int>();
            var table = new List<byte>(768);
            for (int i = 0; i < bgra.Length; i += 4)
            {
                int colour = (bgra[i + 2] << 16) | (bgra[i + 1] << 8) | bgra[i];
                if (colours.ContainsKey(colour))
                    continue;
                if (colours.Count == 256)
                    throw new ArgumentException("The bitmap has more than 256 distinct colours, so it cannot be written with ColorDepth 8; reduce its colours first or use ColorDepth 24.");
                colours.Add(colour, colours.Count);
                table.Add(bgra[i + 2]);
                table.Add(bgra[i + 1]);
                table.Add(bgra[i]);
            }

            palette = table.ToArray();
            return Kind.Palette;
        }

        private static void CheckCompression(Kind kind, TiffEncodeOptions options)
        {
            if (options.IsCcitt && kind != Kind.Bilevel)
                throw new NotSupportedException("CCITT compression writes bilevel images only; use ColorDepth 1.");
            if (options.Compression == TiffWriteCompression.Jpeg && kind != Kind.Rgb)
                throw new NotSupportedException("JPEG compression writes 8-bit RGB images only; use ColorDepth 24 (the alpha channel is discarded).");
        }

        /// <summary>Arranges the 8-bit pixels as the page stores them, row by row.</summary>
        private static byte[] Pack(Kind kind, byte[] bgra, int width, int height, int rowBytes, int samples, byte[]? palette, bool ccitt)
        {
            var raw = new byte[rowBytes * height];
            Dictionary<int, int>? index = null;
            if (kind == Kind.Palette)
            {
                index = new Dictionary<int, int>();
                for (int i = 0; i < palette!.Length; i += 3)
                    index[(palette[i] << 16) | (palette[i + 1] << 8) | palette[i + 2]] = i / 3;
            }

            for (int y = 0; y < height; y++)
            {
                int source = y * width * 4;
                int row = y * rowBytes;
                switch (kind)
                {
                    case Kind.Rgb:
                    case Kind.Rgba:
                        for (int x = 0; x < width; x++, source += 4)
                        {
                            int destination = row + x * samples;
                            raw[destination] = bgra[source + 2];
                            raw[destination + 1] = bgra[source + 1];
                            raw[destination + 2] = bgra[source];
                            if (kind == Kind.Rgba)
                                raw[destination + 3] = bgra[source + 3];
                        }
                        break;

                    case Kind.Grey:
                        for (int x = 0; x < width; x++, source += 4)
                            raw[row + x] = bgra[source];
                        break;

                    case Kind.Palette:
                        for (int x = 0; x < width; x++, source += 4)
                            raw[row + x] = (byte)index![(bgra[source + 2] << 16) | (bgra[source + 1] << 8) | bgra[source]];
                        break;

                    case Kind.Bilevel:
                        // Luminance at least mid grey is white. BlackIsZero: white is 1. CCITT data has white runs as 0 bits
                        // and black as 1 (the page is then WhiteIsZero). The first pixel of a row is the top bit.
                        for (int x = 0; x < width; x++, source += 4)
                        {
                            int luma = (bgra[source + 2] * 77 + bgra[source + 1] * 150 + bgra[source] * 29) >> 8;
                            if ((luma >= 128) != ccitt)
                                raw[row + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                        }
                        break;
                }
            }

            return raw;
        }

        /// <summary>The 16-bit-per-sample pixels as little-endian words in R, G, B, A order, straight alpha.</summary>
        private static byte[] Pack16(Bitmap bitmap, Kind kind, int rowBytes)
        {
            int width = bitmap._width, height = bitmap._height, stride = bitmap._stride;
            byte[] source = bitmap._pixels;
            var raw = new byte[rowBytes * height];
            for (int y = 0; y < height; y++)
            {
                int from = y * stride, to = y * rowBytes;
                if (kind == Kind.Grey16)
                {
                    Buffer.BlockCopy(source, from, raw, to, rowBytes);
                    continue;
                }

                int samples = kind == Kind.Rgb16 ? 3 : 4;
                bool premultiplied = bitmap._format == PixelFormat.Format64bppPArgb;
                int step = samples * 2;
                for (int x = 0; x < width; x++, from += step, to += step)
                {
                    // Memory order is B, G, R, A.
                    int alpha = samples == 4 ? source[from + 6] | (source[from + 7] << 8) : 65535;
                    for (int c = 0; c < 3; c++)
                    {
                        int lo = source[from + 2 * (2 - c)], hi = source[from + 2 * (2 - c) + 1];
                        if (premultiplied)
                        {
                            int word = alpha == 0 ? 0 : Math.Min(65535, (int)(((long)(lo | (hi << 8)) * 65535 + alpha / 2) / alpha));
                            lo = word & 255;
                            hi = word >> 8;
                        }

                        raw[to + 2 * c] = (byte)lo;
                        raw[to + 2 * c + 1] = (byte)hi;
                    }

                    if (samples == 4)
                    {
                        raw[to + 6] = source[from + 6];
                        raw[to + 7] = source[from + 7];
                    }
                }
            }

            return raw;
        }

        /// <summary>
        /// Predictor 2: each sample becomes its difference to the same sample of the pixel to the left (modulo 256, or modulo
        /// 65536 on little-endian 16-bit words).
        /// </summary>
        private static void ApplyHorizontalPredictor(byte[] data, int rowBytes, int rows, int samples, int bytesPerSample)
        {
            int step = samples * bytesPerSample;
            for (int y = 0; y < rows; y++)
            {
                int row = y * rowBytes;
                if (bytesPerSample == 1)
                {
                    for (int i = rowBytes - 1; i >= step; i--)
                        data[row + i] = (byte)(data[row + i] - data[row + i - step]);
                }
                else
                {
                    for (int i = rowBytes - 2; i >= step; i -= 2)
                    {
                        int value = data[row + i] | (data[row + i + 1] << 8);
                        int left = data[row + i - step] | (data[row + i - step + 1] << 8);
                        int difference = (value - left) & 0xFFFF;
                        data[row + i] = (byte)difference;
                        data[row + i + 1] = (byte)(difference >> 8);
                    }
                }
            }
        }

        /// <summary>One strip or tile as a complete JPEG stream; a tile that reaches past the page repeats the edge pixels.</summary>
        private static byte[] JpegSegment(byte[] bgra, int width, int height, int x0, int y0, int segmentWidth, int rows, int quality, bool tiled)
        {
            using var part = new Bitmap(segmentWidth, rows, PixelFormat.Format24bppRgb);
            for (int r = 0; r < rows; r++)
            {
                int sourceRow = Math.Min(y0 + r, height - 1);
                int target = r * part._stride;
                for (int x = 0; x < segmentWidth; x++, target += 3)
                {
                    int source = (sourceRow * width + Math.Min(x0 + x, width - 1)) * 4;
                    part._pixels[target] = bgra[source];
                    part._pixels[target + 1] = bgra[source + 1];
                    part._pixels[target + 2] = bgra[source + 2];
                }
            }

            using var stream = new MemoryStream();
            var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);
            new Jpeg.JpegEncoder().Encode(part, stream, parameters);
            return stream.ToArray();
        }
    }
}
