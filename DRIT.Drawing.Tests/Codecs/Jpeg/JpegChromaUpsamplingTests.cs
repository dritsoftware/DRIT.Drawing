using System;
using System.IO;
using DRIT.Drawing.Codecs.Jpeg;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs.Jpeg;

/// <summary>
/// Subsampled chroma is expanded with the triangle filter that libjpeg uses by default (weights 3 and 1 towards the nearer
/// input sample, with the first and last real sample as the edge), not by repeating samples.
/// </summary>
[TestClass]
public sealed class JpegChromaUpsamplingTests
{
    private static byte[] Expand(byte[] plane, int planeWidth, int planeHeight, int width, int height, int h, int v, int maxH, int maxV, bool fancy = true)
        => UpsampleBuffer.UpsampleToFullResolution(plane, planeWidth, planeHeight, width, height, h, v, maxH, maxV, fancy);

    [TestMethod]
    public void HalfAcross_IsATriangleFilterWithTheEdgeSamplesKept()
    {
        // 4:2:2: a ramp of 10, 50, 90, 130 becomes a finer ramp; the first and the last output sample are the edge inputs.
        byte[] result = Expand(new byte[] { 10, 50, 90, 130 }, 4, 1, 8, 1, 1, 1, 2, 1);
        CollectionAssert.AreEqual(new byte[] { 10, 20, 40, 60, 80, 100, 120, 130 }, result);
    }

    [TestMethod]
    public void HalfDown_WeightsTheNearerRowThreeToOne_AndRepeatsTheEdgeRows()
    {
        // 4:4:0: two rows of 0 and 40 give 0, 10, 30, 40 (the bias is 1 for the upper and 2 for the lower output row).
        var plane = new byte[] { 0, 0, 40, 40 };
        byte[] result = Expand(plane, 2, 2, 2, 4, 1, 1, 1, 2);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 10, 10, 30, 30, 40, 40 }, result);
    }

    [TestMethod]
    public void HalfAcrossAndDown_KeepsAFlatPlaneFlat_AndFollowsARamp()
    {
        var flat = new byte[4 * 4];
        Array.Fill(flat, (byte)77);
        Assert.IsTrue(Array.TrueForAll(Expand(flat, 4, 4, 8, 8, 1, 1, 2, 2), b => b == 77));

        // value = 16 x + 32 y on a 6 x 5 plane: away from the edges the 8 x 10 output is the same ramp sampled between the inputs.
        var ramp = new byte[6 * 5];
        for (int y = 0; y < 5; y++)
        for (int x = 0; x < 6; x++)
            ramp[y * 6 + x] = (byte)(16 * x + 32 * y);
        byte[] result = Expand(ramp, 6, 5, 12, 10, 1, 1, 2, 2);
        for (int y = 2; y < 8; y++)
        for (int x = 2; x < 10; x++)
        {
            double expected = 16 * ((x - 0.5) / 2) + 32 * ((y - 0.5) / 2);
            Assert.IsTrue(Math.Abs(result[y * 12 + x] - expected) <= 1.0, $"({x},{y}): {result[y * 12 + x]} instead of about {expected}");
        }
    }

    [TestMethod]
    public void TheBlockPaddingOfAPlaneNeverReachesThePicture()
    {
        // A 9 pixel wide image has 5 chroma samples, in a plane that is 8 wide per block: 3 padding columns and rows hold junk.
        byte[] Plane(byte padding)
        {
            var p = new byte[16 * 8];
            Array.Fill(p, padding);
            for (int y = 0; y < 3; y++)
            for (int x = 0; x < 5; x++)
                p[y * 16 + x] = (byte)(30 * x + 20 * y);
            return p;
        }

        byte[] clean = Expand(Plane(0), 16, 8, 9, 5, 1, 1, 2, 2);
        byte[] junk = Expand(Plane(255), 16, 8, 9, 5, 1, 1, 2, 2);
        CollectionAssert.AreEqual(clean, junk);
        CollectionAssert.AreEqual(clean, Expand(Plane(1), 16, 8, 9, 5, 1, 1, 2, 2));
    }

    [TestMethod]
    public void WithoutFancy_OrForOtherRatios_SamplesAreRepeated()
    {
        byte[] plain = Expand(new byte[] { 10, 50, 90, 130 }, 4, 1, 8, 1, 1, 1, 2, 1, fancy: false);
        CollectionAssert.AreEqual(new byte[] { 10, 10, 50, 50, 90, 90, 130, 130 }, plain);

        // a plane of two samples across has too little to filter; libjpeg repeats them as well
        byte[] narrow = Expand(new byte[] { 10, 50 }, 2, 1, 4, 1, 1, 1, 2, 1);
        CollectionAssert.AreEqual(new byte[] { 10, 10, 50, 50 }, narrow);

        // four to one is not a ratio of two: repeated
        byte[] quarter = Expand(new byte[] { 10, 50 }, 2, 1, 8, 1, 1, 1, 4, 1);
        CollectionAssert.AreEqual(new byte[] { 10, 10, 10, 10, 50, 50, 50, 50 }, quarter);
    }

    // ── The decoder uses it ──────────────────────────────────────────────────

    [TestMethod]
    public void Decoder_ExpandsFourTwoZeroChromaLikeLibjpeg_AndNotAtAnEighthScale()
    {
        // Progressive 4:2:0 files made in code. The hash is FNV-1a over the RGB bytes, in rows, of the picture that libjpeg-turbo gives
        // (Pillow 12.1.0); the 3 x 3 file has chroma planes of two samples, which libjpeg repeats instead of filtering.
        foreach ((int width, int height, int seed, uint hash) in Pins)
        {
            using Bitmap decoded = Decode(new ProgressiveJpegBuilder(width, height, 3, true, seed).Build());
            Assert.AreEqual(hash, RgbHash(decoded), $"{width}x{height}");
        }
    }

    private static readonly (int Width, int Height, int Seed, uint Hash)[] Pins =
    {
        (37, 29, 21, 3222782067u),
        (3, 3, 22, 1879649996u),
        (64, 48, 23, 2409210356u),
    };

    private static uint RgbHash(Bitmap bitmap)
    {
        uint hash = 2166136261;
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            var c = bitmap.GetPixel(x, y);
            foreach (byte b in new[] { c.R, c.G, c.B })
                hash = (hash ^ b) * 16777619;
        }
        return hash;
    }
}
