using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Text;

namespace DRIT.Drawing.Rendering.EmfPlus
{
    /// <summary>A pen as the file defines it: the pen itself (its width is set at every use, from <see cref="Unit"/> and <see cref="Width"/>), and what it cannot show.</summary>
    internal sealed class PlusPen
    {
        public Pen Pen = null!;
        public int Unit;
        public float Width;
        public bool HasCustomCap;
    }

    /// <summary>A font as the file defines it; the size is in <see cref="Unit"/> and is converted at every use.</summary>
    internal sealed class PlusFont
    {
        public string Family = "";
        public float Size;
        public int Unit;
        public FontStyle Style;
    }

    /// <summary>The settings of an image-attributes object that the player uses.</summary>
    internal sealed class PlusImageAttributes
    {
        public WrapMode WrapMode;
        public Color ClampColor;
    }

    /// <summary>An object that is read but not played (custom line caps): it holds its place in the object table.</summary>
    internal sealed class PlusUnsupportedObject
    {
        public string Code = "";
    }

    /// <summary>The objects of an EMF+ file (brush, pen, path, region, image, font, string format, image attributes), decoded to the drawing types of the library.</summary>
    internal static class PlusObjects
    {
        public const int Brush = 1, Pen = 2, Path = 3, Region = 4, Image = 5, Font = 6, StringFormat = 7, ImageAttributes = 8, CustomLineCap = 9;

        // limits that hostile data would otherwise set
        private const int MaxPoints = 4_000_000;
        private const long MaxImagePixels = 64L * 1024 * 1024;
        private const int MaxNestedMetafileDepth = 4;

        /// <summary>Decodes one object. Throws <see cref="InvalidDataException"/> when the data is damaged.</summary>
        public static object Read(int type, byte[] data, PlaybackLimits limits)
        {
            var r = new PlusBytes(data);
            switch (type)
            {
                case Brush: return ReadBrush(r, limits);
                case Pen: return ReadPen(r, limits);
                case Path: return ReadPath(r);
                case Region: return ReadRegion(r);
                case Image: return ReadImage(r, limits);
                case Font: return ReadFont(r);
                case StringFormat: return ReadStringFormat(r);
                case ImageAttributes: return ReadImageAttributes(r);
                case CustomLineCap: return new PlusUnsupportedObject { Code = "CustomLineCapNotPlayed" };
                default: return new PlusUnsupportedObject { Code = "EmfPlusObjectNotPlayed" };
            }
        }

        public sealed class PlaybackLimits
        {
            public int Depth;
        }

        // ── brushes ──────────────────────────────────────────────────────────

        public static Brush ReadBrush(PlusBytes r, PlaybackLimits limits)
        {
            r.U32(); // version
            uint type = r.U32();
            switch (type)
            {
                case 0: return new SolidBrush(r.Argb());
                case 1:
                {
                    uint style = r.U32();
                    var fore = r.Argb();
                    var back = r.Argb();
                    return new HatchBrush((HatchStyle)style, fore, back);
                }
                case 2: return ReadTextureBrush(r, limits);
                case 3: return ReadPathGradientBrush(r);
                case 4: return ReadLinearGradientBrush(r);
                default: throw new InvalidDataException("The EMF+ brush type is unknown.");
            }
        }

        private static Brush ReadTextureBrush(PlusBytes r, PlaybackLimits limits)
        {
            uint flags = r.U32();
            var wrap = (WrapMode)r.U32();
            Gdi.Affine transform = Gdi.Affine.Identity;
            if ((flags & 0x2) != 0) transform = r.ReadAffine();
            var image = ReadImage(r, limits);
            var brush = new TextureBrush(image, wrap);
            if ((flags & 0x2) != 0) brush.Transform = transform.ToMatrix();
            return brush;
        }

        private static Brush ReadLinearGradientBrush(PlusBytes r)
        {
            uint flags = r.U32();
            var wrap = (WrapMode)r.U32();
            var rect = r.ReadRectF();
            var start = r.Argb();
            var end = r.Argb();
            r.Skip(8); // the colours again, reserved
            Gdi.Affine? transform = (flags & 0x2) != 0 ? r.ReadAffine() : null;

            if (rect.Width <= 0 || rect.Height <= 0) throw new InvalidDataException("The EMF+ gradient rectangle has no area.");
            var brush = new LinearGradientBrush(rect, start, end, LinearGradientMode.Horizontal);
            brush.WrapMode = wrap == WrapMode.Clamp ? WrapMode.TileFlipX : wrap; // a gradient cannot clamp in the library: it repeats
            if (transform.HasValue) brush.Transform = transform.Value.ToMatrix();
            brush.GammaCorrection = (flags & 0x80) != 0; // the colours are mixed as light

            if ((flags & 0x4) != 0)
            {
                int count = r.Count(r.U32(), 8);
                var positions = new float[count];
                var colors = new Color[count];
                for (int i = 0; i < count; i++) positions[i] = r.F32();
                for (int i = 0; i < count; i++) colors[i] = r.Argb();
                if (count >= 2) brush.InterpolationColors = new ColorBlend(count) { Colors = colors, Positions = positions };
            }
            else if ((flags & 0x8) != 0)
            {
                int count = r.Count(r.U32(), 8);
                var positions = new float[count];
                var factors = new float[count];
                for (int i = 0; i < count; i++) positions[i] = r.F32();
                for (int i = 0; i < count; i++) factors[i] = r.F32();
                if (count >= 2) brush.Blend = new Blend(count) { Factors = factors, Positions = positions };
            }

            return brush;
        }

        private static Brush ReadPathGradientBrush(PlusBytes r)
        {
            uint flags = r.U32();
            var wrap = (WrapMode)r.U32();
            var center = r.Argb();
            var centerPoint = r.ReadPointF();
            int surroundCount = r.Count(r.U32(), 4);
            var surround = new Color[surroundCount];
            for (int i = 0; i < surroundCount; i++) surround[i] = r.Argb();

            GraphicsPath boundary;
            if ((flags & 0x1) != 0)
            {
                uint size = r.U32();
                int length = (int)Math.Min(size, (uint)r.Remaining);
                boundary = ReadPath(new PlusBytes(r.Buffer, r.Position, length));
                r.Skip(length);
            }
            else
            {
                int count = r.Count(r.U32(), 8);
                var points = new PointF[count];
                for (int i = 0; i < count; i++) points[i] = r.ReadPointF();
                boundary = new GraphicsPath();
                if (count >= 3) boundary.AddPolygon(points);
            }

            if (boundary.PointCount < 3) throw new InvalidDataException("The EMF+ gradient boundary has no area.");
            var brush = new PathGradientBrush(boundary, wrap == WrapMode.Clamp ? WrapMode.Clamp : wrap);
            brush.CenterColor = center;
            brush.CenterPoint = centerPoint;
            if (surround.Length > 0) brush.SurroundColors = surround;

            if ((flags & 0x2) != 0) brush.Transform = r.ReadAffine().ToMatrix();
            if ((flags & 0x4) != 0)
            {
                int count = r.Count(r.U32(), 8);
                var positions = new float[count];
                var colors = new Color[count];
                for (int i = 0; i < count; i++) positions[i] = r.F32();
                for (int i = 0; i < count; i++) colors[i] = r.Argb();
                if (count >= 2) brush.InterpolationColors = new ColorBlend(count) { Colors = colors, Positions = positions };
            }
            else if ((flags & 0x8) != 0)
            {
                int count = r.Count(r.U32(), 8);
                var positions = new float[count];
                var factors = new float[count];
                for (int i = 0; i < count; i++) positions[i] = r.F32();
                for (int i = 0; i < count; i++) factors[i] = r.F32();
                if (count >= 2) brush.Blend = new Blend(count) { Factors = factors, Positions = positions };
            }

            if ((flags & 0x40) != 0 && r.Remaining >= 12)
            {
                r.U32();
                brush.FocusScales = new PointF(r.F32(), r.F32());
            }

            return brush;
        }

        // ── pens ─────────────────────────────────────────────────────────────

        public static PlusPen ReadPen(PlusBytes r, PlaybackLimits limits)
        {
            r.U32(); // version
            r.U32(); // type
            uint flags = r.U32();
            int unit = (int)r.U32();
            float width = r.F32();

            Gdi.Affine? transform = (flags & 0x1) != 0 ? r.ReadAffine() : null;
            int startCap = (flags & 0x2) != 0 ? r.I32() : 0;
            int endCap = (flags & 0x4) != 0 ? r.I32() : 0;
            int join = (flags & 0x8) != 0 ? r.I32() : 0;
            float miter = (flags & 0x10) != 0 ? r.F32() : 10f;
            uint dashStyle = (flags & 0x20) != 0 ? r.U32() : 0;
            int dashCap = (flags & 0x40) != 0 ? r.I32() : 0;
            float dashOffset = (flags & 0x80) != 0 ? r.F32() : 0;
            float[]? dashPattern = null;
            if ((flags & 0x100) != 0)
            {
                int count = r.Count(r.U32(), 4);
                dashPattern = new float[count];
                for (int i = 0; i < count; i++) dashPattern[i] = r.F32();
            }

            int alignment = (flags & 0x200) != 0 ? r.I32() : 0;
            float[]? compound = null;
            if ((flags & 0x400) != 0)
            {
                int count = r.Count(r.U32(), 4);
                compound = new float[count];
                for (int i = 0; i < count; i++) compound[i] = r.F32();
            }

            bool customCap = false;
            if ((flags & 0x800) != 0) { int size = r.Count(r.U32(), 1); r.Skip(size); customCap = true; }
            if ((flags & 0x1000) != 0) { int size = r.Count(r.U32(), 1); r.Skip(size); customCap = true; }

            var brush = ReadBrush(r, limits);
            var pen = new Pen(brush, Math.Max(width, 0f));
            if (transform.HasValue && transform.Value.IsInvertible) pen.Transform = transform.Value.ToMatrix();
            if ((flags & 0x2) != 0 || (flags & 0x4) != 0) pen.SetLineCap(ToCap(startCap), ToCap(endCap), (DashCap)dashCap);
            if ((flags & 0x8) != 0) pen.LineJoin = (LineJoin)join;
            if ((flags & 0x10) != 0 && miter >= 1f) pen.MiterLimit = miter;
            if ((flags & 0x20) != 0 && dashStyle != 5) pen.DashStyle = (DashStyle)dashStyle;
            if (dashPattern != null && dashPattern.Length > 0 && (dashStyle == 5 || (flags & 0x20) == 0)) pen.DashPattern = dashPattern;
            if ((flags & 0x80) != 0) pen.DashOffset = dashOffset;
            if ((flags & 0x200) != 0) pen.Alignment = (PenAlignment)alignment;
            if (compound != null && compound.Length >= 2 && compound.Length % 2 == 0) pen.CompoundArray = compound;

            return new PlusPen { Pen = pen, Unit = unit, Width = width, HasCustomCap = customCap };
        }

        private static LineCap ToCap(int value) => value switch
        {
            0 or 1 or 2 or 3 or 0x10 or 0x11 or 0x12 or 0x13 or 0x14 => (LineCap)value,
            _ => LineCap.Flat,
        };

        // ── paths ────────────────────────────────────────────────────────────

        /// <summary>
        /// A path: the number of points, flags (0x4000: the points are 16-bit integers, 0x0800: relative, 0x1000: the types are run-length coded), the points, then the types.
        /// The flag bits were read from the documentation of the format; the reading is checked against the size of the object.
        /// </summary>
        public static GraphicsPath ReadPath(PlusBytes r)
        {
            int start = r.Position;
            r.U32(); // version
            int count = r.Count(r.U32(), 1);
            uint flags = r.U32();
            if (count > MaxPoints) throw new InvalidDataException("The EMF+ path has too many points.");
            bool compressed = (flags & 0x4000) != 0;
            bool relative = (flags & 0x0800) != 0;
            bool rle = (flags & 0x1000) != 0;

            var points = r.Points(count, compressed, relative);
            var types = new byte[count];
            if (rle)
            {
                int filled = 0;
                while (filled < count)
                {
                    int b0 = r.U8();
                    byte t = r.U8();
                    int run = b0 & 0x3F;
                    bool bezier = (b0 & 0x80) != 0;
                    byte value = bezier ? (byte)((t & ~3) | 3) : t;
                    for (int i = 0; i < run && filled < count; i++) types[filled++] = value;
                    if (run == 0) break;
                }
            }
            else
            {
                for (int i = 0; i < count; i++) types[i] = r.U8();
            }

            r.AlignTo4(start);
            // bit 0x2000 is the fill mode of the path: set, the figures are filled with the winding rule (GDI+ writes it for FillMode.Winding)
            var fillMode = (flags & 0x2000) != 0 ? FillMode.Winding : FillMode.Alternate;
            if (count == 0) return new GraphicsPath(fillMode);
            GraphicsPath result = BuildPath(points, types);
            result.FillMode = fillMode;
            return result;
        }

        private static GraphicsPath BuildPath(PointF[] points, byte[] types)
        {
            // the library validates the point types as GDI+ does; a start type anywhere else only starts a new figure
            try
            {
                return new GraphicsPath(points, types);
            }
            catch (ArgumentException)
            {
                var path = new GraphicsPath();
                int i = 0;
                while (i < points.Length)
                {
                    int kind = types[i] & 7;
                    if (kind == 0) { path.StartFigure(); i++; continue; }
                    if (kind == 3 && i + 2 < points.Length)
                    {
                        path.AddBezier(i > 0 ? points[i - 1] : points[i], points[i], points[i + 1], points[i + 2]);
                        i += 3;
                        continue;
                    }

                    if (i > 0) path.AddLine(points[i - 1], points[i]);
                    i++;
                }

                return path;
            }
        }

        // ── regions ──────────────────────────────────────────────────────────

        public static Region ReadRegion(PlusBytes r)
        {
            r.U32(); // version
            r.U32(); // a count that does not say how many nodes follow: the tree decides
            int budget = 100_000;
            return ReadRegionNode(r, ref budget, 0);
        }

        private static Region ReadRegionNode(PlusBytes r, ref int budget, int depth)
        {
            if (depth > 256 || --budget < 0) throw new InvalidDataException("The EMF+ region is nested too deeply.");
            uint type = r.U32();
            switch (type)
            {
                case 0x10000000:
                    return new Region(r.ReadRectF());
                case 0x10000001:
                {
                    int size = r.Count(r.U32(), 1);
                    var path = ReadPath(new PlusBytes(r.Buffer, r.Position, size));
                    r.Skip(size);
                    return new Region(path);
                }
                case 0x10000002:
                {
                    var empty = new Region();
                    empty.MakeEmpty();
                    return empty;
                }
                case 0x10000003:
                    return new Region();
                case 1: case 2: case 3: case 4: case 5:
                {
                    var left = ReadRegionNode(r, ref budget, depth + 1);
                    var right = ReadRegionNode(r, ref budget, depth + 1);
                    switch (type)
                    {
                        case 1: left.Intersect(right); break;
                        case 2: left.Union(right); break;
                        case 3: left.Xor(right); break;
                        case 4: left.Exclude(right); break;
                        case 5: left = ComplementOf(left, right); break;
                    }

                    return left;
                }
                default:
                    throw new InvalidDataException("The EMF+ region node type is unknown.");
            }
        }

        // the part of the second region that the first does not cover
        private static Region ComplementOf(Region first, Region second)
        {
            var result = second.Clone();
            result.Exclude(first);
            return result;
        }

        // ── fonts and formats ────────────────────────────────────────────────

        public static PlusFont ReadFont(PlusBytes r)
        {
            r.U32(); // version
            float size = r.F32();
            int unit = (int)r.U32();
            int style = r.I32();
            r.U32(); // reserved
            int length = r.Count(r.U32(), 2);
            var name = new char[length];
            for (int i = 0; i < length; i++) name[i] = (char)r.U16();
            return new PlusFont { Family = new string(name).TrimEnd('\0'), Size = size, Unit = unit, Style = (FontStyle)(style & 0xF) };
        }

        public static StringFormat ReadStringFormat(PlusBytes r)
        {
            r.U32(); // version
            uint flags = r.U32();
            if (r.Remaining <= 40)
            {
                // the short form written by Office: the flags, then five fields that carry nothing for drawing, the alignments and the trimming
                r.Skip(20);
                uint shortAlignment = r.U32();
                uint shortLine = r.U32();
                int shortTrimming = r.I32();
                return new StringFormat((StringFormatFlags)flags)
                {
                    Alignment = (StringAlignment)shortAlignment,
                    LineAlignment = (StringAlignment)shortLine,
                    Trimming = (StringTrimming)shortTrimming,
                };
            }

            r.U32(); // language
            uint alignment = r.U32();
            uint lineAlignment = r.U32();
            r.U32(); // digit substitution
            r.U32(); // digit language
            float firstTab = r.F32();
            int hotkey = r.I32();
            r.F32(); // leading margin
            r.F32(); // trailing margin
            r.F32(); // tracking
            int trimming = r.I32();
            int tabCount = r.Count(r.U32(), 4);
            int rangeCount = r.Count(r.U32(), 8);

            var format = new StringFormat((StringFormatFlags)flags)
            {
                Alignment = (StringAlignment)alignment,
                LineAlignment = (StringAlignment)lineAlignment,
                Trimming = (StringTrimming)trimming,
                HotkeyPrefix = (HotkeyPrefix)hotkey,
            };
            if (tabCount > 0)
            {
                var tabs = new float[tabCount];
                for (int i = 0; i < tabCount; i++) tabs[i] = r.F32();
                format.SetTabStops(firstTab, tabs);
            }

            return format;
        }

        public static PlusImageAttributes ReadImageAttributes(PlusBytes r)
        {
            r.U32(); // version
            r.U32(); // reserved
            var wrap = (WrapMode)r.U32();
            var clamp = r.Argb();
            return new PlusImageAttributes { WrapMode = wrap, ClampColor = clamp };
        }

        // ── images ───────────────────────────────────────────────────────────

        public static Image ReadImage(PlusBytes r, PlaybackLimits limits)
        {
            r.U32(); // version
            uint type = r.U32();
            if (type == 1) return ReadBitmap(r);
            if (type == 2) return ReadMetafile(r, limits);
            throw new InvalidDataException("The EMF+ image has no data.");
        }

        private static Image ReadBitmap(PlusBytes r)
        {
            int width = r.I32();
            int height = r.I32();
            int stride = r.I32();
            uint format = r.U32();
            int dataType = r.I32();
            if (dataType == 1)
            {
                // compressed: PNG, JPEG, GIF, TIFF or another format the decoders know
                var bytes = r.Bytes(r.Remaining);
                using var stream = new MemoryStream(bytes, writable: false);
                return Bitmap.FromStream(stream);
            }

            if (width <= 0 || height <= 0 || (long)width * height > MaxImagePixels) throw new InvalidDataException("The EMF+ bitmap has an invalid size.");
            int bits = (int)((format >> 8) & 0xFF);
            bool indexed = (format & 0x00010000) != 0;
            uint[]? palette = null;
            if (indexed)
            {
                r.U32(); // palette flags
                int count = r.Count(r.U32(), 4);
                palette = new uint[count];
                for (int i = 0; i < count; i++) palette[i] = r.U32();
            }

            if (bits is not (1 or 4 or 8 or 16 or 24 or 32 or 48 or 64)) throw new InvalidDataException("The EMF+ pixel format is not supported.");
            long needed = (long)Math.Abs(stride) * height;
            if (stride == 0 || needed > r.Remaining) throw new InvalidDataException("The EMF+ bitmap data is shorter than its size.");
            var raw = r.Bytes((int)needed);

            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            int outStride = Bitmap.CalcStride(width, PixelFormat.Format32bppArgb);
            var dst = bitmap._pixels;
            bool alpha = (format & 0x00040000) != 0;
            bool premultiplied = (format & 0x00080000) != 0;
            for (int y = 0; y < height; y++)
            {
                int row = y * Math.Abs(stride);
                for (int x = 0; x < width; x++)
                {
                    uint argb = PixelAt(raw, row, x, bits, format, palette, alpha, premultiplied);
                    int o = y * outStride + x * 4;
                    dst[o] = (byte)argb;
                    dst[o + 1] = (byte)(argb >> 8);
                    dst[o + 2] = (byte)(argb >> 16);
                    dst[o + 3] = (byte)(argb >> 24);
                }
            }

            return bitmap;
        }

        private static uint PixelAt(byte[] raw, int row, int x, int bits, uint format, uint[]? palette, bool alpha, bool premultiplied)
        {
            int index;
            switch (bits)
            {
                case 1:
                    index = (raw[row + (x >> 3)] >> (7 - (x & 7))) & 1;
                    return palette != null && index < palette.Length ? palette[index] : (index != 0 ? 0xFFFFFFFFu : 0xFF000000u);
                case 4:
                    index = (raw[row + (x >> 1)] >> ((x & 1) == 0 ? 4 : 0)) & 0xF;
                    return palette != null && index < palette.Length ? palette[index] : 0xFF000000u;
                case 8:
                    index = raw[row + x];
                    return palette != null && index < palette.Length ? palette[index] : 0xFF000000u | (uint)(index * 0x010101);
                case 16:
                {
                    int v = raw[row + x * 2] | (raw[row + x * 2 + 1] << 8);
                    if (format == 0x00021005) return Expand(v, 5, 5, 5, 10, 5, 0);
                    if (format == 0x00021006) return Expand(v, 5, 6, 5, 11, 5, 0);
                    if (format == 0x00061007) return (uint)((v & 0x8000) != 0 ? 0xFF000000 : 0) | (Expand(v, 5, 5, 5, 10, 5, 0) & 0x00FFFFFF);
                    return 0xFF000000u | (uint)(v & 0xFFFF) * 0x10101u & 0xFFFFFF;
                }
                case 24:
                {
                    int o = row + x * 3;
                    return 0xFF000000u | (uint)(raw[o + 2] << 16) | (uint)(raw[o + 1] << 8) | raw[o];
                }
                case 32:
                {
                    int o = row + x * 4;
                    uint v = BitConverter.ToUInt32(raw, o);
                    if (!alpha) return 0xFF000000u | (v & 0x00FFFFFFu);
                    if (!premultiplied) return v;
                    uint a = v >> 24;
                    if (a == 0 || a == 255) return v;
                    uint rr = Math.Min(255u, (((v >> 16) & 255) * 255 + a / 2) / a);
                    uint gg = Math.Min(255u, (((v >> 8) & 255) * 255 + a / 2) / a);
                    uint bb = Math.Min(255u, ((v & 255) * 255 + a / 2) / a);
                    return a << 24 | rr << 16 | gg << 8 | bb;
                }
                default:
                {
                    // 48 and 64 bits per pixel: the high byte of each 16-bit channel
                    int step = bits / 8;
                    int o = row + x * step;
                    uint b = raw[o + 1], g = raw[o + 3], rr = raw[o + 5];
                    uint a = bits == 64 ? raw[o + 7] : 255u;
                    return a << 24 | rr << 16 | g << 8 | b;
                }
            }
        }

        private static uint Expand(int v, int rBits, int gBits, int bBits, int rShift, int unused, int bShift)
        {
            int b = v & ((1 << bBits) - 1);
            int g = (v >> bBits) & ((1 << gBits) - 1);
            int rr = (v >> (bBits + gBits)) & ((1 << rBits) - 1);
            uint R = (uint)(rr * 255 / ((1 << rBits) - 1));
            uint G = (uint)(g * 255 / ((1 << gBits) - 1));
            uint B = (uint)(b * 255 / ((1 << bBits) - 1));
            return 0xFF000000u | R << 16 | G << 8 | B;
        }

        private static Image ReadMetafile(PlusBytes r, PlaybackLimits limits)
        {
            if (limits.Depth >= MaxNestedMetafileDepth) throw new InvalidDataException("The EMF+ metafile is nested too deeply.");
            uint kind = r.U32(); // 1 WMF, 2 WMF with a placeable header, 3 EMF, 4 EMF+ only, 5 EMF+ dual
            int size = r.Count(r.U32(), 1);
            var bytes = r.Bytes(size);
            if (kind == 2 && bytes.Length > 24 && BitConverter.ToUInt32(bytes, 0) == 0x9AC6CDD7 && bytes[22] == 0 && bytes[23] == 0)
            {
                // the placeable header of 22 bytes is padded to 24 in the object: the WMF header follows
                var unpadded = new byte[bytes.Length - 2];
                Buffer.BlockCopy(bytes, 0, unpadded, 0, 22);
                Buffer.BlockCopy(bytes, 24, unpadded, 22, bytes.Length - 24);
                bytes = unpadded;
            }

            limits.Depth++;
            try
            {
                return new Imaging.Metafile(new MemoryStream(bytes, writable: false));
            }
            finally
            {
                limits.Depth--;
            }
        }
    }
}
