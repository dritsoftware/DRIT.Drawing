using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Geometry;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>Property items: orientation, description and the other descriptive tags of TIFF and JPEG files.</summary>
[TestClass]
public class ImagePropertyTests
{
    private const int Description = 0x010E, Make = 0x010F, Model = 0x0110, Orientation = 0x0112, Software = 0x0131,
        DateTime = 0x0132, Artist = 0x013B, Copyright = 0x8298, Icc = 0x8773;

    // ── Builders ─────────────────────────────────────────────────────────────

    private static PropertyItem Text(int id, string text)
    {
        byte[] value = Encoding.ASCII.GetBytes(text + "\0");
        return new PropertyItem { Id = id, Len = value.Length, Type = 2, Value = value };
    }

    private static PropertyItem Short(int id, int value)
        => new PropertyItem { Id = id, Len = 2, Type = 3, Value = new[] { (byte)value, (byte)(value >> 8) } };

    private static PropertyItem Profile(int length, int seed)
    {
        var value = new byte[length];
        new Random(seed).NextBytes(value);
        WriteRgbSignature(value);
        return new PropertyItem { Id = Icc, Len = length, Type = 7, Value = value };
    }

    /// <summary>The colour space signature of an ICC profile (bytes 16 to 19): the encoders only write profiles that describe RGB pixels.</summary>
    private static void WriteRgbSignature(byte[] profile) => Encoding.ASCII.GetBytes("RGB ", 0, 4, profile, 16);

    private static string AsText(PropertyItem? item) => Encoding.ASCII.GetString(item!.Value).TrimEnd('\0');

    private static byte[] Save(Bitmap bitmap, ImageFormat format, EncoderParameters? parameters = null)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, format, parameters);
        return stream.ToArray();
    }

    private static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream, ImageDecodeLimits.Default);
    }

    private static EncoderParameters Compression(EncoderValue compression, int? tile = null, int? colorDepth = null)
    {
        var list = new List<EncoderParameter> { new EncoderParameter(Encoder.Compression, (long)compression) };
        if (tile != null) list.Add(new EncoderParameter(Encoder.TileSize, tile.Value));
        if (colorDepth != null) list.Add(new EncoderParameter(Encoder.ColorDepth, colorDepth.Value));
        return new EncoderParameters { Param = list.ToArray() };
    }

    private static Bitmap WithAllProperties(int width = 20, int height = 12)
    {
        Bitmap bitmap = CodecTestBuilders.Pattern(width, height);
        bitmap.SetPropertyItem(Short(Orientation, 6));
        bitmap.SetPropertyItem(Text(Description, "A long description that does not fit in a tag entry"));
        bitmap.SetPropertyItem(Text(Make, "Acme"));
        bitmap.SetPropertyItem(Text(Model, "Cam"));
        bitmap.SetPropertyItem(Text(Software, "DRIT.Drawing tests"));
        bitmap.SetPropertyItem(Text(DateTime, "2026:12:19 10:20:30"));
        bitmap.SetPropertyItem(Text(Artist, "Someone"));
        bitmap.SetPropertyItem(Text(Copyright, "(c) nobody"));
        return bitmap;
    }

    private static void AssertSameProperties(Bitmap expected, Bitmap actual, string context, bool skipIcc = false)
    {
        foreach (PropertyItem item in expected.PropertyItems)
        {
            if (skipIcc && item.Id == Icc) continue;
            PropertyItem? got = actual.GetPropertyItem(item.Id);
            Assert.IsNotNull(got, $"{context}: property 0x{item.Id:X4} is missing");
            Assert.AreEqual(item.Type, got.Type, $"{context}: type of 0x{item.Id:X4}");
            CollectionAssert.AreEqual(item.Value, got.Value, $"{context}: value of 0x{item.Id:X4}");
            Assert.AreEqual(item.Value.Length, got.Len, context);
        }
    }

    /// <summary>A little-endian or big-endian TIFF of one 2x1 grey page with the given extra tags, hand-made.</summary>
    private static byte[] HandMadeTiff(bool little, params (int Tag, int Type, int Count, byte[] Value)[] extra)
    {
        var tags = new List<(int Tag, int Type, int Count, byte[] Value)>
        {
            (256, 4, 1, Long(2, little)), (257, 4, 1, Long(1, little)), (258, 3, 1, Word(8, little)), (259, 3, 1, Word(1, little)),
            (262, 3, 1, Word(1, little)), (277, 3, 1, Word(1, little)), (278, 4, 1, Long(1, little)),
        };
        tags.AddRange(extra);
        tags.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        // strip offset and count are added last, once the layout is known
        int count = tags.Count + 2;
        int dataStart = 8 + 2 + 12 * count + 4;
        var directory = new MemoryStream();
        var data = new MemoryStream();
        var all = new List<(int Tag, int Type, int Count, byte[] Value)>(tags);
        all.Add((273, 4, 1, null!));
        all.Add((279, 4, 1, Long(2, little)));
        all.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        foreach (var (tag, type, n, value) in all)
        {
            directory.Write(Word(tag, little)); directory.Write(Word(type, little)); directory.Write(Long(n, little));
            if (tag == 273)
            {
                directory.Write(new byte[4]); // patched below
            }
            else if (value.Length <= 4)
            {
                var field = new byte[4];
                Array.Copy(value, field, value.Length);
                directory.Write(field);
            }
            else
            {
                directory.Write(Long(dataStart + (int)data.Length, little));
                data.Write(value);
                if ((value.Length & 1) != 0) data.WriteByte(0);
            }
        }

        int stripOffset = dataStart + (int)data.Length;
        byte[] dir = directory.ToArray();
        int at = all.FindIndex(e => e.Tag == 273) * 12 + 8;
        Array.Copy(Long(stripOffset, little), 0, dir, at, 4);

        var file = new MemoryStream();
        file.Write(new[] { (byte)(little ? 'I' : 'M'), (byte)(little ? 'I' : 'M') });
        file.Write(Word(42, little));
        file.Write(Long(8, little));
        file.Write(Word(count, little));
        file.Write(dir);
        file.Write(Long(0, little));
        file.Write(data.ToArray());
        file.Write(new byte[] { 10, 200 });
        return file.ToArray();
    }

    private static byte[] Word(int v, bool little) => little ? new[] { (byte)v, (byte)(v >> 8) } : new[] { (byte)(v >> 8), (byte)v };

    private static byte[] Long(int v, bool little)
        => little ? new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) } : new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    private static (int, int, int, byte[]) Ascii(int tag, string text)
    {
        byte[] value = Encoding.ASCII.GetBytes(text + "\0");
        return (tag, 2, value.Length, value);
    }

    // ── The API ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void ItemsCanBeSetReplacedListedAndRemoved()
    {
        using var bitmap = new Bitmap(4, 4);
        Assert.AreEqual(0, bitmap.GetPropertyIdList().Length);

        bitmap.SetPropertyItem(Short(Orientation, 3));
        bitmap.SetPropertyItem(Text(Software, "x"));
        CollectionAssert.AreEquivalent(new[] { Orientation, Software }, bitmap.GetPropertyIdList());
        Assert.AreEqual(2, bitmap.PropertyItems.Length);

        bitmap.SetPropertyItem(Short(Orientation, 8));
        Assert.AreEqual(2, bitmap.GetPropertyIdList().Length, "same ID replaces");
        Assert.AreEqual(8, bitmap.GetPropertyItem(Orientation)!.Value[0]);

        bitmap.RemovePropertyItem(Orientation);
        Assert.IsNull(bitmap.GetPropertyItem(Orientation));
        bitmap.RemovePropertyItem(Orientation); // nothing there: no error
        bitmap.RemovePropertyItem(Software);
        Assert.AreEqual(0, bitmap.PropertyItems.Length);
    }

    [TestMethod]
    public void ItemsAreCopiedOnTheWayInAndOut()
    {
        using var bitmap = new Bitmap(4, 4);
        PropertyItem given = Short(Orientation, 6);
        bitmap.SetPropertyItem(given);
        given.Value[0] = 1;
        PropertyItem got = bitmap.GetPropertyItem(Orientation)!;
        Assert.AreEqual(6, got.Value[0]);
        got.Value[0] = 2;
        Assert.AreEqual(6, bitmap.GetPropertyItem(Orientation)!.Value[0]);
        bitmap.PropertyItems[0].Value[0] = 3;
        Assert.AreEqual(6, bitmap.GetPropertyItem(Orientation)!.Value[0]);
    }

    [TestMethod]
    public void BadItemsAreRefused()
    {
        using var bitmap = new Bitmap(4, 4);
        Assert.ThrowsException<ArgumentNullException>(() => bitmap.SetPropertyItem(null!));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SetPropertyItem(new PropertyItem { Id = 70000, Len = 0, Type = 1, Value = new byte[0] }));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => bitmap.SetPropertyItem(new PropertyItem { Id = -1, Len = 0, Type = 1, Value = new byte[0] }));
        Assert.ThrowsException<ArgumentException>(() => bitmap.SetPropertyItem(new PropertyItem { Id = 5, Len = 3, Type = 1, Value = new byte[2] }));
        Assert.ThrowsException<ArgumentException>(() => bitmap.SetPropertyItem(new PropertyItem { Id = 5, Len = 0, Type = 1, Value = null! }));
    }

    [TestMethod]
    public void ClonesKeepTheirOwnItems()
    {
        using Bitmap source = WithAllProperties();
        using var copy = (Bitmap)source.Clone();
        AssertSameProperties(source, copy, "clone");
        copy.SetPropertyItem(Short(Orientation, 1));
        Assert.AreEqual(6, source.GetPropertyItem(Orientation)!.Value[0]);

        using Bitmap region = source.Clone(new Rectangle(0, 0, 5, 5), PixelFormat.Format32bppArgb);
        AssertSameProperties(source, region, "region clone");
    }

    /// <summary>
    /// The mapping documented on <see cref="Bitmap.GetPropertyItem"/> and in the TIFF plan, against the upright layouts Pillow's
    /// <c>ImageOps.exif_transpose</c> gives for a 3x2 picture numbered 1 to 6 row by row.
    /// </summary>
    [TestMethod]
    public void TheDocumentedRotateFlipTypeAppliesEachOrientation()
    {
        var cases = new (int Orientation, RotateFlipType Type, int[][] Expected)[]
        {
            (2, RotateFlipType.RotateNoneFlipX, new[] { new[] { 3, 2, 1 }, new[] { 6, 5, 4 } }),
            (3, RotateFlipType.Rotate180FlipNone, new[] { new[] { 6, 5, 4 }, new[] { 3, 2, 1 } }),
            (4, RotateFlipType.Rotate180FlipX, new[] { new[] { 4, 5, 6 }, new[] { 1, 2, 3 } }),
            (5, RotateFlipType.Rotate90FlipX, new[] { new[] { 1, 4 }, new[] { 2, 5 }, new[] { 3, 6 } }),
            (6, RotateFlipType.Rotate90FlipNone, new[] { new[] { 4, 1 }, new[] { 5, 2 }, new[] { 6, 3 } }),
            (7, RotateFlipType.Rotate270FlipX, new[] { new[] { 6, 3 }, new[] { 5, 2 }, new[] { 4, 1 } }),
            (8, RotateFlipType.Rotate270FlipNone, new[] { new[] { 3, 6 }, new[] { 2, 5 }, new[] { 1, 4 } }),
        };

        foreach (var (orientation, type, expected) in cases)
        {
            using var picture = new Bitmap(3, 2);
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                picture.SetPixel(x, y, Color.FromArgb(255, y * 3 + x + 1, 0, 0));
            picture.RotateFlip(type);
            Assert.AreEqual(expected.Length, picture.Height, "orientation " + orientation);
            Assert.AreEqual(expected[0].Length, picture.Width, "orientation " + orientation);
            for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
                Assert.AreEqual(expected[y][x], picture.GetPixel(x, y).R, $"orientation {orientation} at ({x},{y})");
        }
    }

    // ── TIFF ─────────────────────────────────────────────────────────────────

    public static IEnumerable<object[]> TiffOptions()
    {
        yield return new object[] { null!, "default" };
        yield return new object[] { Compression(EncoderValue.CompressionLZW), "lzw" };
        yield return new object[] { Compression(EncoderValue.CompressionDeflate, tile: 16), "deflate tiles" };
        yield return new object[] { Compression(EncoderValue.CompressionPackBits, colorDepth: 8), "palette/grey" };
        yield return new object[] { Compression(EncoderValue.CompressionCCITT4, colorDepth: 1), "ccitt" };
        yield return new object[] { Compression(EncoderValue.CompressionJpeg, colorDepth: 24), "jpeg" };
    }

    [TestMethod]
    [DynamicData(nameof(TiffOptions), DynamicDataSourceType.Method)]
    public void TiffKeepsEveryDescriptiveItem(EncoderParameters? parameters, string name)
    {
        using Bitmap source = WithAllProperties();
        source.SetPropertyItem(Profile(300, 4));
        byte[] file = Save(source, ImageFormat.Tiff, parameters);
        using Bitmap decoded = Decode(file);
        AssertSameProperties(source, decoded, name);
        Assert.AreEqual(source.PropertyItems.Length, decoded.PropertyItems.Length, name);
    }

    [TestMethod]
    public void TiffDirectoriesWithPropertiesStayInTagOrder()
    {
        using Bitmap source = WithAllProperties();
        source.SetPropertyItem(Profile(777, 1));
        foreach (EncoderParameters? parameters in new[] { null, Compression(EncoderValue.CompressionLZW), Compression(EncoderValue.CompressionNone, tile: 16, colorDepth: 32) })
        {
            byte[] file = Save(source, ImageFormat.Tiff, parameters);
            int ifd = BitConverter.ToInt32(file, 4);
            int count = BitConverter.ToUInt16(file, ifd);
            int previous = -1;
            for (int i = 0; i < count; i++)
            {
                int tag = BitConverter.ToUInt16(file, ifd + 2 + 12 * i);
                Assert.IsTrue(tag > previous, $"tag {tag} after {previous}");
                previous = tag;
            }
        }
    }

    [TestMethod]
    public void TiffWithoutPropertiesIsUnchanged()
    {
        // No property items: the file is the one written before property items existed (see the golden-bytes tests).
        using var source = new Bitmap(9, 7, PixelFormat.Format24bppRgb);
        byte[] file = Save(source, ImageFormat.Tiff);
        int ifd = BitConverter.ToInt32(file, 4);
        Assert.AreEqual(12, BitConverter.ToUInt16(file, ifd));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(0, decoded.PropertyItems.Length);
    }

    [TestMethod]
    public void TiffPagesHaveTheirOwnItems()
    {
        using Bitmap first = CodecTestBuilders.Pattern(10, 10);
        using Bitmap second = CodecTestBuilders.Pattern(12, 8);
        first.SetPropertyItem(Short(Orientation, 6));
        first.SetPropertyItem(Text(Description, "first page"));
        second.SetPropertyItem(Short(Orientation, 3));

        using var stream = new MemoryStream();
        first.Save(stream, ImageFormat.Tiff, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.MultiFrame) } });
        first.SaveAdd(second, new EncoderParameters { Param = new[] { new EncoderParameter(Encoder.SaveFlag, (long)EncoderValue.LastFrame) } });

        stream.Position = 0;
        using var decoded = new Bitmap(stream);
        Assert.AreEqual(6, decoded.GetPropertyItem(Orientation)!.Value[0]);
        Assert.AreEqual("first page", AsText(decoded.GetPropertyItem(Description)));

        decoded.SelectActiveFrame(FrameDimension.Page, 1);
        Assert.AreEqual(3, decoded.GetPropertyItem(Orientation)!.Value[0]);
        Assert.IsNull(decoded.GetPropertyItem(Description));

        decoded.SelectActiveFrame(FrameDimension.Page, 0);
        Assert.AreEqual("first page", AsText(decoded.GetPropertyItem(Description)));
    }

    [TestMethod]
    public void OrientationIsReportedAndNeverApplied()
    {
        using Bitmap source = CodecTestBuilders.Pattern(13, 5);
        source.SetPropertyItem(Short(Orientation, 6));
        using Bitmap decoded = Decode(Save(source, ImageFormat.Tiff));
        Assert.AreEqual(13, decoded.Width);
        Assert.AreEqual(5, decoded.Height);
        CodecTestBuilders.AssertSamePixels(source, decoded, "pixels stay as stored");
        Assert.AreEqual(6, decoded.GetPropertyItem(Orientation)!.Value[0]);
    }

    [TestMethod]
    public void ItemsThatCannotBeWrittenAreLeftOut()
    {
        using Bitmap source = CodecTestBuilders.Pattern(6, 6);
        source.SetPropertyItem(Short(Orientation, 9));                                                        // out of range
        source.SetPropertyItem(new PropertyItem { Id = Description, Len = 2, Type = 3, Value = new byte[2] }); // text with a SHORT type
        source.SetPropertyItem(new PropertyItem { Id = Icc, Len = 10, Type = 7, Value = new byte[10] });       // too short for a profile
        source.SetPropertyItem(new PropertyItem { Id = 0x0100, Len = 4, Type = 4, Value = new byte[4] });      // ImageWidth: describes the pixels
        using var plain = new Bitmap(6, 6);
        byte[] withItems = Save(source, ImageFormat.Tiff), without = Save(plain, ImageFormat.Tiff);
        Assert.AreEqual(BitConverter.ToUInt16(without, BitConverter.ToInt32(without, 4)), BitConverter.ToUInt16(withItems, BitConverter.ToInt32(withItems, 4)),
            "no extra tags in the TIFF directory");
        Assert.AreEqual(-1, IndexOf(Save(source, ImageFormat.Jpeg), new byte[] { 0xFF, 0xE1 }), "no Exif block in the JPEG");
        foreach (ImageFormat format in new[] { ImageFormat.Tiff, ImageFormat.Jpeg })
        {
            using Bitmap decoded = Decode(Save(source, format));
            Assert.AreEqual(0, decoded.PropertyItems.Length, format.ToString());
        }
    }

    [TestMethod]
    public void TextWithoutATerminatorIsTerminated()
    {
        using Bitmap source = CodecTestBuilders.Pattern(6, 6);
        source.SetPropertyItem(new PropertyItem { Id = Software, Len = 5, Type = 2, Value = Encoding.ASCII.GetBytes("Hello") });
        using Bitmap decoded = Decode(Save(source, ImageFormat.Tiff));
        CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("Hello\0"), decoded.GetPropertyItem(Software)!.Value);
    }

    [TestMethod]
    public void HandMadeTiffsOfBothByteOrdersGiveTheirItems()
    {
        foreach (bool little in new[] { true, false })
        {
            byte[] file = HandMadeTiff(little,
                (Orientation, 3, 1, Word(8, little)),
                Ascii(Description, "a description longer than four bytes"),
                Ascii(Make, "abc"),                   // fits in the entry
                Ascii(Software, "Soft"),              // four bytes with the NUL: still in the entry
                (Icc, 7, 130, new byte[130]));
            using Bitmap decoded = Decode(file);
            Assert.AreEqual(2, decoded.Width);
            Assert.AreEqual(8, decoded.GetPropertyItem(Orientation)!.Value[0], little ? "LE" : "BE");
            Assert.AreEqual(0, decoded.GetPropertyItem(Orientation)!.Value[1]);
            Assert.AreEqual("a description longer than four bytes", AsText(decoded.GetPropertyItem(Description)));
            Assert.AreEqual("abc", AsText(decoded.GetPropertyItem(Make)));
            Assert.AreEqual("Soft", AsText(decoded.GetPropertyItem(Software)));
            Assert.AreEqual(130, decoded.GetPropertyItem(Icc)!.Len);
        }
    }

    [TestMethod]
    public void DamagedDescriptiveTagsAreSkippedNotFatal()
    {
        byte[] file = HandMadeTiff(true,
            (Orientation, 3, 1, Word(0, true)),                           // 0 is not an orientation
            (Software, 2, 3000, new byte[8]),                              // count larger than the data: points outside the file
            (Artist, 4, 1, new byte[] { 1, 0, 0, 0 }),                     // wrong type for text
            (Copyright, 2, 6, Encoding.ASCII.GetBytes("fine\0\0")));
        // The Software entry's value offset is made to point past the end of the file.
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(2, decoded.Width);
        Assert.IsNull(decoded.GetPropertyItem(Orientation));
        Assert.IsNull(decoded.GetPropertyItem(Artist));
        Assert.AreEqual("fine", AsText(decoded.GetPropertyItem(Copyright)));
    }

    [TestMethod]
    public void OrientationOutsideOneToEightIsIgnored()
    {
        foreach (int value in new[] { 0, 9, 255, 65535 })
        {
            using Bitmap decoded = Decode(HandMadeTiff(true, (Orientation, 3, 1, Word(value, true))));
            Assert.IsNull(decoded.GetPropertyItem(Orientation), "value " + value);
        }
    }

    // ── JPEG ─────────────────────────────────────────────────────────────────

    [TestMethod]
    public void JpegKeepsTheDescriptiveItemsInAnExifBlock()
    {
        using Bitmap source = WithAllProperties(32, 24);
        byte[] file = Save(source, ImageFormat.Jpeg);
        Assert.IsTrue(IndexOf(file, new byte[] { 0xFF, 0xE1 }) > 0, "an Exif APP1 segment");
        using Bitmap decoded = Decode(file);
        AssertSameProperties(source, decoded, "jpeg");
        Assert.AreEqual(source.PropertyItems.Length, decoded.PropertyItems.Length);
    }

    [TestMethod]
    public void JpegWithoutItemsHasNoExifBlock()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        byte[] file = Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(-1, IndexOf(file, new byte[] { 0xFF, 0xE1 }));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(0, decoded.PropertyItems.Length);
    }

    [TestMethod]
    public void JpegIccProfileIsNotPartOfTheExifBlock()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        source.SetPropertyItem(Profile(500, 1));
        byte[] file = Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(-1, IndexOf(file, new byte[] { 0xFF, 0xE1 }), "the profile is in APP2 segments, not in an Exif block");
        using Bitmap decoded = Decode(file);
        CollectionAssert.AreEqual(source.GetPropertyItem(Icc)!.Value, decoded.GetPropertyItem(Icc)!.Value);
    }

    [TestMethod]
    public void AnExifBlockThatFillsTheSegmentLeavesOutTheLongestText()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        source.SetPropertyItem(Short(Orientation, 6));
        source.SetPropertyItem(new PropertyItem { Id = Description, Len = 70000, Type = 2, Value = new byte[70000] });
        source.SetPropertyItem(Text(Software, "kept"));
        using Bitmap decoded = Decode(Save(source, ImageFormat.Jpeg));
        Assert.AreEqual(6, decoded.GetPropertyItem(Orientation)!.Value[0]);
        Assert.AreEqual("kept", AsText(decoded.GetPropertyItem(Software)));
        Assert.IsNull(decoded.GetPropertyItem(Description));
    }

    private static byte[] ExifBlock(bool little, int orientation, bool badTextOffset = false)
    {
        var tiff = new MemoryStream();
        tiff.Write(new[] { (byte)(little ? 'I' : 'M'), (byte)(little ? 'I' : 'M') });
        tiff.Write(Word(42, little));
        tiff.Write(Long(8, little));
        tiff.Write(Word(2, little));
        // Orientation, SHORT
        tiff.Write(Word(Orientation, little)); tiff.Write(Word(3, little)); tiff.Write(Long(1, little));
        tiff.Write(Word(orientation, little)); tiff.Write(new byte[2]);
        // Description, ASCII "Hello world\0" at the end
        tiff.Write(Word(Description, little)); tiff.Write(Word(2, little)); tiff.Write(Long(12, little));
        tiff.Write(Long(badTextOffset ? 100000 : 8 + 2 + 24 + 4, little));
        tiff.Write(Long(0, little));
        tiff.Write(Encoding.ASCII.GetBytes("Hello world\0"));
        byte[] body = tiff.ToArray();
        var payload = new byte[6 + body.Length];
        Array.Copy(Encoding.ASCII.GetBytes("Exif\0\0"), payload, 6);
        Array.Copy(body, 0, payload, 6, body.Length);
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF; segment[1] = 0xE1;
        segment[2] = (byte)((payload.Length + 2) >> 8); segment[3] = (byte)(payload.Length + 2);
        Array.Copy(payload, 0, segment, 4, payload.Length);
        return segment;
    }

    private static byte[] JpegWithExif(byte[] exifSegment)
    {
        using Bitmap plain = CodecTestBuilders.Pattern(16, 16);
        byte[] jpeg = Save(plain, ImageFormat.Jpeg);
        return CodecTestBuilders.Insert(jpeg, 2, exifSegment); // right after SOI
    }

    [TestMethod]
    public void ExifOfEitherByteOrderIsRead()
    {
        foreach (bool little in new[] { true, false })
        foreach (int orientation in new[] { 1, 2, 3, 4, 5, 6, 7, 8 })
        {
            using Bitmap decoded = Decode(JpegWithExif(ExifBlock(little, orientation)));
            PropertyItem item = decoded.GetPropertyItem(Orientation)!;
            Assert.AreEqual(orientation, item.Value[0] | (item.Value[1] << 8), little ? "LE" : "BE");
            Assert.AreEqual(3, item.Type);
            Assert.AreEqual("Hello world", AsText(decoded.GetPropertyItem(Description)));
            Assert.AreEqual(16, decoded.Width, "the picture is not rotated");
        }
    }

    [TestMethod]
    public void ABadExifOrientationOrOffsetIsSkipped()
    {
        using (Bitmap decoded = Decode(JpegWithExif(ExifBlock(true, 9))))
            Assert.IsNull(decoded.GetPropertyItem(Orientation));
        using (Bitmap decoded = Decode(JpegWithExif(ExifBlock(true, 6, badTextOffset: true))))
        {
            Assert.AreEqual(6, decoded.GetPropertyItem(Orientation)!.Value[0]);
            Assert.IsNull(decoded.GetPropertyItem(Description));
        }
    }

    [TestMethod]
    public void DamagedExifNeverBreaksTheDecoder()
    {
        byte[] exif = ExifBlock(true, 6);
        byte[] file = JpegWithExif(exif);
        var random = new Random(3);
        for (int round = 0; round < 300; round++)
        {
            byte[] damaged = (byte[])file.Clone();
            for (int k = 0; k < 3; k++) damaged[2 + random.Next(exif.Length)] ^= (byte)(1 << random.Next(8));
            try { using Bitmap _ = Decode(damaged); }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or EndOfStreamException) { }
        }
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        for (int i = 0; i + pattern.Length <= data.Length; i++)
        {
            int j = 0;
            while (j < pattern.Length && data[i + j] == pattern[j]) j++;
            if (j == pattern.Length) return i;
        }

        return -1;
    }


    // ── PNG, XMP, IPTC and ICC profiles ──────────────────────────────────────

    private const int XmpId = 0x02BC, IptcId = 0x83BB;

    private const string XmpDocument =
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
        "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">" +
        "<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Gr\u00FC\u00DFe</rdf:li></rdf:Alt></dc:title>" +
        "<dc:subject><rdf:Bag><rdf:li>red</rdf:li><rdf:li>blue</rdf:li></rdf:Bag></dc:subject>" +
        "</rdf:Description></rdf:RDF></x:xmpmeta>";

    private static readonly KeyValuePair<int, string>[] IptcDatasets =
    {
        new(5, "Object"), new(25, "red"), new(25, "blue"), new(80, "J. Photographer"), new(120, "Gr\u00FC\u00DFe \u65E5\u672C"),
    };

    private static Bitmap WithXmpAndIptc(int width = 24, int height = 16)
    {
        Bitmap bitmap = WithAllProperties(width, height);
        bitmap.SetPropertyItem(PropertyItem.FromXmp(XmpDocument));
        bitmap.SetPropertyItem(PropertyItem.FromIptc(IptcDatasets));
        return bitmap;
    }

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

    private static byte[] ChunkData(byte[] png, string type)
    {
        for (int at = 8; at + 8 <= png.Length;)
        {
            int length = (int)(((uint)png[at] << 24) | ((uint)png[at + 1] << 16) | ((uint)png[at + 2] << 8) | png[at + 3]);
            if (Encoding.ASCII.GetString(png, at + 4, 4) == type)
                return png.AsSpan(at + 8, length).ToArray();
            at += 12 + length;
        }
        throw new AssertFailedException("no " + type + " chunk");
    }

    private static string XmpText(Bitmap bitmap) => Encoding.UTF8.GetString(bitmap.GetPropertyItem(XmpId)!.Value);

    [TestMethod]
    public void PngKeepsTheDescriptiveItemsXmpAndProfile()
    {
        using Bitmap source = WithXmpAndIptc();
        source.SetPropertyItem(Profile(300, 4));
        byte[] file = Save(source, ImageFormat.Png);

        List<string> types = ChunkTypes(file);
        int idat = types.IndexOf("IDAT");
        foreach (string type in new[] { "iCCP", "eXIf", "iTXt" })
            Assert.IsTrue(types.IndexOf(type) is > 0 && types.IndexOf(type) < idat, type + " before the image data");
        Assert.IsTrue(types.IndexOf("iCCP") < types.IndexOf("IDAT"));

        using Bitmap decoded = Decode(file);
        AssertSameProperties(source, decoded, "png");
        Assert.AreEqual("Acme", AsText(decoded.GetPropertyItem(Make)));
        Assert.AreEqual(6, decoded.GetPropertyItem(Orientation)!.Value[0]);
        CollectionAssert.AreEqual(source.GetPropertyItem(Icc)!.Value, decoded.GetPropertyItem(Icc)!.Value);
        Assert.AreEqual(XmpText(source), XmpText(decoded));
    }

    [TestMethod]
    public void PngWithoutItemsHasNoMetadataChunks()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        List<string> types = ChunkTypes(Save(source, ImageFormat.Png));
        types.RemoveAll(type => type == "PLTE" || type == "tRNS");   // a picture of few colours is written with a palette
        CollectionAssert.AreEqual(new[] { "IHDR", "pHYs", "IDAT", "IEND" }, types);
        using Bitmap decoded = Decode(Save(source, ImageFormat.Png));
        Assert.AreEqual(0, decoded.PropertyItems.Length);
        Assert.IsNull(decoded.Metadata);
    }

    [TestMethod]
    public void PngMetadataIsQueriedLikeJpegAndTiff()
    {
        using Bitmap source = WithXmpAndIptc();
        using Bitmap decoded = Decode(Save(source, ImageFormat.Png));
        BitmapMetadata metadata = decoded.Metadata!;
        Assert.AreEqual("png", metadata.Format);
        Assert.AreEqual("Acme", metadata.GetQuery("/ifd/{ushort=271}"));
        Assert.AreEqual((ushort)6, metadata.GetQuery("/ifd/{ushort=274}"));
        Assert.AreEqual("Gr\u00FC\u00DFe", metadata.GetQuery("/xmp/dc:title"));
        CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])metadata.GetQuery("/xmp/dc:subject")!);
    }

    [TestMethod]
    public void AnimatedPngKeepsTheItems()
    {
        var frames = new List<AnimationFrame>();
        for (int i = 0; i < 2; i++)
        {
            using Bitmap picture = CodecTestBuilders.Pattern(6, 6);
            var pixels = new byte[6 * 6 * 4];
            for (int y = 0; y < 6; y++)
            for (int x = 0; x < 6; x++)
            {
                Color c = picture.GetPixel(x, y);
                int at = (y * 6 + x) * 4;
                pixels[at] = (byte)(c.B + i); pixels[at + 1] = c.G; pixels[at + 2] = c.R; pixels[at + 3] = 255;
            }
            frames.Add(new AnimationFrame(new Rectangle(0, 0, 6, 6), pixels) { DelayMilliseconds = 40 });
        }
        using var animation = new Bitmap(6, 6, PixelFormat.Format32bppArgb);
        animation.SetAnimationFrames(frames, 0);
        animation.SetPropertyItem(Text(Make, "Acme"));
        animation.SetPropertyItem(PropertyItem.FromXmp(XmpDocument));
        byte[] file = Save(animation, ImageFormat.Png);
        Assert.IsTrue(ChunkTypes(file).IndexOf("eXIf") < ChunkTypes(file).IndexOf("acTL"));
        using Bitmap decoded = Decode(file);
        Assert.AreEqual(2, decoded.GetFrameCount(FrameDimension.Time));
        Assert.AreEqual("Acme", AsText(decoded.GetPropertyItem(Make)));
        Assert.AreEqual(XmpText(animation), XmpText(decoded));
    }

    [TestMethod]
    public void XmpAndIptcAreWrittenToJpegAndTiffAndRead()
    {
        foreach (ImageFormat format in new[] { ImageFormat.Jpeg, ImageFormat.Tiff })
        {
            using Bitmap source = WithXmpAndIptc();
            using Bitmap decoded = Decode(Save(source, format));
            Assert.AreEqual(XmpText(source), XmpText(decoded), format.ToString());
            CollectionAssert.AreEqual(source.GetPropertyItem(IptcId)!.Value, decoded.GetPropertyItem(IptcId)!.Value, format.ToString());
            BitmapMetadata metadata = decoded.Metadata!;
            Assert.AreEqual("Gr\u00FC\u00DFe", metadata.GetQuery("/xmp/dc:title"), format.ToString());
            CollectionAssert.AreEqual(new[] { "red", "blue" }, (string[])metadata.GetQuery("/iptc/{str=Keywords}")!, format.ToString());
            Assert.AreEqual("Gr\u00FC\u00DFe \u65E5\u672C", metadata.GetQuery("/iptc/{str=Caption}"), format.ToString());
            Assert.AreEqual("Object", metadata.GetQuery("/iptc/{ushort=5}"), format.ToString());
        }
    }

    [TestMethod]
    public void ADecodedFileWritesItsMetadataAgain()
    {
        foreach (ImageFormat format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff })
        {
            using Bitmap source = WithXmpAndIptc();
            source.SetPropertyItem(Profile(200, 8));
            using Bitmap first = Decode(Save(source, format));
            using Bitmap second = Decode(Save(first, format));
            AssertSameProperties(first, second, format.ToString());
            Assert.AreEqual(first.PropertyItems.Length, second.PropertyItems.Length, format.ToString());
        }
    }

    [TestMethod]
    public void JpegWritesTheIccProfileInChunks()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        source.SetPropertyItem(Profile(150_000, 3)); // three APP2 segments
        byte[] file = Save(source, ImageFormat.Jpeg);
        int chunks = 0;
        for (int at = 2; at + 4 < file.Length && file[at] == 0xFF && file[at + 1] != 0xDA;)
        {
            int length = (file[at + 2] << 8) | file[at + 3];
            if (file[at + 1] == 0xE2 && Encoding.ASCII.GetString(file, at + 4, 11) == "ICC_PROFILE")
            {
                chunks++;
                Assert.AreEqual(chunks, file[at + 16], "sequence number");
                Assert.AreEqual(3, file[at + 17], "count");
            }
            at += 2 + length;
        }

        Assert.AreEqual(3, chunks);
        using Bitmap decoded = Decode(file);
        CollectionAssert.AreEqual(source.GetPropertyItem(Icc)!.Value, decoded.GetPropertyItem(Icc)!.Value);
    }

    [TestMethod]
    public void OnlyXmpGivesAnEmptyExifBlockAndTheFileIsAlsoStrictlyValid()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        source.SetPropertyItem(PropertyItem.FromXmp(XmpDocument));
        byte[] file = Save(source, ImageFormat.Jpeg);
        using (new StrictConformanceScope())
        {
            using Bitmap decoded = Decode(file);
            Assert.AreEqual(XmpText(source), XmpText(decoded));
            Assert.IsNull(decoded.GetPropertyItem(Orientation));
        }
    }

    [TestMethod]
    public void AnXmpPacketThatDoesNotFitAJpegSegmentIsLeftOutOfTheJpegOnly()
    {
        using Bitmap source = CodecTestBuilders.Pattern(16, 16);
        source.SetPropertyItem(Text(Make, "Acme"));
        string big = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><!--" + new string('a', 70_000) + "--></x:xmpmeta>";
        source.SetPropertyItem(PropertyItem.FromXmp(big));
        using (Bitmap jpeg = Decode(Save(source, ImageFormat.Jpeg)))
        {
            Assert.IsNull(jpeg.GetPropertyItem(XmpId));
            Assert.AreEqual("Acme", AsText(jpeg.GetPropertyItem(Make)));
        }

        foreach (ImageFormat format in new[] { ImageFormat.Png, ImageFormat.Tiff })
        {
            using Bitmap decoded = Decode(Save(source, format));
            Assert.AreEqual(XmpText(source), XmpText(decoded), format.ToString());
        }
    }

    [TestMethod]
    public void XmpIsWrappedInAPacketOnce()
    {
        string withDeclaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + XmpDocument;
        string packet = Encoding.UTF8.GetString(PropertyItem.FromXmp(withDeclaration).Value);
        Assert.IsTrue(packet.StartsWith("<?xpacket begin=", StringComparison.Ordinal));
        Assert.IsTrue(packet.TrimEnd().EndsWith("<?xpacket end=\"w\"?>", StringComparison.Ordinal));
        Assert.IsFalse(packet.Contains("<?xml", StringComparison.Ordinal), "the declaration is dropped");
        Assert.AreEqual(1, packet.Split(new[] { "<?xpacket begin" }, StringSplitOptions.None).Length - 1);

        string again = Encoding.UTF8.GetString(PropertyItem.FromXmp(packet).Value);
        Assert.AreEqual(packet, again, "a packet is kept as it is");
    }

    [TestMethod]
    public void BadXmpIsRefusedByTheFactoryAndLeftOutWhenSetByHand()
    {
        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromXmp("<a><b></a>"));
        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromXmp(""));
        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromXmp("<!DOCTYPE a [<!ENTITY e \"x\">]><a>&e;</a>"));
        Assert.ThrowsException<ArgumentNullException>(() => PropertyItem.FromXmp(null!));

        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        byte[] broken = Encoding.UTF8.GetBytes("<a><b></a>");
        source.SetPropertyItem(new PropertyItem { Id = XmpId, Len = broken.Length, Type = 1, Value = broken });
        byte[] notUtf8 = { 0x3C, 0x61, 0x3E, 0xFF, 0xFE, 0x3C, 0x2F, 0x61, 0x3E };
        using var other = CodecTestBuilders.Pattern(8, 8);
        other.SetPropertyItem(new PropertyItem { Id = XmpId, Len = notUtf8.Length, Type = 1, Value = notUtf8 });
        foreach (Bitmap bitmap in new[] { source, other })
        foreach (ImageFormat format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff })
            Assert.IsNull(Decode(Save(bitmap, format)).GetPropertyItem(XmpId), format.ToString());
    }

    [TestMethod]
    public void IptcDatasetsAreBuiltAndValidated()
    {
        PropertyItem item = PropertyItem.FromIptc(new[] { new KeyValuePair<int, string>(25, "red"), new KeyValuePair<int, string>(25, "blue") });
        Assert.AreEqual(IptcId, item.Id);
        Assert.AreEqual(7, item.Type);
        // 1:90 = UTF-8, then two keywords
        CollectionAssert.AreEqual(new byte[] { 0x1C, 1, 90, 0, 3, 0x1B, 0x25, 0x47, 0x1C, 2, 25, 0, 3, (byte)'r', (byte)'e', (byte)'d',
            0x1C, 2, 25, 0, 4, (byte)'b', (byte)'l', (byte)'u', (byte)'e' }, item.Value);

        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromIptc(Array.Empty<KeyValuePair<int, string>>()));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => PropertyItem.FromIptc(new[] { new KeyValuePair<int, string>(256, "x") }));
        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromIptc(new[] { new KeyValuePair<int, string>(120, new string('x', 40_000)) }));
        Assert.ThrowsException<ArgumentNullException>(() => PropertyItem.FromIptc(null!));
    }

    [TestMethod]
    public void AnIptcBlockThatIsNotDatasetsIsLeftOut()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(new PropertyItem { Id = IptcId, Len = 6, Type = 7, Value = new byte[] { 1, 2, 3, 4, 5, 6 } });
        foreach (ImageFormat format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff })
            Assert.IsNull(Decode(Save(source, format)).GetPropertyItem(IptcId), format.ToString());
    }

    [TestMethod]
    public void AnIptcBlockTooLargeForASegmentIsLeftOutOfTheJpeg()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        var datasets = new List<KeyValuePair<int, string>>();
        for (int i = 0; i < 5; i++)
            datasets.Add(new KeyValuePair<int, string>(120, new string('c', 20_000)));
        source.SetPropertyItem(PropertyItem.FromIptc(datasets));
        Assert.IsNull(Decode(Save(source, ImageFormat.Jpeg)).GetPropertyItem(IptcId));
        Assert.AreEqual(source.GetPropertyItem(IptcId)!.Len, Decode(Save(source, ImageFormat.Tiff)).GetPropertyItem(IptcId)!.Len);
    }

    [TestMethod]
    public void AnOmittedIptcBlockIsReportedInTheEncodeWarnings()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        Assert.AreEqual(0, source.EncodeWarnings.Count);
        var datasets = new List<KeyValuePair<int, string>>();
        for (int i = 0; i < 5; i++)
            datasets.Add(new KeyValuePair<int, string>(120, new string('c', 20_000)));
        source.SetPropertyItem(PropertyItem.FromIptc(datasets));

        Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(1, source.EncodeWarnings.Count);
        StringAssert.Contains(source.EncodeWarnings[0], "IPTC");

        Save(source, ImageFormat.Tiff);
        Assert.AreEqual(0, source.EncodeWarnings.Count, "every save replaces the warnings");
    }

    [TestMethod]
    public void ExifItemsLeftOutOfAJpegAreNamedInTheEncodeWarnings()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromText(Description, new string('d', 40_000)));
        source.SetPropertyItem(PropertyItem.FromText(0x013B, new string('a', 40_000)));
        source.SetPropertyItem(PropertyItem.FromText(Make, "Camera"));

        using Bitmap decoded = Decode(Save(source, ImageFormat.Jpeg));
        Assert.AreEqual(1, source.EncodeWarnings.Count);
        StringAssert.Contains(source.EncodeWarnings[0], "Exif item 0x");
        Assert.IsNotNull(decoded.GetPropertyItem(Make), "the short items stay");
        Assert.IsTrue(decoded.GetPropertyItem(Description) == null || decoded.GetPropertyItem(0x013B) == null);
    }

    [TestMethod]
    public void AMetadataSetThatFitsLeavesNoEncodeWarnings()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromText(Description, "short"));
        Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(0, source.EncodeWarnings.Count);
    }

    [TestMethod]
    public void TheEncodeWarningsSurviveASaveOfATransformedCopy()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        var datasets = new List<KeyValuePair<int, string>>();
        for (int i = 0; i < 5; i++)
            datasets.Add(new KeyValuePair<int, string>(120, new string('c', 20_000)));
        source.SetPropertyItem(PropertyItem.FromIptc(datasets));
        source.RotateFlip(RotateFlipType.Rotate90FlipNone);
        Save(source, ImageFormat.Jpeg);
        Assert.AreEqual(1, source.EncodeWarnings.Count);
    }

    [TestMethod]
    public void TextItemsAreMadeForTheTagsThatAreWritten()
    {
        using Bitmap source = CodecTestBuilders.Pattern(8, 8);
        source.SetPropertyItem(PropertyItem.FromText(Description, "Gr\u00FC\u00DFe"));
        foreach (ImageFormat format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Tiff })
        {
            using Bitmap decoded = Decode(Save(source, format));
            Assert.AreEqual("Gr\u00FC\u00DFe", Encoding.UTF8.GetString(decoded.GetPropertyItem(Description)!.Value).TrimEnd('\0'), format.ToString());
            Assert.AreEqual(2, decoded.GetPropertyItem(Description)!.Type);
        }

        Assert.ThrowsException<ArgumentOutOfRangeException>(() => PropertyItem.FromText(Orientation, "x"));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => PropertyItem.FromText(0x9999, "x"));
        Assert.ThrowsException<ArgumentException>(() => PropertyItem.FromText(Make, ""));
        Assert.ThrowsException<ArgumentNullException>(() => PropertyItem.FromText(Make, null!));
    }

    [TestMethod]
    public void ATiffWithIptcAsLongsAndXmpAsBytesIsRead()
    {
        foreach (bool little in new[] { true, false })
        {
            byte[] iim = PropertyItem.FromIptc(new[] { new KeyValuePair<int, string>(120, "cap") }).Value;
            Assert.AreEqual(0, iim.Length % 4, "a multiple of four for the LONG type");
            byte[] xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>");
            byte[] file = HandMadeTiff(little, (XmpId, 1, xmp.Length, xmp), (IptcId, 4, iim.Length / 4, iim));
            using Bitmap decoded = Decode(file);
            CollectionAssert.AreEqual(iim, decoded.GetPropertyItem(IptcId)!.Value, little ? "LE" : "BE");
            CollectionAssert.AreEqual(xmp, decoded.GetPropertyItem(XmpId)!.Value);
            Assert.AreEqual("cap", decoded.Metadata!.GetQuery("/iptc/{str=Caption}"));
        }
    }

    [TestMethod]
    public void PngExifXmpAndProfileOfOtherWritersAreRead()
    {
        byte[] exifBlock = ExifBlock(true, 3);
        byte[] tiff = exifBlock.AsSpan(4 + 6).ToArray(); // the TIFF structure of the Exif segment
        byte[] xmp = Encoding.UTF8.GetBytes(XmpDocument);
        byte[] Itxt(bool compressed)
        {
            byte[] text = compressed ? ZlibHelper.Compress(xmp) : xmp;
            using var chunk = new MemoryStream();
            chunk.Write(Encoding.ASCII.GetBytes("XML:com.adobe.xmp"));
            chunk.WriteByte(0); chunk.WriteByte(compressed ? (byte)1 : (byte)0); chunk.WriteByte(0);
            chunk.WriteByte(0); chunk.WriteByte(0); // language, translated keyword
            chunk.Write(text);
            return CodecTestBuilders.PngChunk("iTXt", chunk.ToArray());
        }

        var rows = new byte[1 + 3];
        foreach (bool compressed in new[] { false, true })
        foreach (bool prefixed in new[] { false, true })
        {
            byte[] data = prefixed ? CodecTestBuilders.Concat(Encoding.ASCII.GetBytes("Exif\0\0"), tiff) : tiff;
            byte[] png = CodecTestBuilders.Png(1, 1, 8, 2, rows, CodecTestBuilders.PngChunk("eXIf", data), Itxt(compressed));
            using Bitmap decoded = Decode(png);
            Assert.AreEqual(3, decoded.GetPropertyItem(Orientation)!.Value[0], $"compressed={compressed} prefixed={prefixed}");
            Assert.AreEqual("Hello world", AsText(decoded.GetPropertyItem(Description)));
            Assert.AreEqual(XmpDocument, XmpText(decoded));
            Assert.AreEqual("Gr\u00FC\u00DFe", decoded.Metadata!.GetQuery("/xmp/dc:title"));
        }
    }

    [TestMethod]
    public void DamagedPngMetadataChunksNeverFailTheDecode()
    {
        var rows = new byte[1 + 3];
        byte[][] damaged =
        {
            CodecTestBuilders.PngChunk("eXIf", new byte[] { 1, 2, 3 }),
            CodecTestBuilders.PngChunk("eXIf", new byte[40]),
            CodecTestBuilders.PngChunk("iTXt", Encoding.ASCII.GetBytes("XML:com.adobe.xmp\0")),
            CodecTestBuilders.PngChunk("iTXt", Encoding.ASCII.GetBytes("XML:com.adobe.xmp\0\u0001\u0000\0\0not zlib")),
            CodecTestBuilders.PngChunk("iTXt", Encoding.ASCII.GetBytes("Title\0\0\0\0\0hello")),
            CodecTestBuilders.PngChunk("iTXt", Encoding.ASCII.GetBytes("XML:com.adobe.xmp\0\0\0\0\0<a><b></a>")),
        };
        foreach (byte[] chunk in damaged)
        {
            using Bitmap decoded = Decode(CodecTestBuilders.Png(1, 1, 8, 2, rows, chunk));
            Assert.AreEqual(1, decoded.Width);
            Assert.IsNull(decoded.GetPropertyItem(Orientation));
        }
    }

    [TestMethod]
    public void PngProfileOfAnotherWriterIsKeptAndWrittenAgain()
    {
        var profile = new byte[256];
        new Random(5).NextBytes(profile);
        WriteRgbSignature(profile);
        byte[] iccp = CodecTestBuilders.Concat(Encoding.ASCII.GetBytes("my profile\0\0"), ZlibHelper.Compress(profile));
        byte[] png = CodecTestBuilders.Png(1, 1, 8, 2, new byte[4], CodecTestBuilders.PngChunk("iCCP", iccp));
        using Bitmap decoded = Decode(png);
        CollectionAssert.AreEqual(profile, decoded.GetPropertyItem(Icc)!.Value);
        using Bitmap again = Decode(Save(decoded, ImageFormat.Png));
        CollectionAssert.AreEqual(profile, again.GetPropertyItem(Icc)!.Value);
    }

    [DataTestMethod]
    [DataRow("Jpeg")]
    [DataRow("Png")]
    [DataRow("Tiff")]
    public void AProfileOfAnotherColourSpaceIsNotWrittenNextToRgbPixels(string formatName)
    {
        // A CMYK JPEG or TIFF becomes an RGB bitmap and keeps its profile as a property item. Written back beside RGB pixels the
        // profile would describe them as CMYK, so viewers that colour manage would show the picture with the wrong colours.
        ImageFormat format = formatName == "Jpeg" ? ImageFormat.Jpeg : formatName == "Png" ? ImageFormat.Png : ImageFormat.Tiff;
        foreach (string space in new[] { "CMYK", "GRAY", "Lab " })
        {
            using Bitmap source = WithAllProperties();
            PropertyItem profile = Profile(300, 4);
            Encoding.ASCII.GetBytes(space, 0, 4, profile.Value, 16);
            source.SetPropertyItem(profile);

            using Bitmap decoded = Decode(Save(source, format));
            Assert.IsNull(decoded.GetPropertyItem(Icc), $"{formatName}: a {space} profile was written");
            Assert.IsNotNull(source.GetPropertyItem(Icc), "the item of the source is still there to convert colours with");
            Assert.IsNotNull(decoded.GetPropertyItem(Description), "the other items are written as before");
        }

        using Bitmap rgb = WithAllProperties();
        rgb.SetPropertyItem(Profile(300, 4));
        using Bitmap kept = Decode(Save(rgb, format));
        Assert.IsNotNull(kept.GetPropertyItem(Icc), $"{formatName}: an RGB profile is written");
    }

    // ── The external oracle ──────────────────────────────────────────────────

    /// <summary>
    /// Writes a TIFF, a JPEG and a PNG with descriptive items, XMP, IPTC and an ICC profile for <c>internal/Tests/VerifyTiffEncoderOutput.py</c>, which reads them with
    /// Pillow and tifffile and checks the same values. Does nothing unless DRIT_TIFF_ENCODER_EXPORT names a folder.
    /// </summary>
    [TestMethod]
    [TestCategory("TiffOracle")]
    public void ExportFilesWithItemsForTheExternalOracle()
    {
        string? directory = Environment.GetEnvironmentVariable("DRIT_TIFF_ENCODER_EXPORT");
        if (string.IsNullOrEmpty(directory))
            return;
        Directory.CreateDirectory(directory);

        using Bitmap source = WithAllProperties(40, 30);
        source.SetPropertyItem(Profile(400, 9));
        source.SetPropertyItem(PropertyItem.FromXmp(XmpDocument));
        source.SetPropertyItem(PropertyItem.FromIptc(IptcDatasets));
        File.WriteAllBytes(Path.Combine(directory, "props-png.png"), Save(source, ImageFormat.Png));
        File.WriteAllBytes(Path.Combine(directory, "props-tiff.tif"), Save(source, ImageFormat.Tiff, Compression(EncoderValue.CompressionLZW)));
        File.WriteAllBytes(Path.Combine(directory, "props-tiff-tiled.tif"), Save(source, ImageFormat.Tiff, Compression(EncoderValue.CompressionNone, tile: 16)));
        File.WriteAllBytes(Path.Combine(directory, "props-jpeg.jpg"), Save(source, ImageFormat.Jpeg));

        var lines = new StringBuilder();
        foreach (PropertyItem item in source.PropertyItems)
            lines.Append(item.Id).Append(' ').Append(item.Type).Append(' ').Append(BitConverter.ToString(item.Value).Replace("-", "")).Append('\n');
        File.WriteAllText(Path.Combine(directory, "props.txt"), lines.ToString());
    }
}
