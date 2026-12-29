using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DRIT.Drawing.Codecs.JpegXr;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// JPEG XR files written by the Windows imaging encoder (TestAssets/JpegXr, made by internal/Tools/JxrFixtures) decode to
/// the pixels the Windows decoder returns for them. Lossless and 4:4:4 files, tiles, every overlap mode, alpha, grey and
/// the CMYK samples match exactly; samples that are reduced to eight bits differ by one at most; 4:2:0 and 4:2:2 files differ in
/// the filter that restores the subsampled chroma, which the specification leaves open.
/// </summary>
[TestClass]
[TestCategory("JpegXrOracle")]
public sealed class JpegXrOracleTests
{
    private sealed class Entry
    {
        public string name { get; set; } = "";
        public int width { get; set; }
        public int height { get; set; }
        public string format { get; set; } = "";
    }

    private static List<Entry> Manifest()
        => !JpegXrFixtures.Exist
            ? new List<Entry>()
            : JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(Path.Combine(JpegXrFixtures.Folder, "manifest.json")))!;

    public static IEnumerable<object[]> Files()
    {
        foreach (Entry entry in Manifest())
            yield return new object[] { entry.name };
        if (!JpegXrFixtures.Exist)
            yield return new object[] { "" }; // reported as inconclusive by the test
    }

    [TestMethod]
    [DynamicData(nameof(Files), DynamicDataSourceType.Method)]
    public void JpegXr_DecodesAsTheWindowsDecoderDoes(string name)
    {
        JpegXrFixtures.Require();
        Entry entry = Manifest().Find(e => e.name == name)!;
        using var bitmap = new Bitmap(new MemoryStream(JpegXrFixtures.Read(name, ".wdp")));
        Assert.AreEqual(entry.width, bitmap.Width, name + ": width");
        Assert.AreEqual(entry.height, bitmap.Height, name + ": height");
        Assert.AreEqual(ImageFormat.JpegXr, bitmap.RawFormat, name + ": raw format");

        if (name.StartsWith("cmyk", StringComparison.Ordinal))
            return; // the Windows decoder converts CMYK with a colour profile; JpegXr_CmykSamples_AreTheSamplesOfTheFile compares the samples

        byte[] expected = JpegXrFixtures.Read(name, ".bgra");
        long sum = 0;
        int worst = 0, wrong = 0;
        string first = "";
        (int tolerance, double meanLimit, int worstLimit) = Tolerance(name);
        for (int y = 0; y < entry.height; y++)
        {
            for (int x = 0; x < entry.width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                int o = (y * entry.width + x) * 4;
                int diff = Math.Max(Math.Max(Math.Abs(c.B - expected[o]), Math.Abs(c.G - expected[o + 1])),
                                    Math.Max(Math.Abs(c.R - expected[o + 2]), Math.Abs(c.A - expected[o + 3])));
                sum += Math.Abs(c.B - expected[o]) + Math.Abs(c.G - expected[o + 1]) + Math.Abs(c.R - expected[o + 2]) + Math.Abs(c.A - expected[o + 3]);
                worst = Math.Max(worst, diff);
                if (diff > tolerance && wrong++ == 0)
                    first = $"({x},{y}) is {c.B},{c.G},{c.R},{c.A}, expected {expected[o]},{expected[o + 1]},{expected[o + 2]},{expected[o + 3]}";
            }
        }

        double mean = (double)sum / (entry.width * entry.height * 4);
        if (tolerance == 0 || tolerance == 1)
            Assert.AreEqual(0, wrong, $"{name}: {wrong} samples differ by more than {tolerance} (worst {worst}); first {first}");
        else
        {
            Assert.IsTrue(mean <= meanLimit, $"{name}: mean difference {mean:F2} is above {meanLimit}");
            Assert.IsTrue(worst <= worstLimit, $"{name}: worst difference {worst} is above {worstLimit}");
        }
    }

    /// <summary>The allowed difference to the Windows decoder: exact, one level, or mean and worst difference of the chroma filter.</summary>
    private static (int tolerance, double meanLimit, int worstLimit) Tolerance(string name)
    {
        if (name.Contains("_420") || name.Contains("_422"))
            return (int.MaxValue, 3.0, 40);
        foreach (string prefix in new[] { "gray16", "gray32f", "gray_half", "rgb48", "rgba64", "rgb128f", "bgr565", "bgr555", "bgr101010" })
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return (1, 0, 0);
        }
        return (0, 0, 0);
    }

    [TestMethod]
    public void JpegXr_CmykSamples_AreTheSamplesOfTheFile()
    {
        JpegXrFixtures.Require();
        byte[] data = JpegXrFixtures.Read("cmyk32", ".wdp");
        byte[] expected = JpegXrFixtures.Read("cmyk32", ".native");
        JxrContainer container = JxrContainer.Parse(data);
        JxrDecodedStream stream = JxrCodestreamDecoder.Decode(data, container.ImageOffset, container.ImageOffset + container.ImageLength);
        JxrSamples samples = JxrReconstructor.Reconstruct(stream.Header, stream.Primary);
        var native = new byte[stream.Header.Width * stream.Header.Height * 4];
        JxrOutput.ToBgra(stream.Header, samples, stream.Primary.Header, null, null, 0, native);
        CollectionAssert.AreEqual(expected, native);
    }
}
