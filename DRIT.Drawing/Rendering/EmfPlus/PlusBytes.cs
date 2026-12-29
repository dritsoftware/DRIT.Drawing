using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Rendering.EmfPlus
{
    /// <summary>
    /// A bounds-checked little-endian reader over the bytes of one EMF+ record or object. A read beyond the end throws <see cref="InvalidDataException"/>:
    /// the player catches it per record, so one damaged record never stops the picture.
    /// </summary>
    internal sealed class PlusBytes
    {
        private readonly byte[] _data;
        private readonly int _end;
        private int _position;

        public PlusBytes(byte[] data, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > data.Length || length > data.Length - offset)
                throw new InvalidDataException("The EMF+ data is shorter than declared.");
            _data = data;
            _position = offset;
            _end = offset + length;
        }

        public PlusBytes(byte[] data) : this(data, 0, data.Length)
        {
        }

        public int Position => _position;

        public int Remaining => _end - _position;

        public byte[] Buffer => _data;

        private void Need(int count)
        {
            if (count < 0 || count > _end - _position) throw new InvalidDataException("The EMF+ data ends inside a field.");
        }

        public void Skip(int count)
        {
            Need(count);
            _position += count;
        }

        public void AlignTo4(int start)
        {
            int pad = (4 - (_position - start) % 4) % 4;
            if (pad <= Remaining) _position += pad;
        }

        public byte U8()
        {
            Need(1);
            return _data[_position++];
        }

        public ushort U16()
        {
            Need(2);
            ushort v = BitConverter.ToUInt16(_data, _position);
            _position += 2;
            return v;
        }

        public short I16()
        {
            Need(2);
            short v = BitConverter.ToInt16(_data, _position);
            _position += 2;
            return v;
        }

        public uint U32()
        {
            Need(4);
            uint v = BitConverter.ToUInt32(_data, _position);
            _position += 4;
            return v;
        }

        public int I32()
        {
            Need(4);
            int v = BitConverter.ToInt32(_data, _position);
            _position += 4;
            return v;
        }

        public float F32()
        {
            Need(4);
            float v = BitConverter.ToSingle(_data, _position);
            _position += 4;
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("An EMF+ number is not finite.");
            return v;
        }

        /// <summary>A colour: ARGB as a 32-bit value (the bytes are blue, green, red, alpha).</summary>
        public Color Argb()
        {
            uint v = U32();
            return Color.FromArgb((int)(v >> 24), (int)((v >> 16) & 0xFF), (int)((v >> 8) & 0xFF), (int)(v & 0xFF));
        }

        public byte[] Bytes(int count)
        {
            Need(count);
            var copy = new byte[count];
            Array.Copy(_data, _position, copy, 0, count);
            _position += count;
            return copy;
        }

        /// <summary>A count that must fit in what is left of the data when every item takes at least <paramref name="itemSize"/> bytes.</summary>
        public int Count(uint declared, int itemSize)
        {
            if (declared > int.MaxValue || (long)declared * itemSize > Remaining) throw new InvalidDataException("An EMF+ count is larger than the data.");
            return (int)declared;
        }

        public RectangleF ReadRectF()
        {
            float x = F32(), y = F32(), w = F32(), h = F32();
            return new RectangleF(x, y, w, h);
        }

        public RectangleF ReadRectCompressed()
        {
            short x = I16(), y = I16(), w = I16(), h = I16();
            return new RectangleF(x, y, w, h);
        }

        public PointF ReadPointF() => new PointF(F32(), F32());

        public PointF ReadPointCompressed() => new PointF(I16(), I16());

        /// <summary>The six numbers of a transformation (M11, M12, M21, M22, Dx, Dy) in the convention of a GDI+ matrix.</summary>
        public Gdi.Affine ReadAffine()
        {
            float a = F32(), b = F32(), c = F32(), d = F32(), e = F32(), f = F32();
            return new Gdi.Affine(a, b, c, d, e, f);
        }

        /// <summary>
        /// Points: 8 bytes each, 4 when compressed (two 16-bit integers), or relative to the one before (each coordinate one or two bytes: seven or fifteen bits
        /// with a sign, the high bit says which).
        /// </summary>
        public PointF[] Points(int count, bool compressed, bool relative)
        {
            var points = new PointF[count];
            if (relative)
            {
                int x = 0, y = 0;
                for (int i = 0; i < count; i++)
                {
                    x += RelativeValue();
                    y += RelativeValue();
                    points[i] = new PointF(x, y);
                }
            }
            else
            {
                for (int i = 0; i < count; i++) points[i] = compressed ? ReadPointCompressed() : ReadPointF();
            }

            return points;
        }

        private int RelativeValue()
        {
            int first = U8();
            if ((first & 0x80) == 0)
            {
                // seven bits, bit 6 is the sign
                return (first & 0x40) != 0 ? (first & 0x7F) - 0x80 : first;
            }

            int value = ((first & 0x7F) << 8) | U8();
            return (value & 0x4000) != 0 ? value - 0x8000 : value;
        }
    }
}
