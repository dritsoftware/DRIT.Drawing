using System;
using System.IO;
using DRIT.Drawing.Codecs;
using DRIT.Drawing.Codecs.Jpeg;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs.Jpeg;

/// <summary>
/// A progressive JPEG has to be held as coefficients until its last scan. A reduced-size decode keeps only the coefficients that
/// reach the smaller picture, and none of the AC scans at an eighth, so a large file does not cost a coefficient buffer the size of
/// the whole image. The files are written in code (<see cref="ProgressiveJpegBuilder"/>), with the coefficients known.
/// </summary>
[TestClass]
public sealed class ProgressiveReducedDecodeTests
{
    private static Bitmap DecodeReduced(byte[] jpeg, int decodePixelWidth, bool keepAllCoefficients, out int scale)
    {
        var options = new ImageLoadOptions { DecodePixelWidth = decodePixelWidth };
        ReducedDecode? request = CodecValidation.ReducedSizeScope(options, out IDisposable scope);
        using (scope)
        {
            var decoder = new JpegDecoder { Reduced = request, KeepAllCoefficients = keepAllCoefficients };
            Bitmap bitmap = decoder.Decode(new MemoryStream(jpeg));
            scale = request!.Scale;
            return bitmap;
        }
    }

    // ── The builder and the full decode ──────────────────────────────────────

    [TestMethod]
    public void ABuiltProgressiveStream_DecodesToTheCoefficientsThatWentIn()
    {
        // 37 x 29 gray: partial blocks on both edges; every scan of the script (spectral bands, refinements, DC refinement) takes part.
        var builder = new ProgressiveJpegBuilder(37, 29, 1, false, seed: 3);
        using Bitmap decoded = Decode(builder.Build());

        Assert.AreEqual(37, decoded.Width);
        Assert.AreEqual(29, decoded.Height);

        var dequantized = new int[64];
        var expected = new byte[64];
        for (int y = 0; y < 29; y++)
        {
            for (int x = 0; x < 37; x++)
            {
                int offset = ((y / 8) * builder.BlocksX[0] + (x / 8)) * 64;
                for (int i = 0; i < 64; i++)
                    dequantized[i] = builder.Source[0][offset + i] * ProgressiveJpegBuilder.Quantizer;
                IdctTransform.TransformBlock(dequantized, expected);
                int gray = expected[(y % 8) * 8 + (x % 8)];
                Color c = decoded.GetPixel(x, y);
                Assert.AreEqual(gray, c.R, $"pixel ({x},{y})");
            }
        }
    }

    [TestMethod]
    public void AnEighthSizeDecode_IsTheDcCoefficientOfEveryBlock()
    {
        var builder = new ProgressiveJpegBuilder(200, 120, 1, false, seed: 4);
        using Bitmap eighth = DecodeReduced(builder.Build(), 25, keepAllCoefficients: false, out int scale);

        Assert.AreEqual(8, scale);
        Assert.AreEqual(25, eighth.Width);
        Assert.AreEqual(15, eighth.Height);
        var dequantized = new int[64];
        var sample = new byte[1];
        for (int by = 0; by < 15; by++)
        {
            for (int bx = 0; bx < 25; bx++)
            {
                dequantized[0] = builder.Source[0][(by * builder.BlocksX[0] + bx) * 64] * ProgressiveJpegBuilder.Quantizer;
                IdctTransform.TransformReducedBlock(dequantized, 1, sample);
                Assert.AreEqual(sample[0], eighth.GetPixel(bx, by).R, $"block ({bx},{by})");
            }
        }
    }

    // ── Dropping coefficients does not change the picture ────────────────────

    [DataTestMethod]
    [DataRow(1, false, 203, 117, 26)]   // gray, an eighth (odd size: partial blocks)
    [DataRow(1, false, 203, 117, 51)]   // gray, a quarter
    [DataRow(1, false, 203, 117, 102)]  // gray, a half
    [DataRow(3, true, 203, 117, 26)]    // 4:2:0 colour
    [DataRow(3, true, 203, 117, 51)]
    [DataRow(3, true, 203, 117, 102)]
    [DataRow(3, false, 200, 120, 25)]   // 4:4:4 colour
    [DataRow(3, false, 200, 120, 50)]
    [DataRow(3, false, 200, 120, 100)]
    public void AReducedDecode_ThatDropsCoefficients_GivesTheSamePixelsAsOneThatKeepsThem(
        int components, bool subsample, int width, int height, int decodePixelWidth)
    {
        byte[] jpeg = new ProgressiveJpegBuilder(width, height, components, subsample, seed: 11 + decodePixelWidth).Build();

        using Bitmap kept = DecodeReduced(jpeg, decodePixelWidth, keepAllCoefficients: true, out int keptScale);
        using Bitmap dropped = DecodeReduced(jpeg, decodePixelWidth, keepAllCoefficients: false, out int droppedScale);

        Assert.IsTrue(droppedScale >= 2, "the request must have been decoded at a reduced size");
        Assert.AreEqual(keptScale, droppedScale);
        AssertSamePixels(kept, dropped, $"{components} components, 1/{droppedScale}");
    }

    [TestMethod]
    public void AReducedDecode_InStrictMode_ReadsEveryScanAndGivesTheSamePixels()
    {
        byte[] jpeg = new ProgressiveJpegBuilder(120, 80, 3, true, seed: 7).Build();
        using Bitmap lenient = DecodeReduced(jpeg, 15, keepAllCoefficients: false, out _);

        using var strict = new StrictConformanceScope();
        using Bitmap strictBitmap = DecodeReduced(jpeg, 15, keepAllCoefficients: false, out int scale);

        Assert.AreEqual(8, scale);
        AssertSamePixels(lenient, strictBitmap);
    }

    [TestMethod]
    public void ACorruptAcScan_DoesNotStopAnEighthSizeDecode()
    {
        // An eighth is built from the DC scans, so the AC scans are passed over without being read.
        byte[] jpeg = new ProgressiveJpegBuilder(64, 64, 1, false, seed: 5).Build();
        using Bitmap expected = DecodeReduced(jpeg, 8, keepAllCoefficients: false, out _);

        // Fill the entropy data of the AC scan 6..63 (the third scan) with 0xFF 0x00 pairs, which is not a decodable refinement.
        int third = NthMarker(jpeg, 0xDA, 3);
        int dataStart = third + 2 + ((jpeg[third + 2] << 8) | jpeg[third + 3]); // after the SOS segment
        int end = NthMarker(jpeg, 0xDA, 4);
        byte[] damaged = (byte[])jpeg.Clone();
        for (int i = dataStart; i + 1 < end; i += 2)
        {
            damaged[i] = 0xFF;
            damaged[i + 1] = 0x00;
        }

        using (var strict = new StrictConformanceScope())
            Assert.ThrowsException<InvalidDataException>(() => Decode(damaged), "a strict full decode reads the scan and finds it undecodable");
        using (Bitmap lenientFull = Decode(damaged))
            Assert.IsTrue(lenientFull.Width == 64, "a lenient full decode keeps the scans that could be read");

        using Bitmap eighth = DecodeReduced(damaged, 8, keepAllCoefficients: false, out int scale);
        Assert.AreEqual(8, scale);
        AssertSamePixels(expected, eighth);
    }

    private static int NthMarker(byte[] jpeg, byte marker, int n)
    {
        int seen = 0;
        for (int i = 2; i + 1 < jpeg.Length; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] == marker && ++seen == n)
                return i;
        }
        throw new AssertFailedException($"Marker 0x{marker:X2} number {n} not found.");
    }

    // ── What is kept ─────────────────────────────────────────────────────────

    [TestMethod]
    public void TheCoefficientsKept_AreThoseThatReachTheReducedBlock()
    {
        Assert.AreEqual(64, CoefficientLayout.For(8).SlotCount);
        Assert.AreEqual(49, CoefficientLayout.For(4).SlotCount, "frequency 4 averages to zero over two samples");
        Assert.AreEqual(25, CoefficientLayout.For(2).SlotCount, "DC and the odd frequencies in each direction");
        Assert.AreEqual(1, CoefficientLayout.For(1).SlotCount);
        Assert.IsTrue(CoefficientLayout.For(1).OnlyDc);
        Assert.IsFalse(CoefficientLayout.For(1).NeedsNonZeroMask);
        Assert.IsTrue(CoefficientLayout.For(2).NeedsNonZeroMask);
        Assert.IsFalse(CoefficientLayout.Full.NeedsNonZeroMask);
    }

    [TestMethod]
    public void ACoefficientThatIsNotKept_ReallyDoesNotChangeTheReducedBlock()
    {
        // Every coefficient the layout drops, set alone to a large value, must leave the reduced block exactly as the DC alone makes it.
        foreach (int n in new[] { 2, 4 })
        {
            CoefficientLayout layout = CoefficientLayout.For(n);
            var flat = new int[64];
            flat[0] = 100;
            var reference = new byte[n * n];
            IdctTransform.TransformReducedBlock(flat, n, reference);

            for (int i = 1; i < 64; i++)
            {
                if (layout.SlotOf(i) >= 0)
                    continue;
                var coefficients = new int[64];
                coefficients[0] = 100;
                coefficients[i] = 2000;
                var block = new byte[n * n];
                IdctTransform.TransformReducedBlock(coefficients, n, block);
                CollectionAssert.AreEqual(reference, block, $"n={n}, coefficient {i}");
            }
        }
    }

    // ── Memory ───────────────────────────────────────────────────────────────

    private static long Allocated(Action action)
    {
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [TestMethod]
    public void ALargeProgressiveJpeg_DecodedToAnEighth_DoesNotAllocateItsCoefficients()
    {
        // 4096 x 4096 gray: the coefficients alone are 262 144 blocks x 128 bytes = 32 MiB.
        byte[] jpeg = new ProgressiveJpegBuilder(4096, 4096, 1, false, seed: 1, acDensity: 0.3).Build();

        long all = Allocated(() => DecodeReduced(jpeg, 512, keepAllCoefficients: true, out _).Dispose());
        long eighth = Allocated(() => DecodeReduced(jpeg, 512, keepAllCoefficients: false, out _).Dispose());

        Assert.IsTrue(all > 32L * 1024 * 1024, $"reference decode allocated {all}");
        Assert.IsTrue(eighth < 8L * 1024 * 1024, $"eighth-size decode allocated {eighth} bytes");
    }

    [TestMethod]
    public void ALargeProgressiveJpeg_DecodedToAQuarter_KeepsAbout58BytesAndNot128PerBlock()
    {
        byte[] jpeg = new ProgressiveJpegBuilder(4096, 4096, 1, false, seed: 2, acDensity: 0.3).Build();

        long all = Allocated(() => DecodeReduced(jpeg, 1024, keepAllCoefficients: true, out _).Dispose());
        long quarter = Allocated(() => DecodeReduced(jpeg, 1024, keepAllCoefficients: false, out _).Dispose());

        // 25 of 64 coefficients (2 bytes each) and a 64-bit mask per block: 58 bytes a block instead of 128, which is 18.3 MB less over
        // 262 144 blocks. The entropy data and the planes cost the same either way.
        Assert.IsTrue(all - quarter > 16L * 1024 * 1024, $"quarter-size decode allocated {quarter} bytes, the reference {all}");
    }

    [TestMethod]
    public void AnEighthSizeDecode_StaysWithinALimitThatTheCoefficientBufferWouldExceed()
    {
        byte[] jpeg = new ProgressiveJpegBuilder(4096, 4096, 1, false, seed: 6, acDensity: 0.2).Build();
        var limits = new ImageDecodeLimits(maxDecodedBytes: 8L * 1024 * 1024);

        using (var stream = new MemoryStream(jpeg))
        using (var eighth = new Bitmap(stream, new ImageLoadOptions { Limits = limits, DecodePixelWidth = 512 }))
            Assert.AreEqual(512, eighth.Width);

        // At full size the coefficients (32 MiB) are over the limit, as they were before.
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(new MemoryStream(jpeg), limits));
    }
}
