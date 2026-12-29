using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using DRIT.Drawing.Pens;
using DRIT.Drawing.Vector.Emf;

namespace DRIT.Drawing.Tests.Vector
{
    /// <summary>
    /// The classic EMF that a scene is written as, checked record by record (what a metafile consumer such as GDI or GDI+ plays), and drawn again by the player of the library: clips
    /// that are paths, images with alpha, the ends and joins of pens, the fill rule of a stroke's outline, the objects that a restored device context has selected, and the framing of EMF+ records.
    /// </summary>
    [TestClass]
    public class EmfWriterFixesTests
    {
        private const uint EmrSetPolyFillMode = 19;
        private const uint EmrSaveDc = 33;
        private const uint EmrSetWorldTransform = 35;
        private const uint EmrRestoreDc = 34;
        private const uint EmrSelectObject = 37;
        private const uint EmrCreatePen = 38;
        private const uint EmrCreateBrushIndirect = 39;
        private const uint EmrComment = 70;
        private const uint EmrStretchDibits = 81;
        private const uint EmrExtCreatePen = 95;
        private const uint EmrPolyPolygon16 = 91;
        private const uint EmrSelectClipPath = 67;
        private const uint EmrExtSelectClipRgn = 75;
        private const uint EmrAlphaBlend = 114;

        private sealed record Rec(uint Type, int Offset, int Size);

        private static byte[] Emf(Action<Graphics> draw, EmfOutputMode mode = EmfOutputMode.Classic, int size = 100)
        {
            using var image = new SvgImage(size, size) { EmfOutputMode = mode };
            using (var g = image.CreateGraphics())
            {
                g.Clear(Color.White);
                draw(g);
            }

            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Emf);
            return stream.ToArray();
        }

        private static List<Rec> Records(byte[] emf)
        {
            var list = new List<Rec>();
            for (var pos = 0; pos + 8 <= emf.Length;)
            {
                var type = BitConverter.ToUInt32(emf, pos);
                var size = (int)BitConverter.ToUInt32(emf, pos + 4);
                list.Add(new Rec(type, pos, size));
                if (size < 8 || type == 14) break;
                pos += size;
            }

            return list;
        }

        private static uint U(byte[] emf, Rec r, int at) => BitConverter.ToUInt32(emf, r.Offset + at);

        private static Bitmap Play(byte[] emf, int size = 100)
        {
            using var stream = new MemoryStream(emf);
            using var metafile = new DRIT.Drawing.Imaging.Metafile(stream);
            var bitmap = new Bitmap(size, size);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.White);
            g.DrawImage(metafile, new RectangleF(0, 0, size, size));
            return bitmap;
        }

        private static GraphicsPath Diamond(float cx, float cy, float r)
        {
            var path = new GraphicsPath(FillMode.Alternate);
            path.AddPolygon(new[] { new PointF(cx, cy - r), new PointF(cx + r, cy), new PointF(cx, cy + r), new PointF(cx - r, cy) });
            return path;
        }

        // ---- clips ----------------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void APathClip_IsAClipPath_WrittenWithTheIdentityWorldTransform()
        {
            var emf = Emf(g =>
            {
                g.TranslateTransform(10, 0);
                using var path = Diamond(50, 50, 30);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var records = Records(emf);
            var clip = records.FindIndex(r => r.Type == EmrSelectClipPath);
            Assert.IsTrue(clip > 0, "EMR_SELECTCLIPPATH");
            Assert.AreEqual(5u, U(emf, records[clip], 8), "RGN_COPY: the clip replaces the clip");
            // the world transform: the translation, then the identity around the clip (a path in a bracket is made device points by the world transform of the moment), then the translation again
            var transforms = records.Where(r => r.Type == EmrSetWorldTransform).ToList();
            Assert.IsTrue(transforms.Any(t => records.IndexOf(t) < clip && BitConverter.ToSingle(emf, t.Offset + 24) == 0f && BitConverter.ToSingle(emf, t.Offset + 8) == 1f), "the identity before");
            Assert.IsTrue(transforms.Any(t => records.IndexOf(t) > clip && BitConverter.ToSingle(emf, t.Offset + 24) == 10f), "the translation again after");
        }

        [TestMethod]
        public void AClipInsideAClip_IsACopyThenAnIntersection()
        {
            var emf = Emf(g =>
            {
                g.SetClip(new RectangleF(10, 10, 80, 80), CombineMode.Replace);
                using var path = Diamond(50, 50, 45);
                g.SetClip(path, CombineMode.Intersect);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            var modes = Records(emf).Where(r => r.Type == EmfExtSelectOrPath(r)).Select(r => (r.Type, Mode: U(emf, r, r.Type == EmrSelectClipPath ? 8 : 12))).ToList();
            // every change of the clip writes the whole of it again: the last two records are the second clip
            CollectionAssert.AreEqual(new[] { 5u, 1u }, modes.Skip(modes.Count - 2).Select(m => m.Mode).ToArray(), "RGN_COPY then RGN_AND, was " + string.Join(",", modes.Select(m => m.Type + ":" + m.Mode)));
        }

        private static uint EmfExtSelectOrPath(Rec r) => r.Type == EmrSelectClipPath || r.Type == EmrExtSelectClipRgn ? r.Type : 0;

        [TestMethod]
        public void AnInfiniteClip_IsTheDefaultClip()
        {
            var emf = Emf(g =>
            {
                g.SetClip(new RectangleF(10, 10, 20, 20), CombineMode.Replace);
                using var everything = new Region();
                g.SetClip(everything, CombineMode.Replace);
            });

            var reset = Records(emf).Last(r => r.Type == EmrExtSelectClipRgn);
            Assert.AreEqual(0u, U(emf, reset, 8), "no region data");
            Assert.AreEqual(5u, U(emf, reset, 12), "RGN_COPY without a region is the default clip");
        }

        [TestMethod]
        public void APathClip_ClipsWhatThePlayerDraws()
        {
            var emf = Emf(g =>
            {
                using var path = Diamond(50, 50, 30);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            using var bitmap = Play(emf);

            Assert.AreEqual(255, bitmap.GetPixel(50, 50).R);
            Assert.AreEqual(0, bitmap.GetPixel(50, 50).G, "inside the diamond it is red");
            Assert.AreEqual(255, bitmap.GetPixel(10, 10).G, "outside the diamond the page is white");
        }

        [TestMethod]
        public void TwoClips_AreTheirIntersectionWhenPlayed()
        {
            var emf = Emf(g =>
            {
                using var left = new GraphicsPath(FillMode.Alternate);
                left.AddPolygon(new[] { new PointF(0, 0), new PointF(60, 0), new PointF(60, 100), new PointF(0, 100) });
                using var right = new GraphicsPath(FillMode.Alternate);
                right.AddPolygon(new[] { new PointF(40, 0), new PointF(100, 0), new PointF(100, 100), new PointF(40, 100) });
                g.SetClip(left, CombineMode.Replace);
                g.SetClip(right, CombineMode.Intersect);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            });

            using var bitmap = Play(emf);

            Assert.AreEqual(255, bitmap.GetPixel(20, 50).G, "only in the first");
            Assert.AreEqual(0, bitmap.GetPixel(50, 50).G, "in both");
            Assert.AreEqual(255, bitmap.GetPixel(80, 50).G, "only in the second");
        }

        // ---- images ---------------------------------------------------------------------------------------------------------------

        private static Bitmap HalfTransparent()
        {
            var bitmap = new Bitmap(10, 10);
            for (var y = 0; y < 10; y++)
            {
                for (var x = 0; x < 10; x++)
                {
                    bitmap.SetPixel(x, y, x < 5 ? Color.FromArgb(255, 255, 0, 0) : Color.FromArgb(0, 0, 0, 255));
                }
            }

            return bitmap;
        }

        [TestMethod]
        public void AnImageWithAlpha_IsAnAlphaBlend_AndAnOpaqueOneACopy()
        {
            using var translucent = HalfTransparent();
            using var opaque = new Bitmap(10, 10);
            using (var g = Graphics.FromImage(opaque)) g.Clear(Color.Red);

            var withAlpha = Records(Emf(g => g.DrawImage(translucent, new RectangleF(10, 10, 50, 50))));
            var without = Records(Emf(g => g.DrawImage(opaque, new RectangleF(10, 10, 50, 50))));

            Assert.AreEqual(1, withAlpha.Count(r => r.Type == EmrAlphaBlend));
            Assert.AreEqual(0, withAlpha.Count(r => r.Type == EmrStretchDibits));
            Assert.AreEqual(0, without.Count(r => r.Type == EmrAlphaBlend));
            Assert.AreEqual(1, without.Count(r => r.Type == EmrStretchDibits));
        }

        [TestMethod]
        public void AnAlphaBlend_HasTheIdentityAsItsSourceTransform_AndPerPixelAlpha()
        {
            using var translucent = HalfTransparent();
            var emf = Emf(g => g.DrawImage(translucent, new RectangleF(10, 10, 50, 50)));

            var blend = Records(emf).Single(r => r.Type == EmrAlphaBlend);
            Assert.AreEqual(1f, BitConverter.ToSingle(emf, blend.Offset + 8 + 16 + 16 + 4 + 8), "M11 of XformSrc: a zero transform draws nothing");
            Assert.AreEqual(0x01FF0000u, U(emf, blend, 8 + 16 + 16), "AC_SRC_OVER, constant alpha 255, AC_SRC_ALPHA");
        }

        [TestMethod]
        public void AnImageWithAlpha_LetsThePageShowThroughWhenPlayed()
        {
            using var translucent = HalfTransparent();
            var emf = Emf(g =>
            {
                g.Clear(Color.FromArgb(255, 200, 220, 255));
                g.DrawImage(translucent, new RectangleF(10, 10, 80, 80));
            });

            using var bitmap = Play(emf);

            Assert.AreEqual(255, bitmap.GetPixel(25, 50).R);
            Assert.AreEqual(0, bitmap.GetPixel(25, 50).G, "the opaque half is red");
            Assert.AreEqual(220, bitmap.GetPixel(75, 50).G, 3, "the transparent half is what is below");
        }

        // ---- pens -----------------------------------------------------------------------------------------------------------------

        [TestMethod]
        public void AWidePenWithFlatEnds_IsAGeometricPenWithFlatEnds()
        {
            var emf = Emf(g =>
            {
                using var pen = new Pen(Color.Black, 10) { StartCap = LineCap.Flat, EndCap = LineCap.Flat };
                g.DrawLine(pen, 20, 50, 80, 50);
            });

            var records = Records(emf);
            var pen = records.Single(r => r.Type == EmrExtCreatePen);
            var style = U(emf, pen, 8 + 20);
            Assert.AreEqual(0x10000u, style & 0x10000, "a geometric pen");
            Assert.AreEqual(0x200u, style & 0xF00, "flat ends: CreatePen would have made round ones");
            Assert.AreEqual(0, records.Count(r => r.Type == EmrCreatePen));
        }

        [TestMethod]
        public void AFlatEndedLine_IsFlatWhenPlayed()
        {
            var emf = Emf(g =>
            {
                using var pen = new Pen(Color.Black, 10) { StartCap = LineCap.Flat, EndCap = LineCap.Flat };
                g.DrawLine(pen, 20, 50, 80, 50);
            });

            using var bitmap = Play(emf);

            Assert.AreEqual(0, bitmap.GetPixel(25, 50).R);
            Assert.AreEqual(255, bitmap.GetPixel(17, 50).R, "left of the start there is nothing: a round end would reach to x = 15");
            Assert.AreEqual(255, bitmap.GetPixel(83, 50).R);
        }

        [TestMethod]
        public void ADashedPen_HasTheEndsOfItsDashCap()
        {
            var flat = Emf(g =>
            {
                using var pen = new Pen(Color.Black, 6) { DashPattern = new[] { 2f, 1f }, DashCap = DashCap.Flat };
                g.DrawLine(pen, 10, 50, 90, 50);
            });
            var round = Emf(g =>
            {
                using var pen = new Pen(Color.Black, 6) { DashPattern = new[] { 2f, 1f }, DashCap = DashCap.Round };
                g.DrawLine(pen, 10, 50, 90, 50);
            });

            Assert.AreEqual(0x200u, U(flat, Records(flat).Single(r => r.Type == EmrExtCreatePen), 8 + 20) & 0xF00);
            Assert.AreEqual(0u, U(round, Records(round).Single(r => r.Type == EmrExtCreatePen), 8 + 20) & 0xF00, "round ends");
        }

        [TestMethod]
        public void AHairline_IsAPlainPen()
        {
            var records = Records(Emf(g =>
            {
                using var pen = new Pen(Color.Black, 1);
                g.DrawLine(pen, 10, 10, 90, 90);
            }));

            Assert.AreEqual(1, records.Count(r => r.Type == EmrCreatePen));
            Assert.AreEqual(0, records.Count(r => r.Type == EmrExtCreatePen));
        }

        [TestMethod]
        public void TheOutlineOfARoundEndedStroke_IsFilledWithTheWindingRule_ThenTheRuleIsAlternateAgain()
        {
            var emf = Emf(g =>
            {
                using var pen = new Pen(Color.Black, 12) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, 20, 50, 80, 50);
            });
            var records = Records(emf);

            var fill = records.FindIndex(r => r.Type == EmrPolyPolygon16);
            Assert.IsTrue(fill > 0);
            var before = records.Take(fill).Last(r => r.Type == EmrSetPolyFillMode);
            Assert.AreEqual(2u, U(emf, before, 8), "WINDING");
            var after = records.Skip(fill).First(r => r.Type == EmrSetPolyFillMode);
            Assert.AreEqual(1u, U(emf, after, 8), "ALTERNATE");
        }

        // ---- the objects a restored device context has selected --------------------------------------------------------------------

        [TestMethod]
        public void AfterARestore_TheBrushIsSelectedAgain()
        {
            var emf = Emf(g =>
            {
                for (var i = 0; i < 3; i++)
                {
                    var state = g.Save();
                    g.FillRectangle(new SolidBrush(Color.Black), 10 + i * 30, 10, 20, 20);
                    g.Restore(state);
                }
            });

            var records = Records(emf);
            var brush = records.First(r => r.Type == EmrCreateBrushIndirect && U(emf, r, 12) == 0 && U(emf, r, 16) == 0);
            var handle = U(emf, brush, 8);
            Assert.AreEqual(3, records.Count(r => r.Type == EmrSelectObject && U(emf, r, 8) == handle), "RestoreDC gives the device context its old brush back: each fill must select it again");
        }

        [TestMethod]
        public void AfterARestore_ASecondFillOfTheSameColour_IsNotDrawnWithTheDefaultBrush()
        {
            var emf = Emf(g =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var state = g.Save();
                    g.FillRectangle(new SolidBrush(Color.Black), 10 + i * 50, 10, 30, 30);
                    g.Restore(state);
                }
            });

            using var bitmap = Play(emf);

            Assert.AreEqual(0, bitmap.GetPixel(20, 20).R);
            Assert.AreEqual(0, bitmap.GetPixel(70, 20).R);
        }

        // ---- EMF+ ------------------------------------------------------------------------------------------------------------------

        // the EMF+ records of a metafile as (type, flags, size, data size, payload)
        private static List<(ushort Type, ushort Flags, uint Size, uint DataSize, byte[] Payload)> Plus(byte[] emf)
        {
            var list = new List<(ushort, ushort, uint, uint, byte[])>();
            foreach (var r in Records(emf).Where(r => r.Type == EmrComment && BitConverter.ToUInt32(emf, r.Offset + 12) == 0x2B464D45))
            {
                var pos = r.Offset + 16;
                var end = r.Offset + r.Size;
                while (pos + 12 <= end)
                {
                    var type = BitConverter.ToUInt16(emf, pos);
                    var flags = BitConverter.ToUInt16(emf, pos + 2);
                    var size = BitConverter.ToUInt32(emf, pos + 4);
                    var dataSize = BitConverter.ToUInt32(emf, pos + 8);
                    var payload = emf.Skip(pos + 12).Take((int)dataSize).ToArray();
                    list.Add((type, flags, size, dataSize, payload));
                    if (size < 12) break;
                    pos += (int)size;
                }
            }

            return list;
        }

        [TestMethod]
        public void EveryEmfPlusRecord_HasADataSizeThatIsTheSizeLessTheHeader()
        {
            using var image = HalfTransparent();
            var emf = Emf(g =>
            {
                g.DrawImage(image, new RectangleF(10, 10, 50, 50)); // a PNG of a length that is not a multiple of four
                using var path = Diamond(50, 50, 30);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            }, EmfOutputMode.EmfPlusDual);

            var records = Plus(emf);
            Assert.IsTrue(records.Count > 5);
            foreach (var record in records)
            {
                Assert.AreEqual(record.Size - 12, record.DataSize, "type 0x" + record.Type.ToString("X") + ": GDI+ stops reading the metafile at a record whose DataSize is not the padded size");
                Assert.AreEqual(0u, record.Size % 4);
            }
        }

        [TestMethod]
        public void ARegionOfAPath_HasTheLengthOfThePathInItsNode()
        {
            var emf = Emf(g =>
            {
                using var path = Diamond(50, 50, 30);
                using var region = new Region(path);
                g.SetClip(region, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            }, EmfOutputMode.EmfPlusDual);

            var region = Plus(emf).Single(r => r.Type == 0x4008 && (r.Flags & 0x7F00) == 0x0400).Payload;
            Assert.AreEqual(0u, BitConverter.ToUInt32(region, 4), "no nodes below the first");
            Assert.AreEqual(0x10000001u, BitConverter.ToUInt32(region, 8), "a path");
            Assert.AreEqual((uint)(region.Length - 16), BitConverter.ToUInt32(region, 12), "RegionNodePathLength: the size of the path that follows");
        }

        [TestMethod]
        public void ARegionOfTwoNodes_CountsItsNodes()
        {
            var emf = Emf(g =>
            {
                using var region = new Region(new RectangleF(10, 10, 50, 50));
                region.Union(new RectangleF(40, 40, 50, 50));
                g.SetClip(region, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 100, 100);
            }, EmfOutputMode.EmfPlusDual);

            var region = Plus(emf).Single(r => r.Type == 0x4008 && (r.Flags & 0x7F00) == 0x0400).Payload;
            Assert.AreEqual(2u, BitConverter.ToUInt32(region, 4), "an operation and two rectangles: two nodes below the first");
        }

        // ---- a plain dual metafile: what GDI+ plays is the EMF+ copy ------------------------------------------------------------

        private const ushort PlusObject = 0x4008;
        private const ushort PlusFillPath = 0x4014;
        private const ushort PlusGetDc = 0x4004;
        private const ushort PlusSetWorldTransform = 0x402A;
        private const ushort PlusResetWorldTransform = 0x402B;
        private const ushort PlusSetClipRegion = 0x4034;

        private static int ObjectKind(ushort flags) => (flags >> 8) & 0x7F;

        [TestMethod]
        public void ADualMetafile_HasNoGetDcRecords_ThatWouldMakeGdiPlusPlayTheClassicCopyToo()
        {
            var emf = Emf(g =>
            {
                g.FillRectangle(new SolidBrush(Color.Red), 10, 10, 50, 50);
                using var path = Diamond(50, 50, 30);
                g.FillPath(new SolidBrush(Color.Blue), path);
            }, EmfOutputMode.EmfPlusDual);

            var records = Plus(emf);
            Assert.IsTrue(records.Any(r => r.Type == PlusFillPath));
            Assert.IsFalse(records.Any(r => r.Type == PlusGetDc));
        }

        [TestMethod]
        public void AFilledPath_NamesThePathInTheFlagsAndTheBrushInTheData()
        {
            var emf = Emf(g =>
            {
                using var path = Diamond(50, 50, 30);
                g.FillPath(new SolidBrush(Color.Blue), path);
            }, EmfOutputMode.EmfPlusDual);

            var records = Plus(emf);
            var fill = records.Single(r => r.Type == PlusFillPath);
            var pathId = fill.Flags & 0xFF;
            var brushId = (int)BitConverter.ToUInt32(fill.Payload, 0);

            Assert.AreEqual(1, records.Count(r => r.Type == PlusObject && ObjectKind(r.Flags) == 3 && (r.Flags & 0xFF) == pathId), "an object that is a path");
            Assert.AreEqual(1, records.Count(r => r.Type == PlusObject && ObjectKind(r.Flags) == 1 && (r.Flags & 0xFF) == brushId), "an object that is a brush");
        }

        [TestMethod]
        public void ASolidBrushObject_HasTheVersionOfGraphicsPlus()
        {
            var emf = Emf(g => g.FillRectangle(new SolidBrush(Color.Blue), 10, 10, 50, 50), EmfOutputMode.EmfPlusDual);

            var brush = Plus(emf).First(r => r.Type == PlusObject && ObjectKind(r.Flags) == 1).Payload;

            Assert.AreEqual(0xDBC01002u, BitConverter.ToUInt32(brush, 0), "a brush whose version is not GDI+'s is not played");
            Assert.AreEqual(0u, BitConverter.ToUInt32(brush, 4), "solid");
        }

        [TestMethod]
        public void AHorizontalGradient_RunsAlongTheWidthOfItsRectangle()
        {
            var emf = Emf(g =>
            {
                using var brush = new LinearGradientBrush(new PointF(20, 0), new PointF(80, 0), Color.Red, Color.Blue);
                g.FillRectangle(brush, 0, 0, 100, 100);
            }, EmfOutputMode.EmfPlusDual);

            var brushData = Plus(emf).First(r => r.Type == PlusObject && ObjectKind(r.Flags) == 1 && BitConverter.ToUInt32(r.Payload, 4) == 4).Payload;

            Assert.AreEqual(0u, BitConverter.ToUInt32(brushData, 8), "no transformation");
            Assert.AreEqual(20f, BitConverter.ToSingle(brushData, 16), 1e-3);
            Assert.AreEqual(60f, BitConverter.ToSingle(brushData, 24), 1e-3, "the width is the way from the first point to the second");
        }

        [TestMethod]
        public void ADiagonalGradient_IsTurnedByATransformationOfTheBrush()
        {
            var emf = Emf(g =>
            {
                using var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(60, 80), Color.Red, Color.Blue);
                g.FillRectangle(brush, 0, 0, 100, 100);
            }, EmfOutputMode.EmfPlusDual);

            var brushData = Plus(emf).First(r => r.Type == PlusObject && ObjectKind(r.Flags) == 1 && BitConverter.ToUInt32(r.Payload, 4) == 4).Payload;

            Assert.AreEqual(2u, BitConverter.ToUInt32(brushData, 8), "BrushDataTransform");
            Assert.AreEqual(100f, BitConverter.ToSingle(brushData, 24), 1e-3, "the width is the length of the way");
            Assert.AreEqual(0.6f, BitConverter.ToSingle(brushData, 48), 1e-4, "m11 = cos");
            Assert.AreEqual(0.8f, BitConverter.ToSingle(brushData, 52), 1e-4, "m12 = sin");
        }

        [TestMethod]
        public void AClipPath_IsWrittenUnderTheIdentityTransformAndTheWorldComesBack()
        {
            var emf = Emf(g =>
            {
                g.TranslateTransform(10, 10);
                using var path = Diamond(30, 30, 20);
                g.SetClip(path, CombineMode.Replace);
                g.FillRectangle(new SolidBrush(Color.Red), 0, 0, 80, 80);
            }, EmfOutputMode.EmfPlusDual);

            var records = Plus(emf).Where(r => r.Type is PlusSetWorldTransform or PlusResetWorldTransform or PlusSetClipRegion).ToList();
            var clip = records.FindIndex(r => r.Type == PlusSetClipRegion);
            Assert.IsTrue(clip > 0, "a clip region");
            Assert.AreEqual(PlusSetWorldTransform, records[clip - 1].Type, "the region is taken in the world of the moment of the record: the identity is set first");
            Assert.AreEqual(0f, BitConverter.ToSingle(records[clip - 1].Payload, 16), 1e-3);
            Assert.AreEqual(PlusSetWorldTransform, records[clip + 1].Type, "and the translation is set again");
            Assert.AreEqual(10f, BitConverter.ToSingle(records[clip + 1].Payload, 16), 1e-3);
        }
    }
}
