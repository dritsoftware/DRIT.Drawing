using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Picture = DRIT.Drawing.Imaging.Metafile;
using DRIT.Drawing.Vector;
using DRIT.Drawing.Vector.Commands;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DRIT.Drawing.Tests
{
    /// <summary>Plays small hand-built metafiles and checks what lands on the surface (pixels) or in the recorded scene (vectors).</summary>
    [TestClass]
    public class MetafilePlaybackTests
    {
        // ── WMF byte builder ──

        private sealed class WmfBuilder
        {
            private readonly MemoryStream _records = new MemoryStream();
            private readonly BinaryWriter _w;
            private int _largest;
            private int _count;
            public int ObjectCount;

            public WmfBuilder() { _w = new BinaryWriter(_records); }

            public WmfBuilder Record(ushort function, params short[] parameters)
            {
                int words = 3 + parameters.Length;
                _w.Write(words);
                _w.Write(function);
                foreach (short p in parameters) _w.Write(p);
                _largest = Math.Max(_largest, words);
                _count++;
                return this;
            }

            public WmfBuilder RecordBytes(ushort function, byte[] parameters)
            {
                if (parameters.Length % 2 != 0) Array.Resize(ref parameters, parameters.Length + 1);
                int words = 3 + parameters.Length / 2;
                _w.Write(words);
                _w.Write(function);
                _w.Write(parameters);
                _largest = Math.Max(_largest, words);
                _count++;
                return this;
            }

            public WmfBuilder WindowOrg(int x, int y) => Record(0x020B, (short)y, (short)x);
            public WmfBuilder WindowExt(int x, int y) => Record(0x020C, (short)y, (short)x);
            public WmfBuilder SolidBrush(Color c)
                => Record(0x02FC, 0 /* BS_SOLID */, (short)(c.R | (c.G << 8)), (short)c.B, 0);
            public WmfBuilder SolidPen(Color c, int width)
                => Record(0x02FA, 0 /* PS_SOLID */, (short)width, 0, (short)(c.R | (c.G << 8)), (short)c.B);
            public WmfBuilder NullPen() => Record(0x02FA, 5 /* PS_NULL */, 0, 0, 0, 0);
            public WmfBuilder Select(int index) => Record(0x012D, (short)index);
            public WmfBuilder Box(int l, int t, int r, int b) => Record(0x041B, (short)b, (short)r, (short)t, (short)l);
            public WmfBuilder LineTo(int x, int y) => Record(0x0213, (short)y, (short)x);
            public WmfBuilder MoveTo(int x, int y) => Record(0x0214, (short)y, (short)x);

            public byte[] ToBytes(Rectangle? placeable = null)
            {
                var all = new MemoryStream();
                var w = new BinaryWriter(all);
                if (placeable != null)
                {
                    Rectangle r = placeable.Value;
                    short l = (short)r.Left, t = (short)r.Top, rt = (short)r.Right, b = (short)r.Bottom;
                    w.Write(0x9AC6CDD7u);
                    w.Write((short)0);
                    w.Write(l); w.Write(t); w.Write(rt); w.Write(b);
                    w.Write((ushort)1440);
                    w.Write(0u);
                    ushort checksum = 0;
                    foreach (short v in new short[] { unchecked((short)0xCDD7), unchecked((short)0x9AC6), 0, l, t, rt, b, 1440, 0, 0 })
                        checksum ^= unchecked((ushort)v);
                    w.Write(checksum);
                }

                byte[] body = _records.ToArray();
                w.Write((ushort)1);          // memory metafile
                w.Write((ushort)9);          // header size in words
                w.Write((ushort)0x0300);
                w.Write(9 + (body.Length + 6) / 2);
                w.Write((ushort)Math.Max(1, ObjectCount));
                w.Write(_largest);
                w.Write((ushort)0);
                w.Write(body);
                w.Write(3); w.Write((ushort)0); // META_EOF
                return all.ToArray();
            }
        }

        // ── EMF byte builder ──

        private sealed class EmfBuilder
        {
            private readonly MemoryStream _body = new MemoryStream();
            private readonly BinaryWriter _w;
            private int _count = 1;

            public EmfBuilder() { _w = new BinaryWriter(_body); }

            public EmfBuilder Record(uint type, params int[] words)
            {
                _w.Write(type);
                _w.Write(8 + words.Length * 4);
                foreach (int v in words) _w.Write(v);
                _count++;
                return this;
            }

            public EmfBuilder Raw(uint type, byte[] payload)
            {
                Array.Resize(ref payload, (payload.Length + 3) & ~3);
                _w.Write(type);
                _w.Write(8 + payload.Length);
                _w.Write(payload);
                _count++;
                return this;
            }

            public EmfBuilder MapMode(int mode) => Record(17, mode);
            public EmfBuilder WindowExt(int x, int y) => Record(9, x, y);
            public EmfBuilder WindowOrg(int x, int y) => Record(10, x, y);
            public EmfBuilder ViewportExt(int x, int y) => Record(11, x, y);
            public EmfBuilder ViewportOrg(int x, int y) => Record(12, x, y);
            public EmfBuilder Brush(int handle, Color c) => Record(39, handle, 0, c.R | (c.G << 8) | (c.B << 16), 0);
            public EmfBuilder Select(uint handle) => Record(37, unchecked((int)handle));
            public EmfBuilder Box(int l, int t, int r, int b) => Record(43, l, t, r, b);
            public EmfBuilder Save() => Record(33);
            public EmfBuilder Restore() => Record(34, -1);
            public EmfBuilder World(float m11, float m12, float m21, float m22, float dx, float dy)
                => Raw(35, new[] { m11, m12, m21, m22, dx, dy }.SelectMany(BitConverter.GetBytes).ToArray());

            public const uint WhiteBrush = 0x80000000, BlackBrush = 0x80000004, NullBrush = 0x80000005, NullPen = 0x80000008;

            /// <param name="frameMm">The picture in millimetres.</param>
            /// <param name="devicePixels">The reference device: pixels across and down (it measures as many millimetres as the frame).</param>
            public byte[] ToBytes(int frameMmX, int frameMmY, int devicePixelsX, int devicePixelsY, int boundsRight = 1, int boundsBottom = 1)
            {
                Record(14, 0, 16, 20); // EMR_EOF: no palette entries, offset, size of the record
                var all = new MemoryStream();
                var w = new BinaryWriter(all);
                byte[] body = _body.ToArray();
                w.Write(1u); w.Write(88);
                w.Write(0); w.Write(0); w.Write(boundsRight); w.Write(boundsBottom);            // bounds (the ink: not the picture)
                w.Write(0); w.Write(0); w.Write(frameMmX * 100); w.Write(frameMmY * 100);        // frame, 0.01 mm
                w.Write(0x464D4520u); w.Write(0x00010000); w.Write(88 + body.Length); w.Write(_count);
                w.Write((ushort)1); w.Write((ushort)0); w.Write(0); w.Write(0); w.Write(0);
                w.Write(devicePixelsX); w.Write(devicePixelsY);                                  // device, pixels
                w.Write(frameMmX); w.Write(frameMmY);                                            // device, millimetres
                w.Write(body);
                return all.ToArray();
            }
        }

        private static Bitmap Draw(byte[] wmf, int width, int height)
        {
            using var picture = new Picture(new MemoryStream(wmf));
            var target = new Bitmap(width, height, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(target))
                g.DrawImage(picture, new RectangleF(0, 0, width, height));
            return target;
        }

        private static bool Reddish(Color c) => c.A > 200 && c.R > 200 && c.G < 60 && c.B < 60;

        [TestMethod]
        public void Wmf_ScaleViewportExt_TakesItsParametersInTheStoredOrder()
        {
            // the record holds yDenominator, yNumerator, xDenominator, xNumerator: half the width and the whole height
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(0, 0).WindowExt(100, 50).Record(0x0412, 1, 1, 2, 1)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(0, 0, 100, 50);
            using Bitmap drawn = Draw(b.ToBytes(), 200, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)), "the picture is shown in the left half");
            Assert.IsFalse(Reddish(drawn.GetPixel(150, 50)), "and not in the right one");
        }

        [TestMethod]
        public void Wmf_WithoutPlaceableHeader_TakesItsFrameFromTheWindow()
        {
            // window 0,0 .. 100,50; a red square over the left half
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(0, 0).WindowExt(100, 50)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(0, 0, 50, 50);
            byte[] bytes = b.ToBytes();

            using var picture = new Picture(new MemoryStream(bytes));
            Assert.AreEqual(100, picture.Width);
            Assert.AreEqual(50, picture.Height);

            using Bitmap drawn = Draw(bytes, 200, 100);
            Assert.IsTrue(Reddish(drawn.GetPixel(50, 50)), "left half is filled");
            Assert.AreEqual(0, drawn.GetPixel(150, 50).A, "right half is empty");
        }

        [TestMethod]
        public void Wmf_WindowOrigin_MovesTheLogicalCoordinates()
        {
            // window starts at 100,100; the square at logical 100..150 lands in the upper-left quarter of the picture
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(100, 100).WindowExt(100, 100)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(100, 100, 150, 150);
            byte[] bytes = b.ToBytes(new Rectangle(100, 100, 100, 100));

            using Bitmap drawn = Draw(bytes, 100, 100);
            Assert.IsTrue(Reddish(drawn.GetPixel(25, 25)));
            Assert.AreEqual(0, drawn.GetPixel(75, 75).A);
        }

        [TestMethod]
        public void Wmf_ObjectsSelectedAndDeleted_DrawWithTheCurrentOnes()
        {
            // the pen is deleted after the first line: the second line is drawn with the next object created into the free slot
            var b = new WmfBuilder { ObjectCount = 3 };
            b.WindowOrg(0, 0).WindowExt(100, 100)
             .SolidPen(Color.FromArgb(255, 0, 0, 255), 10).Select(0)
             .MoveTo(0, 25).LineTo(100, 25)
             .Record(0x01F0, 0) // META_DELETEOBJECT 0
             .SolidPen(Color.FromArgb(255, 0, 255, 0), 10).Select(0)
             .MoveTo(0, 75).LineTo(100, 75);
            using Bitmap drawn = Draw(b.ToBytes(new Rectangle(0, 0, 100, 100)), 100, 100);

            Color first = drawn.GetPixel(50, 25), second = drawn.GetPixel(50, 75);
            Assert.IsTrue(first.B > 200 && first.R < 60 && first.A > 200, "first line is blue: " + first);
            Assert.IsTrue(second.G > 200 && second.R < 60 && second.A > 200, "second line is green: " + second);
        }

        [TestMethod]
        public void Wmf_SavedAndRestoredState_BringsTheOldBrushBack()
        {
            var b = new WmfBuilder { ObjectCount = 3 };
            b.WindowOrg(0, 0).WindowExt(100, 100).NullPen().Select(0)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(1)
             .Record(0x001E)                           // META_SAVEDC
             .SolidBrush(Color.FromArgb(255, 0, 0, 255)).Select(2)
             .Box(0, 0, 50, 50)                  // blue
             .Record(0x0127, -1)                       // META_RESTOREDC
             .Box(50, 50, 100, 100);             // red again
            using Bitmap drawn = Draw(b.ToBytes(new Rectangle(0, 0, 100, 100)), 100, 100);

            Color blue = drawn.GetPixel(25, 25), red = drawn.GetPixel(75, 75);
            Assert.IsTrue(blue.B > 200 && blue.R < 60, "blue " + blue);
            Assert.IsTrue(Reddish(red), "red " + red);
        }

        [TestMethod]
        public void Wmf_Text_IsDrawnWithTheSelectedColor()
        {
            var b = new WmfBuilder { ObjectCount = 1 };
            b.WindowOrg(0, 0).WindowExt(200, 60)
             .Record(0x0209, 0xFF, 0)                  // META_SETTEXTCOLOR (low word then high word of the ColorRef): red
             .Record(0x0102, 1)                        // META_SETBKMODE transparent
             .RecordBytes(0x02FB, FontBody(40));       // META_CREATEFONTINDIRECT
            b.Select(0);
            byte[] text = Encoding.ASCII.GetBytes("MMMM");
            var body = new MemoryStream();
            var w = new BinaryWriter(body);
            w.Write((short)text.Length); w.Write(text);
            if (text.Length % 2 != 0) w.Write((byte)0);
            w.Write((short)50); w.Write((short)5);     // y, x
            b.RecordBytes(0x0521, body.ToArray());     // META_TEXTOUT
            using Bitmap drawn = Draw(b.ToBytes(new Rectangle(0, 0, 200, 60)), 200, 60);

            int red = 0;
            for (int y = 0; y < drawn.Height; y++)
                for (int x = 0; x < drawn.Width; x++)
                    if (drawn.GetPixel(x, y).A > 128 && drawn.GetPixel(x, y).R > 180 && drawn.GetPixel(x, y).G < 80) red++;
            Assert.IsTrue(red > 40, "text pixels: " + red);
        }

        private static byte[] FontBody(int height)
        {
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write((short)-height);                   // Height (negative = character height)
            w.Write((short)0); w.Write((short)0); w.Write((short)0);
            w.Write((short)400);                       // weight
            w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); // italic, underline, strikeout
            w.Write((byte)0);                          // charset
            w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
            byte[] face = Encoding.ASCII.GetBytes("Arial\0");
            w.Write(face);
            if (face.Length % 2 != 0) w.Write((byte)0);
            return m.ToArray();
        }

        [TestMethod]
        public void Wmf_DrawnOnARecordingSurface_StaysVector()
        {
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(0, 0).WindowExt(100, 100)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(10, 10, 60, 60);
            using var picture = new Picture(new MemoryStream(b.ToBytes(new Rectangle(0, 0, 100, 100))));

            var scene = new VectorScene { Width = 400, Height = 400 };
            using (var g = new RecordingGraphics(scene, 400, 400))
                g.DrawImage(picture, new RectangleF(100, 100, 200, 200));

            Assert.IsTrue(scene.Commands.Any(c => c is FillPathCommand), "a fill command is recorded");
            Assert.IsFalse(scene.Commands.Any(c => c is DrawImageCommand || c is DrawImageAffineCommand), "no raster image is recorded");
        }

        [TestMethod]
        public void Wmf_HugeFrame_IsNotRasterisedAtItsOwnSize()
        {
            // a frame of 30000 x 30000 units would need a 3.6 GB bitmap at its own size
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(0, 0).WindowExt(30000, 30000)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(0, 0, 15000, 30000);
            using Bitmap drawn = Draw(b.ToBytes(new Rectangle(0, 0, 30000, 30000)), 100, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 50)));
            Assert.AreEqual(0, drawn.GetPixel(75, 50).A);
        }

        [TestMethod]
        public void Wmf_DrawnIntoAPartOfTheSurface_LeavesTheRestAlone()
        {
            var b = new WmfBuilder { ObjectCount = 2 };
            b.WindowOrg(0, 0).WindowExt(100, 100)
             .SolidBrush(Color.FromArgb(255, 255, 0, 0)).Select(0).NullPen().Select(1)
             .Box(0, 0, 100, 100);
            using var picture = new Picture(new MemoryStream(b.ToBytes(new Rectangle(0, 0, 100, 100))));

            using var target = new Bitmap(100, 100, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(target))
            {
                g.Clear(Color.FromArgb(255, 0, 255, 0));
                g.DrawImage(picture, new RectangleF(20, 20, 40, 40));
            }

            Assert.IsTrue(Reddish(target.GetPixel(40, 40)));
            Color outside = target.GetPixel(80, 80);
            Assert.IsTrue(outside.G > 200 && outside.R < 60, "outside stays green: " + outside);
        }

        // ── EMF ──

        private static Bitmap DrawEmf(byte[] emf, int width, int height)
        {
            using var picture = new Picture(new MemoryStream(emf));
            var target = new Bitmap(width, height, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(target))
                g.DrawImage(picture, new RectangleF(0, 0, width, height));
            return target;
        }

        private static readonly Color Red = Color.FromArgb(255, 255, 0, 0);

        [TestMethod]
        public void Emf_AnisotropicWindowAndViewport_ScaleTheLogicalUnits()
        {
            var b = new EmfBuilder();
            b.MapMode(8).WindowExt(10, 10).ViewportExt(100, 100)
             .Brush(1, Red).Select(1).Select(EmfBuilder.NullPen)
             .Box(0, 0, 5, 10);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 50)));
            Assert.AreEqual(0, drawn.GetPixel(75, 50).A);
        }

        [TestMethod]
        public void Emf_FixedMapMode_MeasuresInMillimetresOfTheReferenceDevice()
        {
            // MM_LOMETRIC: 0.1 mm a unit, y up; the device has one pixel per millimetre: 500 units are 50 pixels
            var b = new EmfBuilder();
            b.MapMode(2)
             .Brush(1, Red).Select(1).Select(EmfBuilder.NullPen)
             .Box(0, 0, 500, -1000);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 50)), "the left half is filled");
            Assert.AreEqual(0, drawn.GetPixel(75, 50).A);
        }

        [TestMethod]
        public void Emf_WindowOrigin_MovesTheLogicalCoordinates()
        {
            var b = new EmfBuilder();
            b.WindowOrg(50, 50)
             .Brush(1, Red).Select(1).Select(EmfBuilder.NullPen)
             .Box(50, 50, 75, 75);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(10, 10)));
            Assert.AreEqual(0, drawn.GetPixel(60, 60).A);
        }

        [TestMethod]
        public void Emf_RestoredDeviceContext_BringsTheEarlierBrushBack()
        {
            var b = new EmfBuilder();
            b.Select(EmfBuilder.NullPen)
             .Brush(1, Red).Select(1)
             .Save()
             .Brush(2, Color.FromArgb(255, 0, 0, 255)).Select(2)
             .Box(0, 0, 50, 50)
             .Restore()
             .Box(50, 50, 100, 100);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Color blue = drawn.GetPixel(25, 25);
            Assert.IsTrue(blue.B > 200 && blue.R < 60, "blue " + blue);
            Assert.IsTrue(Reddish(drawn.GetPixel(75, 75)), "red again");
        }

        [TestMethod]
        public void Emf_StockObjects_AreSelectable()
        {
            var b = new EmfBuilder();
            b.Select(EmfBuilder.NullPen).Select(EmfBuilder.BlackBrush).Box(0, 0, 100, 100);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Color c = drawn.GetPixel(50, 50);
            Assert.IsTrue(c.A > 200 && c.R < 30 && c.G < 30 && c.B < 30, "black " + c);
        }

        [TestMethod]
        public void Emf_WorldTransform_ScalesWhatFollows()
        {
            var b = new EmfBuilder();
            b.World(0.5f, 0, 0, 0.5f, 0, 0)
             .Brush(1, Red).Select(1).Select(EmfBuilder.NullPen)
             .Box(0, 0, 100, 100);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 100, 100, 100), 100, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(25, 25)));
            Assert.AreEqual(0, drawn.GetPixel(75, 75).A);
        }

        [TestMethod]
        public void Emf_PictureIsTheFrameOfTheHeader_NotTheBoundsOfTheInk()
        {
            // the bounds say that ink is only in the upper-left corner, the frame is 100 x 50 mm: the whole frame is shown
            var b = new EmfBuilder();
            b.Brush(1, Red).Select(1).Select(EmfBuilder.NullPen).Box(0, 0, 100, 50);
            using Bitmap drawn = DrawEmf(b.ToBytes(100, 50, 100, 50, boundsRight: 10, boundsBottom: 10), 200, 100);

            Assert.IsTrue(Reddish(drawn.GetPixel(10, 10)));
            Assert.IsTrue(Reddish(drawn.GetPixel(190, 90)), "the far corner is inside the picture");
        }

        [TestMethod]
        public void Emf_DrawnOnARecordingSurface_StaysVector()
        {
            var b = new EmfBuilder();
            b.Brush(1, Red).Select(1).Select(EmfBuilder.NullPen).Box(10, 10, 60, 60);
            using var picture = new Picture(new MemoryStream(b.ToBytes(100, 100, 100, 100)));

            var scene = new VectorScene { Width = 400, Height = 400 };
            using (var g = new RecordingGraphics(scene, 400, 400))
                g.DrawImage(picture, new RectangleF(100, 100, 200, 200));

            Assert.IsTrue(scene.Commands.Any(c => c is FillPathCommand), "a fill command is recorded");
            Assert.IsFalse(scene.Commands.Any(c => c is DrawImageCommand || c is DrawImageAffineCommand), "no raster image is recorded");
        }

        // ── the public player ──

        private static byte[] LineWmf(int penWidth, Rectangle? placeable, int windowX = 100, int windowY = 100)
        {
            var b = new WmfBuilder { ObjectCount = 1 };
            b.WindowOrg(0, 0).WindowExt(windowX, windowY).SolidPen(Color.FromArgb(255, 0, 0, 255), penWidth).Select(0).MoveTo(0, 50).LineTo(windowX, 50);
            return b.ToBytes(placeable);
        }

        private static float StrokeWidthOf(MetafilePlaybackResult result)
            => result.Scene.Commands.OfType<DrawPathCommand>().First().Pen.Width;

        [TestMethod]
        public void Player_TakesTheNativeSizeFromThePlaceableBoxAndItsUnitsPerInch()
        {
            // the builder writes 1440 units to the inch: a box of 1440 units is one inch, 96 pixels
            var result = MetafilePlayer.Play(LineWmf(1, new Rectangle(0, 0, 1440, 720), 1440, 720));

            Assert.AreEqual(96f, result.NativeSize.Width, 0.01f);
            Assert.AreEqual(48f, result.NativeSize.Height, 0.01f);
            Assert.AreEqual(96, result.Scene.Width);
            Assert.AreEqual(48, result.Scene.Height);
        }

        [TestMethod]
        public void Player_ScalesToTheTargetSizeAndKeepsTheAspectWhenOnlyOneSideIsGiven()
        {
            var result = MetafilePlayer.Play(LineWmf(1, new Rectangle(0, 0, 1440, 720), 1440, 720), new MetafilePlaybackOptions { TargetWidth = 400 });

            Assert.AreEqual(400, result.Scene.Width);
            Assert.AreEqual(200, result.Scene.Height);
        }

        [TestMethod]
        public void Player_GdiProfile_DrawsAPenOfNoWidthOnePixelWide()
        {
            var result = MetafilePlayer.Play(LineWmf(0, new Rectangle(0, 0, 100, 100)), new MetafilePlaybackOptions { TargetWidth = 400, TargetHeight = 400 });

            Assert.AreEqual(1f, StrokeWidthOf(result), 0.001f);
        }

        [TestMethod]
        public void Player_OfficeProfile_RaisesAPenOfNoWidthTo014PointOfThePictureAtItsOwnSize()
        {
            // the picture is 100 units at 1440 to the inch (6.67 px) shown at 400 px: a scale of 60; 0.14 pt is 0.1867 px at its own size
            var result = MetafilePlayer.Play(LineWmf(0, new Rectangle(0, 0, 100, 100)),
                new MetafilePlaybackOptions { Profile = MetafilePlaybackProfile.Office, TargetWidth = 400, TargetHeight = 400 });

            Assert.AreEqual(0.14 * 96 / 72 * 60, StrokeWidthOf(result), 0.01);
        }

        [TestMethod]
        public void Player_OfficeProfile_DrawsAPenOfOneUnitAsWideAsItsUnit_WhereGdiDrawsOnePixel()
        {
            // 100 units (a headerless metafile: pixels, 75 pt) shown at 400 px: a unit is 4 px, well above the hairline
            var bytes = LineWmf(1, null);

            var gdi = MetafilePlayer.Play(bytes, new MetafilePlaybackOptions { TargetWidth = 400, TargetHeight = 400 });
            var office = MetafilePlayer.Play(bytes, new MetafilePlaybackOptions { Profile = MetafilePlaybackProfile.Office, TargetWidth = 400, TargetHeight = 400 });

            Assert.AreEqual(1f, StrokeWidthOf(gdi), 0.001f, "GDI draws a pen of one unit cosmetic");
            Assert.AreEqual(4f, StrokeWidthOf(office), 0.01f);
        }

        [TestMethod]
        public void Player_HairlineWidthOption_OverridesTheProfile()
        {
            var result = MetafilePlayer.Play(LineWmf(0, new Rectangle(0, 0, 100, 100)), new MetafilePlaybackOptions { HairlineWidth = 0.5 });

            Assert.AreEqual(0.5f, StrokeWidthOf(result), 0.001f);
        }

        [TestMethod]
        public void Player_OfficeProfile_IgnoresAPlaceholderPlaceableHeader()
        {
            // a box of one unit at 1440 to the inch: the records state a window of 200 x 100
            byte[] bytes = LineWmf(1, new Rectangle(0, 0, 1, 1), 200, 100);

            var gdi = MetafilePlayer.Play(bytes);
            var office = MetafilePlayer.Play(bytes, new MetafilePlaybackOptions { Profile = MetafilePlaybackProfile.Office });

            Assert.IsTrue(gdi.Scene.Width <= 2, "GDI takes the header at its word");
            Assert.AreEqual(200, office.Scene.Width);
            Assert.AreEqual(100, office.Scene.Height);
        }

        [TestMethod]
        public void Player_ReportsWhatItCouldNotPlay()
        {
            var b = new WmfBuilder { ObjectCount = 1 };
            b.WindowOrg(0, 0).WindowExt(100, 100).Record(0x0419, 0, 0, 10, 10); // META_FLOODFILL
            var result = MetafilePlayer.Play(b.ToBytes(new Rectangle(0, 0, 100, 100)));

            Assert.AreEqual(1, result.Diagnostics.Count);
            Assert.AreEqual("FloodFillNotPlayed", result.Diagnostics[0].Code);
            Assert.AreEqual(1, result.Diagnostics[0].Count);
            Assert.IsFalse(string.IsNullOrEmpty(result.Diagnostics[0].Description));
        }

        [TestMethod]
        public void Player_StopsAtTheRecordLimit_AndSaysSo()
        {
            var b = new WmfBuilder { ObjectCount = 1 };
            b.WindowOrg(0, 0).WindowExt(100, 100);
            for (int i = 0; i < 20; i++) b.MoveTo(i, i);
            var result = MetafilePlayer.Play(b.ToBytes(new Rectangle(0, 0, 100, 100)), new MetafilePlaybackOptions { Limits = new MetafilePlaybackLimits { MaxRecords = 5 } });

            Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "RecordLimitReached"));
        }

        [TestMethod]
        public void Player_RefusesInputOverTheByteLimit_AndBytesThatAreNoMetafile()
        {
            byte[] bytes = LineWmf(1, new Rectangle(0, 0, 100, 100));
            Assert.ThrowsException<InvalidDataException>(() => MetafilePlayer.Play(bytes, new MetafilePlaybackOptions { Limits = new MetafilePlaybackLimits { MaxInputBytes = 10 } }));
            Assert.ThrowsException<InvalidDataException>(() => MetafilePlayer.Play(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }));
        }

        [TestMethod, Timeout(20000)]
        public void Player_EndsAtARecordOfNoSize_InsteadOfLoopingOnIt()
        {
            // the zero padding that some producers write after the end record reads as a record of size 0
            byte[] bytes = LineWmf(1, new Rectangle(0, 0, 100, 100));
            byte[] padded = new byte[bytes.Length + 6];
            Array.Copy(bytes, padded, bytes.Length);
            var result = MetafilePlayer.Play(padded);

            Assert.IsTrue(result.Scene.Commands.Any(c => c is DrawPathCommand));
        }

        [TestMethod]
        public void Player_PlaysAnEmfAtItsFrameSize()
        {
            var b = new EmfBuilder();
            b.Brush(1, Red).Select(1).Select(EmfBuilder.NullPen).Box(0, 0, 50, 50);
            var result = MetafilePlayer.Play(b.ToBytes(100, 50, 100, 50));

            Assert.AreEqual(100 / 25.4 * 96, result.NativeSize.Width, 0.5);
            Assert.AreEqual(50 / 25.4 * 96, result.NativeSize.Height, 0.5);
            Assert.IsTrue(result.Scene.Commands.Any(c => c is FillPathCommand));
        }

        [TestMethod]
        [DataRow(DRIT.Drawing.Drawing2D.HatchStyle.ForwardDiagonal)]
        [DataRow(DRIT.Drawing.Drawing2D.HatchStyle.BackwardDiagonal)]
        public void HatchRectangleWrittenAsEmf_IsPlayedWithTheSamePixelsAsItWasDrawn(DRIT.Drawing.Drawing2D.HatchStyle style)
        {
            // the pattern that is written for a hatch is a bitmap whose first row is the bottom one: the diagonals are not mirrored
            using var direct = new Bitmap(64, 64, DRIT.Drawing.Enums.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(direct))
            using (var hatch = new DRIT.Drawing.Drawing2D.HatchBrush(style, Color.Black, Color.White))
            {
                g.Clear(Color.White);
                g.FillRectangle(hatch, 0, 0, 64, 64);
            }

            using var image = new SvgImage(64, 64, 96f, 96f);
            using (Graphics g = image.CreateGraphics())
            using (var hatch = new DRIT.Drawing.Drawing2D.HatchBrush(style, Color.Black, Color.White))
            {
                g.Clear(Color.White);
                g.FillRectangle(hatch, 0, 0, 64, 64);
            }

            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Emf);
            using Bitmap played = Draw(stream.ToArray(), 64, 64);

            // the lines of the played hatch lie on the lines of the drawn one, not on the mirror image of them
            int drawnDark = 0, drawnDarkAndPlayedDark = 0, drawnLight = 0, drawnLightAndPlayedDark = 0;
            for (int y = 8; y < 56; y++)
                for (int x = 8; x < 56; x++)
                {
                    int was = direct.GetPixel(x, y).R;
                    bool shown = played.GetPixel(x, y).R < 235;
                    if (was < 128) { drawnDark++; if (shown) drawnDarkAndPlayedDark++; }
                    else if (was > 250) { drawnLight++; if (shown) drawnLightAndPlayedDark++; }
                }

            Assert.IsTrue(drawnDarkAndPlayedDark > drawnDark * 0.8, $"{drawnDarkAndPlayedDark} of {drawnDark} pixels of the lines are on lines");
            Assert.IsTrue(drawnLightAndPlayedDark < drawnLight * 0.35, $"{drawnLightAndPlayedDark} of {drawnLight} pixels between the lines are on lines");
        }
    }
}
