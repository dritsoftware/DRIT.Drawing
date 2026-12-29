using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using Encoder = DRIT.Drawing.Imaging.Encoder;

namespace DRIT.Drawing.Tests.Imaging;

[TestClass]
public class ColorProfileTests
{
    // Expected sRGB values were computed once with LittleCMS (Pillow ImageCms.profileToProfile, relative colorimetric) from the profiles IccProfileBuilder makes.
    private static readonly (int R, int G, int B)[] Samples =
    {
        (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (128, 128, 128), (200, 100, 50), (30, 60, 200), (10, 10, 10), (250, 240, 10), (64, 128, 192), (255, 128, 0),
    };

    private static readonly Dictionary<string, (int, int, int)[]> Lcms = new()
    {
        ["adobe"] = new[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (129, 129, 129), (227, 100, 42), (0, 57, 205), (3, 3, 3), (254, 240, 0), (0, 129, 196), (255, 129, 0) },
        ["p3"] = new[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (128, 128, 128), (215, 93, 31), (17, 61, 208), (10, 10, 10), (252, 240, 0), (32, 130, 197), (255, 119, 0) },
        ["prophoto"] = new[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (146, 146, 146), (255, 80, 47), (0, 82, 223), (10, 10, 10), (255, 241, 0), (0, 157, 211), (255, 100, 0) },
    };

    private static Bitmap SampleBitmap()
    {
        var bmp = new Bitmap(Samples.Length, 1, PixelFormat.Format32bppArgb);
        for (int i = 0; i < Samples.Length; i++) bmp.SetPixel(i, 0, Color.FromArgb(200, Samples[i].R, Samples[i].G, Samples[i].B));
        return bmp;
    }

    private static void AssertMatches(Bitmap converted, (int R, int G, int B)[] expected, int tolerance)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            Color c = converted.GetPixel(i, 0);
            Assert.AreEqual(200, c.A, "alpha is kept");
            Assert.IsTrue(Math.Abs(c.R - expected[i].R) <= tolerance && Math.Abs(c.G - expected[i].G) <= tolerance && Math.Abs(c.B - expected[i].B) <= tolerance,
                $"sample {i}: got ({c.R},{c.G},{c.B}), LittleCMS gives {expected[i]}");
        }
    }

    [TestMethod]
    public void Header_IsParsed()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.AdobeRgb());
        Assert.AreEqual(2, profile.MajorVersion);
        Assert.AreEqual("mntr", profile.ProfileClass);
        Assert.AreEqual("RGB", profile.DataColorSpace.Trim());
        Assert.AreEqual("XYZ", profile.ConnectionSpace.Trim());
        Assert.AreEqual("Test Adobe RGB (gamma 2.2)", profile.Description);
        Assert.IsTrue(profile.CanConvertToSrgb);
        Assert.IsFalse(profile.IsSrgb);
        CollectionAssert.AreEqual(IccProfileBuilder.AdobeRgb(), profile.GetData());
    }

    [TestMethod]
    [DataRow("adobe")]
    [DataRow("p3")]
    [DataRow("prophoto")]
    public void ConvertToSrgb_AgreesWithLittleCms(string name)
    {
        byte[] data = name switch { "adobe" => IccProfileBuilder.AdobeRgb(), "p3" => IccProfileBuilder.DisplayP3(), _ => IccProfileBuilder.ProPhotoTable() };
        using var source = SampleBitmap();
        using var converted = ColorProfile.FromBytes(data).ConvertToSrgb(source);
        AssertMatches(converted, Lcms[name], 2);
    }

    [TestMethod]
    public void SrgbProfile_IsRecognisedAndLeavesPixelsAlone()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.Srgb());
        Assert.IsTrue(profile.IsSrgb);
        using var source = SampleBitmap();
        using var converted = profile.ConvertToSrgb(source);
        AssertMatches(converted, Samples, 0);
        Assert.IsFalse(ColorProfile.FromBytes(IccProfileBuilder.AdobeRgb()).IsSrgb);
    }

    [TestMethod]
    public void GrayProfile_ToneCurveIsApplied()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.Gray22());
        Assert.IsTrue(profile.CanConvertToSrgb);
        using var source = SampleBitmap();
        using var converted = profile.ConvertToSrgb(source);
        // LittleCMS, gray gamma 2.2 to sRGB: 128 -> 129, 10 -> 3 (the samples are grays only in the first column of each channel, so check the grays)
        var expected = new Dictionary<int, int> { [0] = 0, [1] = 255, [5] = 129, [8] = 3 };
        foreach (var (index, value) in expected)
        {
            Color c = converted.GetPixel(index, 0);
            Assert.IsTrue(Math.Abs(c.R - value) <= 2 && c.R == c.G && c.G == c.B, $"sample {index}: {c}");
        }
    }

    [TestMethod]
    public void LookupTableProfile_IsRefused()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.Cmyk());
        Assert.IsFalse(profile.CanConvertToSrgb);
        using var source = SampleBitmap();
        Assert.ThrowsException<NotSupportedException>(() => profile.ConvertToSrgb(source));
    }

    [TestMethod]
    public void NotAProfile_Throws()
    {
        Assert.ThrowsException<InvalidDataException>(() => ColorProfile.FromBytes(new byte[200]));
        Assert.ThrowsException<InvalidDataException>(() => ColorProfile.FromBytes(new byte[10]));
    }

    [TestMethod]
    public void Png_ICCPChunk_BecomesTheColorProfile()
    {
        byte[] icc = IccProfileBuilder.AdobeRgb();
        byte[] png = WithIccp(PlainPng(), icc);
        using var image = Image.FromStream(new MemoryStream(png));
        Assert.IsNotNull(image.ColorProfile);
        CollectionAssert.AreEqual(icc, image.ColorProfile!.GetData());
        using var converted = image.ConvertToSrgb();
        Assert.AreEqual(PixelFormat.Format32bppArgb, converted.PixelFormat);
    }

    [TestMethod]
    public void Png_WithALookupTableProfile_ConvertsWithTheGivenIntent()
    {
        byte[] icc = IccProfileBuilder.RgbAToB(4);
        byte[] png = WithIccp(PlainPng(), icc);
        using var image = Image.FromStream(new MemoryStream(png));
        Assert.IsNotNull(image.ColorProfile);

        using Bitmap source = SampleBitmap();
        foreach (RenderingIntent intent in new[] { RenderingIntent.RelativeColorimetric, RenderingIntent.Perceptual })
        {
            using Bitmap expected = ColorProfile.FromBytes(icc).ConvertToSrgb(source, intent);
            using Bitmap converted = image.ConvertToSrgb(intent);
            for (int i = 0; i < Samples.Length; i++) Assert.AreEqual(expected.GetPixel(i, 0), converted.GetPixel(i, 0), $"{intent}, sample {i}");
        }

        using Bitmap relative = image.ConvertToSrgb();
        using Bitmap perceptual = image.ConvertToSrgb(RenderingIntent.Perceptual);
        Assert.AreNotEqual(relative.GetPixel(8, 0), perceptual.GetPixel(8, 0), "a version 4 perceptual rendering is taken to the black of sRGB, so a dark sample differs");
    }

    [TestMethod]
    public void Jpeg_Icc_ChunksAreAssembledInOrder()
    {
        byte[] icc = IccProfileBuilder.AdobeRgb().Concat(new byte[3000]).ToArray(); // long enough for several chunks
        byte[] jpeg = WithApp2(PlainJpeg(), icc, 1200);
        using var image = Image.FromStream(new MemoryStream(jpeg));
        Assert.IsNotNull(image.ColorProfile);
        CollectionAssert.AreEqual(icc, image.GetPropertyItem(0x8773)!.Value);
    }

    [TestMethod]
    public void ImageWithoutProfile_ConvertsToAPlainCopy()
    {
        using var image = new Bitmap(SampleBitmap());
        Assert.IsNull(image.ColorProfile);
        using var copy = image.ConvertToSrgb();
        AssertMatches(copy, Samples, 0);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static byte[] PlainPng()
    {
        using var bmp = SampleBitmap(); using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static byte[] PlainJpeg()
    {
        using var bmp = new Bitmap(16, 16, PixelFormat.Format24bppRgb); using var ms = new MemoryStream();
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Orange);
        bmp.Save(ms, ImageFormat.Jpeg);
        return ms.ToArray();
    }

    private static uint Crc(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
        return ~crc;
    }

    private static byte[] WithIccp(byte[] png, byte[] icc)
    {
        byte[] body;
        using (var ms = new MemoryStream())
        {
            ms.Write(Encoding.ASCII.GetBytes("test\0\0"), 0, 6);
            ms.WriteByte(0x78); ms.WriteByte(0x9C);
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, true)) deflate.Write(icc, 0, icc.Length);
            uint a = 1, b = 0;
            foreach (byte x in icc) { a = (a + x) % 65521; b = (b + a) % 65521; }
            uint adler = (b << 16) | a;
            ms.Write(new[] { (byte)(adler >> 24), (byte)(adler >> 16), (byte)(adler >> 8), (byte)adler }, 0, 4);
            body = ms.ToArray();
        }
        byte[] type = Encoding.ASCII.GetBytes("iCCP");
        byte[] crcInput = type.Concat(body).ToArray();
        uint crc = Crc(crcInput);
        var chunk = new List<byte>();
        chunk.AddRange(new[] { (byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length });
        chunk.AddRange(crcInput);
        chunk.AddRange(new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc });
        int insertAt = 8 + 8 + 13 + 4; // signature + IHDR chunk
        return png.Take(insertAt).Concat(chunk).Concat(png.Skip(insertAt)).ToArray();
    }

    private static byte[] WithApp2(byte[] jpeg, byte[] icc, int chunkSize)
    {
        int count = (icc.Length + chunkSize - 1) / chunkSize;
        var output = new List<byte> { 0xFF, 0xD8 };
        for (int i = 0; i < count; i++)
        {
            byte[] part = icc.Skip(i * chunkSize).Take(chunkSize).ToArray();
            int length = 2 + 12 + 2 + part.Length;
            output.AddRange(new byte[] { 0xFF, 0xE2, (byte)(length >> 8), (byte)length });
            output.AddRange(Encoding.ASCII.GetBytes("ICC_PROFILE\0"));
            output.Add((byte)(i + 1)); output.Add((byte)count);
            output.AddRange(part);
        }
        output.AddRange(jpeg.Skip(2));
        return output.ToArray();
    }
}
