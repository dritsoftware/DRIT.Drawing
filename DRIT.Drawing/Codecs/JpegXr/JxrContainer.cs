using System;
using System.Collections.Generic;
using System.IO;

namespace DRIT.Drawing.Codecs.JpegXr
{
    /// <summary>
    /// The JPEG XR file container (ITU-T T.832 Annex A): a TIFF-like directory with the pixel format, the position of the
    /// codestream(s) and the metadata.
    /// </summary>
    internal sealed class JxrContainer
    {
        public const ushort TagPixelFormat = 0xBC01;
        public const ushort TagSpatialTransform = 0xBC02;
        public const ushort TagImageWidth = 0xBC80;
        public const ushort TagImageHeight = 0xBC81;
        public const ushort TagWidthResolution = 0xBC82;
        public const ushort TagHeightResolution = 0xBC83;
        public const ushort TagImageOffset = 0xBCC0;
        public const ushort TagImageByteCount = 0xBCC1;
        public const ushort TagAlphaOffset = 0xBCC2;
        public const ushort TagAlphaByteCount = 0xBCC3;

        public readonly struct Entry
        {
            public Entry(ushort type, uint count, uint value, uint valueOffsetField)
            {
                Type = type;
                Count = count;
                Value = value;
                FieldOffset = valueOffsetField;
            }

            public readonly ushort Type;
            public readonly uint Count;
            public readonly uint Value;        // the 4 bytes of the value field, or the offset when the value is larger
            public readonly uint FieldOffset;  // file offset of that value field
        }

        private readonly byte[] _data;
        private readonly Dictionary<ushort, Entry> _entries = new Dictionary<ushort, Entry>();

        public Guid PixelFormat { get; private set; }
        public int ImageOffset { get; private set; }
        public int ImageLength { get; private set; }
        public int AlphaOffset { get; private set; }
        public int AlphaLength { get; private set; }
        public int SpatialTransform { get; private set; }
        public float DpiX { get; private set; }
        public float DpiY { get; private set; }

        public byte[] Data => _data;
        public IReadOnlyDictionary<ushort, Entry> Entries => _entries;

        private JxrContainer(byte[] data) => _data = data;

        public static bool HasSignature(byte[] header)
            => header.Length >= 4 && header[0] == 0x49 && header[1] == 0x49 && header[2] == 0xBC && header[3] <= 1;

        public static JxrContainer Parse(byte[] data)
        {
            if (data.Length < 16 || !HasSignature(data))
                throw new InvalidDataException("The data is not a JPEG XR file.");
            var c = new JxrContainer(data);
            uint ifd = ReadU32(data, 4);
            if (ifd < 8 || ifd + 2 > data.Length)
                throw new InvalidDataException("The JPEG XR directory lies outside the file.");
            int count = ReadU16(data, (int)ifd);
            if (ifd + 2 + (long)count * 12 > data.Length)
                throw new InvalidDataException("The JPEG XR directory is truncated.");
            for (int i = 0; i < count; i++)
            {
                int p = (int)ifd + 2 + i * 12;
                ushort tag = ReadU16(data, p);
                c._entries[tag] = new Entry(ReadU16(data, p + 2), ReadU32(data, p + 4), ReadU32(data, p + 8), (uint)(p + 8));
            }

            if (!c._entries.TryGetValue(TagPixelFormat, out Entry pf) || pf.Count != 16)
                throw new InvalidDataException("The JPEG XR file has no pixel format.");
            byte[]? guid = c.GetBytes(pf);
            if (guid == null || guid.Length != 16)
                throw new InvalidDataException("The JPEG XR pixel format is malformed.");
            c.PixelFormat = new Guid(guid);

            c.ImageOffset = c.RequiredInt(TagImageOffset, "image offset");
            c.ImageLength = c.RequiredInt(TagImageByteCount, "image byte count");
            CodecValidation.ValidateRange(c.ImageOffset, c.ImageLength, data.Length, "JPEG XR image data");
            if (c._entries.ContainsKey(TagAlphaOffset) && c._entries.ContainsKey(TagAlphaByteCount))
            {
                c.AlphaOffset = c.RequiredInt(TagAlphaOffset, "alpha offset");
                c.AlphaLength = c.RequiredInt(TagAlphaByteCount, "alpha byte count");
                CodecValidation.ValidateRange(c.AlphaOffset, c.AlphaLength, data.Length, "JPEG XR alpha data");
            }
            if (c._entries.TryGetValue(TagSpatialTransform, out Entry st))
                c.SpatialTransform = (int)c.ReadNumber(st);
            c.DpiX = c.ReadFloatTag(TagWidthResolution);
            c.DpiY = c.ReadFloatTag(TagHeightResolution);
            return c;
        }

        private int RequiredInt(ushort tag, string what)
        {
            if (!_entries.TryGetValue(tag, out Entry e))
                throw new InvalidDataException("The JPEG XR file has no " + what + ".");
            long v = ReadNumber(e);
            if (v < 0 || v > int.MaxValue)
                throw new InvalidDataException("The JPEG XR " + what + " is out of range.");
            return (int)v;
        }

        private static int TypeSize(ushort type)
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

        /// <summary>The bytes of an entry's value, or null when they lie outside the file.</summary>
        public byte[]? GetBytes(Entry e)
        {
            long size = (long)TypeSize(e.Type) * e.Count;
            if (size <= 0)
                return null;
            if (size <= 4)
            {
                var small = new byte[size];
                Array.Copy(_data, e.FieldOffset, small, 0, size);
                return small;
            }
            if (e.Value + size > _data.Length || size > int.MaxValue)
                return null;
            var big = new byte[size];
            Array.Copy(_data, e.Value, big, 0, size);
            return big;
        }

        /// <summary>The first element of an integer entry.</summary>
        public long ReadNumber(Entry e)
        {
            switch (e.Type)
            {
                case 1: case 6: case 7: return _data[e.FieldOffset];
                case 3: case 8: return ReadU16(_data, (int)e.FieldOffset);
                default: return ReadU32(_data, (int)e.FieldOffset);
            }
        }

        private float ReadFloatTag(ushort tag)
        {
            if (!_entries.TryGetValue(tag, out Entry e) || e.Type != 11 || e.Count != 1)
                return 0;
            return BitConverter.ToSingle(BitConverter.GetBytes(e.Value), 0);
        }

        internal static ushort ReadU16(byte[] d, int p)
        {
            if (p < 0 || p + 2 > d.Length) throw new InvalidDataException("The JPEG XR file is truncated.");
            return (ushort)(d[p] | (d[p + 1] << 8));
        }

        internal static uint ReadU32(byte[] d, int p)
        {
            if (p < 0 || p + 4 > d.Length) throw new InvalidDataException("The JPEG XR file is truncated.");
            return (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24));
        }
    }
}
