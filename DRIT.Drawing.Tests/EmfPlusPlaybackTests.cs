using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Picture = DRIT.Drawing.Imaging.Metafile;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>Plays small hand-built EMF+ files (GDI+ records in EMF comments) and checks the pixels and the diagnostics.</summary>
    [TestClass]
    public class EmfPlusPlaybackTests
    {
        private const ushort Header = 0x4001, GetDc = 0x4004, ObjectRecord = 0x4008, Clear = 0x4009, FillRects = 0x400A, DrawLines = 0x400D, FillEllipse = 0x400E,
            FillRegion = 0x4013, FillPath = 0x4014, DrawPath = 0x4015, Save = 0x4025, Restore = 0x4026, SetWorldTransform = 0x402A, MultiplyWorldTransform = 0x402C,
            SetRenderingOrigin = 0x401D, SetPageTransform = 0x4030, SetClipRect = 0x4032, SetClipRegion = 0x4034, SetTsGraphics = 0x4039;

        private const int ObjBrush = 1, ObjPen = 2, ObjPath = 3, ObjRegion = 4;

        private static readonly Color Red = Color.FromArgb(255, 255, 0, 0);

        // ── byte builders ──

        private sealed class PlusBuilder
        {
            private readonly MemoryStream _records = new MemoryStream();
            private readonly BinaryWriter _w;

            public PlusBuilder() { _w = new BinaryWriter(_records); }

            public PlusBuilder Record(ushort type, ushort flags, params byte[][] parts)
            {
                byte[] data = parts.SelectMany(p => p).ToArray();
                int padded = (data.Length + 3) & ~3;
                _w.Write(type);
                _w.Write(flags);
                _w.Write(12 + padded);
                _w.Write(data.Length);
                _w.Write(data);
                for (int i = data.Length; i < padded; i++) _w.Write((byte)0);
                return this;
            }

            public PlusBuilder Object(int type, int id, byte[] data) => Record(ObjectRecord, (ushort)((type << 8) | id), data);

            public byte[] Comment() => _records.ToArray();
        }

        private static byte[] U32(params uint[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

        private static byte[] F32(params float[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

        private static byte[] Argb(Color c) => U32((uint)((c.A << 24) | (c.R << 16) | (c.G << 8) | c.B));

        private static byte[] SolidBrushObject(Color c) => U32(0xDBC01002, 0).Concat(Argb(c)).ToArray();

        private static byte[] PenObject(float width, Color c, uint flags = 0, params byte[][] optional)
            => U32(0xDBC01002, 0, flags, 0 /* world units */).Concat(F32(width)).Concat(optional.SelectMany(p => p)).Concat(SolidBrushObject(c)).ToArray();

        // a path of points and types: version, count, flags, points, types, padding
        private static byte[] PathObject(PointF[] points, byte[] types, bool compressed = false, bool winding = false)
        {
            var bytes = new List<byte>();
            bytes.AddRange(U32(0xDBC01002, (uint)points.Length, (compressed ? 0x4000u : 0) | (winding ? 0x2000u : 0)));
            foreach (var p in points)
            {
                if (compressed) { bytes.AddRange(BitConverter.GetBytes((short)p.X)); bytes.AddRange(BitConverter.GetBytes((short)p.Y)); }
                else bytes.AddRange(F32(p.X, p.Y));
            }

            bytes.AddRange(types);
            while (bytes.Count % 4 != 0) bytes.Add(0);
            return bytes.ToArray();
        }

        private static byte[] RectPath(float l, float t, float r, float b)
            => PathObject(new[] { new PointF(l, t), new PointF(r, t), new PointF(r, b), new PointF(l, b) }, new byte[] { 0x00, 0x01, 0x01, 0x81 });

        // region: version, node count, then a rectangle node
        private static byte[] RectRegion(float l, float t, float w, float h)
            => U32(0xDBC01002, 1, 0x10000000).Concat(F32(l, t, w, h)).ToArray();

        /// <summary>An EMF whose comments carry the EMF+ records; <paramref name="fallback"/> are the EMF records of the same picture (a dual file).</summary>
        private static byte[] Emf(PlusBuilder plus, bool dual, int frameMm = 100, int devicePixels = 100, Action<List<byte>>? fallback = null, int dpi = 96)
        {
            var header = new PlusBuilder().Record(Header, (ushort)(dual ? 1 : 0), U32(0xDBC01002, 0, (uint)dpi, (uint)dpi)).Comment();
            var body = new List<byte>();
            AddComment(body, header.Concat(plus.Comment()).ToArray());
            int records = 2;
            if (fallback != null)
            {
                var emf = new List<byte>();
                fallback(emf);
                body.AddRange(emf);
                records += CountRecords(emf);
            }

            body.AddRange(BitConverter.GetBytes(14)); body.AddRange(BitConverter.GetBytes(20)); // EMR_EOF
            body.AddRange(BitConverter.GetBytes(0)); body.AddRange(BitConverter.GetBytes(16)); body.AddRange(BitConverter.GetBytes(20));

            var all = new MemoryStream();
            var w = new BinaryWriter(all);
            w.Write(1u); w.Write(88);
            w.Write(0); w.Write(0); w.Write(devicePixels - 1); w.Write(devicePixels - 1);
            w.Write(0); w.Write(0); w.Write(frameMm * 100); w.Write(frameMm * 100);
            w.Write(0x464D4520u); w.Write(0x00010000); w.Write(88 + body.Count); w.Write(records);
            w.Write((ushort)1); w.Write((ushort)0); w.Write(0); w.Write(0); w.Write(0);
            w.Write(devicePixels); w.Write(devicePixels);
            w.Write(frameMm); w.Write(frameMm);
            w.Write(body.ToArray());
            return all.ToArray();
        }

        private static void AddComment(List<byte> body, byte[] plusRecords)
        {
            // EMR_COMMENT: type 70, size, data size, "EMF+", the EMF+ records
            int dataSize = 4 + plusRecords.Length;
            int padded = (dataSize + 3) & ~3;
            body.AddRange(BitConverter.GetBytes(70));
            body.AddRange(BitConverter.GetBytes(12 + padded));
            body.AddRange(BitConverter.GetBytes(dataSize));
            body.AddRange(BitConverter.GetBytes(0x2B464D45u));
            body.AddRange(plusRecords);
            for (int i = dataSize; i < padded; i++) body.Add(0);
        }

        private static int CountRecords(List<byte> emf)
        {
            int count = 0, pos = 0;
            while (pos + 8 <= emf.Count) { pos += BitConverter.ToInt32(emf.ToArray(), pos + 4); count++; }
            return count;
        }

        private static void FallbackBox(List<byte> emf, Color color, int l, int t, int r, int b)
        {
            // CREATEBRUSHINDIRECT 1, SELECTOBJECT 1, SELECTOBJECT null pen, RECTANGLE
            void Rec(int type, params int[] words)
            {
                emf.AddRange(BitConverter.GetBytes(type));
                emf.AddRange(BitConverter.GetBytes(8 + words.Length * 4));
                foreach (int v in words) emf.AddRange(BitConverter.GetBytes(v));
            }

            Rec(39, 1, 0, color.R | (color.G << 8) | (color.B << 16), 0);
            Rec(37, 1);
            Rec(37, unchecked((int)0x80000008));
            Rec(43, l, t, r, b);
        }

        private static Bitmap Draw(byte[] emf, int size = 100)
        {
            using var picture = new Picture(new MemoryStream(emf));
            var target = new Bitmap(size, size, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(target))
                g.DrawImage(picture, new RectangleF(0, 0, size, size));
            return target;
        }

        private static byte[] SolidFill(Color c, float l, float t, float w, float h)
            => U32(0, 0, 0).Take(0).Concat(Argb(c)).Concat(U32(1)).Concat(F32(l, t, w, h)).ToArray();

        private static bool Reddish(Color c) => c.A > 200 && c.R > 200 && c.G < 60 && c.B < 60;

        private static bool Bluish(Color c) => c.A > 200 && c.B > 200 && c.R < 60 && c.G < 60;

        // ── tests ──

        [TestMethod]
        public void FillRects_WithAColourInTheRecord_FillsTheRectangle()
        {
            var plus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 10, 10, 40, 30));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
            Assert.AreEqual(0, drawn.GetPixel(70, 70).A);
        }

        [TestMethod]
        public void FillRects_WithABrushObject_UsesTheObject()
        {
            var plus = new PlusBuilder()
                .Object(ObjBrush, 3, SolidBrushObject(Red))
                .Record(FillRects, 0, U32(3, 1), F32(10, 10, 40, 30));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
        }

        [TestMethod]
        public void FillRects_WithCompressedRectangles_ReadsIntegers()
        {
            var plus = new PlusBuilder().Record(FillRects, 0xC000, Argb(Red), U32(1), BitConverter.GetBytes((short)10), BitConverter.GetBytes((short)10),
                BitConverter.GetBytes((short)40), BitConverter.GetBytes((short)30));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
        }

        [TestMethod]
        public void Picture_IsScaledFromTheDeviceOfTheHeaderToTheTarget()
        {
            // the picture is 100 units across, drawn 200 pixels wide: a rectangle of 40 units covers 80 pixels
            var plus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 40, 40));
            using var drawn = Draw(Emf(plus, dual: false), 200);

            Assert.IsTrue(Reddish(drawn.GetPixel(70, 70)));
            Assert.AreEqual(0, drawn.GetPixel(90, 90).A);
        }

        [TestMethod]
        public void WorldTransform_MovesAndScalesWhatFollows()
        {
            var plus = new PlusBuilder()
                .Record(SetWorldTransform, 0, F32(2, 0, 0, 2, 10, 10))
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 20, 20));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(40, 40)), "the rectangle is at 10..50");
            Assert.AreEqual(0, drawn.GetPixel(5, 5).A);
            Assert.AreEqual(0, drawn.GetPixel(60, 60).A);
        }

        [TestMethod]
        public void MultiplyWorldTransform_PrependsUnlessTheRecordAppends()
        {
            // scale by 2 first, then translate by 10 (prepended translation is applied to the points first, then the scale of the world)
            var prepend = new PlusBuilder()
                .Record(SetWorldTransform, 0, F32(2, 0, 0, 2, 0, 0))
                .Record(MultiplyWorldTransform, 0, F32(1, 0, 0, 1, 10, 10))
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 5, 5));
            using var a = Draw(Emf(prepend, dual: false));
            Assert.IsTrue(Reddish(a.GetPixel(25, 25)), "10..20 in the world, doubled: 20..30");

            var append = new PlusBuilder()
                .Record(SetWorldTransform, 0, F32(2, 0, 0, 2, 0, 0))
                .Record(MultiplyWorldTransform, 0x2000, F32(1, 0, 0, 1, 10, 10))
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 5, 5));
            using var b = Draw(Emf(append, dual: false));
            Assert.IsTrue(Reddish(b.GetPixel(15, 15)), "doubled first (0..10), then moved by 10: 10..20");
            Assert.AreEqual(0, b.GetPixel(25, 25).A);
        }

        [TestMethod]
        public void PageTransform_InInches_ScalesByTheDpiOfTheHeader()
        {
            // 96 dpi: one inch is 96 device pixels, so a 0.25 inch square is 24 pixels
            var plus = new PlusBuilder()
                .Record(SetPageTransform, 4, F32(1))
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 0.25f, 0.25f));
            using var drawn = Draw(Emf(plus, dual: false, frameMm: 254, devicePixels: 960), 960);

            Assert.IsTrue(Reddish(drawn.GetPixel(20, 20)));
            Assert.AreEqual(0, drawn.GetPixel(30, 30).A);
        }

        [TestMethod]
        public void Restore_BringsBackTheWorldTransformAndTheClip()
        {
            var plus = new PlusBuilder()
                .Record(Save, 0, U32(0))
                .Record(SetWorldTransform, 0, F32(1, 0, 0, 1, 50, 0))
                .Record(SetClipRect, 0, F32(0, 0, 20, 20))
                .Record(Restore, 0, U32(0))
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 60, 30, 30));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(10, 80)), "no transform, no clip");
            Assert.AreEqual(0, drawn.GetPixel(60, 80).A);
        }

        [TestMethod]
        public void ClipRect_LimitsWhatFollows()
        {
            var plus = new PlusBuilder()
                .Record(SetClipRect, 0x0100, F32(0, 0, 50, 100)) // intersect
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 50)));
            Assert.AreEqual(0, drawn.GetPixel(75, 50).A);
        }

        [TestMethod]
        public void ClipRegion_ActsAsAClip_AndFillRegionFillsIt()
        {
            var clip = new PlusBuilder()
                .Object(ObjRegion, 5, RectRegion(0, 0, 50, 100))
                .Record(SetClipRegion, 0x0105, Array.Empty<byte>())
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 100, 100));
            using var clipped = Draw(Emf(clip, dual: false));
            Assert.IsTrue(Reddish(clipped.GetPixel(25, 50)));
            Assert.AreEqual(0, clipped.GetPixel(75, 50).A);

            var fill = new PlusBuilder()
                .Object(ObjRegion, 5, RectRegion(60, 10, 20, 20))
                .Record(FillRegion, 0x8005, Argb(Red));
            using var filled = Draw(Emf(fill, dual: false));
            Assert.IsTrue(Reddish(filled.GetPixel(70, 20)));
            Assert.AreEqual(0, filled.GetPixel(40, 20).A);
        }

        [TestMethod]
        public void DrawPath_StrokesWithThePenWidthOfTheWorld()
        {
            // a horizontal line at y = 50 with a pen 10 units wide, in a world scaled by 2: 20 pixels thick on the 200 pixel target... here 1:1 at 100, so 10
            var plus = new PlusBuilder()
                .Object(ObjPath, 2, PathObject(new[] { new PointF(10, 50), new PointF(90, 50) }, new byte[] { 0x00, 0x01 }))
                .Object(ObjPen, 4, PenObject(10, Red))
                .Record(DrawPath, 2, U32(4));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)));
            Assert.IsTrue(Reddish(drawn.GetPixel(50, 46)));
            Assert.AreEqual(0, drawn.GetPixel(50, 40).A);
        }

        [TestMethod]
        public void FillPath_WithCompressedPoints_FillsTheShape()
        {
            var plus = new PlusBuilder()
                .Object(ObjPath, 2, PathObject(new[] { new PointF(10, 10), new PointF(60, 10), new PointF(60, 60), new PointF(10, 60) }, new byte[] { 0x00, 0x01, 0x01, 0x81 }, compressed: true))
                .Record(FillPath, 0x8002, Argb(Red));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 30)));
            Assert.AreEqual(0, drawn.GetPixel(80, 80).A);
        }

        // two rectangles that run the same way: the inner one is a hole for the alternate rule and is covered twice for the winding rule
        private static byte[] NestedRectanglesPath(bool winding)
            => PathObject(new[]
            {
                new PointF(10, 10), new PointF(90, 10), new PointF(90, 90), new PointF(10, 90),
                new PointF(30, 30), new PointF(70, 30), new PointF(70, 70), new PointF(30, 70),
            }, new byte[] { 0x00, 0x01, 0x01, 0x81, 0x00, 0x01, 0x01, 0x81 }, winding: winding);

        [TestMethod]
        public void FillPath_WithTheAlternateRule_LeavesTheInnerFigureEmpty()
        {
            var plus = new PlusBuilder()
                .Object(ObjPath, 2, NestedRectanglesPath(winding: false))
                .Record(FillPath, 0x8002, Argb(Red));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(20, 50)));
            Assert.AreEqual(0, drawn.GetPixel(50, 50).A, "the inner figure is a hole");
        }

        [TestMethod]
        public void FillPath_WithTheWindingFlagOfThePath_FillsTheInnerFigureToo()
        {
            var plus = new PlusBuilder()
                .Object(ObjPath, 2, NestedRectanglesPath(winding: true))
                .Record(FillPath, 0x8002, Argb(Red));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(20, 50)));
            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)), "figures that run the same way add up under the winding rule");
        }

        [TestMethod]
        public void FillEllipse_FillsInsideTheEllipseOnly()
        {
            var plus = new PlusBuilder().Record(FillEllipse, 0x8000, Argb(Red), F32(0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)));
            Assert.AreEqual(0, drawn.GetPixel(2, 2).A, "the corner is outside the ellipse");
        }

        [TestMethod]
        public void LinearGradientBrush_RunsFromTheFirstToTheSecondColour()
        {
            // flags 0, wrap tile, rectangle 0..100, start red, end blue, two reserved colours
            byte[] gradient = U32(0xDBC01002, 4, 0, 0).Concat(F32(0, 0, 100, 100)).Concat(Argb(Red)).Concat(Argb(Color.FromArgb(255, 0, 0, 255))).Concat(U32(0, 0)).ToArray();
            var plus = new PlusBuilder()
                .Object(ObjBrush, 1, gradient)
                .Record(FillRects, 0, U32(1, 1), F32(0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(drawn.GetPixel(3, 50).R > 200 && drawn.GetPixel(3, 50).B < 50, "red at the start");
            Assert.IsTrue(drawn.GetPixel(96, 50).B > 200 && drawn.GetPixel(96, 50).R < 50, "blue at the end");
            Assert.IsTrue(drawn.GetPixel(50, 50).R > 90 && drawn.GetPixel(50, 50).B > 90, "a mixture in the middle");
        }

        [TestMethod]
        public void LinearGradientBrush_WithTheGammaFlag_MixesTheColoursAsLight()
        {
            // black to white: halfway, linear light of gamma 2.2 is 0.5^(1/2.2) = 0.73 of the range, not the middle grey of 0.5
            byte[] ramp(uint flags) => U32(0xDBC01002, 4, flags, 0).Concat(F32(0, 0, 100, 100)).Concat(Argb(Color.Black)).Concat(Argb(Color.White)).Concat(U32(0, 0)).ToArray();
            int Middle(uint flags)
            {
                var plus = new PlusBuilder().Object(ObjBrush, 1, ramp(flags)).Record(FillRects, 0, U32(1, 1), F32(0, 0, 100, 100));
                using var drawn = Draw(Emf(plus, dual: false));
                return drawn.GetPixel(50, 50).R;
            }

            Assert.AreEqual(128, Middle(0), 6);
            Assert.AreEqual(186, Middle(0x80), 6);
        }

        [TestMethod]
        public void HatchBrush_StartsAtTheRenderingOriginOfTheFile()
        {
            // style 1 (vertical): the first column of every cell of eight is black; the origin moves the columns
            byte[] hatch = U32(0xDBC01002, 1, 1).Concat(Argb(Color.Black)).Concat(Argb(Color.White)).ToArray();
            int BlackColumnNear(uint originX)
            {
                var plus = new PlusBuilder()
                    .Record(SetRenderingOrigin, 0, U32(originX, 0))
                    .Object(ObjBrush, 1, hatch)
                    .Record(FillRects, 0, U32(1, 1), F32(0, 0, 100, 100));
                using var drawn = Draw(Emf(plus, dual: false));
                for (int x = 8; x < 16; x++)
                    if (drawn.GetPixel(x, 50).R < 128) return x;
                return -1;
            }

            Assert.AreEqual(8, BlackColumnNear(0));
            Assert.AreEqual(11, BlackColumnNear(3));
        }

        [TestMethod]
        public void ObjectInSeveralRecords_IsAssembledBeforeItIsUsed()
        {
            byte[] brush = SolidBrushObject(Red);
            // the first record carries the total size and the first bytes, the next the rest
            var plus = new PlusBuilder()
                .Record(ObjectRecord, (ushort)(0x8000 | (ObjBrush << 8) | 3), U32((uint)brush.Length), brush.Take(4).ToArray())
                .Record(ObjectRecord, (ushort)(0x8000 | (ObjBrush << 8) | 3), U32((uint)brush.Length), brush.Skip(4).ToArray())
                .Record(FillRects, 0, U32(3, 1), F32(10, 10, 40, 30));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
        }

        [TestMethod]
        public void Clear_FillsThePicture()
        {
            var plus = new PlusBuilder().Record(Clear, 0, Argb(Red));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)));
            Assert.IsTrue(Reddish(drawn.GetPixel(1, 98)));
        }

        [TestMethod]
        public void Coordinates_AreDeviceUnitsOfTheReferenceDevice_NotUnitsOfTheDpiInTheHeader()
        {
            // the reference device is 200 pixels across (a different resolution than the 96 dpi of the EMF+ header): 50 units are a quarter of the picture
            var plus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 50, 50));
            using var drawn = Draw(Emf(plus, dual: false, frameMm: 100, devicePixels: 200), 200);

            Assert.IsTrue(Reddish(drawn.GetPixel(45, 45)));
            Assert.AreEqual(0, drawn.GetPixel(55, 55).A);
        }

        [TestMethod]
        public void PathGradientBrush_RunsFromTheCentreColourToTheSurroundingColour()
        {
            // flags 0, wrap clamp, centre colour red, centre point, one surrounding colour (blue), four boundary points
            var gradient = U32(0xDBC01002, 3, 0, 4).Concat(Argb(Red)).Concat(F32(50, 50)).Concat(U32(1)).Concat(Argb(Color.FromArgb(255, 0, 0, 255))).Concat(U32(4))
                .Concat(F32(0, 0, 100, 0, 100, 100, 0, 100)).ToArray();
            var plus = new PlusBuilder()
                .Object(ObjBrush, 1, gradient)
                .Record(FillRects, 0, U32(1, 1), F32(0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            var centre = drawn.GetPixel(50, 50);
            var edge = drawn.GetPixel(4, 50);
            Assert.IsTrue(centre.R > 220 && centre.B < 40, "red in the centre: " + centre);
            Assert.IsTrue(edge.B > 150 && edge.R < 100, "bluish at the edge: " + edge);
        }

        [TestMethod]
        public void HatchBrush_AlternatesForegroundAndBackground()
        {
            // style 0 (horizontal), black on white
            byte[] hatch = U32(0xDBC01002, 1, 0).Concat(Argb(Color.Black)).Concat(Argb(Color.White)).ToArray();
            var plus = new PlusBuilder()
                .Object(ObjBrush, 1, hatch)
                .Record(FillRects, 0, U32(1, 1), F32(0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            bool dark = false, light = false;
            for (int y = 10; y < 30; y++)
            {
                var c = drawn.GetPixel(50, y);
                if (c.R < 80) dark = true;
                if (c.R > 200) light = true;
            }

            Assert.IsTrue(dark && light, "both colours occur in a column of the hatch");
        }

        [TestMethod]
        public void BitmapImage_WithRawPixels_IsDrawnInItsRectangle()
        {
            // a 2 x 2 bitmap of 32 bits per pixel (blue, green, red, alpha): red, green / blue, white
            byte[] pixels =
            {
                0, 0, 255, 255, 0, 255, 0, 255,
                255, 0, 0, 255, 255, 255, 255, 255,
            };
            byte[] image = U32(0xDBC01002, 1).Concat(U32(2, 2, 8, 0x0026200A, 0)).Concat(pixels).ToArray();
            var plus = new PlusBuilder()
                .Object(5, 2, image)
                .Record(0x401A, 0x0002 | 0x4000, U32(0, 2), F32(0, 0, 2, 2), BitConverter.GetBytes((short)10), BitConverter.GetBytes((short)10), BitConverter.GetBytes((short)40),
                    BitConverter.GetBytes((short)40));
            using var drawn = Draw(Emf(plus, dual: false));

            // the picture is smoothed when it is enlarged (the default of a Graphics is bilinear), so the colours are read next to the corners of the rectangle
            Assert.IsTrue(Reddish(drawn.GetPixel(11, 11)), "upper left is red");
            Assert.IsTrue(drawn.GetPixel(48, 11).G > 200 && drawn.GetPixel(48, 11).R < 60, "upper right is green");
            Assert.IsTrue(Bluish(drawn.GetPixel(11, 48)), "lower left is blue");
        }

        [TestMethod]
        public void MetafileImage_IsPlayedIntoItsRectangle_UnderTheTransformationOfTheOuterFile()
        {
            // the inner file is a red box over its whole picture; the outer file halves everything and draws the inner one into 0..100
            var innerPlus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 100, 100));
            byte[] inner = Emf(innerPlus, dual: false);
            byte[] image = U32(0xDBC01002, 2, 5, (uint)inner.Length).Concat(inner).ToArray();
            var plus = new PlusBuilder()
                .Object(5, 2, image)
                .Record(SetWorldTransform, 0, F32(0.5f, 0, 0, 0.5f, 0, 0))
                .Record(0x401A, 0x0002, U32(0, 2), F32(0, 0, 100, 100), F32(0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 25)), "the inner picture covers half of the outer one");
            Assert.AreEqual(0, drawn.GetPixel(75, 75).A);
        }

        [TestMethod]
        public void Region_OfTwoRectanglesIntersected_ClipsToTheOverlap()
        {
            // version, count, And node with two rectangle nodes
            byte[] region = U32(0xDBC01002, 2, 1, 0x10000000).Concat(F32(0, 0, 60, 100)).Concat(U32(0x10000000)).Concat(F32(40, 0, 60, 100)).ToArray();
            var plus = new PlusBuilder()
                .Object(ObjRegion, 5, region)
                .Record(SetClipRegion, 0x0105, Array.Empty<byte>())
                .Record(FillRects, 0x8000, SolidFill(Red, 0, 0, 100, 100));
            using var drawn = Draw(Emf(plus, dual: false));

            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)), "in the overlap 40..60");
            Assert.AreEqual(0, drawn.GetPixel(20, 50).A);
            Assert.AreEqual(0, drawn.GetPixel(80, 50).A);
        }

        // ── dual files ──

        [TestMethod]
        public void DualFile_IsDrawnFromTheEmfPlusRecords_NotTheFallback()
        {
            var plus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 10, 10, 40, 30));
            byte[] file = Emf(plus, dual: true, fallback: emf => FallbackBox(emf, Color.FromArgb(255, 0, 0, 255), 0, 0, 100, 100));
            using var drawn = Draw(file);

            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
            Assert.AreEqual(0, drawn.GetPixel(80, 80).A, "the EMF fallback (a blue box over everything) is not played");
        }

        [TestMethod]
        public void DualFile_WithARecordThatCannotBePlayed_FallsBackToTheEmfRecords()
        {
            var plus = new PlusBuilder()
                .Record(FillRects, 0x8000, SolidFill(Red, 10, 10, 40, 30))
                .Record(SetTsGraphics, 0, new byte[16]);
            byte[] file = Emf(plus, dual: true, fallback: emf => FallbackBox(emf, Color.FromArgb(255, 0, 0, 255), 0, 0, 100, 100));
            using var picture = new Picture(new MemoryStream(file));
            var result = MetafilePlayer.Play(picture, new MetafilePlaybackOptions());

            Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "EmfPlusFallbackToEmf"));
            using var drawn = Draw(file);
            Assert.IsTrue(Bluish(drawn.GetPixel(80, 80)));
        }

        [TestMethod]
        public void GetDc_LetsTheEmfRecordsThatFollowDraw()
        {
            var plus = new PlusBuilder().Record(GetDc, 0);
            byte[] file = Emf(plus, dual: true, fallback: emf => FallbackBox(emf, Color.FromArgb(255, 0, 0, 255), 10, 10, 50, 50));
            using var drawn = Draw(file);

            Assert.IsTrue(Bluish(drawn.GetPixel(30, 30)));
        }

        // ── damaged and hostile data ──

        [TestMethod]
        public void DamagedObject_IsReported_AndTheOtherRecordsAreStillPlayed()
        {
            var plus = new PlusBuilder()
                .Object(ObjPath, 2, new byte[] { 1, 0, 0, 0, 255, 255, 255, 127, 0, 0, 0, 0 }) // far more points than data
                .Record(FillRects, 0x8000, SolidFill(Red, 10, 10, 40, 30));
            byte[] file = Emf(plus, dual: false);
            using var picture = new Picture(new MemoryStream(file));
            var result = MetafilePlayer.Play(picture, new MetafilePlaybackOptions());

            Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "EmfPlusObjectDamaged"));
            using var drawn = Draw(file);
            Assert.IsTrue(Reddish(drawn.GetPixel(30, 25)));
        }

        [TestMethod]
        public void RectangleCountLargerThanTheData_DoesNotThrow()
        {
            var plus = new PlusBuilder()
                .Record(FillRects, 0x8000, Argb(Red), U32(0x7FFFFFFF), F32(10, 10, 40, 30))
                .Record(FillRects, 0x8000, SolidFill(Red, 60, 60, 30, 30));
            byte[] file = Emf(plus, dual: false);
            using var picture = new Picture(new MemoryStream(file));
            var result = MetafilePlayer.Play(picture, new MetafilePlaybackOptions());

            Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "EmfPlusRecordInvalid"));
            using var drawn = Draw(file);
            Assert.IsTrue(Reddish(drawn.GetPixel(75, 75)), "the next record is played");
        }

        [TestMethod]
        public void StringFormat_InTheShortFormOfOffice_IsReadWithItsAlignments()
        {
            byte[] data = U32(0xDBC01003).Concat(U32(0x1000)).Concat(new byte[20]).Concat(U32(1)).Concat(U32(2)).Concat(U32(3)).Concat(U32(0)).ToArray();
            var format = (DRIT.Drawing.Text.StringFormat)DRIT.Drawing.Rendering.EmfPlus.PlusObjects.Read(7, data, new DRIT.Drawing.Rendering.EmfPlus.PlusObjects.PlaybackLimits());

            Assert.AreEqual(DRIT.Drawing.Text.StringAlignment.Center, format.Alignment);
            Assert.AreEqual(DRIT.Drawing.Text.StringAlignment.Far, format.LineAlignment);
            Assert.AreEqual(DRIT.Drawing.Text.StringTrimming.EllipsisCharacter, format.Trimming);
        }

        [TestMethod]
        public void RecordingSurface_KeepsEmfPlusDrawingVector()
        {
            var plus = new PlusBuilder().Record(FillRects, 0x8000, SolidFill(Red, 10, 10, 40, 30));
            using var picture = new Picture(new MemoryStream(Emf(plus, dual: false)));
            var result = MetafilePlayer.Play(picture, new MetafilePlaybackOptions());

            Assert.IsTrue(result.Scene.Commands.Any(c => c is DRIT.Drawing.Vector.Commands.FillPathCommand));
            Assert.IsFalse(result.Scene.Commands.Any(c => c is DRIT.Drawing.Vector.Commands.DrawImageCommand));
        }
    }
}
