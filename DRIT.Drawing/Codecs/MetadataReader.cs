using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>Reads Exif/TIFF directories, XMP packets and IPTC blocks into the entries of a <see cref="BitmapMetadata"/>. Damaged input is skipped, never fatal.</summary>
    internal static class MetadataReader
    {
        private const int MaxValueBytes = 256 * 1024;
        private const int MaxEntriesPerDirectory = 1024;
        private const int ExifIfdPointer = 0x8769, GpsIfdPointer = 0x8825, XmpTag = 700, IptcTag = 33723;

        // tags that only describe how the pixels are stored, not what the picture is
        private static readonly HashSet<int> Structural = new HashSet<int> { 273, 279, 324, 325, 513, 514, 34665, 34853, 40965 };

        /// <summary>The Exif APP1 payload ("Exif\0\0" and a TIFF structure), XMP and the Photoshop APP13 payload of a JPEG.</summary>
        public static BitmapMetadata? FromJpeg(byte[]? exif, byte[]? xmp, byte[]? app13)
        {
            var entries = new List<KeyValuePair<string, object>>();
            if (exif != null && exif.Length > 14)
                ReadTiffStructure(exif, 6, entries, includeXmpAndIptc: false);
            if (xmp != null)
                ReadXmp(xmp, entries);
            if (app13 != null)
                ReadPhotoshopIptc(app13, entries);
            return entries.Count == 0 ? null : new BitmapMetadata("jpg", entries);
        }

        /// <summary>The Exif chunk (a TIFF structure), the XMP packet, the IPTC block and the text chunks (as queries) of a PNG file.</summary>
        public static BitmapMetadata? FromPng(byte[]? exif, byte[]? xmp, byte[]? iptc, List<KeyValuePair<string, object>> text)
        {
            var entries = new List<KeyValuePair<string, object>>();
            if (exif != null && exif.Length > 8)
            {
                bool prefixed = exif.Length > 14 && exif[0] == 'E' && exif[1] == 'x' && exif[2] == 'i' && exif[3] == 'f' && exif[4] == 0 && exif[5] == 0;
                ReadTiffStructure(exif, prefixed ? 6 : 0, entries, includeXmpAndIptc: false);
            }
            if (xmp != null)
                ReadXmp(xmp, entries);
            if (iptc != null)
                ReadIptc(iptc, entries);
            entries.AddRange(text);
            return entries.Count == 0 ? null : new BitmapMetadata("png", entries);
        }

        /// <summary>The first directory of a TIFF file, classic or BigTIFF (and its Exif and GPS directories, XMP and IPTC).</summary>
        public static BitmapMetadata? FromTiff(byte[] file, bool littleEndian, bool bigTiff, long ifdOffset)
        {
            if (file == null || ifdOffset <= 0 || ifdOffset >= file.Length)
                return null;
            var entries = new List<KeyValuePair<string, object>>();
            ReadDirectory(file, 0, littleEndian, bigTiff, (int)ifdOffset, "/ifd", entries, true, 0);
            return entries.Count == 0 ? null : new BitmapMetadata("tiff", entries);
        }

        private static void ReadTiffStructure(byte[] data, int tiffBase, List<KeyValuePair<string, object>> entries, bool includeXmpAndIptc)
        {
            if (data.Length < tiffBase + 8) return;
            bool little = data[tiffBase] == 'I' && data[tiffBase + 1] == 'I';
            if (!little && !(data[tiffBase] == 'M' && data[tiffBase + 1] == 'M')) return;
            if (U16(data, tiffBase + 2, little) != 42) return;
            long ifd = U32(data, tiffBase + 4, little);
            if (ifd < 8 || tiffBase + ifd + 2 > data.Length) return;
            ReadDirectory(data, tiffBase, little, false, (int)(tiffBase + ifd), "/ifd", entries, includeXmpAndIptc, 0);
        }

        private static void ReadDirectory(byte[] d, int tiffBase, bool little, bool big, int at, string path, List<KeyValuePair<string, object>> entries, bool includeXmpAndIptc, int depth)
        {
            // a BigTIFF directory has an eight-byte count, entries of 20 bytes (an eight-byte count and an eight-byte value) and room for eight bytes inline
            int head = big ? 8 : 2, entrySize = big ? 20 : 12, valueAt = big ? 12 : 8;
            if (at < 0 || at + head > d.Length || depth > 2) return;
            long total = big ? U64(d, at, little) : U16(d, at, little);
            int count = total > MaxEntriesPerDirectory ? MaxEntriesPerDirectory : (int)total;
            for (int i = 0; i < count; i++)
            {
                long e = at + head + (long)entrySize * i;
                if (e + entrySize > d.Length) break;
                int tag = U16(d, (int)e, little), type = U16(d, (int)e + 2, little);
                long n = big ? U64(d, (int)e + 4, little) : U32(d, (int)e + 4, little);

                if ((tag == ExifIfdPointer || tag == GpsIfdPointer) && (type == 4 || (big && (type == 13 || type == 16))) && n == 1)
                {
                    long sub = tiffBase + (big ? U64(d, (int)e + valueAt, little) : U32(d, (int)e + valueAt, little));
                    if (sub > 0 && sub < d.Length)
                        ReadDirectory(d, tiffBase, little, big, (int)sub, path + (tag == ExifIfdPointer ? "/exif" : "/gps"), entries, false, depth + 1);
                    continue;
                }

                byte[]? raw = ValueBytes(d, tiffBase, little, big, (int)e, type, n);
                if (raw == null) continue;

                if (includeXmpAndIptc && tag == XmpTag && depth == 0)
                {
                    ReadXmp(raw, entries);
                    continue;
                }
                if (includeXmpAndIptc && tag == IptcTag && depth == 0)
                {
                    ReadIptc(raw, entries);
                    continue;
                }
                if (Structural.Contains(tag)) continue;

                object? value = Convert(raw, type, n, little);
                if (value != null)
                    entries.Add(new KeyValuePair<string, object>(path + "/{ushort=" + tag.ToString(CultureInfo.InvariantCulture) + "}", value));
            }
        }

        private static int TypeSize(int type)
        {
            switch (type)
            {
                case 1: case 2: case 6: case 7: return 1;
                case 3: case 8: return 2;
                case 4: case 9: case 11: return 4;
                case 5: case 10: case 12: return 8;
                default: return 0;
            }
        }

        private static byte[]? ValueBytes(byte[] d, int tiffBase, bool little, bool big, int entry, int type, long count)
        {
            int size = TypeSize(type);
            if (size == 0 || count <= 0 || count > MaxValueBytes) return null;
            long total = size * count;
            if (total > MaxValueBytes) return null;
            int valueAt = big ? 12 : 8;
            long at = total <= (big ? 8 : 4) ? entry + valueAt : tiffBase + (big ? U64(d, entry + valueAt, little) : U32(d, entry + valueAt, little));
            if (at < 0 || at > d.Length || at + total > d.Length) return null;
            var raw = new byte[total];
            Buffer.BlockCopy(d, (int)at, raw, 0, (int)total);
            return raw;
        }

        /// <summary>The <c>/xmp/...</c> entries of an XMP packet.</summary>
        internal static List<KeyValuePair<string, object>> XmpEntries(byte[] packet)
        {
            var entries = new List<KeyValuePair<string, object>>();
            ReadXmp(packet, entries);
            return entries;
        }

        /// <summary>The <c>/iptc/...</c> entries of an IIM block.</summary>
        internal static List<KeyValuePair<string, object>> IptcEntries(byte[] block)
        {
            var entries = new List<KeyValuePair<string, object>>();
            ReadIptc(block, entries);
            return entries;
        }

        /// <summary>The text of an IPTC dataset: UTF-8, or Latin-1 when the bytes are not valid UTF-8 (older files do not declare a character set).</summary>
        internal static string IptcText(byte[] data, int offset, int length)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(data, offset, length);
            }
            catch (ArgumentException)
            {
                return Encoding.GetEncoding(28591).GetString(data, offset, length);
            }
        }

        /// <summary>A value of a TIFF field type as a .NET value.</summary>
        internal static object? ConvertValue(byte[] raw, int type, long count, bool little) => Convert(raw, type, count, little);

        private static object? Convert(byte[] raw, int type, long count, bool little)
        {
            int n = (int)count;
            switch (type)
            {
                case 2:
                    return Encoding.UTF8.GetString(raw).TrimEnd('\0');
                case 7:
                    return raw;
                case 1: return n == 1 ? (object)raw[0] : raw;
                case 6: return Pick(n, i => (sbyte)raw[i]);
                case 3: return Pick(n, i => (ushort)U16(raw, i * 2, little));
                case 8: return Pick(n, i => (short)U16(raw, i * 2, little));
                case 4: return Pick(n, i => (uint)U32(raw, i * 4, little));
                case 9: return Pick(n, i => (int)U32(raw, i * 4, little));
                case 11: return Pick(n, i => BitConverter.ToSingle(Ordered(raw, i * 4, 4, little), 0));
                case 12: return Pick(n, i => BitConverter.ToDouble(Ordered(raw, i * 8, 8, little), 0));
                case 5: return Pick(n, i => { uint den = (uint)U32(raw, i * 8 + 4, little); return den == 0 ? double.NaN : U32(raw, i * 8, little) / (double)den; });
                case 10: return Pick(n, i => { int den = (int)U32(raw, i * 8 + 4, little); return den == 0 ? double.NaN : (int)U32(raw, i * 8, little) / (double)den; });
                default: return null;
            }
        }

        private static object Pick<T>(int n, Func<int, T> read)
        {
            if (n == 1) return read(0)!;
            var values = new T[n];
            for (int i = 0; i < n; i++) values[i] = read(i);
            return values;
        }

        // ── XMP ──────────────────────────────────────────────────────────────────

        private const string XmpHeader = "http://ns.adobe.com/xap/1.0/\0";

        private static void ReadXmp(byte[] packet, List<KeyValuePair<string, object>> entries)
        {
            int start = 0;
            string header = XmpHeader;
            if (packet.Length > header.Length && Encoding.ASCII.GetString(packet, 0, header.Length) == header)
                start = header.Length;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 };
                using (var reader = XmlReader.Create(new MemoryStream(packet, start, packet.Length - start), settings))
                {
                    XDocument doc = XDocument.Load(reader);
                    XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
                    foreach (XElement description in doc.Descendants(rdf + "Description"))
                    {
                        foreach (XAttribute attribute in description.Attributes())
                        {
                            if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace == rdf || attribute.Name.NamespaceName == "http://www.w3.org/XML/1998/namespace") continue;
                            string? prefix = description.GetPrefixOfNamespace(attribute.Name.Namespace);
                            if (prefix != null)
                                entries.Add(new KeyValuePair<string, object>("/xmp/" + prefix + ":" + attribute.Name.LocalName, attribute.Value));
                        }
                        foreach (XElement property in description.Elements())
                        {
                            string? prefix = property.GetPrefixOfNamespace(property.Name.Namespace);
                            if (prefix == null) continue;
                            object? value = XmpValue(property, rdf);
                            if (value != null)
                                entries.Add(new KeyValuePair<string, object>("/xmp/" + prefix + ":" + property.Name.LocalName, value));
                        }
                    }
                }
            }
            catch (XmlException) { }
            catch (InvalidOperationException) { }
        }

        private static object? XmpValue(XElement property, XNamespace rdf)
        {
            XElement? container = property.Elements().FirstOrDefault(e => e.Name == rdf + "Seq" || e.Name == rdf + "Bag" || e.Name == rdf + "Alt");
            if (container == null)
                return property.HasElements ? null : property.Value;
            var items = container.Elements(rdf + "li").Select(li => li.Value).ToArray();
            if (items.Length == 0) return null;
            return container.Name == rdf + "Alt" ? (object)items[0] : items;
        }

        // ── IPTC ─────────────────────────────────────────────────────────────────

        private static void ReadPhotoshopIptc(byte[] app13, List<KeyValuePair<string, object>> entries)
        {
            byte[]? block = ImageMetadata.ExtractIptc(app13);
            if (block != null)
                ReadIptc(block, entries);
        }

        private static void ReadIptc(byte[] block, List<KeyValuePair<string, object>> entries)
        {
            var datasets = new SortedDictionary<int, List<string>>();
            int p = 0;
            while (p + 5 <= block.Length && block[p] == 0x1C)
            {
                int record = block[p + 1], dataset = block[p + 2];
                int length = (block[p + 3] << 8) | block[p + 4];
                p += 5;
                if ((length & 0x8000) != 0) return; // extended datasets are not supported
                if (p + length > block.Length) return;
                if (record == 2)
                {
                    if (!datasets.TryGetValue(dataset, out List<string>? list))
                        datasets[dataset] = list = new List<string>();
                    list.Add(IptcText(block, p, length));
                }
                p += length;
            }
            foreach (var pair in datasets)
                entries.Add(new KeyValuePair<string, object>("/iptc/{ushort=" + pair.Key.ToString(CultureInfo.InvariantCulture) + "}",
                    pair.Value.Count == 1 ? (object)pair.Value[0] : pair.Value.ToArray()));
        }

        /// <summary>The bytes of a number in the byte order of this machine, for <see cref="BitConverter"/>.</summary>
        private static byte[] Ordered(byte[] d, int o, int length, bool little)
        {
            var bytes = new byte[length];
            Buffer.BlockCopy(d, o, bytes, 0, length);
            if (little != BitConverter.IsLittleEndian) Array.Reverse(bytes);
            return bytes;
        }

        private static int U16(byte[] d, int o, bool little) => little ? d[o] | (d[o + 1] << 8) : (d[o] << 8) | d[o + 1];

        private static long U64(byte[] d, int o, bool little)
        {
            if (o + 8 > d.Length) return 0;
            ulong v = 0;
            for (int i = 0; i < 8; i++)
                v = little ? v | ((ulong)d[o + i] << (8 * i)) : (v << 8) | d[o + i];
            return v > long.MaxValue ? long.MaxValue : (long)v;
        }

        private static long U32(byte[] d, int o, bool little)
            => little ? (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24)) : (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);
    }
}
