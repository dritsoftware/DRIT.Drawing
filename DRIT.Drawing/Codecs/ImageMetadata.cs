using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using DRIT.Drawing.Codecs.Jpeg;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>
    /// The descriptive metadata the TIFF, JPEG and PNG codecs carry as <see cref="PropertyItem"/>s: the property ID is the TIFF/Exif tag
    /// number, the type is the TIFF field type, and SHORT values are little-endian whatever the file's byte order. Besides the Exif
    /// tags there are the ICC profile (0x8773), an XMP packet (0x02BC: the UTF-8 text of the packet) and an IPTC-IIM block (0x83BB:
    /// the bytes of the datasets).
    /// </summary>
    internal static class ImageMetadata
    {
        public const int ImageDescription = 0x010E;
        public const int Make = 0x010F;
        public const int Model = 0x0110;
        public const int Orientation = 0x0112;
        public const int Software = 0x0131;
        public const int DateTime = 0x0132;
        public const int Artist = 0x013B;
        public const int Copyright = 0x8298;
        public const int IccProfile = 0x8773;
        public const int Xmp = 0x02BC;
        public const int Iptc = 0x83BB;

        public const short TypeByte = 1;
        public const short TypeAscii = 2;
        public const short TypeShort = 3;
        public const short TypeUndefined = 7;

        /// <summary>The text items and the orientation; these are what an Exif block carries.</summary>
        public static readonly int[] DescriptiveTags =
            { ImageDescription, Make, Model, Orientation, Software, DateTime, Artist, Copyright };

        /// <summary>Longest text value kept; a longer one is left out rather than cut.</summary>
        private const int MaxTextLength = 64 * 1024;

        public static bool IsText(int id)
            => id == ImageDescription || id == Make || id == Model || id == Software || id == DateTime || id == Artist || id == Copyright;

        /// <summary>The value of a text item, NUL-terminated as TIFF requires, or null when it is not usable text.</summary>
        public static byte[]? TextValue(byte[] raw)
        {
            if (raw.Length == 0 || raw.Length > MaxTextLength)
                return null;
            if (raw[raw.Length - 1] == 0)
                return raw;
            var terminated = new byte[raw.Length + 1];
            Buffer.BlockCopy(raw, 0, terminated, 0, raw.Length);
            return terminated;
        }

        public static PropertyItem Item(int id, short type, byte[] value)
            => new PropertyItem { Id = id, Len = value.Length, Type = type, Value = value };

        public static PropertyItem OrientationItem(int value)
            => Item(Orientation, TypeShort, new[] { (byte)value, (byte)(value >> 8) });

        /// <summary>Adds an item to a freshly decoded bitmap, replacing one with the same ID.</summary>
        public static void Add(Bitmap bitmap, PropertyItem item)
        {
            bitmap._properties ??= new List<PropertyItem>();
            int at = bitmap._properties.FindIndex(p => p.Id == item.Id);
            if (at >= 0)
                bitmap._properties[at] = item;
            else
                bitmap._properties.Add(item);
        }

        /// <summary>The value of an orientation item (1 to 8) or 0 when the item is missing or malformed.</summary>
        public static int OrientationOf(PropertyItem? item)
        {
            if (item == null || item.Type != TypeShort || item.Value == null || item.Value.Length != 2)
                return 0;
            int value = item.Value[0] | (item.Value[1] << 8);
            return value >= 1 && value <= 8 ? value : 0;
        }

        /// <summary>
        /// The items of <paramref name="bitmap"/> that can be written as tags of the first TIFF directory, in ascending tag order: the descriptive
        /// tags, the tags of other Exif kinds that belong there, and optionally the ICC profile, the XMP packet and the IPTC block. Items of the wrong
        /// type or with an unusable value are skipped, so a hand-made item cannot produce an invalid file. The Exif and GPS directories are
        /// <see cref="ExifTags.Collect"/>.
        /// <paramref name="iccColorSpaces"/> names the colour spaces (the four-letter signature at offset 16 of a profile, such as <c>"RGB "</c>)
        /// that the encoder's pixel data can have; a profile of another space is left out. A decoder that turns CMYK or grey samples into an RGB
        /// bitmap keeps the profile of the file as a property item, and writing it next to RGB pixels would describe them as CMYK.
        /// Null accepts every profile.
        /// </summary>
        public static List<PropertyItem> Writable(Bitmap bitmap, bool includeIccProfile, bool includeXmpAndIptc = false, string[]? iccColorSpaces = null)
        {
            var result = new List<PropertyItem>();
            if (bitmap._properties == null)
                return result;
            result.AddRange(ExifTags.Collect(bitmap, forTiff: true).Ifd0);
            foreach (PropertyItem item in bitmap._properties)
            {
                byte[]? value = item.Value;
                if (value == null)
                    continue;
                if (includeIccProfile && item.Id == IccProfile && (item.Type == TypeUndefined || item.Type == 1) && value.Length >= 128
                    && (iccColorSpaces == null || Array.IndexOf(iccColorSpaces, ProfileColorSpace(value)) >= 0))
                {
                    result.Add(Item(item.Id, TypeUndefined, value));
                }
                else if (includeXmpAndIptc && item.Id == Xmp && IsByteType(item.Type))
                {
                    byte[]? packet = XmpPacket(value);
                    if (packet != null)
                        result.Add(Item(Xmp, TypeByte, packet));
                }
                else if (includeXmpAndIptc && item.Id == Iptc && IsByteType(item.Type))
                {
                    if (IsIptcBlock(value))
                        result.Add(Item(Iptc, TypeUndefined, value));
                }
            }

            result.Sort((x, y) => x.Id.CompareTo(y.Id));
            return result;
        }

        private static bool IsByteType(short type) => type == TypeByte || type == TypeUndefined;

        /// <summary>The colour space signature of an ICC profile (header bytes 16 to 19), such as "RGB ", "GRAY" or "CMYK".</summary>
        private static string ProfileColorSpace(byte[] profile)
            => System.Text.Encoding.ASCII.GetString(profile, 16, 4);

        /// <summary>The profile colour spaces that fit RGB pixel data.</summary>
        internal static readonly string[] RgbColorSpaces = { "RGB " };

        /// <summary>The profile colour spaces that fit one channel of grey (an RGB profile is accepted as well where the format allows it).</summary>
        internal static readonly string[] GrayColorSpaces = { "GRAY" };

        /// <summary>
        /// True when the bitmap carries an ICC profile of grey pixels and all its pixels are grey: such a picture is written with one channel, so the profile
        /// still describes what is in the file. A loaded grey JPEG, PNG or TIFF is a 32-bit bitmap with the profile as a property item.
        /// </summary>
        internal static bool IsGrayWithGrayProfile(Bitmap bitmap)
        {
            if (!HasIccProfileOf(bitmap, "GRAY")) return false;
            byte[] bgra = PixelExport.ToStraightBgra(bitmap);
            for (int i = 0; i < bgra.Length; i += 4)
                if (bgra[i] != bgra[i + 1] || bgra[i] != bgra[i + 2]) return false;
            return true;
        }

        /// <summary>True when the bitmap has an ICC profile item whose colour space is <paramref name="space"/>.</summary>
        internal static bool HasIccProfileOf(Bitmap bitmap, string space)
        {
            if (bitmap._properties == null) return false;
            foreach (PropertyItem item in bitmap._properties)
                if (item.Id == IccProfile && item.Value != null && item.Value.Length >= 128 && (item.Type == TypeUndefined || item.Type == 1)
                    && ProfileColorSpace(item.Value) == space)
                    return true;
            return false;
        }

        // ── XMP ──────────────────────────────────────────────────────────────────

        private const int MaxXmpLength = 16 * 1024 * 1024;
        private const string XmpPacketBegin = "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>";
        private const string XmpPacketEnd = "<?xpacket end=\"w\"?>";

        /// <summary>
        /// The UTF-8 bytes of an XMP packet for <paramref name="text"/>, which is either a packet (<c>&lt;?xpacket begin ... end?&gt;</c>) or
        /// the XML of the document (<c>&lt;x:xmpmeta&gt;</c>, with or without an XML declaration); a document is wrapped in a packet. Null
        /// when the text is not well-formed XML (a DTD is refused as well).
        /// </summary>
        public static byte[]? XmpPacket(string text)
        {
            string body = text.TrimStart('\uFEFF').Trim();
            if (body.Length == 0 || body.Length > MaxXmpLength)
                return null;

            bool wrapped = body.StartsWith("<?xpacket", StringComparison.Ordinal);
            if (wrapped)
            {
                if (body.IndexOf("<?xpacket end=", StringComparison.Ordinal) < 0)
                    return null;
            }
            else if (body.StartsWith("<?xml", StringComparison.Ordinal))
            {
                int end = body.IndexOf("?>", StringComparison.Ordinal);
                if (end < 0)
                    return null;
                body = body.Substring(end + 2).TrimStart();
            }

            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmpLength };
                using (var reader = XmlReader.Create(new StringReader(body), settings))
                    while (reader.Read())
                    {
                    }
            }
            catch (XmlException)
            {
                return null;
            }

            return new UTF8Encoding(false).GetBytes(wrapped ? body : XmpPacketBegin + "\n" + body + "\n" + XmpPacketEnd);
        }

        /// <summary><see cref="XmpPacket(string)"/> for the UTF-8 bytes of an XMP item; null also when the bytes are not valid UTF-8.</summary>
        public static byte[]? XmpPacket(byte[] raw)
        {
            if (raw.Length == 0 || raw.Length > MaxXmpLength)
                return null;
            try
            {
                return XmpPacket(new UTF8Encoding(false, true).GetString(raw));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // ── IPTC-IIM ─────────────────────────────────────────────────────────────

        private const int MaxIptcLength = 1024 * 1024;

        /// <summary>Whether <paramref name="block"/> is a sequence of IIM datasets (0x1C, record, dataset, 16-bit length, data), optionally followed by zero padding.</summary>
        public static bool IsIptcBlock(byte[] block)
        {
            if (block.Length < 5 || block.Length > MaxIptcLength)
                return false;
            int p = 0;
            int count = 0;
            while (p + 5 <= block.Length && block[p] == 0x1C)
            {
                int length = (block[p + 3] << 8) | block[p + 4];
                if ((length & 0x8000) != 0)
                    return false; // extended datasets are not written
                p += 5 + length;
                if (p > block.Length)
                    return false;
                count++;
            }

            for (; p < block.Length; p++)
                if (block[p] != 0)
                    return false;
            return count > 0;
        }

        /// <summary>
        /// The IIM block for datasets of record 2 (dataset number and text; a dataset may occur more than once, as the keywords do), preceded by
        /// the coded character set 1:90 = UTF-8 so that the text is read back as UTF-8.
        /// </summary>
        public static byte[] BuildIptc(IEnumerable<KeyValuePair<int, string>> datasets)
        {
            if (datasets == null)
                throw new ArgumentNullException(nameof(datasets));
            using (var stream = new MemoryStream())
            {
                stream.Write(new byte[] { 0x1C, 0x01, 90, 0x00, 0x03, 0x1B, 0x25, 0x47 }, 0, 8);
                int count = 0;
                foreach (KeyValuePair<int, string> dataset in datasets)
                {
                    if (dataset.Key < 0 || dataset.Key > 255)
                        throw new ArgumentOutOfRangeException(nameof(datasets), "An IPTC dataset number is 0 to 255.");
                    if (dataset.Value == null)
                        throw new ArgumentException("An IPTC dataset value must not be null.", nameof(datasets));
                    byte[] value = Encoding.UTF8.GetBytes(dataset.Value);
                    if (value.Length > 32767)
                        throw new ArgumentException("An IPTC dataset holds at most 32,767 bytes.", nameof(datasets));
                    stream.Write(new byte[] { 0x1C, 0x02, (byte)dataset.Key, (byte)(value.Length >> 8), (byte)value.Length }, 0, 5);
                    stream.Write(value, 0, value.Length);
                    count++;
                }

                if (count == 0)
                    throw new ArgumentException("At least one IPTC dataset is needed.", nameof(datasets));
                if (stream.Length > MaxIptcLength)
                    throw new ArgumentException("The IPTC datasets are too large.", nameof(datasets));
                return stream.ToArray();
            }
        }

        private const string PhotoshopHeader = "Photoshop 3.0\0";

        /// <summary>The payload of a Photoshop APP13 segment holding <paramref name="iim"/> as the IPTC resource (0x0404), or null when it does not fit in a segment.</summary>
        public static byte[]? PhotoshopIrb(byte[] iim)
        {
            int padded = iim.Length + (iim.Length & 1);
            if (PhotoshopHeader.Length + 12 + padded > 65533)
                return null;
            var payload = new byte[PhotoshopHeader.Length + 12 + padded];
            Encoding.ASCII.GetBytes(PhotoshopHeader, 0, PhotoshopHeader.Length, payload, 0);
            int p = PhotoshopHeader.Length;
            payload[p] = (byte)'8'; payload[p + 1] = (byte)'B'; payload[p + 2] = (byte)'I'; payload[p + 3] = (byte)'M';
            payload[p + 4] = 0x04; payload[p + 5] = 0x04; // resource 0x0404
            payload[p + 6] = 0; payload[p + 7] = 0;       // empty Pascal name, padded to an even length
            payload[p + 8] = (byte)(iim.Length >> 24); payload[p + 9] = (byte)(iim.Length >> 16);
            payload[p + 10] = (byte)(iim.Length >> 8); payload[p + 11] = (byte)iim.Length;
            Buffer.BlockCopy(iim, 0, payload, p + 12, iim.Length);
            return payload;
        }

        /// <summary>The IIM block of a Photoshop APP13 payload (the IPTC resource 0x0404), or null.</summary>
        public static byte[]? ExtractIptc(byte[] app13)
        {
            if (app13.Length < PhotoshopHeader.Length || Encoding.ASCII.GetString(app13, 0, PhotoshopHeader.Length) != PhotoshopHeader)
                return null;
            int p = PhotoshopHeader.Length;
            while (p + 12 <= app13.Length && app13[p] == '8' && app13[p + 1] == 'B' && app13[p + 2] == 'I' && app13[p + 3] == 'M')
            {
                int id = (app13[p + 4] << 8) | app13[p + 5];
                int nameLength = app13[p + 6];
                int q = p + 7 + nameLength;
                if ((nameLength + 1) % 2 == 1)
                    q++; // the Pascal name is padded to an even length
                if (q + 4 > app13.Length)
                    return null;
                long size = ((long)app13[q] << 24) | ((long)app13[q + 1] << 16) | ((long)app13[q + 2] << 8) | app13[q + 3];
                q += 4;
                if (size < 0 || q + size > app13.Length)
                    return null;
                if (id == 0x0404)
                {
                    var block = new byte[size];
                    Buffer.BlockCopy(app13, q, block, 0, (int)size);
                    return block;
                }

                p = (int)(q + size + (size % 2));
            }

            return null;
        }

        // ── Exif (JPEG APP1) ─────────────────────────────────────────────────────

        /// <summary>
        /// Reads the descriptive items of the first directory of an Exif APP1 payload ("Exif\0\0" and a TIFF structure) into the
        /// bitmap. Anything damaged is skipped: metadata never decides whether the picture can be read.
        /// </summary>
        public static void ReadExif(byte[] payload, Bitmap bitmap)
        {
            if (payload == null || !HasExifPrefix(payload))
                return;
            ExifTags.Read(payload, 6, bitmap, tiffFile: false);
        }

        /// <summary>The Exif data of a PNG <c>eXIf</c> chunk: a TIFF structure, which some writers precede with "Exif\0\0".</summary>
        public static void ReadPngExif(byte[] chunk, Bitmap bitmap)
        {
            if (chunk != null)
                ExifTags.Read(chunk, HasExifPrefix(chunk) ? 6 : 0, bitmap, tiffFile: false);
        }

        /// <summary>
        /// The Exif APP1 payload for the bitmap's Exif, GPS and descriptive items (little-endian, three directories), or null when there is
        /// nothing to write or it would not fit in a JPEG segment.
        /// </summary>
        public static byte[]? BuildExif(Bitmap bitmap, List<string>? omitted = null) => BuildExifBytes(bitmap, withPrefix: true, omitted);

        /// <summary>The data of a PNG <c>eXIf</c> chunk (a TIFF structure without the "Exif" prefix), or null when there is nothing to write.</summary>
        public static byte[]? BuildPngExif(Bitmap bitmap) => BuildExifBytes(bitmap, withPrefix: false);

        private static byte[]? BuildExifBytes(Bitmap bitmap, bool withPrefix, List<string>? omitted = null)
        {
            ExifSet set = ExifTags.Collect(bitmap, forTiff: false);
            // A JPEG segment holds 65 533 bytes; leave out the longest values first until the block fits.
            while (set.Count > 0)
            {
                byte[] block = ExifTags.BuildStructure(set, withPrefix);
                if (!withPrefix || block.Length <= 65533)
                    return block;
                List<PropertyItem>? owner = null;
                int at = -1, max = -1;
                foreach (List<PropertyItem> list in new[] { set.Ifd0, set.Exif, set.Gps })
                    for (int i = 0; i < list.Count; i++)
                        if (list[i].Value.Length > max)
                        {
                            max = list[i].Value.Length;
                            owner = list;
                            at = i;
                        }

                omitted?.Add($"The Exif item 0x{owner![at].Id:X4} ({max} bytes) was left out: the Exif data of a JPEG file holds 65,533 bytes.");
                owner!.RemoveAt(at);
            }

            return null;
        }

        /// <summary>
        /// The application segments of a JPEG file for the bitmap's metadata, in file order: the Exif block (an empty one when only XMP is
        /// there, which a strict reader of this library asks for), the XMP packet, the ICC profile in <c>ICC_PROFILE</c> chunks and the
        /// IPTC block in a Photoshop resource. A piece that does not fit in a segment, or is not usable, is left out.
        /// </summary>
        public static List<KeyValuePair<JpegMarker, byte[]>> JpegSegments(Bitmap bitmap, bool grayscale = false, List<string>? omitted = null)
        {
            var segments = new List<KeyValuePair<JpegMarker, byte[]>>();
            byte[]? exif = BuildExif(bitmap, omitted);
            byte[]? xmp = null, iptc = null, icc = null;
            List<byte[]>? xmpExtension = null;
            foreach (PropertyItem item in Writable(bitmap, includeIccProfile: true, includeXmpAndIptc: true, iccColorSpaces: grayscale ? GrayColorSpaces : RgbColorSpaces))
            {
                if (item.Id == Xmp)
                {
                    const string header = ExtendedXmp.StandardHeader;
                    byte[] main = item.Value;
                    byte[]? extension = null;
                    if (header.Length + main.Length > 65533)
                    {
                        // too large for one segment: the main packet names the rest, which follows in segments of its own
                        (byte[] Main, byte[] Extension)? split = ExtendedXmp.Split(item.Value, 65533 - header.Length);
                        main = split?.Main ?? Array.Empty<byte>();
                        extension = split?.Extension;
                        if (split == null)
                            omitted?.Add($"The XMP packet ({item.Value.Length} bytes) was left out: it does not fit in a JPEG segment and cannot be split into an extension.");
                    }

                    if (main.Length > 0)
                    {
                        xmp = new byte[header.Length + main.Length];
                        Encoding.ASCII.GetBytes(header, 0, header.Length, xmp, 0);
                        Buffer.BlockCopy(main, 0, xmp, header.Length, main.Length);
                        if (extension != null)
                            xmpExtension = ExtensionSegments(extension);
                    }
                }
                else if (item.Id == Iptc)
                {
                    iptc = PhotoshopIrb(item.Value);
                    if (iptc == null)
                        omitted?.Add($"The IPTC block ({item.Value.Length} bytes) was left out: a JPEG segment holds at most 65,507 bytes of it.");
                }
                else if (item.Id == IccProfile)
                {
                    icc = item.Value;
                }
            }

            if (exif == null && xmp != null)
                exif = ExifTags.BuildStructure(new ExifSet(), withPrefix: true);
            if (exif != null)
                segments.Add(new KeyValuePair<JpegMarker, byte[]>(JpegMarker.APP1, exif));
            if (xmp != null)
                segments.Add(new KeyValuePair<JpegMarker, byte[]>(JpegMarker.APP1, xmp));
            if (xmpExtension != null)
                foreach (byte[] piece in xmpExtension)
                    segments.Add(new KeyValuePair<JpegMarker, byte[]>(JpegMarker.APP1, piece));
            if (icc != null)
            {
                const int perSegment = 65533 - 14;
                int chunks = (icc.Length + perSegment - 1) / perSegment;
                if (chunks > 255)
                    omitted?.Add($"The ICC profile ({icc.Length} bytes) was left out: a JPEG file holds at most 255 segments of it.");
                if (chunks <= 255)
                {
                    for (int i = 0; i < chunks; i++)
                    {
                        int length = Math.Min(perSegment, icc.Length - i * perSegment);
                        var payload = new byte[14 + length];
                        Encoding.ASCII.GetBytes("ICC_PROFILE\0", 0, 12, payload, 0);
                        payload[12] = (byte)(i + 1);
                        payload[13] = (byte)chunks;
                        Buffer.BlockCopy(icc, i * perSegment, payload, 14, length);
                        segments.Add(new KeyValuePair<JpegMarker, byte[]>(JpegMarker.APP2, payload));
                    }
                }
            }

            if (iptc != null)
                segments.Add(new KeyValuePair<JpegMarker, byte[]>(JpegMarker.APP13, iptc));
            return segments;
        }

        private static List<byte[]> ExtensionSegments(byte[] extension)
        {
            string guid;
            using (var md5 = System.Security.Cryptography.MD5.Create())
                guid = BitConverter.ToString(md5.ComputeHash(extension)).Replace("-", "");
            var pieces = new List<byte[]>();
            for (int offset = 0; offset < extension.Length; offset += ExtendedXmp.PieceLength)
            {
                int length = Math.Min(ExtendedXmp.PieceLength, extension.Length - offset);
                var payload = new byte[ExtendedXmp.ExtensionHeader.Length + 32 + 8 + length];
                int at = Encoding.ASCII.GetBytes(ExtendedXmp.ExtensionHeader, 0, ExtendedXmp.ExtensionHeader.Length, payload, 0);
                at += Encoding.ASCII.GetBytes(guid, 0, 32, payload, at);
                payload[at++] = (byte)(extension.Length >> 24); payload[at++] = (byte)(extension.Length >> 16); payload[at++] = (byte)(extension.Length >> 8); payload[at++] = (byte)extension.Length;
                payload[at++] = (byte)(offset >> 24); payload[at++] = (byte)(offset >> 16); payload[at++] = (byte)(offset >> 8); payload[at++] = (byte)offset;
                Buffer.BlockCopy(extension, offset, payload, at, length);
                pieces.Add(payload);
            }

            return pieces;
        }

        private static bool HasExifPrefix(byte[] p)
            => p.Length >= 6 && p[0] == 'E' && p[1] == 'x' && p[2] == 'i' && p[3] == 'f' && p[4] == 0 && p[5] == 0;
    }
}
