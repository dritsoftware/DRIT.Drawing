using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>JPEG XR input that is damaged, unsupported or hostile is reported as such and never takes long or crashes.</summary>
[TestClass]
public sealed class JpegXrRobustnessTests
{
    private static readonly byte[] Guid24bppBgr = { 0x0c, 0x6f, 0x5d, 0x24, 0x95, 0x1a, 0x84, 0x42, 0xb0, 0xe4, 0xd8, 0x5c, 0x7a, 0x5a, 0x75, 0x4f };

    /// <summary>A container around the given codestream bytes, with the entries a reader needs.</summary>
    private static byte[] Container(byte[] codestream)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(new byte[] { 0x49, 0x49, 0xBC, 0x01 });
        w.Write(8u);                       // the directory follows the header
        w.Write((ushort)3);
        int guidAt = 8 + 2 + 3 * 12 + 4;
        int dataAt = guidAt + 16;
        Entry(w, 0xBC01, 1, 16, (uint)guidAt);
        Entry(w, 0xBCC0, 4, 1, (uint)dataAt);
        Entry(w, 0xBCC1, 4, 1, (uint)codestream.Length);
        w.Write(0u);
        w.Write(Guid24bppBgr);
        w.Write(codestream);
        return ms.ToArray();
    }

    private static void Entry(BinaryWriter w, ushort tag, ushort type, uint count, uint value)
    {
        w.Write(tag);
        w.Write(type);
        w.Write(count);
        w.Write(value);
    }

    private static byte[] Codestream(byte versionAndSubVersion)
    {
        var data = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("WMPHOTO").CopyTo(data, 0);
        data[8] = versionAndSubVersion;
        return data;
    }

    private static Exception Decode(byte[] file)
    {
        try
        {
            using var bitmap = new Bitmap(new MemoryStream(file));
        }
        catch (Exception ex)
        {
            return ex;
        }
        throw new AssertFailedException("The data was decoded.");
    }

    [TestMethod]
    public void JpegXr_PreStandardOperators_AreNotSupported()
    {
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(Container(Codestream(0x10)))));
        Assert.IsInstanceOfType(ex.InnerException, typeof(NotSupportedException));
        StringAssert.Contains(ex.InnerException!.Message, "sub version 0");
    }

    [TestMethod]
    public void JpegXr_UnknownVersion_IsNotSupported()
    {
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(Container(Codestream(0x21)))));
        Assert.IsInstanceOfType(ex.InnerException, typeof(NotSupportedException));
    }

    [TestMethod]
    public void JpegXr_CodestreamWithoutSignature_IsInvalid()
    {
        byte[] codestream = Codestream(0x11);
        codestream[0] = (byte)'X';
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(Container(codestream))));
        Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException));
    }

    [TestMethod]
    public void JpegXr_DirectoryOutsideTheFile_IsInvalid()
    {
        byte[] file = Container(Codestream(0x11));
        file[4] = 0xff;
        file[5] = 0xff;
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(file)));
        Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException));
    }

    [TestMethod]
    public void JpegXr_CodestreamOutsideTheFile_IsInvalid()
    {
        byte[] file = Container(Codestream(0x11));
        // the byte count entry is the third entry: its value field is at 8 + 2 + 2 * 12 + 8
        file[8 + 2 + 2 * 12 + 8 + 3] = 0x7f;
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(new MemoryStream(file)));
        Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException));
    }

    [TestMethod]
    public void JpegXr_TruncatedHeader_IsInvalid()
    {
        foreach (int length in new[] { 4, 8, 16, 30 })
        {
            byte[] file = Container(Codestream(0x11));
            Array.Resize(ref file, length);
            Exception ex = Decode(file);
            Assert.IsInstanceOfType(ex, typeof(ArgumentException), $"{length} bytes");
            Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException), $"{length} bytes");
        }
    }

    [TestMethod]
    public void JpegXr_Save_IsNotSupported()
    {
        using var bitmap = new Bitmap(4, 4);
        Assert.ThrowsException<NotSupportedException>(() => bitmap.Save(new MemoryStream(), ImageFormat.JpegXr));
    }

    [TestMethod]
    public void JpegXr_ImageFormat_HasTheWicGuid()
    {
        Assert.AreEqual(new Guid("57a37caa-367a-4540-916b-f183c5093a4b"), ImageFormat.JpegXr.Guid);
        Assert.AreEqual("JpegXr", ImageFormat.JpegXr.ToString());
    }

    private static readonly string[] FuzzFiles =
    {
        "bgr24_q90_444", "bgr24_q90_420", "bgr24_422_qq40", "bgra32_lossless", "bgra32_interleaved", "bgr24_tiles", "gray16_lossless",
        "cmyk32", "rgb128f", "bgr24_ov2",
    };

    private static void MustFailCleanly(byte[] file, string what)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            using var bitmap = new Bitmap(new MemoryStream(file));
        }
        catch (ArgumentException ex) when (ex.InnerException is InvalidDataException || ex.InnerException is NotSupportedException)
        {
        }
        catch (Exception ex)
        {
            Assert.Fail($"{what}: {ex.GetType().Name}: {ex.Message}");
        }
        Assert.IsTrue(watch.ElapsedMilliseconds < 10000, $"{what}: took {watch.ElapsedMilliseconds} ms");
    }

    [TestMethod]
    public void JpegXr_TruncatedFiles_AreReportedAsInvalid()
    {
        JpegXrFixtures.Require();
        foreach (string name in FuzzFiles)
        {
            byte[] file = JpegXrFixtures.Read(name, ".wdp");
            for (int i = 1; i <= 40; i++)
            {
                int length = (int)((long)file.Length * i / 41);
                var part = new byte[length];
                Array.Copy(file, part, length);
                MustFailCleanly(part, $"{name} cut to {length} of {file.Length} bytes");
            }
        }
    }

    [TestMethod]
    public void JpegXr_DamagedFiles_NeverEndInAnUnexpectedException()
    {
        JpegXrFixtures.Require();
        var random = new Random(20261220);
        foreach (string name in FuzzFiles)
        {
            byte[] file = JpegXrFixtures.Read(name, ".wdp");
            for (int round = 0; round < 60; round++)
            {
                byte[] damaged = (byte[])file.Clone();
                int flips = 1 + round % 4;
                for (int k = 0; k < flips; k++)
                    damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
                string what = $"{name} round {round}";
                var watch = Stopwatch.StartNew();
                try
                {
                    using var bitmap = new Bitmap(new MemoryStream(damaged));
                }
                catch (ArgumentException ex) when (ex.InnerException is InvalidDataException || ex.InnerException is NotSupportedException)
                {
                }
                catch (Exception ex)
                {
                    Assert.Fail($"{what}: {ex.GetType().Name}: {ex.Message}");
                }
                Assert.IsTrue(watch.ElapsedMilliseconds < 10000, $"{what}: took {watch.ElapsedMilliseconds} ms");
            }
        }
    }

    [TestMethod]
    public void JpegXr_DecodeLimits_RejectLargeImages()
    {
        JpegXrFixtures.Require();
        byte[] file = JpegXrFixtures.Read("bgr24_q90_444", ".wdp");
        var limits = new ImageDecodeLimits(maxPixels: 100);
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(file), limits));
    }

    [TestMethod]
    public void JpegXr_Metadata_ReportsResolution()
    {
        JpegXrFixtures.Require();
        using var bitmap = new Bitmap(new MemoryStream(JpegXrFixtures.Read("bgr24_q90_444", ".wdp")));
        Assert.AreEqual(96f, bitmap.HorizontalResolution, 0.01f);
        Assert.AreEqual(96f, bitmap.VerticalResolution, 0.01f);
    }
}
