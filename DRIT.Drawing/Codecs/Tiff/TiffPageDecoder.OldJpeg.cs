using System;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs.Tiff
{
    internal static partial class TiffPageDecoder
    {
        // ── Old-style JPEG (compression 6) ───────────────────────────────────────

        /// <summary>
        /// Compression 6 is the draft JPEG-in-TIFF of TIFF 6.0: the strips (or tiles) hold entropy-coded data without the
        /// frame, table and scan headers, and the tables are found through JPEGQTables, JPEGDCTables and JPEGACTables (519
        /// to 521, offsets of 64-byte quantization tables and of Huffman tables in the DHT layout). As libtiff does, every
        /// strip is decoded as a JPEG stream of its own that is put together here from those tags, the image size and
        /// YCbCrSubSampling, and handed to the JPEG decoder, which repeats subsampled chroma samples (libtiff reads the raw samples of
        /// such a strip and repeats them; the smoothing libjpeg does for a JPEG file is not applied, and compression 7 keeps it). Some writers start a strip with its own scan header, and
        /// one puts the strip offset inside the scan header of the JPEGInterchangeFormat stream; both are skipped.
        /// Only baseline (JPEGProc 1) data with at most one scan per strip is read.
        /// </summary>
        private static void DecodeOldJpeg(byte[] file, TiffDirectory d, Page p, Bitmap bmp)
        {
            if (p.Planar != 1)
                throw new NotSupportedException("TIFF planar old-style JPEG images are not supported.");
            if (d.Single(512, 1) != 1)
                throw new NotSupportedException("TIFF old-style JPEG other than baseline (JPEGProc 1) is not supported.");
            if (p.BitsPerSample != 8 || p.SampleFormat != 1)
                throw new NotSupportedException("TIFF old-style JPEG with other than 8-bit samples is not supported.");
            if (p.Photometric != 1 && p.Photometric != 2 && p.Photometric != 6)
                throw new NotSupportedException($"TIFF old-style JPEG with photometric interpretation {p.Photometric} is not supported.");
            if (p.SamplesPerPixel != 1 && p.SamplesPerPixel != 3)
                throw new NotSupportedException("TIFF old-style JPEG needs one or three samples per pixel.");
            if (!d.Has(519) || !d.Has(520) || !d.Has(521))
                throw new NotSupportedException("TIFF old-style JPEG without JPEGQTables, JPEGDCTables and JPEGACTables is not supported.");

            int components = p.SamplesPerPixel;
            long[] quant = d.Values(519, 0, maxCount: 4), dc = d.Values(520, 0, maxCount: 4), ac = d.Values(521, 0, maxCount: 4);
            if (quant.Length == 0 || dc.Length == 0 || ac.Length == 0)
                throw new InvalidDataException("TIFF old-style JPEG table offsets are missing.");

            // YCbCr data is taken from the JPEG decoder as it is (an Adobe marker says "no colour transform") and converted here
            // by the TIFF rules, which, like libtiff, honour ReferenceBlackWhite and YCbCrCoefficients.
            bool ycc = components == 3 && p.Photometric == 6;
            var converter = ycc ? new YCbCrToRgb(d) : null;
            byte[] tables = BuildOldJpegTables(file, quant, dc, ac, components, (int)d.Single(515, 0), p.Photometric == 2 || ycc);
            long skipTo = InterchangeScanEnd(file, d, out long interchangeEnd);
            int h = components == 3 && p.Photometric == 6 ? p.SubH : 1, v = components == 3 && p.Photometric == 6 ? p.SubV : 1;
            if (h < 1 || h > 4 || v < 1 || v > 4)
                throw new InvalidDataException($"TIFF YCbCrSubSampling {h},{v} is not defined.");

            bool quirkUsed = false; // the interchange stream is one JPEG, so only one strip can start inside it
            foreach (Segment s in Segments(d, p))
            {
                byte[] data = SegmentData(file, s);
                bool insideHeader = !quirkUsed && skipTo > s.Offset;
                quirkUsed |= insideHeader;
                // A strip inside the interchange stream may be declared shorter than the data that follows it there
                // (the stream is the whole JPEG, and its length is the better guide to where the data ends).
                if (insideHeader && interchangeEnd > s.Offset + data.Length)
                {
                    data = new byte[interchangeEnd - s.Offset];
                    Buffer.BlockCopy(file, (int)s.Offset, data, 0, data.Length);
                }

                int start = 0;
                if (insideHeader && skipTo - s.Offset < data.Length)
                    start = (int)(skipTo - s.Offset);
                if (data.Length - start >= 4 && data[start] == 0xFF && data[start + 1] == 0xDA)
                    start += 2 + ((data[start + 2] << 8) | data[start + 3]);
                if (start > data.Length)
                    throw new InvalidDataException("TIFF old-style JPEG strip is shorter than its scan header.");

                byte[] stream = BuildOldJpegStream(tables, components, s.Width, s.Rows, h, v, data, start);
                Bitmap part;
                try
                {
                    using var ms = new MemoryStream(stream, writable: false);
                    part = new Jpeg.JpegDecoder { ReplicateChroma = true }.Decode(ms);
                }
                catch (Exception ex) when (ex is not NotSupportedException && ex is not OutOfMemoryException)
                {
                    throw new InvalidDataException("TIFF old-style JPEG strip cannot be decoded: " + ex.Message, ex);
                }

                using (part)
                {
                    int width = Math.Min(s.Width, p.Width - s.X);
                    int rows = Math.Min(s.Rows, p.Height - s.Y);
                    if (part._width < width || part._height < rows)
                        throw new InvalidDataException("TIFF old-style JPEG strip is smaller than the part of the image it covers.");
                    for (int r = 0; r < rows; r++)
                    {
                        if (converter == null)
                        {
                            Buffer.BlockCopy(part._pixels, r * part._stride, bmp._pixels, (s.Y + r) * bmp._stride + s.X * 4, width * 4);
                            continue;
                        }

                        int from = r * part._stride, to = (s.Y + r) * bmp._stride + s.X * 4;
                        for (int x = 0; x < width; x++, from += 4, to += 4)
                        {
                            // The decoder's red, green and blue hold Y, Cb and Cr.
                            converter.Convert(part._pixels[from + 2], part._pixels[from + 1], part._pixels[from], out byte red, out byte green, out byte blue);
                            bmp._pixels[to] = blue;
                            bmp._pixels[to + 1] = green;
                            bmp._pixels[to + 2] = red;
                            bmp._pixels[to + 3] = 255;
                        }
                    }
                }
            }
        }

        /// <summary>The quantization, Huffman and (when given) restart-interval segments, and for RGB data an Adobe marker saying "no colour transform".</summary>
        private static byte[] BuildOldJpegTables(byte[] file, long[] quant, long[] dc, long[] ac, int components, int restartInterval, bool rgb)
        {
            var output = new MemoryStream();
            if (rgb)
                output.Write(new byte[] { 0xFF, 0xEE, 0x00, 0x0E, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, 0 }, 0, 16);

            for (int i = 0; i < quant.Length; i++)
            {
                CodecValidation.ValidateRange(quant[i], 64, file.Length, "TIFF JPEGQTables");
                output.Write(new byte[] { 0xFF, 0xDB, 0x00, 0x43, (byte)i }, 0, 5);
                output.Write(file, (int)quant[i], 64);
            }

            for (int cls = 0; cls < 2; cls++)
            {
                long[] offsets = cls == 0 ? dc : ac;
                for (int i = 0; i < offsets.Length; i++)
                {
                    CodecValidation.ValidateRange(offsets[i], 16, file.Length, "TIFF Huffman table");
                    int symbols = 0;
                    for (int k = 0; k < 16; k++) symbols += file[offsets[i] + k];
                    if (symbols > 256)
                        throw new InvalidDataException("TIFF Huffman table has more than 256 symbols.");
                    CodecValidation.ValidateRange(offsets[i], 16 + symbols, file.Length, "TIFF Huffman table");
                    int length = 2 + 1 + 16 + symbols;
                    output.Write(new byte[] { 0xFF, 0xC4, (byte)(length >> 8), (byte)length, (byte)((cls << 4) | i) }, 0, 5);
                    output.Write(file, (int)offsets[i], 16 + symbols);
                }
            }

            if (restartInterval > 0)
                output.Write(new byte[] { 0xFF, 0xDD, 0x00, 0x04, (byte)(restartInterval >> 8), (byte)restartInterval }, 0, 6);
            return output.ToArray();
        }

        private static byte[] BuildOldJpegStream(byte[] tables, int components, int width, int height, int h, int v, byte[] data, int start)
        {
            var output = new MemoryStream(tables.Length + data.Length + 64);
            output.Write(new byte[] { 0xFF, 0xD8 }, 0, 2);
            // Tables first, except the restart interval, which is allowed anywhere before the scan.
            output.Write(tables, 0, tables.Length);

            // Frame header: 8-bit baseline, one table pair per component (the last table is shared when fewer are given).
            int length = 8 + 3 * components;
            output.Write(new byte[] { 0xFF, 0xC0, (byte)(length >> 8), (byte)length, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, (byte)components }, 0, 10);
            for (int c = 0; c < components; c++)
                output.Write(new byte[] { (byte)(c + 1), c == 0 ? (byte)((h << 4) | v) : (byte)0x11, (byte)Math.Min(c, QuantTableCount(tables) - 1) }, 0, 3);

            length = 6 + 2 * components;
            output.Write(new byte[] { 0xFF, 0xDA, (byte)(length >> 8), (byte)length, (byte)components }, 0, 5);
            for (int c = 0; c < components; c++)
            {
                int table = Math.Min(c, HuffmanTableCount(tables) - 1);
                output.Write(new byte[] { (byte)(c + 1), (byte)((table << 4) | table) }, 0, 2);
            }

            output.Write(new byte[] { 0, 63, 0 }, 0, 3);
            output.Write(data, start, data.Length - start);
            output.Write(new byte[] { 0xFF, 0xD9 }, 0, 2);
            return output.ToArray();
        }

        private static int QuantTableCount(byte[] tables) => CountMarkers(tables, 0xDB);

        /// <summary>The number of table ids per class (the DC and AC lists are the same length in practice).</summary>
        private static int HuffmanTableCount(byte[] tables) => Math.Max(1, CountMarkers(tables, 0xC4) / 2);

        private static int CountMarkers(byte[] tables, byte marker)
        {
            int count = 0, i = 0;
            while (i + 4 <= tables.Length && tables[i] == 0xFF)
            {
                if (tables[i + 1] == marker) count++;
                i += 2 + ((tables[i + 2] << 8) | tables[i + 3]);
            }

            return Math.Max(1, count);
        }

        /// <summary>
        /// Where the scan header of the JPEGInterchangeFormat stream (513, 514) ends in the file, or 0 when there is no such
        /// stream or it has no scan header; <paramref name="interchangeEnd"/> is where that stream ends. A strip whose offset lies before the
        /// scan header's end starts inside the header.
        /// </summary>
        private static long InterchangeScanEnd(byte[] file, TiffDirectory d, out long interchangeEnd)
        {
            interchangeEnd = 0;
            if (!d.Has(513) || !d.Has(514))
                return 0;
            long offset = d.Single(513, 0), length = d.Single(514, 0);
            if (offset <= 0 || length < 4 || offset > file.Length - length)
                return 0;
            long position = offset + 2, end = offset + length;
            if (file[offset] != 0xFF || file[offset + 1] != 0xD8)
                return 0;
            while (position + 4 <= end && file[position] == 0xFF)
            {
                int marker = file[position + 1];
                long segment = (file[position + 2] << 8) | file[position + 3];
                if (marker == 0xDA)
                {
                    interchangeEnd = end;
                    return Math.Min(position + 2 + segment, end);
                }

                position += 2 + segment;
            }

            return 0;
        }
    }
}
