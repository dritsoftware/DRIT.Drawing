using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Codecs.Png;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    internal sealed class PngCodec : IImageCodec
    {
        private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
        // Image-data chunks may be as large as the whole input; every other chunk is metadata.
        private static long MaxImageChunkLength => CodecValidation.MaxSourceBytes;
        private const long MaxMetadataChunkLength = CodecValidation.MaxMetadataBytes;
        private static long MaxCompressedDataLength => CodecValidation.MaxSourceBytes;

        public bool CanDecode(byte[] header)
        {
            if (header.Length < 8) return false;
            for (int i = 0; i < 8; i++)
                if (header[i] != Signature[i]) return false;
            return true;
        }

        // ─── Decode ──────────────────────────────────────────────────────────────

        public Bitmap Decode(Stream stream)
        {
            bool strict = DecodePolicy.Strict;
            var sig = new byte[8];
            PngHelpers.ReadFull(stream, sig, 0, 8);
            for (int i = 0; i < Signature.Length; i++)
            {
                if (sig[i] != Signature[i])
                    throw new InvalidDataException("Invalid PNG signature.");
            }

            int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
            byte[]? palette = null;
            byte[]? trnsData = null;
            int dpiX = 0, dpiY = 0;
            byte[]? iccProfile = null;
            byte[]? exifChunk = null;
            byte[]? xmpPacket = null;
            byte[]? iptcBlock = null;
            var textEntries = new List<KeyValuePair<string, object>>();
            var idatBuffer = new MemoryStream();
            long compressedDataLength = 0;

            ApngAnimationControl? acTL = null;
            ApngFrameControl? pendingFC = null;
            ApngFrameControl? defaultImageFC = null;
            var frameDataList = new List<(ApngFrameControl fc, MemoryStream data)>();
            MemoryStream? pendingFrameData = null;
            bool defaultImageIsFrame0 = false;
            bool sawFirstIdat = false;
            bool sawIhdr = false;
            bool sawIend = false;
            bool hasApngSequence = false;
            uint nextApngSequence = 0;

            void CompletePendingFrame()
            {
                if (!pendingFC.HasValue)
                    return;

                if (pendingFrameData == null || pendingFrameData.Length == 0)
                    throw new InvalidDataException("APNG frame has no fdAT data.");
                CodecValidation.ValidateCount(frameDataList.Count + 1, CodecValidation.MaxFrameCount, "APNG frame count");
                frameDataList.Add((pendingFC.Value, pendingFrameData));
                pendingFC = null;
                pendingFrameData = null;
            }

            var chunkHeader = new byte[8];
            var crcBuf = new byte[4];
            string? damagedEnd = null;      // lenient mode: why the chunks stopped before IEND
            bool damagedImageData = false;  // lenient mode: an IDAT chunk whose checksum did not match
            while (true)
            {
                string chunkType;
                int chunkLen;
                byte[] chunkData;
                try
                {
                    PngHelpers.ReadFull(stream, chunkHeader, 0, 8);
                    uint chunkLengthValue = BinaryBE.ReadUInt32(chunkHeader, 0);
                    chunkType = System.Text.Encoding.ASCII.GetString(chunkHeader, 4, 4);
                    ValidateChunkType(chunkType);

                    if (!sawIhdr && chunkType != "IHDR")
                        throw new InvalidDataException("PNG IHDR must be the first chunk.");

                    bool isImageData = chunkType == "IDAT" || chunkType == "fdAT";
                    long maxChunkLength = isImageData ? MaxImageChunkLength : MaxMetadataChunkLength;
                    if (chunkLengthValue > maxChunkLength)
                        throw new InvalidDataException($"PNG chunk {chunkType} is too large: {chunkLengthValue} bytes.");
                    chunkLen = (int)chunkLengthValue;

                    if (!strict && chunkType == "IDAT" && sawIhdr && !acTL.HasValue && stream.CanSeek
                        && chunkLen + 4L > stream.Length - stream.Position)
                    {
                        // The file ends inside the image data: what is there is decoded (a browser shows the rows that arrived).
                        int available = (int)Math.Max(0, Math.Min(chunkLen, stream.Length - stream.Position));
                        if (available > 0)
                        {
                            var part = new byte[available];
                            PngHelpers.ReadFull(stream, part, 0, available);
                            idatBuffer.Write(part, 0, available);
                            sawFirstIdat = true;
                        }
                        throw new EndOfStreamException("The file ends inside the image data.");
                    }

                    // The payload is only allocated after the stream has proven it can supply it.
                    chunkData = PngHelpers.ReadChunkPayload(stream, chunkLen);

                    PngHelpers.ReadFull(stream, crcBuf, 0, 4);
                }
                catch (Exception ex) when (!strict && sawFirstIdat && !acTL.HasValue && (ex is InvalidDataException || ex is EndOfStreamException))
                {
                    damagedEnd = ex.Message.TrimEnd('.');
                    break;
                }

                uint crc = Crc32.Update(Crc32.Start, chunkHeader, 4, 4);
                crc = Crc32.Update(crc, chunkData, 0, chunkLen);
                if (BinaryBE.ReadUInt32(crcBuf, 0) != Crc32.Finish(crc))
                {
                    // A damaged checksum on data the decoder needs is an error, except in the image data of a lenient decode,
                    // which is read as far as it inflates. Damaged optional chunks (text, gamma, pHYs, tRNS, ...) are dropped, as libpng does.
                    if (!strict && chunkType == "IDAT" && !acTL.HasValue)
                        damagedImageData = true;
                    else if (strict || IsEssentialChunk(chunkType))
                        throw new InvalidDataException($"PNG CRC mismatch for {chunkType}.");
                    else
                        continue;
                }

                switch (chunkType)
                {
                    case "IHDR":
                        if (sawIhdr || chunkLen != 13)
                            throw new InvalidDataException("PNG must contain exactly one 13-byte IHDR chunk.");
                        width = (int)BinaryBE.ReadUInt32(chunkData, 0);
                        height = (int)BinaryBE.ReadUInt32(chunkData, 4);
                        bitDepth = chunkData[8];
                        colorType = chunkData[9];
                        interlace = chunkData[12];
                        ValidateHeader(width, height, bitDepth, colorType, chunkData[10], chunkData[11], interlace);
                        sawIhdr = true;
                        break;

                    case "PLTE":
                        if (sawFirstIdat || chunkLen == 0 || chunkLen % 3 != 0 || chunkLen / 3 > 256)
                            throw new InvalidDataException("Invalid or late PNG PLTE chunk.");
                        palette = chunkData;
                        break;

                    case "tRNS":
                        if (sawFirstIdat)
                        {
                            if (strict)
                                throw new InvalidDataException("PNG tRNS must precede image data.");
                            break;
                        }
                        try
                        {
                            ValidateTransparencyData(chunkData, colorType, palette);
                            trnsData = chunkData;
                        }
                        catch (InvalidDataException) when (!strict)
                        {
                            // An unusable transparency chunk only means "fully opaque".
                        }
                        break;

                    case "iCCP":
                        // name, NUL, compression method (0 = zlib), then the compressed profile; an unusable profile is simply not kept
                        if (iccProfile == null && !sawFirstIdat)
                        {
                            int nameEnd = Array.IndexOf(chunkData, (byte)0);
                            if (nameEnd > 0 && nameEnd + 2 < chunkLen && chunkData[nameEnd + 1] == 0)
                            {
                                try
                                {
                                    var iccZlib = new byte[chunkLen - nameEnd - 2];
                                    Buffer.BlockCopy(chunkData, nameEnd + 2, iccZlib, 0, iccZlib.Length);
                                    byte[] profile = ZlibHelper.Decompress(iccZlib, 16 * 1024 * 1024);
                                    if (profile.Length >= 128)
                                        iccProfile = profile;
                                }
                                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is ArgumentException)
                                {
                                }
                            }
                        }
                        break;

                    case "eXIf":
                        // a damaged or second Exif chunk is ignored: metadata never decides whether the picture can be read
                        if (exifChunk == null && chunkLen >= 8)
                            exifChunk = chunkData;
                        break;

                    case "tEXt":
                    case "zTXt":
                    case "iTXt":
                        ReadTextChunk(chunkType, chunkData, ref xmpPacket, ref iptcBlock, textEntries);
                        break;

                    case "pHYs":
                        if (chunkLen != 9)
                        {
                            if (strict)
                                throw new InvalidDataException("PNG pHYs chunk must contain 9 bytes.");
                            break;
                        }
                        if (chunkData[8] == 1)
                        {
                            dpiX = (int)Math.Round(BinaryBE.ReadUInt32(chunkData, 0) * 0.0254);
                            dpiY = (int)Math.Round(BinaryBE.ReadUInt32(chunkData, 4) * 0.0254);
                        }
                        break;

                    case "acTL":
                        if (acTL.HasValue || sawFirstIdat || chunkLen != 8)
                            throw new InvalidDataException("APNG acTL is duplicated, late, or malformed.");
                        acTL = ApngAnimationControl.Parse(chunkData);
                        if (acTL.Value.NumFrames <= 0)
                            throw new InvalidDataException("APNG must declare at least one frame.");
                        hasApngSequence = true;
                        nextApngSequence = 0;
                        break;

                    case "fcTL":
                        if (!acTL.HasValue || chunkLen != 26)
                            throw new InvalidDataException("APNG fcTL requires a valid acTL and 26-byte payload.");
                        CompletePendingFrame();
                        pendingFC = ApngFrameControl.Parse(chunkData);
                        ValidateSequence(pendingFC.Value.SequenceNumber, ref nextApngSequence, hasApngSequence);
                        ValidateFrameControl(pendingFC.Value, width, height);
                        if (!sawFirstIdat && defaultImageFC == null)
                        {
                            defaultImageFC = pendingFC;
                            defaultImageIsFrame0 = true;
                            pendingFC = null;
                        }
                        else
                        {
                            pendingFrameData = new MemoryStream();
                        }
                        break;

                    case "IDAT":
                        if (chunkLen == 0 || (acTL.HasValue && pendingFC.HasValue && !defaultImageIsFrame0))
                            throw new InvalidDataException("PNG IDAT is empty or appears inside an APNG frame.");
                        compressedDataLength += chunkLen;
                        if (compressedDataLength > MaxCompressedDataLength)
                            throw new InvalidDataException("PNG compressed data exceeds the configured limit.");
                        idatBuffer.Write(chunkData, 0, chunkLen);
                        sawFirstIdat = true;
                        break;

                    case "fdAT":
                        if (!acTL.HasValue || !pendingFC.HasValue || pendingFrameData == null || chunkLen < 4)
                            throw new InvalidDataException("APNG fdAT has no active frame or is too short.");
                        ValidateSequence(BinaryBE.ReadUInt32(chunkData, 0), ref nextApngSequence, hasApngSequence);
                        compressedDataLength += chunkLen - 4;
                        if (compressedDataLength > MaxCompressedDataLength)
                            throw new InvalidDataException("PNG compressed data exceeds the configured limit.");
                        pendingFrameData.Write(chunkData, 4, chunkLen - 4);
                        break;

                    case "IEND":
                        if (chunkLen != 0)
                            throw new InvalidDataException("PNG IEND must be empty.");
                        CompletePendingFrame();
                        sawIend = true;
                        break;

                    default:
                        if (IsCriticalChunk(chunkType))
                            throw new InvalidDataException($"Unsupported critical PNG chunk {chunkType}.");
                        break;
                }

                if (sawIend)
                    break;
            }

            if (!sawIhdr || !sawFirstIdat || idatBuffer.Length == 0 || (!sawIend && (strict || acTL.HasValue)))
                throw new InvalidDataException("PNG is missing IHDR, IDAT, or IEND.");
            // Bytes after IEND are ignored by libpng and browsers (and legitimately occur when a PNG is
            // embedded in a larger stream); they are only an error when strict conformance is requested.
            if (strict && stream.ReadByte() != -1)
                throw new InvalidDataException("PNG contains data after IEND.");
            if (colorType == 3 && palette == null)
                throw new InvalidDataException("Palette PNG is missing PLTE.");

            int channels = PngHelpers.GetChannels(colorType);
            long strideLong = ((long)width * bitDepth * channels + 7) / 8;
            int stride = CodecValidation.CheckedBufferLength(strideLong, "PNG row");
            int bppFilter = Math.Max(1, (bitDepth * channels) / 8);
            long expectedRawLength = interlace == 0
                ? (long)height * (stride + 1)
                : PngHelpers.Adam7RawLength(width, height, bitDepth, channels);
            CodecValidation.CheckedBufferLength(expectedRawLength, "PNG filtered data");
            CodecValidation.CheckedBufferLength((long)width * height * 4, "PNG decoded pixels");

            byte[] compressed = idatBuffer.ToArray();
            idatBuffer.Dispose();
            // The inflated size is fully determined by IHDR: never let the stream produce more.
            byte[] raw;
            int decodedRows = height;
            string? partialReason = damagedEnd;
            if (strict || acTL.HasValue)
            {
                raw = ZlibHelper.Decompress(compressed, expectedRawLength);
                if (raw.Length != expectedRawLength)
                    throw new InvalidDataException("PNG decompressed data length does not match IHDR.");
            }
            else
            {
                try
                {
                    raw = ZlibHelper.Decompress(compressed, expectedRawLength);
                }
                catch (InvalidDataException) when (compressed.Length > 2)
                {
                    // Cut short or damaged data: keep the bytes that inflate before the defect.
                    raw = new byte[expectedRawLength];
                    int got = Deflate.Inflater.InflateIntoTolerant(compressed, 2, compressed.Length - 2, raw, (int)expectedRawLength, out _, out bool damaged);
                    if (got == 0)
                        throw;
                    raw = Truncate(raw, got, (int)expectedRawLength);
                    partialReason ??= got == expectedRawLength ? "the compressed image data is longer than the image or its checksum does not match"
                        : damaged ? "the compressed image data is damaged" : "the compressed image data ends early";
                    if (interlace == 0)
                        decodedRows = Math.Min(height, got / (stride + 1));
                }

                if (raw.Length != expectedRawLength)
                {
                    int got = raw.Length;
                    raw = Truncate(raw, got, (int)expectedRawLength);
                    partialReason ??= "the compressed image data ends early";
                    if (interlace == 0)
                        decodedRows = Math.Min(height, got / (stride + 1));
                }
            }

            byte[]? interlacedRgba = interlace == 1
                ? PngHelpers.ReconstructAdam7Rgba(raw, width, height, bitDepth, colorType, palette, trnsData)
                : null;
            int filteredRows = height;
            byte[] pixels = interlacedRgba ?? (strict || acTL.HasValue
                ? PngHelpers.ReconstructFilters(raw, width, height, stride, bppFilter)
                : PngHelpers.ReconstructFilters(raw, width, height, stride, bppFilter, tolerant: true, out filteredRows));
            if (filteredRows < decodedRows)
            {
                decodedRows = filteredRows;
                partialReason ??= "a row names a filter that does not exist";
            }

            var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            bmp._rawFormat = ImageFormat.Png;
            if (iccProfile != null)
                ImageMetadata.Add(bmp, ImageMetadata.Item(ImageMetadata.IccProfile, ImageMetadata.TypeUndefined, iccProfile));
            AttachMetadata(bmp, exifChunk, xmpPacket, iptcBlock, textEntries);
            if (dpiX > 0) bmp._dpiX = dpiX;
            if (dpiY > 0) bmp._dpiY = dpiY;

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte r;
                byte g;
                byte b;
                byte a;
                if (interlacedRgba != null)
                {
                    int rgbaOffset = (y * width + x) * 4;
                    r = interlacedRgba[rgbaOffset];
                    g = interlacedRgba[rgbaOffset + 1];
                    b = interlacedRgba[rgbaOffset + 2];
                    a = interlacedRgba[rgbaOffset + 3];
                }
                else
                {
                    PngHelpers.GetPixelRgba(pixels, x, y, stride, bitDepth, colorType,
                        palette, trnsData, out r, out g, out b, out a);
                }
                int off = y * bmp._stride + x * 4;
                bmp._pixels[off] = b;
                bmp._pixels[off + 1] = g;
                bmp._pixels[off + 2] = r;
                bmp._pixels[off + 3] = a;
            }

            if (decodedRows == 0 && interlacedRgba == null)
                throw new InvalidDataException("PNG has no row that can be read.");
            if (decodedRows < height && interlacedRgba == null)
            {
                // the rows that never arrived are transparent
                Array.Clear(bmp._pixels, decodedRows * bmp._stride, (height - decodedRows) * bmp._stride);
            }
            if (partialReason != null || damagedImageData)
            {
                bool rowsMissing = decodedRows < height || (interlace == 1 && partialReason != null);
                if (partialReason == null)
                    partialReason = "a checksum of the image data does not match";
                bmp.AddDecodeWarning($"The PNG is cut short or damaged ({partialReason}); " + (rowsMissing
                    ? (interlace == 0 ? $"{decodedRows} of {height} rows were decoded and the rest is transparent." : "the picture holds what could be decoded.")
                    : "the picture is complete."));
            }

            if (acTL.HasValue && acTL.Value.NumFrames > 0)
            {
                var frames = new List<AnimationFrame>();
                long decodedFrameBytes = 0;

                void AddFrame(ApngFrameControl fc, byte[] data)
                {
                    // Aggregate budget: the per-frame limits alone allow gigabytes from a small file.
                    decodedFrameBytes = CodecValidation.AddAnimationFrame(decodedFrameBytes, fc.Width, fc.Height, "APNG");
                    frames.Add(ApngFrameBuilder.Build(fc, data, bitDepth, colorType, palette, trnsData, interlace));
                }

                if (defaultImageIsFrame0 && defaultImageFC.HasValue)
                    AddFrame(defaultImageFC.Value, compressed);

                foreach (var (fc, data) in frameDataList)
                    AddFrame(fc, data.ToArray());

                if (frames.Count != acTL.Value.NumFrames)
                    throw new InvalidDataException("APNG frame count does not match acTL.");
                bmp.SetAnimationFrames(frames, acTL.Value.NumPlays);
            }

            return bmp;
        }

        /// <summary>The first <paramref name="used"/> bytes of <paramref name="data"/> in an array of <paramref name="length"/> bytes (the rest zero).</summary>
        private static byte[] Truncate(byte[] data, int used, int length)
        {
            var result = new byte[length];
            Buffer.BlockCopy(data, 0, result, 0, Math.Min(Math.Min(used, data.Length), length));
            return result;
        }

        private static void ValidateHeader(int width, int height, int bitDepth, int colorType, byte compression, byte filter, int interlace)
        {
            CodecValidation.ValidateDimensions(width, height, "PNG");
            if (compression != 0 || filter != 0 || (interlace != 0 && interlace != 1))
                throw new InvalidDataException("PNG uses an unsupported compression, filter, or interlace method.");

            bool valid = colorType switch
            {
                0 => bitDepth is 1 or 2 or 4 or 8 or 16,
                2 => bitDepth is 8 or 16,
                3 => bitDepth is 1 or 2 or 4 or 8,
                4 => bitDepth is 8 or 16,
                6 => bitDepth is 8 or 16,
                _ => false
            };
            if (!valid)
                throw new InvalidDataException($"PNG color type {colorType} and bit depth {bitDepth} are invalid.");
        }

        private static void ValidateTransparencyData(byte[] data, int colorType, byte[]? palette)
        {
            int maximum = colorType switch
            {
                0 => 2,
                2 => 6,
                3 => palette?.Length / 3 ?? 0,
                _ => 0
            };
            if (maximum == 0 || data.Length > maximum)
                throw new InvalidDataException("PNG tRNS payload is invalid for the color type.");
        }

        private static void ValidateFrameControl(ApngFrameControl frame, int canvasWidth, int canvasHeight)
        {
            if (frame.Width <= 0 || frame.Height <= 0
                || frame.XOffset < 0 || frame.YOffset < 0
                || (long)frame.XOffset + frame.Width > canvasWidth
                || (long)frame.YOffset + frame.Height > canvasHeight
                || (int)frame.DisposeMethod > 2
                || (int)frame.BlendMethod > 1)
            {
                throw new InvalidDataException("APNG frame control is outside the canvas or uses an invalid mode.");
            }
        }

        private static void ValidateSequence(uint actual, ref uint expected, bool enabled)
        {
            if (!enabled || actual != expected)
                throw new InvalidDataException($"APNG sequence number {actual} was expected to be {expected}.");
            expected++;
        }

        private static void ValidateChunkType(string chunkType)
        {
            if (chunkType.Length != 4)
                throw new InvalidDataException("PNG chunk type is invalid.");
            for (int i = 0; i < chunkType.Length; i++)
            {
                if (!char.IsLetter(chunkType[i]))
                    throw new InvalidDataException("PNG chunk type is invalid.");
            }
        }

        /// <summary>Chunks whose content the decoder cannot do without (critical chunks plus APNG control chunks).</summary>
        private static bool IsEssentialChunk(string chunkType)
            => chunkType == "IHDR" || chunkType == "PLTE" || chunkType == "IDAT" || chunkType == "IEND"
            || chunkType == "acTL" || chunkType == "fcTL" || chunkType == "fdAT"
            || IsCriticalChunk(chunkType);

        private static bool IsCriticalChunk(string chunkType)
            => chunkType.Length > 0 && char.IsUpper(chunkType[0]);

        private const string XmpKeyword = "XML:com.adobe.xmp";
        private const string IptcKeyword = "Raw profile type iptc";
        private const int MaxTextEntries = 256;
        private const int MaxTextLength = 1024 * 1024;

        /// <summary>
        /// Reads a <c>tEXt</c>, <c>zTXt</c> or <c>iTXt</c> chunk: the XMP packet (keyword <c>XML:com.adobe.xmp</c>), an IPTC block in the
        /// "raw profile" form that ImageMagick and ExifTool use, or a text entry for the metadata queries. A damaged chunk is skipped.
        /// </summary>
        private static void ReadTextChunk(string type, byte[] chunk, ref byte[]? xmpPacket, ref byte[]? iptcBlock, List<KeyValuePair<string, object>> entries)
        {
            int keywordEnd = Array.IndexOf(chunk, (byte)0);
            if (keywordEnd < 1 || keywordEnd > 79)
                return;
            string keyword = System.Text.Encoding.GetEncoding(28591).GetString(chunk, 0, keywordEnd);
            byte[]? text; // the text bytes: Latin-1 for tEXt and zTXt, UTF-8 for iTXt
            int p = keywordEnd + 1;
            try
            {
                if (type == "tEXt")
                {
                    text = Tail(chunk, p);
                }
                else if (type == "zTXt")
                {
                    if (p >= chunk.Length || chunk[p] != 0)
                        return;
                    text = ZlibHelper.Decompress(Tail(chunk, p + 1), MaxTextLength);
                }
                else
                {
                    if (p + 2 > chunk.Length || chunk[p] > 1 || (chunk[p] == 1 && chunk[p + 1] != 0))
                        return;
                    bool compressed = chunk[p] == 1;
                    p += 2;
                    for (int field = 0; field < 2; field++) // language tag and translated keyword
                    {
                        int end = p < chunk.Length ? Array.IndexOf(chunk, (byte)0, p) : -1;
                        if (end < 0)
                            return;
                        p = end + 1;
                    }

                    text = Tail(chunk, p);
                    if (compressed)
                        text = ZlibHelper.Decompress(text, MaxTextLength * 16);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is ArgumentException)
            {
                return;
            }

            if (text.Length == 0)
                return;
            if (keyword == XmpKeyword)
            {
                if (xmpPacket == null && type == "iTXt")
                    xmpPacket = text;
                return;
            }

            if (keyword == IptcKeyword)
            {
                if (iptcBlock == null)
                    iptcBlock = ReadRawProfile(text);
                return;
            }

            if (keyword.StartsWith("Raw profile type ", StringComparison.Ordinal) || text.Length > MaxTextLength || entries.Count >= MaxTextEntries)
                return;
            string query = "/" + type + "/{str=" + keyword + "}";
            string value = type == "iTXt" ? new System.Text.UTF8Encoding(false, false).GetString(text) : System.Text.Encoding.GetEncoding(28591).GetString(text);
            if (!entries.Exists(e => string.Equals(e.Key, query, StringComparison.OrdinalIgnoreCase)))
                entries.Add(new KeyValuePair<string, object>(query, value));
        }

        /// <summary>
        /// The IIM block inside an ImageMagick "raw profile": a newline, a name, a newline, the length, a newline and the data as hexadecimal
        /// text in lines. The data is the IIM itself or a Photoshop resource (<c>8BIM</c> 0x0404) around it.
        /// </summary>
        private static byte[]? ReadRawProfile(byte[] text)
        {
            string s = System.Text.Encoding.ASCII.GetString(text);
            string[] lines = s.Split('\n');
            int at = 0;
            while (at < lines.Length && lines[at].Trim().Length == 0)
                at++;
            at++; // the profile name
            if (at >= lines.Length || !int.TryParse(lines[at].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int length)
                || length < 5 || length > 1024 * 1024)
                return null;
            var data = new List<byte>(length);
            for (at++; at < lines.Length && data.Count < length; at++)
            {
                string line = lines[at].Trim();
                if (line.Length % 2 != 0)
                    return null;
                for (int i = 0; i + 1 < line.Length && data.Count < length; i += 2)
                {
                    int hi = HexValue(line[i]), lo = HexValue(line[i + 1]);
                    if (hi < 0 || lo < 0)
                        return null;
                    data.Add((byte)((hi << 4) | lo));
                }
            }

            if (data.Count != length)
                return null;
            byte[] bytes = data.ToArray();
            if (bytes[0] == 0x1C)
                return ImageMetadata.IsIptcBlock(bytes) ? bytes : null;
            byte[] header = System.Text.Encoding.ASCII.GetBytes("Photoshop 3.0\0");
            if (bytes.Length >= 4 && bytes[0] == '8' && bytes[1] == 'B' && bytes[2] == 'I' && bytes[3] == 'M')
            {
                var wrapped = new byte[header.Length + bytes.Length];
                Buffer.BlockCopy(header, 0, wrapped, 0, header.Length);
                Buffer.BlockCopy(bytes, 0, wrapped, header.Length, bytes.Length);
                bytes = wrapped;
            }

            byte[]? iim = ImageMetadata.ExtractIptc(bytes);
            return iim != null && ImageMetadata.IsIptcBlock(iim) ? iim : null;
        }

        private static byte[] Tail(byte[] data, int from)
        {
            var tail = new byte[Math.Max(0, data.Length - from)];
            Buffer.BlockCopy(data, from, tail, 0, tail.Length);
            return tail;
        }

        private static int HexValue(char c)
            => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

        /// <summary>The "raw profile" text for an IIM block: the IPTC resource (<c>8BIM</c> 0x0404) as hexadecimal lines of 36 bytes, as ImageMagick writes it.</summary>
        private static byte[] WriteRawProfile(byte[] iim)
        {
            var resource = new byte[12 + iim.Length + (iim.Length & 1)];
            resource[0] = (byte)'8'; resource[1] = (byte)'B'; resource[2] = (byte)'I'; resource[3] = (byte)'M';
            resource[4] = 0x04; resource[5] = 0x04; // resource 0x0404, empty name
            resource[8] = (byte)(iim.Length >> 24); resource[9] = (byte)(iim.Length >> 16); resource[10] = (byte)(iim.Length >> 8); resource[11] = (byte)iim.Length;
            Buffer.BlockCopy(iim, 0, resource, 12, iim.Length);
            var text = new System.Text.StringBuilder();
            text.Append("\nIPTC profile\n").Append(resource.Length.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(8)).Append('\n');
            for (int i = 0; i < resource.Length; i++)
            {
                text.Append(resource[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                if ((i + 1) % 36 == 0 || i == resource.Length - 1)
                    text.Append('\n');
            }

            return System.Text.Encoding.ASCII.GetBytes(text.ToString());
        }

        private static void AttachMetadata(Bitmap bmp, byte[]? exifChunk, byte[]? xmpPacket, byte[]? iptcBlock, List<KeyValuePair<string, object>> textEntries)
        {
            try
            {
                if (exifChunk != null)
                    ImageMetadata.ReadPngExif(exifChunk, bmp);
                if (xmpPacket != null)
                    ImageMetadata.Add(bmp, ImageMetadata.Item(ImageMetadata.Xmp, ImageMetadata.TypeByte, xmpPacket));
                if (iptcBlock != null)
                    ImageMetadata.Add(bmp, ImageMetadata.Item(ImageMetadata.Iptc, ImageMetadata.TypeUndefined, iptcBlock));
                BitmapMetadata? metadata = MetadataReader.FromPng(exifChunk, xmpPacket, iptcBlock, textEntries);
                bmp._metadata = metadata;
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException || ex is InvalidDataException)
            {
                // metadata never decides whether the picture can be read
            }
        }

        // ─── Encode ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Writes the chunks for the bitmap's metadata: <c>iCCP</c> (the ICC profile), <c>eXIf</c> (the Exif, GPS and descriptive tags), an <c>iTXt</c> chunk with the
        /// XMP packet, the IPTC block as the "raw profile" text that ImageMagick and ExifTool read (a PNG file has no standard place for it) and the text entries
        /// of the metadata queries (<c>tEXt</c>, <c>zTXt</c>, <c>iTXt</c>). Call after IHDR and before the image data.
        /// </summary>
        private static void WriteMetadataChunks(Stream stream, Bitmap bmp, int colorType = 6)
        {
            // a grey PNG (colour types 0 and 4) takes a grey profile, or the RGB profile of the picture it was made from; any other type an RGB one
            string[] iccSpaces = colorType == 0 || colorType == 4 ? new[] { "GRAY", "RGB " } : ImageMetadata.RgbColorSpaces;
            foreach (PropertyItem item in ImageMetadata.Writable(bmp, includeIccProfile: true, includeXmpAndIptc: true, iccColorSpaces: iccSpaces))
            {
                if (item.Id == ImageMetadata.IccProfile)
                {
                    byte[] compressed = ZlibHelper.Compress(item.Value);
                    var chunk = new byte[12 + 1 + compressed.Length];
                    System.Text.Encoding.ASCII.GetBytes("ICC profile\0", 0, 12, chunk, 0);
                    chunk[12] = 0; // compression method: zlib
                    Buffer.BlockCopy(compressed, 0, chunk, 13, compressed.Length);
                    PngHelpers.WriteChunk(stream, "iCCP", chunk);
                }
                else if (item.Id == ImageMetadata.Xmp)
                {
                    // keyword, NUL, not compressed, method 0, empty language tag, empty translated keyword, the packet
                    var chunk = new byte[XmpKeyword.Length + 5 + item.Value.Length];
                    System.Text.Encoding.ASCII.GetBytes(XmpKeyword, 0, XmpKeyword.Length, chunk, 0);
                    Buffer.BlockCopy(item.Value, 0, chunk, XmpKeyword.Length + 5, item.Value.Length);
                    PngHelpers.WriteChunk(stream, "iTXt", chunk);
                }
                else if (item.Id == ImageMetadata.Iptc)
                {
                    WriteTextChunk(stream, "zTXt", IptcKeyword, WriteRawProfile(item.Value));
                }
            }

            byte[]? exif = ImageMetadata.BuildPngExif(bmp);
            if (exif != null)
                PngHelpers.WriteChunk(stream, "eXIf", exif);

            if (bmp._metadata != null)
            {
                foreach ((string chunkType, string keyword, string text) in bmp._metadata.TextEntries())
                {
                    if (chunkType == "commentext" || keyword == XmpKeyword || keyword.StartsWith("Raw profile type ", StringComparison.Ordinal))
                        continue;
                    if (chunkType == "iTXt")
                    {
                        byte[] utf8 = new System.Text.UTF8Encoding(false).GetBytes(text);
                        byte[] key = System.Text.Encoding.GetEncoding(28591).GetBytes(keyword);
                        var chunk = new byte[key.Length + 5 + utf8.Length];
                        Buffer.BlockCopy(key, 0, chunk, 0, key.Length);
                        Buffer.BlockCopy(utf8, 0, chunk, key.Length + 5, utf8.Length);
                        PngHelpers.WriteChunk(stream, "iTXt", chunk);
                    }
                    else
                    {
                        WriteTextChunk(stream, chunkType, keyword, System.Text.Encoding.GetEncoding(28591).GetBytes(text));
                    }
                }
            }
        }

        private static void WriteTextChunk(Stream stream, string type, string keyword, byte[] latin1Text)
        {
            byte[] key = System.Text.Encoding.GetEncoding(28591).GetBytes(keyword);
            byte[] body = type == "zTXt" ? ZlibHelper.Compress(latin1Text) : latin1Text;
            var chunk = new byte[key.Length + 1 + (type == "zTXt" ? 1 : 0) + body.Length];
            Buffer.BlockCopy(key, 0, chunk, 0, key.Length);
            int at = key.Length + 1;
            if (type == "zTXt")
                at++; // compression method 0
            Buffer.BlockCopy(body, 0, chunk, at, body.Length);
            PngHelpers.WriteChunk(stream, type, chunk);
        }

        public void Encode(Bitmap bmp, Stream stream, EncoderParameters? parameters)
        {
            int frameCount = bmp.GetFrameCount(FrameDimension.Time);
            if (frameCount > 1)
            {
                EncodeApng(bmp, stream, frameCount);
                return;
            }

            EncodeStatic(bmp, stream, WantsInterlace(parameters), RequestedLevel(parameters));
        }

        /// <summary><see cref="Encoder.CompressionLevel"/>, 0 to 9, or null for the default policy.</summary>
        private static int? RequestedLevel(EncoderParameters? parameters)
        {
            if (parameters?.Param == null)
                return null;
            foreach (EncoderParameter p in parameters.Param)
            {
                if (p == null || p.Encoder != Encoder.CompressionLevel.Guid)
                    continue;
                if (p._valueLong < 0 || p._valueLong > 9)
                    throw new ArgumentException("The PNG compression level is 0 to 9.", nameof(parameters));
                return (int)p._valueLong;
            }
            return null;
        }

        /// <summary><see cref="Encoder.ScanMethod"/> with <see cref="EncoderValue.ScanMethodInterlaced"/> asks for Adam7 interlacing.</summary>
        private static bool WantsInterlace(EncoderParameters? parameters)
        {
            if (parameters?.Param == null)
                return false;
            foreach (EncoderParameter p in parameters.Param)
                if (p != null && p.Encoder == Encoder.ScanMethod.Guid)
                    return p._valueLong == (long)EncoderValue.ScanMethodInterlaced;
            return false;
        }

        // pass start x, start y, step x, step y of the seven Adam7 passes
        private static readonly int[][] Adam7Passes =
        {
            new[] { 0, 0, 8, 8 }, new[] { 4, 0, 8, 8 }, new[] { 0, 4, 4, 8 }, new[] { 2, 0, 4, 4 },
            new[] { 0, 2, 2, 4 }, new[] { 1, 0, 2, 2 }, new[] { 0, 1, 1, 2 },
        };

        /// <summary>Pictures of up to this many pixels are encoded in more than one way, and the smallest result is kept.</summary>
        private const long TrialPixels = 1 << 20;

        /// <summary>
        /// Pictures of up to this many pixels (256 x 256) are deflated again at the highest effort when no level was asked for.
        /// That pass is worth 4 to 6.5 % of the size of a photograph and takes ten to fifteen times as long as the save without it
        /// (3 s instead of 0.2 s for 1024 x 640), so it is kept for pictures where it costs a fraction of a second; a larger picture
        /// that is wanted as small as possible asks for <see cref="Encoder.CompressionLevel"/> 9.
        /// </summary>
        private const long FinestPixels = 1 << 16;

        /// <summary>
        /// A larger picture whose default-effort result is no more than this many bytes is deflated again as well: the time of that
        /// pass follows the size of the result (about 2 ms a kilobyte for flat graphics, 5 to 10 for photographs and noise), so
        /// a drawing, a gradient or line art, which shrinks by a fifth to a third, still takes a fraction of a second.
        /// </summary>
        private const int FinestBytes = 1 << 16;

        /// <summary>The bytes the palette chunks of an encoding take in the file (a chunk has 12 bytes of framing), 0 without a palette.</summary>
        private static int PaletteChunkBytes(PngEncoding encoding)
            => (encoding.Palette == null ? 0 : encoding.Palette.Length + 12) + (encoding.PaletteAlpha == null ? 0 : encoding.PaletteAlpha.Length + 12);

        /// <summary>The filtered rows of a picture (all seven passes of an interlaced one), deflated.</summary>
        private static byte[] CompressImage(PngEncoding encoding, int width, int height, bool adaptive, bool interlace, int level, bool? filtered = null)
        {
            using var raw = new MemoryStream();
            if (!interlace)
            {
                PngFilter.Append(encoding.Rows, encoding.RowBytes, height, encoding.BytesPerPixel, adaptive, raw);
            }
            else
            {
                // seven reduced images, each filtered on its own, one after the other
                foreach (int[] pass in Adam7Passes)
                {
                    byte[]? rows = encoding.ExtractPass(width, height, pass, out int passWidth, out int passHeight);
                    if (rows == null)
                        continue;
                    PngFilter.Append(rows, encoding.RowBytesFor(passWidth), passHeight, encoding.BytesPerPixel, adaptive, raw);
                }
            }
            // libpng's rule: rows that went through the filters are deflated with Z_FILTERED (no short matches)
            return ZlibHelper.Compress(raw.ToArray(), level, filtered ?? adaptive);
        }

        private static byte[] SmallerOf(byte[] first, byte[] second) => second.Length < first.Length ? second : first;

        private static void EncodeStatic(Bitmap bmp, Stream stream, bool interlace = false, int? requestedLevel = null)
        {
            // The rules of thumb (a palette for 256 colours or fewer, the filter with the smallest sum for each row) are right for
            // most pictures and wrong for some: a smooth synthetic gradient is smaller unfiltered, and a tiny picture is smaller
            // without a palette. Where the picture is small enough that trying is cheap, the alternatives are written as well and
            // the smallest file is kept.
            PngEncoding encoding = PngEncoding.Create(bmp);
            bool trial = (long)bmp._width * bmp._height <= TrialPixels;
            int level = requestedLevel ?? 6;

            // The candidates are compared at the default effort; the winner of a picture of up to FinestPixels is then deflated again at
            // the highest, which is where most of the gap to dedicated optimisers closes. A larger picture is deflated once, at the default,
            // unless that result is small.
            var candidates = new List<(PngEncoding Encoding, bool Adaptive, byte[] Data, int Size)>();
            Consider(encoding, encoding.AdaptiveFilter);
            if (trial)
            {
                if (encoding.AdaptiveFilter)
                    Consider(encoding, false);
                if (encoding.ColorType == 3)
                {
                    PngEncoding direct = PngEncoding.Create(bmp, allowPalette: false);
                    Consider(direct, direct.AdaptiveFilter);
                    if (direct.AdaptiveFilter)
                        Consider(direct, false);
                }
            }
            candidates.Sort((x, y) => x.Size.CompareTo(y.Size));
            encoding = candidates[0].Encoding;
            byte[] idatData = candidates[0].Data;
            int idatSize = candidates[0].Size;
            if (trial && requestedLevel == null && ((long)bmp._width * bmp._height <= FinestPixels || idatSize <= FinestBytes))
            {
                // The best candidate, and a runner-up that was close, are deflated again at the highest effort with both strategies:
                // the strategy that suits the data is not always the one libpng's rule names, and a close second can win by it.
                for (int i = 0; i < candidates.Count && i < 2 && candidates[i].Size <= candidates[0].Size * 1.1; i++)
                {
                    foreach (bool filtered in new[] { true, false })
                    {
                        byte[] finest = CompressImage(candidates[i].Encoding, bmp._width, bmp._height, candidates[i].Adaptive, interlace, 9, filtered);
                        int size = finest.Length + PaletteChunkBytes(candidates[i].Encoding);
                        if (size < idatSize)
                        {
                            idatData = finest;
                            idatSize = size;
                            encoding = candidates[i].Encoding;
                        }
                    }
                }
            }

            void Consider(PngEncoding candidate, bool adaptive)
            {
                // the whole file is what counts: a palette is a chunk of its own (and so is the alpha of its entries)
                byte[] data = CompressImage(candidate, bmp._width, bmp._height, adaptive, interlace, level);
                candidates.Add((candidate, adaptive, data, data.Length + PaletteChunkBytes(candidate)));
            }

            uint ppmX = (uint)Math.Round(bmp._dpiX / 0.0254);
            uint ppmY = (uint)Math.Round(bmp._dpiY / 0.0254);

            stream.Write(Signature, 0, 8);

            var ihdr = new byte[13];
            BinaryBE.WriteUInt32(ihdr, 0, (uint)bmp._width);
            BinaryBE.WriteUInt32(ihdr, 4, (uint)bmp._height);
            ihdr[8] = (byte)encoding.BitDepth;
            ihdr[9] = (byte)encoding.ColorType;
            ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = (byte)(interlace ? 1 : 0);
            PngHelpers.WriteChunk(stream, "IHDR", ihdr);

            var phys = new byte[9];
            BinaryBE.WriteUInt32(phys, 0, ppmX);
            BinaryBE.WriteUInt32(phys, 4, ppmY);
            phys[8] = 1;
            PngHelpers.WriteChunk(stream, "pHYs", phys);
            WriteMetadataChunks(stream, bmp, encoding.ColorType);

            // the palette comes after the colour-space chunks and before the image data
            if (encoding.Palette != null)
            {
                PngHelpers.WriteChunk(stream, "PLTE", encoding.Palette);
                if (encoding.PaletteAlpha != null)
                    PngHelpers.WriteChunk(stream, "tRNS", encoding.PaletteAlpha);
            }

            PngHelpers.WriteChunk(stream, "IDAT", idatData);
            PngHelpers.WriteChunk(stream, "IEND", Array.Empty<byte>());
        }

        /// <summary>
        /// Writes an APNG with every frame as a full-canvas image carrying its own delay, and the animation's
        /// loop count. Frames are composed on a private canvas, so the bitmap's active frame is left untouched.
        /// </summary>
        private static void EncodeApng(Bitmap bmp, Stream stream, int frameCount)
        {
            List<AnimationFrame> frames = bmp.GetAnimationFrames()
                ?? throw new InvalidOperationException("The bitmap reports several frames but holds none.");
            int canvasW = bmp._width;
            int canvasH = bmp._height;

            uint ppmX = (uint)Math.Round(bmp._dpiX / 0.0254);
            uint ppmY = (uint)Math.Round(bmp._dpiY / 0.0254);

            stream.Write(Signature, 0, 8);

            var ihdr = new byte[13];
            BinaryBE.WriteUInt32(ihdr, 0, (uint)canvasW);
            BinaryBE.WriteUInt32(ihdr, 4, (uint)canvasH);
            ihdr[8] = 8;
            ihdr[9] = 6;
            ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
            PngHelpers.WriteChunk(stream, "IHDR", ihdr);

            var phys = new byte[9];
            BinaryBE.WriteUInt32(phys, 0, ppmX);
            BinaryBE.WriteUInt32(phys, 4, ppmY);
            phys[8] = 1;
            PngHelpers.WriteChunk(stream, "pHYs", phys);
            WriteMetadataChunks(stream, bmp);

            var actl = new byte[8];
            BinaryBE.WriteUInt32(actl, 0, (uint)frameCount);
            BinaryBE.WriteUInt32(actl, 4, (uint)Math.Max(0, bmp.GetAnimationLoopCount()));
            PngHelpers.WriteChunk(stream, "acTL", actl);

            var animator = new FrameAnimator(canvasW, canvasH, frames);
            uint seq = 0;
            for (int i = 0; i < frameCount; i++)
            {
                byte[] canvas = animator.Compose(i);

                var rgba = new byte[checked(canvasW * canvasH * 4)];
                for (int p = 0; p < canvasW * canvasH; p++)
                {
                    rgba[p * 4] = canvas[p * 4 + 2];
                    rgba[p * 4 + 1] = canvas[p * 4 + 1];
                    rgba[p * 4 + 2] = canvas[p * 4];
                    rgba[p * 4 + 3] = canvas[p * 4 + 3];
                }
                using var filtered = new MemoryStream();
                PngFilter.Append(rgba, canvasW * 4, canvasH, 4, true, filtered);
                byte[] rawData = filtered.ToArray();

                // a frame is a picture like any other: small ones are deflated at the highest effort with whichever strategy is smaller
                byte[] compressed = (long)canvasW * canvasH <= TrialPixels
                    ? SmallerOf(ZlibHelper.Compress(rawData, 9, true), ZlibHelper.Compress(rawData, 9, false))
                    : ZlibHelper.Compress(rawData, 6, true);

                var fctl = new byte[26];
                BinaryBE.WriteUInt32(fctl, 0, seq++);
                BinaryBE.WriteUInt32(fctl, 4, (uint)canvasW);
                BinaryBE.WriteUInt32(fctl, 8, (uint)canvasH);
                BinaryBE.WriteUInt32(fctl, 12, 0);
                BinaryBE.WriteUInt32(fctl, 16, 0);
                BinaryBE.WriteUInt16(fctl, 20, (ushort)Math.Max(0, Math.Min(65535, frames[i].DelayMilliseconds)));
                BinaryBE.WriteUInt16(fctl, 22, 1000);   // delay = milliseconds / 1000 s
                fctl[24] = 0;   // dispose: none (every frame is a complete canvas)
                fctl[25] = 0;   // blend: source
                PngHelpers.WriteChunk(stream, "fcTL", fctl);

                if (i == 0)
                {
                    PngHelpers.WriteChunk(stream, "IDAT", compressed);
                }
                else
                {
                    var fdat = new byte[4 + compressed.Length];
                    BinaryBE.WriteUInt32(fdat, 0, seq++);
                    Buffer.BlockCopy(compressed, 0, fdat, 4, compressed.Length);
                    PngHelpers.WriteChunk(stream, "fdAT", fdat);
                }
            }

            PngHelpers.WriteChunk(stream, "IEND", Array.Empty<byte>());
        }
    }
}
