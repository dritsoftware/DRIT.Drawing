using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>Metadata by query, on JPEG and TIFF files that the tests assemble byte by byte (no image files are checked in).</summary>
[TestClass]
public class BitmapMetadataTests
{
    private sealed class Ifd
    {
        public readonly List<(int Tag, int Type, int Count, byte[] Data)> Entries = new();

        public Ifd Ascii(int tag, string text) { byte[] b = Encoding.ASCII.GetBytes(text + "\0"); Entries.Add((tag, 2, b.Length, b)); return this; }
        public Ifd Short(int tag, params int[] values) { Entries.Add((tag, 3, values.Length, values.SelectMany(v => new[] { (byte)v, (byte)(v >> 8) }).ToArray())); return this; }
        public Ifd Long(int tag, params uint[] values) { Entries.Add((tag, 4, values.Length, values.SelectMany(BitConverter.GetBytes).ToArray())); return this; }
        public Ifd Rational(int tag, params (uint N, uint D)[] values) { Entries.Add((tag, 5, values.Length, values.SelectMany(v => BitConverter.GetBytes(v.N).Concat(BitConverter.GetBytes(v.D))).ToArray())); return this; }
        public Ifd Undefined(int tag, byte[] data) { Entries.Add((tag, 7, data.Length, data)); return this; }
        public Ifd Pointer(int tag, Ifd target) { Entries.Add((tag, 4, 1, null!)); Targets[tag] = target; return this; }
        public readonly Dictionary<int, Ifd> Targets = new();

        /// <summary>Writes this directory and what it points to into <paramref name="file"/> (little-endian); returns its offset.</summary>
        public int WriteTo(List<byte> file)
        {
            var ordered = Entries.OrderBy(e => e.Tag).ToList();
            var targetOffsets = new Dictionary<int, int>();
            foreach (var pair in Targets) targetOffsets[pair.Key] = pair.Value.WriteTo(file);

            int dataStart = file.Count + 2 + 12 * ordered.Count + 4;
            var data = new List<byte>();
            int start = file.Count;
            file.Add((byte)ordered.Count); file.Add((byte)(ordered.Count >> 8));
            foreach (var (tag, type, count, bytes) in ordered)
            {
                file.AddRange(BitConverter.GetBytes((ushort)tag)); file.AddRange(BitConverter.GetBytes((ushort)type)); file.AddRange(BitConverter.GetBytes((uint)count));
                byte[] value = bytes ?? BitConverter.GetBytes((uint)targetOffsets[tag]);
                if (value.Length <= 4) { file.AddRange(value); for (int i = value.Length; i < 4; i++) file.Add(0); }
                else { file.AddRange(BitConverter.GetBytes((uint)(dataStart + data.Count))); data.AddRange(value); if (data.Count % 2 == 1) data.Add(0); }
            }
            file.AddRange(new byte[4]); // no next directory
            file.AddRange(data);
            return start;
        }
    }

    private static byte[] TiffStructure(Ifd ifd0)
    {
        // header, one pixel at offset 8, the sub-directories first (so their offsets are known), then IFD0 at the end; the header points at IFD0
        var file = new List<byte> { (byte)'I', (byte)'I', 42, 0, 0, 0, 0, 0, 0x80, 0 };
        int at = ifd0.WriteTo(file);
        byte[] result = file.ToArray();
        Buffer.BlockCopy(BitConverter.GetBytes(at), 0, result, 4, 4);
        return result;
    }

    private static Ifd SampleIfd0() => new Ifd()
        .Ascii(271, "ACME").Ascii(272, "Cam 1").Short(274, 6)
        .Pointer(34665, new Ifd().Rational(33434, (1, 250)).Rational(33437, (28, 10)).Short(34855, 400).Undefined(36864, Encoding.ASCII.GetBytes("0231")))
        .Pointer(34853, new Ifd().Ascii(1, "N").Rational(2, (47, 1), (30, 1), (15, 1)));

    private const string Xmp = "<?xpacket begin='\uFEFF' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
        + "<rdf:Description xmlns:dc='http://purl.org/dc/elements/1.1/' xmlns:xmp='http://ns.adobe.com/xap/1.0/' xmp:Rating='4'>"
        + "<dc:title><rdf:Alt><rdf:li xml:lang='x-default'>Hello</rdf:li></rdf:Alt></dc:title>"
        + "<dc:creator><rdf:Seq><rdf:li>Ann</rdf:li><rdf:li>Bob</rdf:li></rdf:Seq></dc:creator>"
        + "<dc:format>image/jpeg</dc:format></rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end='w'?>";

    private static byte[] IptcBlock()
    {
        var b = new List<byte>();
        void Dataset(int number, string text) { byte[] t = Encoding.UTF8.GetBytes(text); b.AddRange(new byte[] { 0x1C, 2, (byte)number, (byte)(t.Length >> 8), (byte)t.Length }); b.AddRange(t); }
        Dataset(25, "red"); Dataset(25, "blue"); Dataset(80, "Ann"); Dataset(120, "A caption");
        return b.ToArray();
    }

    private static byte[] Segment(byte marker, byte[] payload)
    {
        int length = payload.Length + 2;
        return new byte[] { 0xFF, marker, (byte)(length >> 8), (byte)length }.Concat(payload).ToArray();
    }

    private static byte[] JpegWith(params byte[][] segments)
    {
        using var bitmap = new Bitmap(8, 8);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Jpeg);
        byte[] jpeg = stream.ToArray();
        // after SOI (and any JFIF APP0)
        int at = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0) at = 4 + ((jpeg[4] << 8) | jpeg[5]);
        return jpeg.Take(at).Concat(segments.SelectMany(s => s)).Concat(jpeg.Skip(at)).ToArray();
    }

    private static byte[] FullJpeg()
    {
        byte[] exif = Encoding.ASCII.GetBytes("Exif\0\0").Concat(TiffStructure(SampleIfd0())).ToArray();
        byte[] xmp = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0").Concat(Encoding.UTF8.GetBytes(Xmp)).ToArray();
        // an 8BIM resource 0x0404 (IPTC-NAA) in a Photoshop 3.0 block; the Pascal name is empty and padded
        byte[] iptc = IptcBlock();
        byte[] resource = Encoding.ASCII.GetBytes("8BIM").Concat(new byte[] { 0x04, 0x04, 0, 0 })
            .Concat(new[] { (byte)(iptc.Length >> 24), (byte)(iptc.Length >> 16), (byte)(iptc.Length >> 8), (byte)iptc.Length }).Concat(iptc).ToArray();
        byte[] app13 = Encoding.ASCII.GetBytes("Photoshop 3.0\0").Concat(resource).ToArray();
        return JpegWith(Segment(0xE1, exif), Segment(0xE1, xmp), Segment(0xED, app13));
    }

    [TestMethod]
    public void AJpeg_AnswersExifGpsXmpAndIptcQueries()
    {
        using var bitmap = new Bitmap(new MemoryStream(FullJpeg()));
        BitmapMetadata meta = bitmap.Metadata!;
        Assert.IsNotNull(meta);
        Assert.AreEqual("jpg", meta.Format);

        Assert.AreEqual("ACME", meta.GetQuery("/app1/ifd/{ushort=271}"));
        Assert.AreEqual("Cam 1", meta.GetQuery("/ifd/{ushort=272}"), "the /app1 prefix is optional");
        Assert.AreEqual((ushort)6, meta.GetQuery("/app1/ifd/{ushort=274}"));
        Assert.AreEqual(1 / 250.0, (double)meta.GetQuery("/app1/ifd/exif/{ushort=33434}")!, 1e-12);
        Assert.AreEqual(2.8, (double)meta.GetQuery("/app1/ifd/exif/{ushort=33437}")!, 1e-12);
        Assert.AreEqual((ushort)400, meta.GetQuery("/app1/ifd/exif/{uint=34855}"));
        CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("0231"), (byte[])meta.GetQuery("/app1/ifd/exif/{ushort=36864}")!);
        Assert.AreEqual("N", meta.GetQuery("/app1/ifd/gps/{ushort=1}"));
        CollectionAssert.AreEqual(new[] { 47.0, 30.0, 15.0 }, (double[])meta.GetQuery("/app1/ifd/gps/{ushort=2}")!);

        Assert.AreEqual("4", meta.GetQuery("/xmp/xmp:Rating"));
        Assert.AreEqual("Hello", meta.GetQuery("/xmp/dc:title"));
        CollectionAssert.AreEqual(new[] { "Ann", "Bob" }, (string[])meta.GetQuery("/xmp/dc:creator")!);
        Assert.AreEqual("image/jpeg", meta.GetQuery("/xmp/dc:format"));

        CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])meta.GetQuery("/app13/irb/8bimiptc/iptc/{str=Keywords}")!);
        Assert.AreEqual("Ann", meta.GetQuery("/iptc/{str=By-line}"));
        Assert.AreEqual("A caption", meta.GetQuery("/iptc/{ushort=120}"));

        Assert.IsNull(meta.GetQuery("/ifd/{ushort=1}"));
        Assert.IsFalse(meta.ContainsQuery("/ifd/exif/{ushort=1}"));
        Assert.IsTrue(meta.ContainsQuery("/IFD/EXIF/{USHORT=33434}"));
        Assert.IsNull(meta.GetQuery("not a query"));
        Assert.IsTrue(meta.Queries.Contains("/ifd/exif/{ushort=33434}"));
        Assert.ThrowsException<ArgumentNullException>(() => meta.GetQuery(null!));
    }

    [TestMethod]
    public void TheDescriptivePropertyItemsStillWorkBesideTheQueries()
    {
        using var bitmap = new Bitmap(new MemoryStream(FullJpeg()));
        Assert.AreEqual(6, bitmap.GetPropertyItem(0x0112)!.Value[0]);
        Assert.AreEqual("ACME\0", Encoding.ASCII.GetString(bitmap.GetPropertyItem(0x010F)!.Value));
    }

    [TestMethod]
    public void AJpegWithoutMetadata_HasNone_AndADamagedBlockIsSkipped()
    {
        using var plain = new Bitmap(new MemoryStream(JpegWith()));
        Assert.IsNull(plain.Metadata);

        byte[] broken = Encoding.ASCII.GetBytes("Exif\0\0").Concat(new byte[] { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 0xFF, 0x7F, 1, 2, 3 }).ToArray();
        using var damaged = new Bitmap(new MemoryStream(JpegWith(Segment(0xE1, broken))));
        Assert.AreEqual(8, damaged.Width, "the picture is read in any case");
    }

    [TestMethod]
    public void ATiff_AnswersQueriesOfItsFirstDirectory_AndEachPageHasItsOwn()
    {
        using var first = new Bitmap(6, 5);
        using var second = new Bitmap(4, 4);
        using var stream = new MemoryStream();
        first.Save(stream, ImageFormat.Tiff, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.MultiFrame) } });
        first.SaveAdd(second, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.LastFrame) } });

        stream.Position = 0;
        using var decoded = new Bitmap(stream);
        BitmapMetadata meta = decoded.Metadata!;
        Assert.AreEqual("tiff", meta.Format);
        Assert.AreEqual(6u, Convert.ToUInt32(meta.GetQuery("/ifd/{ushort=256}")), "ImageWidth of the first page");
        decoded.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.AreEqual(4u, Convert.ToUInt32(decoded.Metadata!.GetQuery("/ifd/{ushort=256}")), "and of the second");
    }

    [TestMethod]
    public void ATiffWithAnExifDirectoryXmpAndIptc_AnswersThem()
    {
        // a one-pixel grey TIFF written by hand: the image tags, a pointer to an Exif directory, XMP (700) and IPTC (33723)
        var ifd0 = new Ifd().Ascii(271, "ACME")
            .Long(256, 1).Long(257, 1).Short(258, 8).Short(259, 1).Short(262, 1).Long(273, 8).Short(277, 1).Long(278, 1).Long(279, 1)
            .Pointer(34665, new Ifd().Rational(33434, (1, 60)))
            .Undefined(700, Encoding.UTF8.GetBytes(Xmp))
            .Undefined(33723, IptcBlock());
        using var decoded = new Bitmap(new MemoryStream(TiffStructure(ifd0)));
        Assert.AreEqual(1, decoded.Width);

        BitmapMetadata meta = decoded.Metadata!;
        Assert.AreEqual("ACME", meta.GetQuery("/ifd/{ushort=271}"));
        Assert.AreEqual(1 / 60.0, (double)meta.GetQuery("/ifd/exif/{ushort=33434}")!, 1e-12);
        Assert.AreEqual("Hello", meta.GetQuery("/xmp/dc:title"));
        CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])meta.GetQuery("/iptc/{str=Keywords}")!);
        Assert.AreEqual("A caption", meta.GetQuery("/iptc/{str=Caption}"));
        Assert.IsFalse(meta.ContainsQuery("/ifd/{ushort=273}"), "the strip offsets only say where the pixels are");
    }
}
