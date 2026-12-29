using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Codecs.Tiff
{
    /// <summary>
    /// One image file directory (IFD) of a classic TIFF or a BigTIFF: its tags, read with bounds checks against the file.
    /// BigTIFF differs only in the sizes of the fields: an 8-byte entry count, 20-byte entries with 8-byte counts and
    /// values, 8-byte offsets, and the extra integer types LONG8, SLONG8 and IFD8.
    /// </summary>
    internal sealed class TiffDirectory
    {
        private const int MaxIfdEntries = 4096;

        private readonly byte[] _file;
        private readonly Dictionary<int, Entry> _entries;

        // One parsed IFD entry; the value field itself is interpreted lazily.
        private readonly struct Entry
        {
            public Entry(int type, long count, int valueFieldOffset)
            {
                Type = type;
                Count = count;
                ValueFieldOffset = valueFieldOffset;
            }

            public int Type { get; }
            public long Count { get; }
            public int ValueFieldOffset { get; }
        }

        /// <summary>Reads the IFD at <paramref name="offset"/>; <paramref name="next"/> is the offset of the next one (0: none).</summary>
        public TiffDirectory(byte[] file, bool littleEndian, bool bigTiff, long offset, out long next)
        {
            _file = file;
            Offset = offset;
            LittleEndian = littleEndian;
            BigTiff = bigTiff;
            int countSize = bigTiff ? 8 : 2, entrySize = bigTiff ? 20 : 12, offsetSize = bigTiff ? 8 : 4;

            CodecValidation.ValidateRange(offset, countSize, file.Length, "TIFF IFD");
            long declared = bigTiff ? U64((int)offset) : U16((int)offset);
            int count = declared > MaxIfdEntries ? MaxIfdEntries + 1 : (int)declared;
            CodecValidation.ValidateCount(count, MaxIfdEntries, "TIFF IFD entry count");

            int entryBase = (int)offset + countSize;
            CodecValidation.ValidateRange(entryBase, count * (long)entrySize, file.Length, "TIFF IFD entries");
            _entries = new Dictionary<int, Entry>(count);
            for (int i = 0; i < count; i++)
            {
                int e = entryBase + i * entrySize;
                long entryCount = bigTiff ? U64(e + 4) : U32(e + 4);
                _entries[U16(e)] = new Entry(U16(e + 2), entryCount, e + 4 + offsetSize);
            }

            long nextField = entryBase + count * (long)entrySize;
            next = nextField + offsetSize <= file.Length ? (bigTiff ? U64((int)nextField) : U32((int)nextField)) : 0;
        }

        /// <summary>The bytes of the whole file.</summary>
        public byte[] File => _file;

        /// <summary>The offset of this directory in the file.</summary>
        public long Offset { get; }

        public bool LittleEndian { get; }

        /// <summary>True for a BigTIFF (header version 43), false for a classic TIFF (42).</summary>
        public bool BigTiff { get; }

        /// <summary>Bytes of a value that fit in the entry itself instead of at an offset.</summary>
        private int InlineSize => BigTiff ? 8 : 4;

        public bool Has(int tag) => _entries.ContainsKey(tag);

        /// <summary>The integer values of a BYTE, SHORT or LONG tag; <paramref name="defaultValue"/> alone when it is absent.</summary>
        public long[] Values(int tag, long defaultValue, int maxCount = 1024)
        {
            if (!_entries.TryGetValue(tag, out Entry entry))
                return new[] { defaultValue };
            int size = IntegerSize(entry.Type, tag);
            int start = ValueStart(entry, size, maxCount, tag);
            var values = new long[entry.Count];
            for (int i = 0; i < values.Length; i++)
            {
                int o = start + i * size;
                values[i] = size == 1 ? _file[o] : size == 2 ? U16(o) : size == 4 ? U32(o) : U64(o);
            }
            return values;
        }

        /// <summary>
        /// The values of a numeric tag of any type (the type of SMinSampleValue follows the samples) as doubles; null when the tag is
        /// absent or not numeric.
        /// </summary>
        public double[]? Doubles(int tag, int maxCount = 64)
        {
            if (!_entries.TryGetValue(tag, out Entry entry))
                return null;
            int size;
            switch (entry.Type)
            {
                case 1: case 6: size = 1; break;                // BYTE, SBYTE
                case 3: case 8: size = 2; break;                // SHORT, SSHORT
                case 4: case 9: case 11: size = 4; break;       // LONG, SLONG, FLOAT
                case 5: case 10: case 12: size = 8; break;      // RATIONAL, SRATIONAL, DOUBLE
                default: return null;
            }
            int start = ValueStart(entry, size, maxCount, tag);
            var values = new double[entry.Count];
            for (int i = 0; i < values.Length; i++)
            {
                int o = start + i * size;
                switch (entry.Type)
                {
                    case 1: values[i] = _file[o]; break;
                    case 6: values[i] = (sbyte)_file[o]; break;
                    case 3: values[i] = U16(o); break;
                    case 8: values[i] = (short)U16(o); break;
                    case 4: values[i] = U32(o); break;
                    case 9: values[i] = (int)U32(o); break;
                    case 11: values[i] = TiffSamples.Single(U32(o)); break;
                    case 12: values[i] = BitConverter.Int64BitsToDouble((long)RawU64(o)); break;
                    case 5: { uint d = U32(o + 4); values[i] = d == 0 ? double.NaN : U32(o) / (double)d; break; }
                    default: { int d = (int)U32(o + 4); values[i] = d == 0 ? double.NaN : (int)U32(o) / (double)d; break; }
                }
            }
            return values;
        }

        public long Single(int tag, long defaultValue)
        {
            long[] values = Values(tag, defaultValue);
            return values.Length > 0 ? values[0] : defaultValue;
        }

        public long Require(int tag, string name)
        {
            if (!_entries.ContainsKey(tag))
                throw new InvalidDataException($"TIFF {name} is missing.");
            return Single(tag, 0);
        }

        /// <summary>The raw bytes of a BYTE or UNDEFINED tag (JPEGTables), or null when it is absent.</summary>
        public byte[]? Bytes(int tag, int maxCount)
        {
            if (!_entries.TryGetValue(tag, out Entry entry))
                return null;
            if (entry.Type != 1 && entry.Type != 7)
                throw new InvalidDataException($"TIFF tag {tag} has field type {entry.Type}, not bytes.");
            int start = ValueStart(entry, 1, maxCount, tag);
            var bytes = new byte[entry.Count];
            Buffer.BlockCopy(_file, start, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>
        /// The bytes of a tag that holds a block of data (XMP, IPTC): BYTE or UNDEFINED, or LONG as Photoshop writes the IPTC block (the bytes
        /// are returned as stored, without swapping). Null when the tag is absent or of another type.
        /// </summary>
        public byte[]? Block(int tag, int maxBytes)
        {
            if (!_entries.TryGetValue(tag, out Entry entry))
                return null;
            if (entry.Type == 1 || entry.Type == 7)
                return Bytes(tag, maxBytes);
            if (entry.Type != 4)
                return null;
            int start = ValueStart(entry, 4, maxBytes / 4, tag);
            var bytes = new byte[checked(entry.Count * 4)];
            Buffer.BlockCopy(_file, start, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>The bytes of an ASCII tag as stored (normally with the terminating NUL), or null when it is absent or not text.</summary>
        public byte[]? Text(int tag, int maxCount)
        {
            if (!_entries.TryGetValue(tag, out Entry entry) || entry.Type != 2 || entry.Count < 1)
                return null;
            int start = ValueStart(entry, 1, maxCount, tag);
            var bytes = new byte[entry.Count];
            Buffer.BlockCopy(_file, start, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>The first value of a RATIONAL tag; 0 when it is absent, of another type or has a zero denominator.</summary>
        public double Rational(int tag)
        {
            if (!_entries.TryGetValue(tag, out Entry entry) || entry.Type != 5 || entry.Count < 1)
                return 0;
            // A BigTIFF holds a single rational (8 bytes) in the entry itself.
            long offset = BigTiff && entry.Count == 1 ? entry.ValueFieldOffset : ReadOffset(entry.ValueFieldOffset);
            CodecValidation.ValidateRange(offset, 8, _file.Length, "TIFF rational value");
            uint numerator = U32((int)offset), denominator = U32((int)offset + 4);
            return denominator == 0 ? 0 : numerator / (double)denominator;
        }

        private int ValueStart(Entry entry, int size, int maxCount, int tag)
        {
            CodecValidation.ValidateCount(entry.Count > int.MaxValue ? int.MaxValue : (int)entry.Count, maxCount, $"TIFF tag {tag} value count");
            long total = entry.Count * size;
            if (total <= InlineSize)
                return entry.ValueFieldOffset;
            long valueOffset = ReadOffset(entry.ValueFieldOffset);
            CodecValidation.ValidateRange(valueOffset, total, _file.Length, $"TIFF tag {tag} values");
            return (int)valueOffset;
        }

        private long ReadOffset(int position) => BigTiff ? U64(position) : U32(position);

        private int IntegerSize(int type, int tag)
        {
            switch (type)
            {
                case 1: return 1;   // BYTE
                case 3: return 2;   // SHORT
                case 4: return 4;   // LONG
                case 13: return 4;  // IFD
                case 16:            // LONG8
                case 18:            // IFD8
                    if (BigTiff) return 8;
                    break;
            }
            throw new NotSupportedException($"TIFF field type {type} is not supported for tag {tag}.");
        }

        public int U16(int off)
        {
            if (off < 0 || off > _file.Length - 2)
                throw new InvalidDataException("TIFF value lies outside the file.");
            return LittleEndian ? _file[off] | (_file[off + 1] << 8) : (_file[off] << 8) | _file[off + 1];
        }

        /// <summary>An 8-byte value (BigTIFF); one that does not fit in a signed 64-bit integer cannot be an offset or count of a real file.</summary>
        public long U64(int off)
        {
            ulong value = RawU64(off);
            if (value > long.MaxValue)
                throw new InvalidDataException("TIFF 64-bit value is out of range.");
            return (long)value;
        }

        private ulong RawU64(int off)
        {
            if (off < 0 || off > _file.Length - 8)
                throw new InvalidDataException("TIFF value lies outside the file.");
            ulong value = 0;
            for (int i = 0; i < 8; i++)
                value |= (ulong)_file[LittleEndian ? off + i : off + 7 - i] << (8 * i);
            return value;
        }

        public uint U32(int off)
        {
            if (off < 0 || off > _file.Length - 4)
                throw new InvalidDataException("TIFF value lies outside the file.");
            return LittleEndian
                ? (uint)(_file[off] | (_file[off + 1] << 8) | (_file[off + 2] << 16) | (_file[off + 3] << 24))
                : (uint)((_file[off] << 24) | (_file[off + 1] << 16) | (_file[off + 2] << 8) | _file[off + 3]);
        }
    }
}
