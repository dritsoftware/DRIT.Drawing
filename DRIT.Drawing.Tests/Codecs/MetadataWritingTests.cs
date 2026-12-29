using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>Writing metadata by query string, GPS and Exif tags, PNG text, extended XMP, IPTC in PNG and GIF comments.</summary>
[TestClass]
public class MetadataWritingTests
{
    private const int XmpId = 0x02BC, IptcId = 0x83BB, ExifVersion = 0x9000, GpsVersion = 0;

    private static readonly ImageFormat[] Formats = { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff };

    private static byte[] Save(Bitmap bitmap, ImageFormat format)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, format);
        return stream.ToArray();
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    private static Bitmap RoundTrip(Bitmap bitmap, ImageFormat format) => Decode(Save(bitmap, format));

    private static Bitmap Blank(string format = "jpg", int width = 16, int height = 10)
    {
        Bitmap bitmap = CodecTestBuilders.Pattern(width, height);
        bitmap.Metadata = new BitmapMetadata(format);
        return bitmap;
    }

    private static byte[] Le(params uint[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(bytes, i * 4);
        return bytes;
    }

    private static PropertyItem Item(int id, int type, byte[] value) => new PropertyItem { Id = id, Type = (short)type, Len = value.Length, Value = value };

    private static string AsText(PropertyItem? item) => Encoding.ASCII.GetString(item!.Value).TrimEnd('\0');

    private static string ImageFormatName(ImageFormat format) => format.Equals(ImageFormat.Png) ? "png" : format.Equals(ImageFormat.Tiff) ? "tiff" : "jpg";

    // ── GPS and other Exif tags ───────────────────────────────────────────────

    private static void SetGpsAndExif(Bitmap bitmap)
    {
        bitmap.SetPropertyItem(Item(1, 2, Encoding.ASCII.GetBytes("N\0")));              // GPSLatitudeRef
        bitmap.SetPropertyItem(Item(2, 5, Le(47, 1, 30, 1, 1500, 100)));                 // GPSLatitude 47 30 15
        bitmap.SetPropertyItem(Item(3, 2, Encoding.ASCII.GetBytes("E\0")));
        bitmap.SetPropertyItem(Item(4, 5, Le(19, 1, 2, 1, 3, 1)));
        bitmap.SetPropertyItem(Item(5, 1, new byte[] { 0 }));                            // GPSAltitudeRef
        bitmap.SetPropertyItem(Item(6, 5, Le(1234, 10)));                                // GPSAltitude 123.4
        bitmap.SetPropertyItem(Item(0x829A, 5, Le(1, 250)));                             // ExposureTime
        bitmap.SetPropertyItem(Item(0x829D, 5, Le(28, 10)));                             // FNumber
        bitmap.SetPropertyItem(Item(0x8827, 3, new byte[] { 0x20, 0x03 }));              // ISO 800
        bitmap.SetPropertyItem(Item(0x9003, 2, Encoding.ASCII.GetBytes("2026:12:20 08:09:10\0")));
        bitmap.SetPropertyItem(Item(0x9286, 7, Encoding.ASCII.GetBytes("ASCII\0\0\0hello")));
    }

    [TestMethod]
    public void GpsAndExifItemsSurviveEveryFormat()
    {
        foreach (ImageFormat format in Formats)
        {
            using Bitmap source = CodecTestBuilders.Pattern(18, 12);
            SetGpsAndExif(source);
            using Bitmap decoded = RoundTrip(source, format);
            foreach (PropertyItem item in source.PropertyItems)
            {
                PropertyItem? got = decoded.GetPropertyItem(item.Id);
                Assert.IsNotNull(got, format + " item 0x" + item.Id.ToString("X4"));
                Assert.AreEqual(item.Type, got.Type, format + " type of 0x" + item.Id.ToString("X4"));
                CollectionAssert.AreEqual(item.Value, got.Value, format + " value of 0x" + item.Id.ToString("X4"));
            }
        }
    }

    [TestMethod]
    public void ExifVersionAndGpsVersionAreAddedWhenTheyAreNeeded()
    {
        foreach (ImageFormat format in Formats)
        {
            using Bitmap source = CodecTestBuilders.Pattern(8, 8);
            source.SetPropertyItem(Item(0x8827, 3, new byte[] { 100, 0 }));
            source.SetPropertyItem(Item(1, 2, Encoding.ASCII.GetBytes("S\0")));
            using Bitmap decoded = RoundTrip(source, format);
            Assert.AreEqual("0230", AsText(decoded.GetPropertyItem(ExifVersion)), format.ToString());
            CollectionAssert.AreEqual(new byte[] { 2, 3, 0, 0 }, decoded.GetPropertyItem(GpsVersion)!.Value, format.ToString());
        }
    }

    [TestMethod]
    public void AnExifVersionThatTheCallerSetIsKept()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(Item(ExifVersion, 7, Encoding.ASCII.GetBytes("0221")));
        source.SetPropertyItem(Item(0x8827, 3, new byte[] { 100, 0 }));
        using Bitmap decoded = RoundTrip(source, ImageFormat.Jpeg);
        Assert.AreEqual("0221", Encoding.ASCII.GetString(decoded.GetPropertyItem(ExifVersion)!.Value));
    }

    [TestMethod]
    public void GpsAndExifTagsAreReadThroughQueries()
    {
        using Bitmap source = CodecTestBuilders.Pattern(18, 12);
        SetGpsAndExif(source);
        foreach (ImageFormat format in Formats)
        {
            using Bitmap decoded = RoundTrip(source, format);
            BitmapMetadata metadata = decoded.Metadata!;
            Assert.AreEqual("N", metadata.GetQuery("/ifd/gps/{ushort=1}"), format.ToString());
            CollectionAssert.AreEqual(new[] { 47.0, 30.0, 15.0 }, (double[])metadata.GetQuery("/ifd/gps/{ushort=2}")!, format.ToString());
            Assert.AreEqual(123.4, (double)metadata.GetQuery("/ifd/gps/{ushort=6}")!, 1e-9, format.ToString());
            Assert.AreEqual(0.004, (double)metadata.GetQuery("/ifd/exif/{ushort=33434}")!, 1e-9, format.ToString());
            Assert.AreEqual((ushort)800, metadata.GetQuery("/ifd/exif/{ushort=34855}"), format.ToString());
        }
    }

    [TestMethod]
    public void BigEndianExifWithSubDirectoriesIsRead()
    {
        // II/MM TIFF header, IFD0 with the Exif and GPS pointers, an Exif IFD (FNumber, ISO) and a GPS IFD (latitude ref), all big-endian
        var tiff = new List<byte>();
        void U16(int v) { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); }
        void U32(int v) { tiff.Add((byte)(v >> 24)); tiff.Add((byte)(v >> 16)); tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); }
        tiff.AddRange(new byte[] { (byte)'M', (byte)'M' }); U16(42); U32(8);
        U16(2);
        U16(0x8769); U16(4); U32(1); U32(38);   // Exif pointer
        U16(0x8825); U16(4); U32(1); U32(82);   // GPS pointer
        U32(0);
        Assert.AreEqual(38, tiff.Count);
        U16(2);
        U16(0x829D); U16(5); U32(1); U32(68);   // FNumber at 68
        U16(0x8827); U16(3); U32(1); U16(400); U16(0);
        U32(0);
        Assert.AreEqual(68, tiff.Count);
        U32(56); U32(10);                        // 5.6
        Assert.AreEqual(76, tiff.Count);
        while (tiff.Count < 82) tiff.Add(0);
        U16(1);
        U16(1); U16(2); U32(2); tiff.AddRange(new byte[] { (byte)'S', 0, 0, 0 });
        U32(0);

        byte[] exif = Encoding.ASCII.GetBytes("Exif\0\0").Concat(tiff).ToArray();
        byte[] jpegBytes;
        using (Bitmap plain = CodecTestBuilders.Pattern(8, 8))
            jpegBytes = Save(plain, ImageFormat.Jpeg);
        byte[] withExif = CodecTestBuilders.Insert(jpegBytes, 2, CodecTestBuilders.JpegSegment(0xE1, exif));

        using Bitmap decoded = Decode(withExif);
        Assert.AreEqual(5.6, ((double)decoded.Metadata!.GetQuery("/ifd/exif/{ushort=33437}")!), 1e-9);
        Assert.AreEqual((ushort)400, decoded.Metadata!.GetQuery("/ifd/exif/{ushort=34855}"));
        Assert.AreEqual("S", decoded.Metadata!.GetQuery("/ifd/gps/{ushort=1}"));
        // the items are little-endian regardless of the file
        CollectionAssert.AreEqual(new byte[] { 144, 1 }, decoded.GetPropertyItem(0x8827)!.Value);
    }

    [TestMethod]
    public void MakerNoteAndPointerTagsAreNotWritten()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(Item(0x927C, 7, new byte[] { 1, 2, 3, 4 }));
        source.SetPropertyItem(Item(0x8769, 4, Le(100)));
        source.SetPropertyItem(Item(0x8825, 4, Le(100)));
        source.SetPropertyItem(Item(0x8827, 3, new byte[] { 100, 0 }));
        using Bitmap decoded = RoundTrip(source, ImageFormat.Jpeg);
        Assert.IsNull(decoded.GetPropertyItem(0x927C));
        Assert.IsNull(decoded.GetPropertyItem(0x8769));
        Assert.IsNull(decoded.GetPropertyItem(0x8825));
        Assert.IsNotNull(decoded.GetPropertyItem(0x8827));
    }

    // ── Writing by query ─────────────────────────────────────────────────────

    [TestMethod]
    public void QueriesWriteIfdExifAndGpsTagsToEveryFormat()
    {
        foreach (ImageFormat format in Formats)
        {
            using Bitmap source = Blank(ImageFormatName(format));
            BitmapMetadata md = source.Metadata!;
            md.SetQuery("/ifd/{ushort=271}", "Acme");
            md.SetQuery("/ifd/{ushort=274}", (ushort)6);
            md.SetQuery("/ifd/exif/{ushort=33434}", 0.004);
            md.SetQuery("/ifd/exif/{ushort=34855}", (ushort)800);
            md.SetQuery("/ifd/gps/{ushort=1}", "N");
            md.SetQuery("/ifd/gps/{ushort=2}", new[] { 47.0, 30.0, 15.0 });

            // property items follow the queries
            Assert.AreEqual("Acme", AsText(source.GetPropertyItem(271)));
            CollectionAssert.AreEqual(new byte[] { 6, 0 }, source.GetPropertyItem(274)!.Value);

            using Bitmap decoded = RoundTrip(source, format);
            BitmapMetadata read = decoded.Metadata!;
            Assert.AreEqual("Acme", read.GetQuery("/ifd/{ushort=271}"), format.ToString());
            Assert.AreEqual((ushort)6, read.GetQuery("/ifd/{ushort=274}"), format.ToString());
            Assert.AreEqual(0.004, (double)read.GetQuery("/ifd/exif/{ushort=33434}")!, 1e-9, format.ToString());
            Assert.AreEqual((ushort)800, read.GetQuery("/ifd/exif/{ushort=34855}"), format.ToString());
            CollectionAssert.AreEqual(new[] { 47.0, 30.0, 15.0 }, (double[])read.GetQuery("/ifd/gps/{ushort=2}")!, format.ToString());
        }
    }

    [TestMethod]
    public void QueryNamesAreNormalised()
    {
        using Bitmap source = Blank();
        source.Metadata!.SetQuery("/app1/ifd/ { ushort = 271 }", "Acme");
        Assert.AreEqual("Acme", source.Metadata.GetQuery("/ifd/{ushort=271}"));
        Assert.AreEqual("Acme", source.Metadata.GetQuery("/app1/ifd/{ushort=271}"));
    }

    [TestMethod]
    public void RemovingAQueryRemovesTheItem()
    {
        using Bitmap source = Blank();
        source.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        Assert.IsNotNull(source.GetPropertyItem(271));
        source.Metadata.RemoveQuery("/ifd/{ushort=271}");
        Assert.IsNull(source.GetPropertyItem(271));
        Assert.IsFalse(source.Metadata.ContainsQuery("/ifd/{ushort=271}"));
        source.Metadata.RemoveQuery("/ifd/{ushort=271}"); // nothing happens
    }

    [TestMethod]
    public void ATagInTheWrongDirectoryOrAStructuralTagIsRefused()
    {
        using Bitmap source = Blank();
        BitmapMetadata md = source.Metadata!;
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/gps/{ushort=271}", "Acme"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/exif/{ushort=271}", "Acme"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=33434}", 1.0));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=256}", (uint)10));    // ImageWidth
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=34665}", (uint)10));  // Exif pointer
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=70000}", "x"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/nonsense", "x"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=271}", (ushort)3));    // Make is text
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/ifd/{ushort=271}", ""));
        Assert.ThrowsException<ArgumentNullException>(() => md.SetQuery("/ifd/{ushort=271}", null!));
        Assert.AreEqual(0, md.Count);
        Assert.AreEqual(0, source.PropertyItems.Length);
    }

    [TestMethod]
    public void PropertyItemsAndQueriesStayInStep()
    {
        using Bitmap source = Blank();
        BitmapMetadata md = source.Metadata!;
        source.SetPropertyItem(Item(271, 2, Encoding.ASCII.GetBytes("Acme\0")));
        Assert.AreEqual("Acme", md.GetQuery("/ifd/{ushort=271}"));
        source.SetPropertyItem(Item(0x8827, 3, new byte[] { 0x90, 1 }));
        Assert.AreEqual((ushort)400, md.GetQuery("/ifd/exif/{ushort=34855}"));
        source.RemovePropertyItem(271);
        Assert.IsFalse(md.ContainsQuery("/ifd/{ushort=271}"));
        source.SetPropertyItem(PropertyItem.FromXmp("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:Rating=\"4\"/></rdf:RDF></x:xmpmeta>"));
        Assert.AreEqual("4", md.GetQuery("/xmp/xmp:Rating"));
        source.RemovePropertyItem(XmpId);
        Assert.IsFalse(md.ContainsQuery("/xmp/xmp:Rating"));
    }

    [TestMethod]
    public void TheMetadataOfABitmapIsBuiltFromItsItems()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        Assert.IsNull(source.Metadata);
        source.SetPropertyItem(Item(271, 2, Encoding.ASCII.GetBytes("Acme\0")));
        Assert.AreEqual("Acme", source.Metadata!.GetQuery("/ifd/{ushort=271}"));
        Assert.AreSame(source.Metadata, source.Metadata);
        source.Metadata.SetQuery("/ifd/{ushort=272}", "Cam");
        Assert.AreEqual("Cam", AsText(source.GetPropertyItem(272)));
    }

    [TestMethod]
    public void AssigningMetadataCopiesItAndNullRemovesIt()
    {
        using Bitmap first = Blank();
        first.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        first.Metadata.SetQuery("/xmp/dc:title", "Hello");

        using Bitmap second = CodecTestBuilders.Pattern(8, 8);
        second.SetPropertyItem(Item(272, 2, Encoding.ASCII.GetBytes("Old\0")));
        second.Metadata = first.Metadata;
        Assert.IsNull(second.GetPropertyItem(272), "the items the metadata does not hold are replaced");
        Assert.AreEqual("Acme", AsText(second.GetPropertyItem(271)));

        second.Metadata!.SetQuery("/ifd/{ushort=271}", "Other");
        Assert.AreEqual("Acme", AsText(first.GetPropertyItem(271)), "the copy is independent");

        second.Metadata = null;
        Assert.AreEqual(0, second.PropertyItems.Length);
        Assert.IsNull(second.Metadata);
    }

    [TestMethod]
    public void AClonedMetadataBelongsToNoImage()
    {
        using Bitmap source = Blank();
        source.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        BitmapMetadata copy = source.Metadata.Clone();
        copy.SetQuery("/ifd/{ushort=271}", "Other");
        Assert.AreEqual("Acme", AsText(source.GetPropertyItem(271)));
        Assert.AreEqual("Other", copy.GetQuery("/ifd/{ushort=271}"));

        var free = new BitmapMetadata("jpg");
        free.SetQuery("/iptc/{str=Caption}", "free");
        Assert.AreEqual("free", free.GetQuery("/iptc/{str=Caption}"));
        source.Metadata = free;
        Assert.IsNotNull(source.GetPropertyItem(IptcId));
        Assert.IsNull(source.GetPropertyItem(271));
    }

    [TestMethod]
    public void ABitmapCloneKeepsItsOwnMetadata()
    {
        using Bitmap source = Blank();
        source.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        using var clone = (Bitmap)source.Clone();
        clone.Metadata!.SetQuery("/ifd/{ushort=271}", "Other");
        Assert.AreEqual("Acme", AsText(source.GetPropertyItem(271)));
        Assert.AreEqual("Other", AsText(clone.GetPropertyItem(271)));
    }

    [TestMethod]
    public void XmpQueriesWriteTextListsAndLanguageAlternatives()
    {
        foreach (ImageFormat format in Formats)
        {
            using Bitmap source = Blank(ImageFormatName(format));
            BitmapMetadata md = source.Metadata!;
            md.SetQuery("/xmp/dc:title", "Gr\u00FC\u00DFe");
            md.SetQuery("/xmp/dc:subject", new[] { "red", "blue" });
            md.SetQuery("/xmp/dc:creator", new[] { "A", "B" });
            md.SetQuery("/xmp/xmp:Rating", "5");
            md.SetQuery("/xmp/photoshop:City", "Pécs");

            using Bitmap decoded = RoundTrip(source, format);
            BitmapMetadata read = decoded.Metadata!;
            Assert.AreEqual("Gr\u00FC\u00DFe", read.GetQuery("/xmp/dc:title"), format.ToString());
            CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])read.GetQuery("/xmp/dc:subject")!, format.ToString());
            CollectionAssert.AreEqual(new[] { "A", "B" }, (string[])read.GetQuery("/xmp/dc:creator")!, format.ToString());
            Assert.AreEqual("5", read.GetQuery("/xmp/xmp:Rating"), format.ToString());
            Assert.AreEqual("Pécs", read.GetQuery("/xmp/photoshop:City"), format.ToString());
        }
    }

    [TestMethod]
    public void XmpPropertiesAreReplacedAndRemoved()
    {
        using Bitmap source = Blank();
        BitmapMetadata md = source.Metadata!;
        md.SetQuery("/xmp/dc:title", "One");
        md.SetQuery("/xmp/dc:title", "Two");
        md.SetQuery("/xmp/dc:subject", new[] { "a", "b", "c" });
        md.SetQuery("/xmp/dc:subject", new[] { "d" });
        Assert.AreEqual("Two", md.GetQuery("/xmp/dc:title"));
        CollectionAssert.AreEqual(new[] { "d" }, (string[])md.GetQuery("/xmp/dc:subject")!);
        md.RemoveQuery("/xmp/dc:title");
        Assert.IsFalse(md.ContainsQuery("/xmp/dc:title"));
        Assert.IsTrue(md.ContainsQuery("/xmp/dc:subject"));
        string packet = Encoding.UTF8.GetString(source.GetPropertyItem(XmpId)!.Value);
        Assert.IsFalse(packet.Contains("One") || packet.Contains("Two"));
        Assert.IsTrue(packet.Contains("<?xpacket begin"));
    }

    [TestMethod]
    public void AnXmpPropertyOfAnUnknownPrefixIsRefusedUntilThePacketDeclaresIt()
    {
        using Bitmap source = Blank();
        BitmapMetadata md = source.Metadata!;
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/xmp/nope:Thing", "x"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/xmp/NoPrefix", "x"));

        source.SetPropertyItem(PropertyItem.FromXmp("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            "<rdf:Description rdf:about=\"\" xmlns:my=\"urn:example:my\" my:Existing=\"1\"/></rdf:RDF></x:xmpmeta>"));
        md.SetQuery("/xmp/my:Thing", "declared");
        Assert.AreEqual("declared", md.GetQuery("/xmp/my:Thing"));
        Assert.AreEqual("1", md.GetQuery("/xmp/my:Existing"));
    }

    [TestMethod]
    public void IptcQueriesWriteDatasetsByNumberAndByName()
    {
        foreach (ImageFormat format in Formats)
        {
            using Bitmap source = Blank(ImageFormatName(format));
            BitmapMetadata md = source.Metadata!;
            md.SetQuery("/iptc/{str=Caption}", "A caption \u65E5\u672C");
            md.SetQuery("/iptc/{ushort=25}", new[] { "red", "blue" });
            md.SetQuery("/iptc/{str=By-line}", "Someone");

            using Bitmap decoded = RoundTrip(source, format);
            BitmapMetadata read = decoded.Metadata!;
            Assert.AreEqual("A caption \u65E5\u672C", read.GetQuery("/iptc/{str=Caption}"), format.ToString());
            CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])read.GetQuery("/iptc/{ushort=25}")!, format.ToString());
            Assert.AreEqual("Someone", read.GetQuery("/iptc/{ushort=80}"), format.ToString());
        }
    }

    [TestMethod]
    public void IptcDatasetsAreReplacedRemovedAndCheckedAndTheBlockIsDroppedWhenEmpty()
    {
        using Bitmap source = Blank();
        BitmapMetadata md = source.Metadata!;
        md.SetQuery("/iptc/{str=Caption}", "one");
        md.SetQuery("/iptc/{str=Caption}", "two");
        Assert.AreEqual("two", md.GetQuery("/iptc/{str=Caption}"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/iptc/{str=NotADataset}", "x"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/iptc/{ushort=300}", "x"));
        md.RemoveQuery("/iptc/{str=Caption}");
        Assert.IsNull(source.GetPropertyItem(IptcId));
    }

    // ── PNG text ─────────────────────────────────────────────────────────────

    private static List<string> ChunkTypes(byte[] png)
    {
        var types = new List<string>();
        for (int at = 8; at + 8 <= png.Length;)
        {
            long length = ((long)png[at] << 24) | ((long)png[at + 1] << 16) | ((long)png[at + 2] << 8) | png[at + 3];
            types.Add(Encoding.ASCII.GetString(png, at + 4, 4));
            at += 12 + (int)length;
        }
        return types;
    }

    private static List<byte[]> Chunks(byte[] png, string type)
    {
        var found = new List<byte[]>();
        for (int at = 8; at + 8 <= png.Length;)
        {
            int length = (int)(((uint)png[at] << 24) | ((uint)png[at + 1] << 16) | ((uint)png[at + 2] << 8) | png[at + 3]);
            if (Encoding.ASCII.GetString(png, at + 4, 4) == type)
                found.Add(png.Skip(at + 8).Take(length).ToArray());
            at += 12 + length;
        }
        return found;
    }

    [TestMethod]
    public void PngTextEntriesRoundTripWithTheirChunkTypes()
    {
        using Bitmap source = Blank("png");
        BitmapMetadata md = source.Metadata!;
        md.SetQuery("/tEXt/{str=Title}", "Plain text");
        md.SetQuery("/zTXt/{str=Description}", new string('d', 500) + " compressed");
        md.SetQuery("/iTXt/{str=Comment}", "Gr\u00FC\u00DFe \u65E5\u672C");
        md.SetQuery("/tEXt/{str=Caf\u00E9}", "latin-1 \u00E9");

        byte[] file = Save(source, ImageFormat.Png);
        List<string> types = ChunkTypes(file);
        Assert.AreEqual(2, types.Count(t => t == "tEXt"));
        Assert.AreEqual(1, types.Count(t => t == "zTXt"));
        Assert.AreEqual(1, types.Count(t => t == "iTXt"));
        Assert.IsTrue(types.LastIndexOf("tEXt") < types.IndexOf("IDAT") && types.LastIndexOf("iTXt") < types.IndexOf("IDAT"));
        Assert.IsTrue(Chunks(file, "tEXt").Any(c => Encoding.ASCII.GetString(c).StartsWith("Title\0Plain text", StringComparison.Ordinal)));

        using Bitmap decoded = Decode(file);
        BitmapMetadata read = decoded.Metadata!;
        Assert.AreEqual("Plain text", read.GetQuery("/tEXt/{str=Title}"));
        Assert.AreEqual(new string('d', 500) + " compressed", read.GetQuery("/zTXt/{str=Description}"));
        Assert.AreEqual("Gr\u00FC\u00DFe \u65E5\u672C", read.GetQuery("/iTXt/{str=Comment}"));
        Assert.AreEqual("latin-1 \u00E9", read.GetQuery("/tEXt/{str=Caf\u00E9}"));
    }

    [TestMethod]
    public void PngTextIsRefusedWhenItCannotBeStored()
    {
        using Bitmap source = Blank("png");
        BitmapMetadata md = source.Metadata!;
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/tEXt/{str=Title}", "\u65E5\u672C"), "not Latin-1");
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/zTXt/{str=Title}", "\u65E5\u672C"));
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/tEXt/{str=}", "x"), "empty keyword");
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/tEXt/{str=" + new string('k', 80) + "}", "x"), "keyword over 79");
        Assert.ThrowsException<ArgumentException>(() => md.SetQuery("/tEXt/{str=Title}", (ushort)3), "a text entry is a string");
        md.SetQuery("/iTXt/{str=" + new string('k', 79) + "}", "fits");
    }

    [TestMethod]
    public void PngTextEntriesCanBeReplacedAndRemoved()
    {
        using Bitmap source = Blank("png");
        BitmapMetadata md = source.Metadata!;
        md.SetQuery("/tEXt/{str=Title}", "One");
        md.SetQuery("/tEXt/{str=Title}", "Two");
        Assert.AreEqual(1, ChunkTypes(Save(source, ImageFormat.Png)).Count(t => t == "tEXt"));
        md.RemoveQuery("/tEXt/{str=Title}");
        Assert.AreEqual(0, ChunkTypes(Save(source, ImageFormat.Png)).Count(t => t == "tEXt"));
    }

    [TestMethod]
    public void TextEntriesAreOnlyWrittenToPng()
    {
        using Bitmap source = Blank("png");
        source.Metadata!.SetQuery("/tEXt/{str=Title}", "Only for PNG");
        using Bitmap jpeg = RoundTrip(source, ImageFormat.Jpeg);
        Assert.IsNull(jpeg.Metadata);
    }

    [TestMethod]
    public void AHandMadePngWithTextChunksIsRead()
    {
        byte[] plain;
        using (Bitmap pattern = CodecTestBuilders.Pattern(8, 8))
            plain = Save(pattern, ImageFormat.Png);
        int idat = plain.Length - 12;
        for (int at = 8; at + 8 <= plain.Length;)
        {
            int length = (int)(((uint)plain[at] << 24) | ((uint)plain[at + 1] << 16) | ((uint)plain[at + 2] << 8) | plain[at + 3]);
            if (Encoding.ASCII.GetString(plain, at + 4, 4) == "IDAT") { idat = at; break; }
            at += 12 + length;
        }

        byte[] text = CodecTestBuilders.PngChunk("tEXt", Encoding.ASCII.GetBytes("Author\0Somebody"));
        byte[] itxt = CodecTestBuilders.PngChunk("iTXt", Encoding.ASCII.GetBytes("Title\0\0\0\0\0")
            .Concat(Encoding.UTF8.GetBytes("\u00DCber")).ToArray());
        byte[] file = CodecTestBuilders.Insert(plain, idat, CodecTestBuilders.Concat(text, itxt));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual("Somebody", decoded.Metadata!.GetQuery("/tEXt/{str=Author}"));
        Assert.AreEqual("\u00DCber", decoded.Metadata!.GetQuery("/iTXt/{str=Title}"));
    }

    // ── IPTC in PNG ──────────────────────────────────────────────────────────

    [TestMethod]
    public void PngKeepsAnIptcBlockInARawProfileChunk()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromIptc(new[]
        {
            new KeyValuePair<int, string>(5, "Object"), new KeyValuePair<int, string>(25, "red"), new KeyValuePair<int, string>(25, "blue"),
        }));
        byte[] file = Save(source, ImageFormat.Png);
        Assert.IsTrue(ChunkTypes(file).Contains("zTXt"));
        string keyword = Encoding.ASCII.GetString(Chunks(file, "zTXt")[0].TakeWhile(b => b != 0).ToArray());
        Assert.AreEqual("Raw profile type iptc", keyword);

        using Bitmap decoded = Decode(file);
        CollectionAssert.AreEqual(source.GetPropertyItem(IptcId)!.Value, decoded.GetPropertyItem(IptcId)!.Value);
        Assert.IsNull(decoded.Metadata!.GetQuery("/zTXt/{str=Raw profile type iptc}"), "the profile is not a text entry");
        Assert.AreEqual("Object", decoded.Metadata.GetQuery("/iptc/{ushort=5}"));
    }

    private static byte[] PngWithRawProfile(string keyword, string profileText, string chunk = "tEXt")
    {
        byte[] plain;
        using (Bitmap pattern = CodecTestBuilders.Pattern(8, 8))
            plain = Save(pattern, ImageFormat.Png);
        int idat = 0;
        for (int at = 8; at + 8 <= plain.Length;)
        {
            int length = (int)(((uint)plain[at] << 24) | ((uint)plain[at + 1] << 16) | ((uint)plain[at + 2] << 8) | plain[at + 3]);
            if (Encoding.ASCII.GetString(plain, at + 4, 4) == "IDAT") { idat = at; break; }
            at += 12 + length;
        }

        byte[] data = Encoding.ASCII.GetBytes(keyword + "\0" + profileText);
        return CodecTestBuilders.Insert(plain, idat, CodecTestBuilders.PngChunk(chunk, data));
    }

    private static string Hex(byte[] bytes, int perLine = 36)
    {
        var text = new StringBuilder();
        for (int i = 0; i < bytes.Length; i += perLine)
        {
            text.Append('\n');
            text.Append(string.Concat(bytes.Skip(i).Take(perLine).Select(b => b.ToString("x2"))));
        }
        return text.ToString() + "\n";
    }

    private static byte[] Iim(string caption)
    {
        byte[] data = Encoding.UTF8.GetBytes(caption);
        var bytes = new List<byte> { 0x1C, 2, 120, (byte)(data.Length >> 8), (byte)data.Length };
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    [TestMethod]
    public void ImageMagickStyleRawProfilesOfIptcAreRead()
    {
        byte[] iim = Iim("cap!");  // 9 bytes
        // 8BIM resource 0x0404 holding the datasets, padded to even
        var irb = new List<byte>(Encoding.ASCII.GetBytes("8BIM"));
        irb.AddRange(new byte[] { 0x04, 0x04, 0, 0 });
        irb.AddRange(new byte[] { 0, 0, 0, (byte)iim.Length });
        irb.AddRange(iim);
        if (iim.Length % 2 == 1) irb.Add(0);

        foreach (string wrapper in new[] { "8bim", "raw" })
        {
            byte[] payload = wrapper == "raw" ? iim : irb.ToArray();
            string text = "\nipct\n" + payload.Length.ToString().PadLeft(8) + Hex(payload);
            using Bitmap decoded = Decode(PngWithRawProfile("Raw profile type iptc", text));
            Assert.AreEqual("cap!", decoded.Metadata!.GetQuery("/iptc/{ushort=120}"), wrapper);
        }
    }

    [TestMethod]
    public void ARawProfileWithAWrongLengthOrBadHexIsIgnored()
    {
        byte[] iim = Iim("cap!");
        foreach (string text in new[]
                 {
                     "\nipct\n" + (iim.Length + 5).ToString().PadLeft(8) + Hex(iim),
                     "\nipct\n" + iim.Length.ToString().PadLeft(8) + "\nzzzz\n",
                     "\nipct\n" + 0.ToString().PadLeft(8) + "\n\n",
                 })
        {
            using Bitmap decoded = Decode(PngWithRawProfile("Raw profile type iptc", text));
            Assert.IsNull(decoded.GetPropertyItem(IptcId), text);
        }
    }

    // ── extended XMP ─────────────────────────────────────────────────────────

    private static string BigXmp(int properties)
    {
        var text = new StringBuilder();
        text.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">");
        text.Append("<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:my=\"urn:example:big\">");
        text.Append("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Big</rdf:li></rdf:Alt></dc:title>");
        text.Append("<my:Values><rdf:Seq>");
        for (int i = 0; i < properties; i++)
            text.Append("<rdf:li>value number ").Append(i).Append(" with some padding text to make it longer</rdf:li>");
        text.Append("</rdf:Seq></my:Values></rdf:Description></rdf:RDF></x:xmpmeta>");
        return text.ToString();
    }

    private static List<(int Start, byte[] Payload)> App1Segments(byte[] jpeg)
    {
        var found = new List<(int, byte[])>();
        for (int at = 2; at + 4 <= jpeg.Length && jpeg[at] == 0xFF;)
        {
            int marker = jpeg[at + 1];
            if (marker == 0xDA) break;
            int length = (jpeg[at + 2] << 8) | jpeg[at + 3];
            if (marker == 0xE1)
                found.Add((at, jpeg.Skip(at + 4).Take(length - 2).ToArray()));
            at += 2 + length;
        }
        return found;
    }

    [TestMethod]
    public void AnXmpPacketOverTheSegmentLimitIsWrittenAsExtendedXmp()
    {
        string xmp = BigXmp(2000);
        Assert.IsTrue(Encoding.UTF8.GetByteCount(xmp) > 140000);
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromXmp(xmp));
        byte[] file = Save(source, ImageFormat.Jpeg);

        var segments = App1Segments(file);
        string standard = "http://ns.adobe.com/xap/1.0/\0";
        string extension = "http://ns.adobe.com/xmp/extension/\0";
        var main = segments.Where(s => Encoding.ASCII.GetString(s.Payload, 0, Math.Min(s.Payload.Length, standard.Length)) == standard).ToList();
        var pieces = segments.Where(s => s.Payload.Length > extension.Length
            && Encoding.ASCII.GetString(s.Payload, 0, extension.Length) == extension).ToList();
        Assert.AreEqual(1, main.Count);
        Assert.IsTrue(pieces.Count >= 2, "the extension needs several segments: " + pieces.Count);
        Assert.IsTrue(main[0].Payload.Length <= 65533);
        foreach (var piece in pieces)
            Assert.IsTrue(piece.Payload.Length <= 65533);

        // independent reassembly: GUID names the MD5 of the extension, offsets tile the total
        string mainText = Encoding.UTF8.GetString(main[0].Payload, standard.Length, main[0].Payload.Length - standard.Length);
        string guid = Encoding.ASCII.GetString(pieces[0].Payload, extension.Length, 32);
        StringAssert.Contains(mainText, "HasExtendedXMP=\"" + guid + "\"");
        long total = ((long)pieces[0].Payload[extension.Length + 32] << 24) | ((long)pieces[0].Payload[extension.Length + 33] << 16)
            | ((long)pieces[0].Payload[extension.Length + 34] << 8) | pieces[0].Payload[extension.Length + 35];
        var assembled = new byte[total];
        long covered = 0;
        foreach (var piece in pieces)
        {
            int at = extension.Length;
            Assert.AreEqual(guid, Encoding.ASCII.GetString(piece.Payload, at, 32));
            long offset = ((long)piece.Payload[at + 36] << 24) | ((long)piece.Payload[at + 37] << 16) | ((long)piece.Payload[at + 38] << 8) | piece.Payload[at + 39];
            int dataLength = piece.Payload.Length - (at + 40);
            Assert.AreEqual(covered, offset);
            Buffer.BlockCopy(piece.Payload, at + 40, assembled, (int)offset, dataLength);
            covered += dataLength;
        }
        Assert.AreEqual(total, covered);
        Assert.AreEqual(guid, string.Concat(MD5.Create().ComputeHash(assembled).Select(b => b.ToString("X2"))));

        // the main packet holds the title, the extension the long list; strict decoding puts them together
        StringAssert.Contains(mainText, "Big");
        Assert.IsFalse(mainText.Contains("value number 1999"));
        using Bitmap decoded = Decode(file);
        string merged = Encoding.UTF8.GetString(decoded.GetPropertyItem(XmpId)!.Value);
        StringAssert.Contains(merged, "value number 1999");
        StringAssert.Contains(merged, "Big");
        Assert.IsFalse(merged.Contains("HasExtendedXMP"));
        Assert.AreEqual("Big", decoded.Metadata!.GetQuery("/xmp/dc:title"));
    }

    [TestMethod]
    public void ASmallXmpPacketNeedsNoExtension()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromXmp(BigXmp(10)));
        byte[] file = Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(2, App1Segments(file).Count, "Exif + XMP");
        Assert.IsFalse(Encoding.ASCII.GetString(file).Contains("xmp/extension"));
    }

    private static byte[] Corrupt(byte[] file, Func<int, byte[], bool> pick, Action<byte[]> change)
    {
        byte[] copy = (byte[])file.Clone();
        foreach (var (start, payload) in App1Segments(file))
            if (pick(start, payload))
            {
                var segment = new byte[payload.Length];
                Buffer.BlockCopy(copy, start + 4, segment, 0, segment.Length);
                change(segment);
                Buffer.BlockCopy(segment, 0, copy, start + 4, segment.Length);
                return copy;
            }
        throw new AssertFailedException("segment not found");
    }

    [TestMethod]
    public void ExtendedXmpThatIsDamagedOrIncompleteIsIgnoredAndTheMainPacketUsed()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromXmp(BigXmp(2000)));
        byte[] file = Save(source, ImageFormat.Jpeg);
        string extension = "http://ns.adobe.com/xmp/extension/\0";
        bool IsExtension(int start, byte[] payload) => payload.Length > extension.Length && Encoding.ASCII.GetString(payload, 0, extension.Length) == extension;

        // a flipped byte in the extension data: the digest does not match
        byte[] flipped = Corrupt(file, IsExtension, segment => segment[segment.Length - 1] ^= 0xFF);
        using (Bitmap decoded = Decode(flipped))
        {
            string text = Encoding.UTF8.GetString(decoded.GetPropertyItem(XmpId)!.Value);
            Assert.IsFalse(text.Contains("value number 1999"));
            StringAssert.Contains(text, "Big");
        }

        // a segment turned into an unknown one: the pieces no longer tile the total
        byte[] missing = Corrupt(file, IsExtension, segment => segment[10] = (byte)'Z');
        using (Bitmap decoded = Decode(missing))
        {
            string text = Encoding.UTF8.GetString(decoded.GetPropertyItem(XmpId)!.Value);
            Assert.IsFalse(text.Contains("value number 1999"));
            StringAssert.Contains(text, "Big");
        }
    }

    [TestMethod]
    public void ExtendedXmpIsSplitAtTheLimitAndMerged()
    {
        byte[] packet = Encoding.UTF8.GetBytes(BigXmp(3000));
        var split = ExtendedXmp.Split(packet, 65000);
        Assert.IsNotNull(split);
        Assert.IsTrue(split.Value.Main.Length <= 65000);
        Assert.IsTrue(split.Value.Extension.Length > 0);
        Assert.IsNull(ExtendedXmp.Split(Encoding.UTF8.GetBytes(BigXmp(5)), 65000), "a packet that fits is not split");
    }

    // ── GIF ──────────────────────────────────────────────────────────────────

    [TestMethod]
    public void GifKeepsXmpAndAComment()
    {
        using Bitmap source = CodecTestBuilders.Pattern(12, 8);
        source.SetPropertyItem(PropertyItem.FromXmp(BigXmp(5)));
        source.SetPropertyItem(PropertyItem.FromText(0x010F, "ignored by gif"));
        byte[] file = Save(source, ImageFormat.Gif);
        StringAssert.Contains(Encoding.ASCII.GetString(file), "XMP DataXMP");

        using Bitmap decoded = Decode(file);
        Assert.AreEqual("gif", decoded.Metadata!.Format);
        Assert.AreEqual("Big", decoded.Metadata.GetQuery("/xmp/dc:title"));
        Assert.IsNull(decoded.GetPropertyItem(0x010F), "a GIF file has no place for Exif tags");
        Assert.AreEqual(Encoding.UTF8.GetString(source.GetPropertyItem(XmpId)!.Value), Encoding.UTF8.GetString(decoded.GetPropertyItem(XmpId)!.Value));
        // pixels are unchanged by the metadata
        CodecTestBuilders.AssertSamePixels(Decode(Save(CodecTestBuilders.Pattern(12, 8), ImageFormat.Gif)), decoded);
    }

    [TestMethod]
    public void AGifCommentIsWrittenAndRead()
    {
        using Bitmap source = Blank("gif", 12, 8);
        source.Metadata!.SetQuery("/commentext/TextEntry", "A comment \u00FC\u65E5");
        byte[] file = Save(source, ImageFormat.Gif);
        using Bitmap decoded = Decode(file);
        Assert.AreEqual("A comment \u00FC\u65E5", decoded.Metadata!.GetQuery("/commentext/TextEntry"));
        using Bitmap again = RoundTrip(decoded, ImageFormat.Gif);
        Assert.AreEqual("A comment \u00FC\u65E5", again.Metadata!.GetQuery("/commentext/TextEntry"));
    }

    [TestMethod]
    public void GifMetadataIsWrittenToEveryFrameOfAnAnimationOnlyOnce()
    {
        var frames = new List<AnimationFrame>();
        for (int i = 0; i < 2; i++)
        {
            var pixels = new byte[6 * 6 * 4];
            for (int p = 0; p < pixels.Length; p += 4) { pixels[p] = (byte)(i * 100); pixels[p + 3] = 255; }
            frames.Add(new AnimationFrame(new Rectangle(0, 0, 6, 6), pixels) { DelayMilliseconds = 40 });
        }

        using var animation = new Bitmap(6, 6, PixelFormat.Format32bppArgb);
        animation.SetAnimationFrames(frames, 0);
        animation.Metadata = new BitmapMetadata("gif");
        animation.Metadata!.SetQuery("/commentext/TextEntry", "animated");
        animation.Metadata.SetQuery("/xmp/dc:title", "Animated");
        byte[] file = Save(animation, ImageFormat.Gif);
        Assert.AreEqual(1, CountOf(file, "XMP DataXMP"));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(2, decoded.GetFrameCount(FrameDimension.Time));
        Assert.AreEqual("animated", decoded.Metadata!.GetQuery("/commentext/TextEntry"));
        Assert.AreEqual("Animated", decoded.Metadata.GetQuery("/xmp/dc:title"));
    }

    private static int CountOf(byte[] data, string literal)
    {
        string text = Encoding.ASCII.GetString(data);
        int count = 0;
        for (int at = text.IndexOf(literal, StringComparison.Ordinal); at >= 0; at = text.IndexOf(literal, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    [TestMethod]
    public void AHandMadeGifWithACommentAndXmpIsRead()
    {
        byte[] plain;
        using (Bitmap pattern = CodecTestBuilders.Pattern(4, 4))
            plain = Save(pattern, ImageFormat.Gif);
        // after the header (6), logical screen descriptor (7) and the global colour table, insert a comment extension
        int flags = plain[10];
        int tableLength = (flags & 0x80) != 0 ? 3 * (1 << ((flags & 7) + 1)) : 0;
        int at = 13 + tableLength;
        byte[] comment = { 0x21, 0xFE, 5, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', 0 };
        using Bitmap decoded = Decode(CodecTestBuilders.Insert(plain, at, comment));
        Assert.AreEqual("hello", decoded.Metadata!.GetQuery("/commentext/TextEntry"));
    }

    // ── external oracle ──────────────────────────────────────────────────────

    /// <summary>
    /// Writes the files that <c>internal/Tests/VerifyTiffEncoderOutput.py</c> reads with Pillow, tifffile and its own decoders (into the folder
    /// <c>meta</c> of <c>DRIT_TIFF_ENCODER_EXPORT</c>). The values here and in the script must stay the same.
    /// </summary>
    [TestMethod]
    [TestCategory("TiffOracle")]
    public void ExportMetadataFilesForTheExternalOracle()
    {
        string? root = Environment.GetEnvironmentVariable("DRIT_TIFF_ENCODER_EXPORT");
        if (string.IsNullOrEmpty(root))
            return;
        string directory = Path.Combine(root, "meta");
        Directory.CreateDirectory(directory);

        foreach ((ImageFormat format, string extension) in new[] { (ImageFormat.Jpeg, "jpg"), (ImageFormat.Png, "png"), (ImageFormat.Tiff, "tif") })
        {
            using Bitmap source = Blank(ImageFormatName(format), 40, 30);
            BitmapMetadata md = source.Metadata!;
            md.SetQuery("/ifd/{ushort=271}", "Acme");
            md.SetQuery("/ifd/exif/{ushort=33434}", 0.004);
            md.SetQuery("/ifd/exif/{ushort=34855}", (ushort)800);
            md.SetQuery("/ifd/exif/{ushort=36867}", "2026:12:20 08:09:10");
            md.SetQuery("/ifd/gps/{ushort=1}", "N");
            md.SetQuery("/ifd/gps/{ushort=2}", new[] { 47.0, 30.0, 15.0 });
            md.SetQuery("/ifd/gps/{ushort=6}", 123.4);
            md.SetQuery("/iptc/{str=Caption}", "A caption");
            md.SetQuery("/iptc/{str=Keywords}", new[] { "red", "blue" });
            md.SetQuery("/xmp/dc:title", "A title");
            File.WriteAllBytes(Path.Combine(directory, "gps." + extension), Save(source, format));
        }

        using (Bitmap text = Blank("png", 20, 10))
        {
            text.Metadata!.SetQuery("/tEXt/{str=Title}", "Plain text");
            text.Metadata.SetQuery("/zTXt/{str=Description}", new string('d', 300) + " compressed");
            text.Metadata.SetQuery("/iTXt/{str=Comment}", "Gr\u00FC\u00DFe \u65E5\u672C");
            File.WriteAllBytes(Path.Combine(directory, "text.png"), Save(text, ImageFormat.Png));
        }

        using (Bitmap big = CodecTestBuilders.Pattern(8, 8))
        {
            big.SetPropertyItem(PropertyItem.FromXmp(BigXmp(2000)));
            File.WriteAllBytes(Path.Combine(directory, "extended-xmp.jpg"), Save(big, ImageFormat.Jpeg));
        }

        using (Bitmap gif = Blank("gif", 12, 8))
        {
            gif.Metadata!.SetQuery("/commentext/TextEntry", "A GIF comment");
            gif.Metadata.SetQuery("/xmp/dc:title", "A title");
            File.WriteAllBytes(Path.Combine(directory, "meta.gif"), Save(gif, ImageFormat.Gif));
        }
    }

    // ── formats without metadata ─────────────────────────────────────────────

    [TestMethod]
    public void BmpHasNoPlaceForMetadataAndIgnoresTheItems()
    {
        using Bitmap source = Blank("jpg");
        source.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        source.Metadata.SetQuery("/xmp/dc:title", "Title");
        byte[] file = Save(source, ImageFormat.Bmp);
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(0, decoded.PropertyItems.Length);
        Assert.IsNull(decoded.Metadata);
        byte[] plain;
        using (Bitmap pattern = CodecTestBuilders.Pattern(16, 10))
            plain = Save(pattern, ImageFormat.Bmp);
        CollectionAssert.AreEqual(plain, file, "the file is the same with and without items");
    }

    [TestMethod]
    public void WebpCannotBeSavedAtAll()
    {
        using Bitmap source = Blank("jpg");
        source.Metadata!.SetQuery("/ifd/{ushort=271}", "Acme");
        Assert.ThrowsException<NotSupportedException>(() => Save(source, ImageFormat.Webp));
    }
}
