using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Codecs
{
    /// <summary>The Exif directory a tag belongs to. A property item has only an ID, so the ID decides (as in GDI+).</summary>
    internal enum IfdKind
    {
        /// <summary>The first directory of the file (camera, description, software, dates, ...).</summary>
        Ifd0,

        /// <summary>The Exif directory (exposure, lens, pixel dimensions, ...).</summary>
        Exif,

        /// <summary>The GPS directory; its tag numbers are 0 to 31.</summary>
        Gps,
    }

    /// <summary>The property items of a bitmap that go to the three Exif directories, each sorted by ID.</summary>
    internal sealed class ExifSet
    {
        public readonly List<PropertyItem> Ifd0 = new List<PropertyItem>();
        public readonly List<PropertyItem> Exif = new List<PropertyItem>();
        public readonly List<PropertyItem> Gps = new List<PropertyItem>();

        public int Count => Ifd0.Count + Exif.Count + Gps.Count;
    }

    /// <summary>
    /// The Exif and GPS tags as property items: which directory an ID belongs to, which items can be written, how a file's directories are
    /// read into items and how items are laid out as a TIFF structure again. A value is stored as in a little-endian TIFF whatever the
    /// byte order of the file it came from (a RATIONAL is two LONGs), as GDI+ does.
    /// </summary>
    internal static class ExifTags
    {
        public const int ExifPointer = 0x8769, GpsPointer = 0x8825, InteropPointer = 0xA005, MakerNote = 0x927C;
        public const int ExifVersion = 0x9000;

        private const int MaxItems = 2048;
        private const int MaxEntriesPerDirectory = 512;
        private const int MaxValueLength = 64 * 1024;

        public const short Byte = 1, Ascii = 2, Short = 3, Long = 4, Rational = 5, SByte = 6, Undefined = 7, SShort = 8, SLong = 9, SRational = 10, Float = 11, Double = 12;

        public static int TypeSize(int type)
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

        // ── Classification ───────────────────────────────────────────────────────

        /// <summary>The directory of a tag: 0 to 31 is GPS, the exposure and picture tags are Exif, the rest is the first directory.</summary>
        public static IfdKind KindOf(int id)
        {
            if (id >= 0 && id <= 0x1F)
                return IfdKind.Gps;
            if (id == 0x829A || id == 0x829D || (id >= 0x8822 && id <= 0x8835) || (id >= 0x9000 && id <= 0x9292) || (id >= 0xA000 && id <= 0xA500))
                return IfdKind.Exif;
            return IfdKind.Ifd0;
        }

        /// <summary>Tags that are never property items of the Exif kind: the pointers to other directories, the MakerNote (its offsets only hold in the original file) and the blocks that have items of their own.</summary>
        private static bool IsExcluded(int id)
            => id == ExifPointer || id == GpsPointer || id == InteropPointer || id == MakerNote
               || id == ImageMetadata.Xmp || id == ImageMetadata.Iptc || id == ImageMetadata.IccProfile
               || id == 0x0201 || id == 0x0202 || id == 0x8649;

        // Tags that say how the pixels of a TIFF file are stored: never taken from a file, never written back.
        private static readonly HashSet<int> ImageStructure = new HashSet<int>
        {
            254, 255, 256, 257, 258, 259, 262, 263, 264, 265, 266, 273, 277, 278, 279, 280, 281, 284, 290, 291, 292, 293, 317, 320, 321, 322, 323,
            324, 325, 326, 327, 328, 329, 330, 332, 333, 334, 335, 336, 337, 338, 339, 340, 341, 342, 343, 347, 512, 513, 514, 515, 517, 518, 519,
            520, 521, 530, 531, 532,
        };

        // The TIFF encoder writes these itself.
        private static bool IsTiffOwn(int id) => id == 282 || id == 283 || id == 296;

        // The descriptive tags of the first directory that are taken from a TIFF file.
        private static readonly HashSet<int> TiffDescriptive = new HashSet<int>
        {
            0x010D, 0x010E, 0x010F, 0x0110, 0x0112, 0x011D, 0x0131, 0x0132, 0x013B, 0x013C, 0x013E, 0x013F, 0x8298, 0x9C9B, 0x9C9C, 0x9C9D, 0x9C9E, 0x9C9F,
        };

        /// <summary>Whether items with this ID are written to an Exif block or a TIFF directory (the item may still be refused for its value).</summary>
        public static bool IsWritableId(int id, bool forTiff)
            => !IsExcluded(id) && !ImageStructure.Contains(id) && !(forTiff && IsTiffOwn(id));

        // ── Writable items ───────────────────────────────────────────────────────

        /// <summary>
        /// The items of <paramref name="bitmap"/> that can be written to the Exif directories (or, for TIFF, the first directory and the
        /// two Exif directories), checked and normalised. An item of the wrong type or with an unusable value is skipped.
        /// </summary>
        public static ExifSet Collect(Bitmap bitmap, bool forTiff)
        {
            var set = new ExifSet();
            if (bitmap._properties == null)
                return set;
            foreach (PropertyItem item in bitmap._properties)
            {
                if (!IsWritableId(item.Id, forTiff))
                    continue;
                PropertyItem? valid = Validate(item);
                if (valid == null)
                    continue;
                switch (KindOf(item.Id))
                {
                    case IfdKind.Gps: set.Gps.Add(valid); break;
                    case IfdKind.Exif: set.Exif.Add(valid); break;
                    default: set.Ifd0.Add(valid); break;
                }
            }

            set.Ifd0.Sort((a, b) => a.Id.CompareTo(b.Id));
            set.Exif.Sort((a, b) => a.Id.CompareTo(b.Id));
            set.Gps.Sort((a, b) => a.Id.CompareTo(b.Id));
            return set;
        }

        /// <summary>The item as it is written, or null when it is unusable: a valid TIFF type, whole values, texts terminated, the orientation 1 to 8.</summary>
        public static PropertyItem? Validate(PropertyItem item)
        {
            byte[]? value = item.Value;
            int size = TypeSize(item.Type);
            if (value == null || size == 0 || value.Length == 0 || value.Length % size != 0)
                return null;
            if (item.Id == ImageMetadata.Orientation)
                return ImageMetadata.OrientationOf(item) != 0 ? item : null;
            if (ImageMetadata.IsText(item.Id) && item.Type != Ascii)
                return null;
            if (item.Type == Ascii)
            {
                byte[]? text = ImageMetadata.TextValue(value);
                return text == null ? null : ImageMetadata.Item(item.Id, Ascii, text);
            }

            return value.Length > MaxValueLength ? null : item;
        }

        /// <summary>The data a tag needs that the file format asks for: an Exif version, and the GPS version.</summary>
        private static List<PropertyItem> WithRequired(List<PropertyItem> items, IfdKind kind)
        {
            if (items.Count == 0)
                return items;
            int required = kind == IfdKind.Exif ? ExifVersion : 0;
            if (kind == IfdKind.Ifd0 || items.Exists(i => i.Id == required))
                return items;
            var result = new List<PropertyItem>(items);
            result.Add(kind == IfdKind.Exif
                ? ImageMetadata.Item(ExifVersion, Undefined, new[] { (byte)'0', (byte)'2', (byte)'3', (byte)'0' })
                : ImageMetadata.Item(0, Byte, new byte[] { 2, 3, 0, 0 }));
            result.Sort((a, b) => a.Id.CompareTo(b.Id));
            return result;
        }

        // ── Reading ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Reads the first directory of a TIFF structure and its Exif and GPS directories into the property items of the bitmap. For a TIFF
        /// file only the descriptive tags of the first directory are taken. Anything damaged is skipped.
        /// </summary>
        /// <param name="data">The bytes holding the structure.</param>
        /// <param name="tiffBase">The position of the byte-order mark in <paramref name="data"/>.</param>
        /// <param name="bitmap">The bitmap that gets the items.</param>
        /// <param name="tiffFile">The structure is a TIFF file (not an Exif block).</param>
        /// <param name="ifdOffset">The offset of the first directory from <paramref name="tiffBase"/>, or -1 for the one the header names (a TIFF page has its own).</param>
        public static void Read(byte[] data, int tiffBase, Bitmap bitmap, bool tiffFile, long ifdOffset = -1)
        {
            if (data.Length < tiffBase + 8)
                return;
            bool little = data[tiffBase] == 'I' && data[tiffBase + 1] == 'I';
            if (!little && !(data[tiffBase] == 'M' && data[tiffBase + 1] == 'M'))
                return;
            int version = U16(data, tiffBase + 2, little);
            bool big = version == 43;
            if (version != 42 && !big)
                return;
            long ifd0 = ifdOffset >= 0 ? tiffBase + ifdOffset : tiffBase + (big ? U64(data, tiffBase + 8, little) : U32(data, tiffBase + 4, little));
            int budget = MaxItems;
            ReadDirectory(data, tiffBase, little, big, ifd0, IfdKind.Ifd0, bitmap, tiffFile, ref budget);
        }

        private static void ReadDirectory(byte[] d, int tiffBase, bool little, bool big, long at, IfdKind kind, Bitmap bitmap, bool tiffFile, ref int budget)
        {
            // a BigTIFF directory has an eight-byte count, entries of 20 bytes (an eight-byte count and an eight-byte value) and room for eight bytes inline
            int head = big ? 8 : 2, entrySize = big ? 20 : 12, valueAt = big ? 12 : 8, inline = big ? 8 : 4;
            if (at < tiffBase + 8 || at > d.Length || at + head > d.Length)
                return;
            long entries = big ? U64(d, (int)at, little) : U16(d, (int)at, little);
            int count = (int)Math.Min(entries, MaxEntriesPerDirectory);
            for (int i = 0; i < count && budget > 0; i++)
            {
                long entry = at + head + (long)entrySize * i;
                if (entry + entrySize > d.Length)
                    break;
                int tag = U16(d, (int)entry, little);
                int type = U16(d, (int)entry + 2, little);
                long n = big ? U64(d, (int)entry + 4, little) : U32(d, (int)entry + 4, little);

                if (kind == IfdKind.Ifd0 && (tag == ExifPointer || tag == GpsPointer))
                {
                    if ((type == Long || (big && (type == 13 || type == 16))) && n == 1)
                        ReadDirectory(d, tiffBase, little, big, tiffBase + (big ? U64(d, (int)entry + valueAt, little) : U32(d, (int)entry + valueAt, little)),
                            tag == ExifPointer ? IfdKind.Exif : IfdKind.Gps, bitmap, tiffFile, ref budget);
                    continue;
                }

                if (IsExcluded(tag) || ImageStructure.Contains(tag))
                    continue;
                if (tiffFile && kind == IfdKind.Ifd0 && !TiffDescriptive.Contains(tag))
                    continue;
                int size = TypeSize(type);
                if (size == 0 || n < 1 || n > MaxValueLength || n * size > MaxValueLength)
                    continue;
                int total = (int)(n * size);
                long from = total <= inline ? entry + valueAt : tiffBase + (big ? U64(d, (int)entry + valueAt, little) : U32(d, (int)entry + valueAt, little));
                if (from < tiffBase || from > d.Length || from + total > d.Length)
                    continue;

                var raw = new byte[total];
                Buffer.BlockCopy(d, (int)from, raw, 0, total);
                if (!little)
                    SwapElements(raw, type);
                PropertyItem? item = Validate(ImageMetadata.Item(tag, (short)type, raw));
                if (item == null)
                    continue;
                ImageMetadata.Add(bitmap, item);
                budget--;
            }
        }

        private static void SwapElements(byte[] raw, int type)
        {
            int element = type == Rational || type == SRational ? 4 : TypeSize(type);
            if (element < 2)
                return;
            for (int at = 0; at + element <= raw.Length; at += element)
                Array.Reverse(raw, at, element);
        }

        private static int U16(byte[] d, int o, bool little)
            => o + 2 > d.Length ? 0 : little ? d[o] | (d[o + 1] << 8) : (d[o] << 8) | d[o + 1];

        private static long U64(byte[] d, int o, bool little)
        {
            if (o + 8 > d.Length)
                return 0;
            ulong v = 0;
            for (int i = 0; i < 8; i++)
                v = little ? v | ((ulong)d[o + i] << (8 * i)) : (v << 8) | d[o + i];
            return v > long.MaxValue ? long.MaxValue : (long)v;
        }

        private static uint U32(byte[] d, int o, bool little)
            => o + 4 > d.Length ? 0
                : little ? (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24))
                         : (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

        // ── Writing ──────────────────────────────────────────────────────────────

        /// <summary>One entry of a directory to be written: a value of the given type, or a pointer to another directory.</summary>
        public sealed class Entry
        {
            public ushort Tag;
            public ushort Type;
            public uint Count;
            public byte[] Value = Array.Empty<byte>();
            public bool IsPointer;
            public long Pointer;
        }

        public static List<Entry> ToEntries(List<PropertyItem> items)
        {
            var entries = new List<Entry>(items.Count);
            foreach (PropertyItem item in items)
                entries.Add(new Entry { Tag = (ushort)item.Id, Type = (ushort)item.Type, Count = (uint)(item.Value.Length / TypeSize(item.Type)), Value = item.Value });
            return entries;
        }

        /// <summary>
        /// The bytes of one directory (entry count, entries in ascending tag order, a zero link and the values longer than four bytes, each on a
        /// word boundary) for a directory that starts at <paramref name="start"/>, counted from the byte-order mark. Pointer entries carry
        /// their offset in <see cref="Entry.Pointer"/>.
        /// </summary>
        public static byte[] BuildDirectory(List<Entry> entries, long start)
        {
            entries.Sort((a, b) => a.Tag.CompareTo(b.Tag));
            long dataAt = start + 2 + 12L * entries.Count + 4;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((ushort)entries.Count);
                var data = new MemoryStream();
                foreach (Entry entry in entries)
                {
                    writer.Write(entry.Tag);
                    writer.Write(entry.IsPointer ? (ushort)Long : entry.Type);
                    writer.Write(entry.IsPointer ? 1u : entry.Count);
                    if (entry.IsPointer)
                    {
                        writer.Write((uint)entry.Pointer);
                    }
                    else if (entry.Value.Length <= 4)
                    {
                        var inline = new byte[4];
                        Buffer.BlockCopy(entry.Value, 0, inline, 0, entry.Value.Length);
                        writer.Write(inline);
                    }
                    else
                    {
                        if (((dataAt + data.Length) & 1) != 0)
                            data.WriteByte(0);
                        writer.Write((uint)(dataAt + data.Length));
                        data.Write(entry.Value, 0, entry.Value.Length);
                    }
                }

                writer.Write(0u);
                writer.Write(data.ToArray());
                if ((stream.Length & 1) != 0)
                    writer.Write((byte)0);
                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>The Exif and GPS directories (with their required version entries) as entries, for a block that holds them after the first directory.</summary>
        public static List<Entry> ExifEntries(ExifSet set) => ToEntries(WithRequired(set.Exif, IfdKind.Exif));

        /// <summary>See <see cref="ExifEntries"/>.</summary>
        public static List<Entry> GpsEntries(ExifSet set) => ToEntries(WithRequired(set.Gps, IfdKind.Gps));

        /// <summary>
        /// A complete little-endian TIFF structure (header, first directory, Exif and GPS directories) for the items; the data of a JPEG
        /// Exif segment (with the "Exif\0\0" prefix) or of a PNG <c>eXIf</c> chunk (without it).
        /// </summary>
        public static byte[] BuildStructure(ExifSet set, bool withPrefix)
        {
            List<Entry> ifd0 = ToEntries(set.Ifd0);
            List<Entry> exif = ExifEntries(set);
            List<Entry> gps = GpsEntries(set);
            if (exif.Count > 0)
                ifd0.Add(new Entry { Tag = ExifPointer, IsPointer = true });
            if (gps.Count > 0)
                ifd0.Add(new Entry { Tag = GpsPointer, IsPointer = true });

            long exifStart = 8 + BuildDirectory(ifd0, 8).Length;
            long gpsStart = exifStart + (exif.Count > 0 ? BuildDirectory(exif, exifStart).Length : 0);
            foreach (Entry pointer in ifd0)
                if (pointer.IsPointer)
                    pointer.Pointer = pointer.Tag == ExifPointer ? exifStart : gpsStart;

            using (var stream = new MemoryStream())
            {
                if (withPrefix)
                    stream.Write(new byte[] { (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 }, 0, 6);
                stream.Write(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 }, 0, 8);
                byte[] first = BuildDirectory(ifd0, 8);
                stream.Write(first, 0, first.Length);
                if (exif.Count > 0)
                {
                    byte[] block = BuildDirectory(exif, exifStart);
                    stream.Write(block, 0, block.Length);
                }

                if (gps.Count > 0)
                {
                    byte[] block = BuildDirectory(gps, gpsStart);
                    stream.Write(block, 0, block.Length);
                }

                return stream.ToArray();
            }
        }

        // ── Values ───────────────────────────────────────────────────────────────

        /// <summary>The type a well-known tag has (a value given without a type is stored as this), or 0.</summary>
        public static short KnownType(int id)
        {
            switch (id)
            {
                case 0x010D: case 0x010E: case 0x010F: case 0x0110: case 0x011D: case 0x0131: case 0x0132: case 0x013B: case 0x013C: case 0x8298:
                case 0x9003: case 0x9004: case 0x9290: case 0x9291: case 0x9292: case 0xA420: case 0xA430: case 0xA431: case 0xA433: case 0xA434: case 0xA435:
                case 1: case 3: case 8: case 9: case 10: case 12: case 14: case 16: case 18: case 19: case 21: case 23: case 25: case 29:
                    return Ascii;
                case 0x0112: case 0x0213: case 0x8822: case 0x8827: case 0x9207: case 0x9208: case 0x9209: case 0xA001: case 0xA210: case 0xA217:
                case 0xA401: case 0xA402: case 0xA403: case 0xA405: case 0xA406: case 0xA407: case 0xA408: case 0xA409: case 0xA40A: case 0xA40C: case 30:
                    return Short;
                case 0xA002: case 0xA003:
                    return Long;
                case 0x013E: case 0x013F: case 0x829A: case 0x829D: case 0x9102: case 0x9202: case 0x9205: case 0x9206: case 0x920A: case 0xA20E: case 0xA20F:
                case 0xA404: case 0xA432: case 2: case 4: case 6: case 7: case 11: case 13: case 15: case 17: case 20: case 22: case 24: case 26: case 31:
                    return Rational;
                case 0x9201: case 0x9203: case 0x9204:
                    return SRational;
                case 0x9C9B: case 0x9C9C: case 0x9C9D: case 0x9C9E: case 0x9C9F: case 0: case 5:
                    return Byte;
                case 0x9000: case 0x9101: case 0x9286: case 0xA000: case 0xA300: case 0xA301: case 0xA302: case 27: case 28:
                    return Undefined;
                default:
                    return 0;
            }
        }

        /// <summary>The value of an item as a .NET value (<see cref="MetadataReader"/> types: a string for text, numbers, arrays, a RATIONAL as <see cref="double"/>).</summary>
        public static object? ToValue(PropertyItem item)
        {
            int size = TypeSize(item.Type);
            if (size == 0 || item.Value.Length == 0)
                return null;
            return MetadataReader.ConvertValue(item.Value, item.Type, item.Value.Length / size, true);
        }

        private static Array SingleElement(object value)
        {
            Array single = Array.CreateInstance(value.GetType(), 1);
            single.SetValue(value, 0);
            return single;
        }

        /// <summary>
        /// An item for a value given by the caller: a string (text; the Windows XP tags take UTF-16), a number or an array of numbers, a
        /// <see cref="double"/> for a tag that is a RATIONAL, a packed <see cref="ulong"/> (numerator in the low half) or <see cref="byte"/>[].
        /// </summary>
        public static PropertyItem FromValue(int id, object value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            short known = KnownType(id);
            if (value is string text)
            {
                if (id >= 0x9C9B && id <= 0x9C9F)
                    return ImageMetadata.Item(id, Byte, Encoding.Unicode.GetBytes(text + "\0"));
                if (known != 0 && known != Ascii)
                    throw new ArgumentException("Tag " + id + " does not hold text.", nameof(value));
                byte[]? bytes = text.Length == 0 ? null : ImageMetadata.TextValue(Encoding.UTF8.GetBytes(text));
                return bytes == null ? throw new ArgumentException("The text must not be empty and must be shorter than 64 KiB.", nameof(value)) : ImageMetadata.Item(id, Ascii, bytes);
            }

            Array array = value as Array ?? SingleElement(value);
            if (array.Length == 0)
                throw new ArgumentException("A value needs at least one element.", nameof(value));
            Type element = array.GetType().GetElementType()!;
            short type;
            if (element == typeof(byte))
                type = known == Byte ? Byte : Undefined;
            else if (element == typeof(sbyte)) type = SByte;
            else if (element == typeof(ushort)) type = Short;
            else if (element == typeof(short)) type = SShort;
            else if (element == typeof(uint)) type = Long;
            else if (element == typeof(int)) type = SLong;
            else if (element == typeof(float)) type = Float;
            else if (element == typeof(ulong)) type = Rational;
            else if (element == typeof(double)) type = known == SRational ? SRational : known == Rational ? Rational : Double;
            else
                throw new ArgumentException("A value of type " + element.Name + " cannot be stored in a tag.", nameof(value));

            // a number that the tag wants as another integer type is converted
            if (known == Short && (type == SLong || type == Long || type == SShort || type == Byte))
                type = Short;
            else if (known == Long && (type == SLong || type == Short))
                type = Long;

            int size = TypeSize(type);
            var raw = new byte[array.Length * size];
            for (int i = 0; i < array.Length; i++)
            {
                object v = array.GetValue(i)!;
                int at = i * size;
                switch (type)
                {
                    case Byte: case Undefined: raw[at] = (byte)v; break;
                    case SByte: raw[at] = (byte)(sbyte)v; break;
                    case Short: PutUInt(raw, at, 2, Convert.ToUInt64(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                    case SShort: PutUInt(raw, at, 2, (ulong)(ushort)Convert.ToInt16(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                    case Long: PutUInt(raw, at, 4, Convert.ToUInt64(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                    case SLong: PutUInt(raw, at, 4, (uint)Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                    case Float: PutUInt(raw, at, 4, (uint)BitConverter.ToInt32(BitConverter.GetBytes((float)v), 0)); break;
                    case Double: PutUInt(raw, at, 8, (ulong)BitConverter.DoubleToInt64Bits((double)v)); break;
                    case Rational:
                    case SRational:
                    {
                        ulong packed;
                        if (v is ulong p)
                            packed = p;
                        else
                            packed = ToRational((double)v, type == SRational);
                        PutUInt(raw, at, 4, packed & 0xFFFFFFFFUL);
                        PutUInt(raw, at + 4, 4, packed >> 32);
                        break;
                    }
                }
            }

            return ImageMetadata.Item(id, type, raw);
        }

        private static void PutUInt(byte[] raw, int at, int bytes, ulong value)
        {
            for (int i = 0; i < bytes; i++)
                raw[at + i] = (byte)(value >> (8 * i));
        }

        /// <summary>The nearest fraction of two 32-bit integers (numerator in the low half) for a number; exact for numbers with up to six decimals.</summary>
        private static ulong ToRational(double value, bool signed)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException("A rational number must be finite.");
            if (!signed && value < 0)
                throw new ArgumentException("This tag holds an unsigned rational number.");
            double magnitude = Math.Abs(value);
            long limit = signed ? int.MaxValue : uint.MaxValue;
            for (long den = 1; den <= 1000000; den *= 10)
            {
                double num = Math.Round(magnitude * den);
                if (num <= limit && Math.Abs(num / den - magnitude) <= 1e-12 * Math.Max(1.0, magnitude))
                    return Pack(num, den, value < 0);
            }

            // continued fraction
            long h0 = 0, h1 = 1, k0 = 1, k1 = 0;
            double x = magnitude;
            for (int i = 0; i < 40; i++)
            {
                double a = Math.Floor(x);
                long h2 = (long)a * h1 + h0, k2 = (long)a * k1 + k0;
                if (h2 > limit || k2 > int.MaxValue)
                    break;
                h0 = h1; h1 = h2; k0 = k1; k1 = k2;
                double fraction = x - a;
                if (fraction < 1e-12)
                    break;
                x = 1 / fraction;
            }

            if (k1 == 0)
                throw new ArgumentException("The number does not fit a rational of two 32-bit integers.");
            return Pack(h1, k1, value < 0);
        }

        private static ulong Pack(double numerator, long denominator, bool negative)
            => Pack((long)numerator, denominator, negative);

        private static ulong Pack(long numerator, long denominator, bool negative)
        {
            long n = negative ? -numerator : numerator;
            return ((ulong)(uint)denominator << 32) | (uint)(int)n;
        }
    }
}
