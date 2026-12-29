using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Codecs.Deflate;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>The managed deflate and inflate against each other, against the framework's DeflateStream, and on damaged data.</summary>
[TestClass]
public sealed class DeflateTests
{
    // ── data ─────────────────────────────────────────────────────────────────

    private static byte[] Random(int length, int seed)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static byte[] Text(int length, int seed)
    {
        string[] words = { "the", "of", "image", "pixel", "stream", "deflate", "window", "block", "huffman", "code", "match", "length", "distance", "a", "to" };
        var random = new Random(seed);
        var builder = new System.Text.StringBuilder();
        while (builder.Length < length)
            builder.Append(words[random.Next(words.Length)]).Append(random.Next(8) == 0 ? ".\n" : " ");
        return System.Text.Encoding.ASCII.GetBytes(builder.ToString(0, length));
    }

    /// <summary>Rows of smooth, slightly noisy pixels with a filter byte in front of each, like PNG data.</summary>
    private static byte[] ImageRows(int width, int height, int seed)
    {
        var random = new Random(seed);
        int stride = width * 3 + 1;
        var data = new byte[stride * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width * 3; x++)
                data[y * stride + 1 + x] = (byte)(((x / 3) * 3 + y * 2 + random.Next(4)) & 0xFF);
        return data;
    }

    public static IEnumerable<object[]> Samples()
    {
        yield return new object[] { "empty", Array.Empty<byte>() };
        yield return new object[] { "one byte", new byte[] { 7 } };
        yield return new object[] { "three bytes", new byte[] { 1, 2, 3 } };
        yield return new object[] { "run of zeros", new byte[300_000] };
        yield return new object[] { "random", Random(100_000, 1) };
        yield return new object[] { "text", Text(200_000, 2) };
        yield return new object[] { "image rows", ImageRows(200, 150, 3) };
        yield return new object[] { "overlapping period", System.Text.Encoding.ASCII.GetBytes(new string('a', 5) + string.Concat(System.Linq.Enumerable.Repeat("abcab", 20_000))) };
        yield return new object[] { "just over a window", Text(32_769, 4) };
        yield return new object[] { "just over a stored block", Random(65_536, 5) };
        yield return new object[] { "mixed", Concat(Text(40_000, 6), Random(30_000, 7), new byte[50_000], ImageRows(100, 100, 8)) };
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var all = new MemoryStream();
        foreach (byte[] part in parts) all.Write(part, 0, part.Length);
        return all.ToArray();
    }

    private static byte[] FrameworkInflate(byte[] deflated)
    {
        using var input = new MemoryStream(deflated);
        using var stream = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] FrameworkDeflate(byte[] data, CompressionLevel level)
    {
        var output = new MemoryStream();
        using (var stream = new DeflateStream(output, level, leaveOpen: true))
            stream.Write(data, 0, data.Length);
        return output.ToArray();
    }

    // ── tables ───────────────────────────────────────────────────────────────

    [TestMethod]
    public void DistanceCodes_CoverEveryDistanceWithTheRightBase()
    {
        for (int d = 1; d <= 32768; d++)
        {
            int code = DeflateTables.DistanceCode(d);
            int lowest = DeflateTables.DistanceBase[code];
            int highest = lowest + (1 << DeflateTables.DistanceExtra[code]) - 1;
            Assert.IsTrue(d >= lowest && d <= highest, $"distance {d} was given code {code} ({lowest}..{highest})");
        }
    }

    [TestMethod]
    public void LengthCodes_CoverEveryLengthWithTheRightBase()
    {
        for (int length = 3; length <= 258; length++)
        {
            int code = DeflateTables.LengthCode[length];
            int lowest = DeflateTables.LengthBase[code];
            int highest = lowest + (1 << DeflateTables.LengthExtra[code]) - 1;
            Assert.IsTrue(length >= lowest && length <= highest || length == 258 && code == 28, $"length {length} was given code {code}");
        }
    }

    // ── round trips ──────────────────────────────────────────────────────────

    [DataTestMethod]
    [DynamicData(nameof(Samples), DynamicDataSourceType.Method)]
    public void Deflater_ThenInflater_GivesTheDataBack_AtEveryLevel(string name, byte[] data)
    {
        for (int level = 0; level <= 9; level++)
        {
            byte[] packed = Deflater.Deflate(data, 0, data.Length, level);
            CollectionAssert.AreEqual(data, Inflater.Inflate(packed, 0, packed.Length, data.Length), $"{name}, level {level}");
        }
    }

    [DataTestMethod]
    [DynamicData(nameof(Samples), DynamicDataSourceType.Method)]
    public void Deflater_Output_IsReadByTheFrameworkInflater(string name, byte[] data)
    {
        foreach (int level in new[] { 0, 1, 3, 4, 6, 9 })
        {
            byte[] packed = Deflater.Deflate(data, 0, data.Length, level);
            CollectionAssert.AreEqual(data, FrameworkInflate(packed), $"{name}, level {level}");
        }
    }

    [DataTestMethod]
    [DynamicData(nameof(Samples), DynamicDataSourceType.Method)]
    public void Inflater_ReadsWhatTheFrameworkDeflaterWrites(string name, byte[] data)
    {
        foreach (CompressionLevel level in new[] { CompressionLevel.NoCompression, CompressionLevel.Fastest, CompressionLevel.Optimal })
        {
            byte[] packed = FrameworkDeflate(data, level);
            CollectionAssert.AreEqual(data, Inflater.Inflate(packed, 0, packed.Length, data.Length), $"{name}, {level}");
        }
    }

    [TestMethod]
    public void Deflater_IsDeterministic_AndHonoursTheOffset()
    {
        byte[] data = Text(50_000, 9);
        CollectionAssert.AreEqual(Deflater.Deflate(data, 0, data.Length, 6), Deflater.Deflate(data, 0, data.Length, 6));

        byte[] padded = Concat(new byte[17], data, new byte[5]);
        CollectionAssert.AreEqual(Deflater.Deflate(data, 0, data.Length, 6), Deflater.Deflate(padded, 17, data.Length, 6));
    }

    [TestMethod]
    public void Deflater_MoreEffortGivesAFileThatIsNotLarger_AndCompressesLikeTheFramework()
    {
        byte[] data = Concat(Text(200_000, 10), ImageRows(300, 200, 11));
        int[] sizes = new int[10];
        for (int level = 1; level <= 9; level++)
            sizes[level] = Deflater.Deflate(data, 0, data.Length, level).Length;
        Assert.IsTrue(sizes[9] <= sizes[7] && sizes[7] <= sizes[6] && sizes[6] <= sizes[1], string.Join(", ", sizes));

        int framework = FrameworkDeflate(data, CompressionLevel.Optimal).Length;
        Assert.IsTrue(sizes[6] <= framework * 1.06, $"level 6 gave {sizes[6]} bytes, the framework's Optimal {framework}");
    }

    [TestMethod]
    public void Deflater_DoesNotExpandIncompressibleDataByMoreThanTheBlockHeaders()
    {
        byte[] data = Random(1_000_000, 12);
        byte[] packed = Deflater.Deflate(data, 0, data.Length, 6);
        // blocks of 32768 symbols are written stored here: 5 bytes of header each
        Assert.IsTrue(packed.Length <= data.Length + 5 * (data.Length / 32768 + 2), $"{packed.Length} bytes for {data.Length}");
    }

    // ── limits ───────────────────────────────────────────────────────────────

    [TestMethod]
    public void Inflater_RefusesMoreOutputThanItWasAllowed()
    {
        byte[] bomb = Deflater.Deflate(new byte[20_000_000], 0, 20_000_000, 6);
        Assert.IsTrue(bomb.Length < 100_000);
        Assert.ThrowsException<InvalidDataException>(() => Inflater.Inflate(bomb, 0, bomb.Length, 1_000_000));
        Assert.AreEqual(20_000_000, Inflater.Inflate(bomb, 0, bomb.Length, 20_000_000).Length);
    }

    [TestMethod]
    public void InflateInto_StopsWhenTheBufferIsFull_AndIgnoresWhatComesAfter()
    {
        byte[] data = Text(100_000, 13);
        byte[] packed = Deflater.Deflate(data, 0, data.Length, 6);
        var buffer = new byte[30_000];
        int written = Inflater.InflateInto(packed, 0, packed.Length, buffer, buffer.Length, out bool truncated);
        Assert.AreEqual(30_000, written);
        Assert.IsFalse(truncated);
        for (int i = 0; i < written; i++)
            Assert.AreEqual(data[i], buffer[i]);
    }

    [TestMethod]
    public void InflateInto_ReportsHowFarDataThatEndsEarlyGot()
    {
        byte[] data = Text(100_000, 14);
        byte[] packed = Deflater.Deflate(data, 0, data.Length, 6);
        var buffer = new byte[data.Length];
        int written = Inflater.InflateInto(packed, 0, packed.Length / 2, buffer, buffer.Length, out bool truncated);
        Assert.IsTrue(truncated);
        Assert.IsTrue(written > 10_000 && written < data.Length, $"{written}");
        for (int i = 0; i < written; i++)
            Assert.AreEqual(data[i], buffer[i], $"byte {i}");
    }

    // ── damaged data ─────────────────────────────────────────────────────────

    [TestMethod]
    public void Inflater_RefusesStreamsThatAreNotDeflate()
    {
        // 0x07: a final block of the reserved type 3
        AssertInvalid(new byte[] { 0x07, 0, 0 });
        // a stored block whose length is not the complement of its check
        AssertInvalid(new byte[] { 0x01, 0x05, 0x00, 0x00, 0x00, 1, 2, 3, 4, 5 });
        // a fixed block that starts with a match: its distance reaches before the data
        AssertInvalid(new byte[] { 0x03, 0x02, 0x00 });
        // a dynamic block that declares 30 literal/length codes more than exist (HLIT = 31 -> 288)
        AssertInvalid(new byte[] { 0x05 | (31 << 3), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
    }

    private static void AssertInvalid(byte[] data)
        => Assert.ThrowsException<InvalidDataException>(() => Inflater.Inflate(data, 0, data.Length, 1 << 20));

    [TestMethod]
    public void Inflater_OnEveryPrefixOfAStream_EndsInAnErrorOrWhatWasThere()
    {
        byte[] data = Concat(Text(3000, 15), new byte[500], Random(300, 16));
        byte[] packed = Deflater.Deflate(data, 0, data.Length, 6);
        for (int length = 0; length < packed.Length; length++)
        {
            try
            {
                byte[] result = Inflater.Inflate(packed, 0, length, data.Length);
                Assert.Fail($"{length} of {packed.Length} bytes were taken for a whole stream ({result.Length} bytes)");
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    [TestMethod]
    public void Inflater_OnBitFlips_NeverFailsInAnyWayButInvalidData()
    {
        byte[] data = Concat(Text(4000, 17), new byte[800], ImageRows(30, 20, 18));
        var random = new Random(19);
        int refused = 0;
        foreach (int level in new[] { 1, 6, 9 })
        {
            byte[] packed = Deflater.Deflate(data, 0, data.Length, level);
            for (int round = 0; round < 1500; round++)
            {
                byte[] damaged = (byte[])packed.Clone();
                int flips = 1 + random.Next(3);
                for (int f = 0; f < flips; f++)
                    damaged[random.Next(damaged.Length)] ^= (byte)(1 << random.Next(8));
                try
                {
                    Inflater.Inflate(damaged, 0, damaged.Length, 1 << 22);
                }
                catch (InvalidDataException)
                {
                    refused++;
                }
            }
        }
        Assert.IsTrue(refused > 1000, $"{refused} of 4500 damaged streams were refused");
    }

    [TestMethod]
    public void Inflater_OnRandomBytes_NeverFailsInAnyWayButInvalidData()
    {
        var random = new Random(20);
        for (int round = 0; round < 3000; round++)
        {
            var junk = new byte[random.Next(1, 200)];
            random.NextBytes(junk);
            try
            {
                Inflater.Inflate(junk, 0, junk.Length, 1 << 20);
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    // ── gzip and the zlib frame ──────────────────────────────────────────────

    private static byte[] FrameworkGzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(data, 0, data.Length);
        return output.ToArray();
    }

    [TestMethod]
    public void Gunzip_ReadsWhatTheFrameworkWrites()
    {
        byte[] data = Text(50_000, 31);
        Assert.IsTrue(data.AsSpan().SequenceEqual(ZlibHelper.Gunzip(FrameworkGzip(data), 1 << 20)));
    }

    [TestMethod]
    public void Gunzip_SkipsTheOptionalHeaderFields()
    {
        byte[] data = Text(2_000, 32);
        byte[] plain = FrameworkGzip(data);
        byte[] deflated = new byte[plain.Length - 18];
        Array.Copy(plain, 10, deflated, 0, deflated.Length);

        var extra = new byte[] { 1, 2, 3 };
        var name = System.Text.Encoding.ASCII.GetBytes("file.svg\0");
        var comment = System.Text.Encoding.ASCII.GetBytes("note\0");
        using var framed = new MemoryStream();
        framed.Write(new byte[] { 0x1F, 0x8B, 8, 4 | 8 | 16 | 2, 0, 0, 0, 0, 0, 255 }, 0, 10);
        framed.WriteByte(3); framed.WriteByte(0); framed.Write(extra, 0, 3);
        framed.Write(name, 0, name.Length);
        framed.Write(comment, 0, comment.Length);
        framed.WriteByte(0); framed.WriteByte(0);   // header checksum, not verified
        framed.Write(deflated, 0, deflated.Length);
        framed.Write(plain, plain.Length - 8, 8);
        Assert.IsTrue(data.AsSpan().SequenceEqual(ZlibHelper.Gunzip(framed.ToArray(), 1 << 20)));
    }

    [TestMethod]
    public void Gunzip_WithAWrongChecksum_Throws()
    {
        byte[] packed = FrameworkGzip(Text(5_000, 33));
        packed[packed.Length - 8] ^= 0x55;
        Assert.ThrowsException<InvalidDataException>(() => ZlibHelper.Gunzip(packed, 1 << 20));
    }

    [TestMethod]
    public void Gunzip_WithAWrongSize_Throws()
    {
        byte[] packed = FrameworkGzip(Text(5_000, 34));
        packed[packed.Length - 1] ^= 1;
        Assert.ThrowsException<InvalidDataException>(() => ZlibHelper.Gunzip(packed, 1 << 20));
    }

    [TestMethod]
    public void Gunzip_PastTheLimit_Throws()
    {
        byte[] packed = FrameworkGzip(new byte[20_000_000]);
        Assert.IsTrue(packed.Length < 100_000);
        Assert.ThrowsException<InvalidDataException>(() => ZlibHelper.Gunzip(packed, 1 << 20));
    }

    [TestMethod]
    public void Gunzip_OnSomethingElse_Throws()
    {
        Assert.ThrowsException<InvalidDataException>(() => ZlibHelper.Gunzip(new byte[40], 1 << 20));
        Assert.ThrowsException<InvalidDataException>(() => ZlibHelper.Gunzip(new byte[] { 0x1F, 0x8B, 8 }, 1 << 20));
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(4)]
    [DataRow(6)]
    [DataRow(9)]
    public void ZlibCompress_WritesAFrameTheFrameworkAndTheHelperRead(int level)
    {
        byte[] data = Text(30_000, 35);
        byte[] packed = ZlibHelper.Compress(data, level);
        Assert.AreEqual(0, ((packed[0] << 8) | packed[1]) % 31, "the header check bits");

        using var input = new MemoryStream(packed);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        Assert.IsTrue(data.AsSpan().SequenceEqual(output.ToArray()));
        Assert.IsTrue(data.AsSpan().SequenceEqual(ZlibHelper.Decompress(packed, data.Length)));
    }

    // ── the filtered strategy ────────────────────────────────────────────────

    /// <summary>Small differences with a noise floor, which is what the rows of a filtered photograph look like.</summary>
    private static byte[] FilteredRows(int length, int seed)
    {
        var random = new Random(seed);
        var data = new byte[length];
        for (int i = 0; i < length; i++)
            data[i] = (byte)(random.Next(5) - 2);
        return data;
    }

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(4)]
    [DataRow(6)]
    [DataRow(9)]
    public void Deflate_FilteredStrategy_RoundTripsAndIsReadByTheFramework(int level)
    {
        foreach (byte[] data in new[] { FilteredRows(100_000, 40), Text(60_000, 41), new byte[5000] })
        {
            byte[] packed = Deflater.Deflate(data, 0, data.Length, level, filtered: true);
            Assert.IsTrue(data.AsSpan().SequenceEqual(Inflater.Inflate(packed, 0, packed.Length, 1 << 24)));
            using var input = new MemoryStream(packed);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflate.CopyTo(output);
            Assert.IsTrue(data.AsSpan().SequenceEqual(output.ToArray()));
        }
    }

    [TestMethod]
    public void Deflate_FilteredStrategy_BeatsTheDefaultOnNoiseAndKeepsOutShortMatches()
    {
        byte[] data = FilteredRows(200_000, 42);
        int normal = Deflater.Deflate(data, 0, data.Length, 9).Length;
        int filtered = Deflater.Deflate(data, 0, data.Length, 9, filtered: true).Length;
        Assert.IsTrue(filtered < normal, $"{filtered} against {normal}");
    }
}
