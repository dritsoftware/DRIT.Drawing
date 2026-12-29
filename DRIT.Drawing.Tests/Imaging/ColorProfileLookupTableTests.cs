using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>Profiles built on lookup tables (lut8, lut16, lutAToB), the four rendering intents, and conversion of colours of any device space.</summary>
[TestClass]
public class ColorProfileLookupTableTests
{
    private static byte[] Make(string name) => name switch
    {
        "rgblut16" => IccProfileBuilder.RgbLut(false),
        "rgblut8" => IccProfileBuilder.RgbLut(true),
        "rgbatob" => IccProfileBuilder.RgbAToB(4),
        "rgbmat" => IccProfileBuilder.RgbMatrixAToB(),
        "cmyk16" => IccProfileBuilder.CmykLut(false),
        "cmyk8" => IccProfileBuilder.CmykLut(true),
        "cmykv4" => IccProfileBuilder.CmykLut(false, 7, true, 4),
        "graylut" => IccProfileBuilder.GrayLut(),
        "scantint" => IccProfileBuilder.ScannerMatrixTinted(),
        _ => throw new ArgumentException(name),
    };

    // ── Agreement with LittleCMS ─────────────────────────────────────────────

    [TestMethod]
    public void EveryProfileAndIntent_AgreesWithLittleCms()
    {
        foreach (var c in LittleCmsExpectations.All)
        {
            var profile = ColorProfile.FromBytes(Make(c.Profile));
            byte[] actual = profile.ConvertSamplesToSrgb(c.Samples, (RenderingIntent)c.Intent);
            Assert.AreEqual(c.Expected.Length, actual.Length);
            int channels = profile.ChannelCount;
            for (int i = 0; i < actual.Length; i++)
            {
                if (Math.Abs(actual[i] - c.Expected[i]) <= 1) continue;
                int colour = i / 3;
                string sample = string.Join(",", c.Samples.Skip(colour * channels).Take(channels));
                Assert.Fail($"{c.Profile}, intent {c.Intent}: colour ({sample}) channel {i % 3}: got {actual[i]}, LittleCMS gives {c.Expected[i]} (tolerance 1)");
            }
        }
    }

    [TestMethod]
    public void ABitmapOfAnRgbLookupTableProfile_ConvertsLikeTheSamples()
    {
        foreach (string name in new[] { "rgblut16", "rgblut8", "rgbatob", "rgbmat" })
        {
            var profile = ColorProfile.FromBytes(Make(name));
            var colours = LittleCmsExpectations.All.First(c => c.Profile == name).Samples;
            int count = colours.Length / 3;
            using var source = new Bitmap(count, 1, PixelFormat.Format32bppArgb);
            for (int i = 0; i < count; i++) source.SetPixel(i, 0, Color.FromArgb(150, colours[i * 3], colours[i * 3 + 1], colours[i * 3 + 2]));

            byte[] expected = profile.ConvertSamplesToSrgb(colours, RenderingIntent.RelativeColorimetric);
            using var converted = profile.ConvertToSrgb(source);
            for (int i = 0; i < count; i++)
            {
                Color c = converted.GetPixel(i, 0);
                Assert.AreEqual(150, c.A, "alpha is kept");
                Assert.AreEqual((expected[i * 3], expected[i * 3 + 1], expected[i * 3 + 2]), ((byte)c.R, (byte)c.G, (byte)c.B), $"{name} colour {i}");
            }
        }
    }

    // ── What a table is, independent of LittleCMS ────────────────────────────

    [TestMethod]
    public void ATableThatIsAffineInXyz_ConvertsLikeTheMatrixProfileWithTheSameColorants()
    {
        var table = ColorProfile.FromBytes(IccProfileBuilder.AffineXyzLut());
        var matrix = ColorProfile.FromBytes(IccProfileBuilder.AffineXyzMatrix());
        using var source = new Bitmap(125, 1, PixelFormat.Format32bppArgb);
        int n = 0;
        foreach (int r in new[] { 0, 60, 130, 200, 255 })
        foreach (int g in new[] { 0, 60, 130, 200, 255 })
        foreach (int b in new[] { 0, 60, 130, 200, 255 })
            source.SetPixel(n++, 0, Color.FromArgb(255, r, g, b));

        using Bitmap fromTable = table.ConvertToSrgb(source);
        using Bitmap fromMatrix = matrix.ConvertToSrgb(source);
        for (int i = 0; i < n; i++)
        {
            Color a = fromTable.GetPixel(i, 0), m = fromMatrix.GetPixel(i, 0);
            Assert.IsTrue(Math.Abs(a.R - m.R) <= 1 && Math.Abs(a.G - m.G) <= 1 && Math.Abs(a.B - m.B) <= 1, $"colour {i}: table {a}, matrix {m}");
        }
    }

    [TestMethod]
    public void EachIntent_UsesItsOwnTable()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut(false));
        var colour = new[] { 0.55, 0.15, 0.35, 0.05 };
        Color perceptual = profile.ToSrgb(colour, RenderingIntent.Perceptual);
        Color relative = profile.ToSrgb(colour, RenderingIntent.RelativeColorimetric);
        Color saturation = profile.ToSrgb(colour, RenderingIntent.Saturation);

        static int Chroma(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
        Assert.IsTrue(Chroma(perceptual) < Chroma(relative), $"perceptual compresses chroma: {perceptual} / {relative}");
        Assert.IsTrue(Chroma(saturation) > Chroma(relative), $"saturation stretches chroma: {saturation} / {relative}");

        // the perceptual table lifts the black
        Assert.IsTrue(profile.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 }, RenderingIntent.Perceptual).R > profile.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 }, RenderingIntent.RelativeColorimetric).R);
    }

    [TestMethod]
    public void AnIntentWithoutATable_UsesThePerceptualOne()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut(false, 7, threeTables: false));
        var colour = new[] { 0.55, 0.15, 0.35, 0.05 };
        Color perceptual = profile.ToSrgb(colour, RenderingIntent.Perceptual);
        Assert.AreEqual(perceptual, profile.ToSrgb(colour, RenderingIntent.RelativeColorimetric));
        Assert.AreEqual(perceptual, profile.ToSrgb(colour, RenderingIntent.Saturation));
    }

    [TestMethod]
    public void AbsoluteColorimetric_KeepsTheTintOfThePaper()
    {
        var printer = ColorProfile.FromBytes(IccProfileBuilder.CmykLut(false));
        var paper = new[] { 0.0, 0.0, 0.0, 0.0 };
        Color relative = printer.ToSrgb(paper, RenderingIntent.RelativeColorimetric);
        Color absolute = printer.ToSrgb(paper, RenderingIntent.AbsoluteColorimetric);
        Assert.IsTrue(relative.R >= 250 && relative.G >= 250, $"relative maps the paper to white: {relative}");
        // LittleCMS gives (249, 250, 247) for it: the white of the medium (0.914 0.951 0.735) is not that of sRGB
        Assert.IsTrue(absolute.R < relative.R - 3 && absolute.G < relative.G - 3 && absolute.B < relative.B - 5, $"absolute keeps the tint of the paper: {absolute} against {relative}");

        // a matrix profile of a scanner has a medium white too
        var scanner = ColorProfile.FromBytes(IccProfileBuilder.ScannerMatrixTinted());
        var white = new[] { 1.0, 1.0, 1.0 };
        Assert.IsTrue(scanner.ToSrgb(white, RenderingIntent.AbsoluteColorimetric).R < scanner.ToSrgb(white, RenderingIntent.RelativeColorimetric).R - 3);
    }

    [TestMethod]
    public void ADisplayMatrixProfile_RendersEveryIntentTheSame()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.AdobeRgb());
        using var source = new Bitmap(4, 1, PixelFormat.Format32bppArgb);
        source.SetPixel(0, 0, Color.FromArgb(255, 200, 100, 50));
        source.SetPixel(1, 0, Color.FromArgb(255, 0, 0, 0));
        source.SetPixel(2, 0, Color.FromArgb(255, 255, 255, 255));
        source.SetPixel(3, 0, Color.FromArgb(255, 30, 60, 200));
        using Bitmap reference = profile.ConvertToSrgb(source);
        foreach (RenderingIntent intent in Enum.GetValues(typeof(RenderingIntent)))
        {
            using Bitmap converted = profile.ConvertToSrgb(source, intent);
            for (int i = 0; i < 4; i++) Assert.AreEqual(reference.GetPixel(i, 0), converted.GetPixel(i, 0), intent.ToString());
        }
    }

    // ── Colours of any device space ──────────────────────────────────────────

    [TestMethod]
    public void ChannelCount_FollowsTheColourSpace()
    {
        Assert.AreEqual(3, ColorProfile.FromBytes(IccProfileBuilder.AdobeRgb()).ChannelCount);
        Assert.AreEqual(1, ColorProfile.FromBytes(IccProfileBuilder.Gray22()).ChannelCount);
        Assert.AreEqual(4, ColorProfile.FromBytes(IccProfileBuilder.Cmyk()).ChannelCount);
        Assert.AreEqual(4, ColorProfile.FromBytes(IccProfileBuilder.CmykLut()).ChannelCount);
    }

    [TestMethod]
    public void ACmykProfile_ConvertsColoursButNotBitmaps()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        Assert.IsTrue(profile.CanConvertToSrgb);
        Color black = profile.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 });
        Assert.IsTrue(black.R < 100 && black.G < 100 && black.B < 100, black.ToString());

        using var bitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        var ex = Assert.ThrowsException<NotSupportedException>(() => profile.ConvertToSrgb(bitmap));
        StringAssert.Contains(ex.Message, "ToSrgb");
    }

    [TestMethod]
    public void ConvertSamplesToSrgb_ReadsEightBitSamplesAndRepeatedColours()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        byte[] samples = { 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 0, 0 };
        byte[] rgb = profile.ConvertSamplesToSrgb(samples, RenderingIntent.RelativeColorimetric);
        Assert.AreEqual(12, rgb.Length);
        CollectionAssert.AreEqual(rgb.Take(3).ToArray(), rgb.Skip(3).Take(3).ToArray(), "the same colour twice gives the same result");
        Color single = profile.ToSrgb(new[] { 0.0, 0.0, 0.0, 1.0 });
        Assert.AreEqual((single.R, single.G, single.B), (rgb[0], rgb[1], rgb[2]));
        Assert.AreNotEqual(rgb[0], rgb[6], "white paper is not black");
    }

    [TestMethod]
    public void BadArguments_AreRefused()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        Assert.ThrowsException<ArgumentException>(() => profile.ToSrgb(new[] { 0.0, 0.0, 0.0 }));
        Assert.ThrowsException<ArgumentException>(() => profile.ConvertSamplesToSrgb(new byte[7], RenderingIntent.Perceptual));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => profile.ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }, (RenderingIntent)7));
        Assert.ThrowsException<ArgumentNullException>(() => profile.ToSrgb(null!));
        Assert.ThrowsException<NotSupportedException>(() => ColorProfile.FromBytes(IccProfileBuilder.Cmyk()).ToSrgb(new[] { 0.0, 0.0, 0.0, 0.0 }));
    }

    [TestMethod]
    public void ValuesOutsideZeroToOne_AreClamped()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        Assert.AreEqual(profile.ToSrgb(new[] { 1.0, 0.0, 0.0, 0.0 }), profile.ToSrgb(new[] { 3.0, -2.0, 0.0, 0.0 }));
    }

    // ── Damaged and unusual profiles ─────────────────────────────────────────

    [TestMethod]
    public void DamagedTables_AreRefusedOrConvertedButNeverCrash()
    {
        var random = new Random(12);
        foreach (string name in new[] { "cmyk16", "cmyk8", "cmykv4", "rgblut16", "rgbatob", "rgbmat", "graylut" })
        {
            byte[] original = Make(name);
            int tableEnd = 132 + 12 * (int)(((uint)original[128] << 24) | ((uint)original[129] << 16) | ((uint)original[130] << 8) | original[131]);
            for (int attempt = 0; attempt < 250; attempt++)
            {
                byte[] damaged = (byte[])original.Clone();
                int edits = 1 + random.Next(4);
                for (int e = 0; e < edits; e++)
                {
                    // half of the edits fall in the first bytes of the tags, where the structure is
                    int at = random.Next(2) == 0 ? tableEnd + random.Next(Math.Min(64, damaged.Length - tableEnd)) : tableEnd + random.Next(damaged.Length - tableEnd);
                    damaged[at] = (byte)random.Next(256);
                }

                try
                {
                    var profile = ColorProfile.FromBytes(damaged);
                    if (!profile.CanConvertToSrgb) continue;
                    int channels = profile.ChannelCount;
                    foreach (RenderingIntent intent in Enum.GetValues(typeof(RenderingIntent)))
                        profile.ConvertSamplesToSrgb(new byte[channels * 3], intent);
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException)
                {
                }
                catch (Exception ex)
                {
                    Assert.Fail($"{name}, attempt {attempt}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    [TestMethod]
    public void ATableWithAHugeGridDeclaredInASmallTag_IsRefused()
    {
        byte[] profile = IccProfileBuilder.CmykLut(false, 7, threeTables: false);
        int at = FindTag(profile, "mft2"); // the data of A2B0: 'mft2', reserved, inputs, outputs, grid points
        profile[at + 10] = 255;            // 255 ^ 4 grid points would need gigabytes
        var damaged = ColorProfile.FromBytes(profile);
        Assert.IsFalse(damaged.CanConvertToSrgb);
        Assert.ThrowsException<NotSupportedException>(() => damaged.ToSrgb(new[] { 0.0, 0, 0, 0 }));
    }

    [TestMethod]
    public void ATableWithTheWrongNumberOfInputs_IsRefused()
    {
        byte[] profile = IccProfileBuilder.CmykLut(false, 7, threeTables: false);
        profile[FindTag(profile, "mft2") + 8] = 3; // three inputs in a CMYK profile
        Assert.IsFalse(ColorProfile.FromBytes(profile).CanConvertToSrgb);
    }

    private static int FindTag(byte[] profile, string signature)
    {
        for (int i = 128; i + 4 <= profile.Length; i++)
            if (profile[i] == signature[0] && profile[i + 1] == signature[1] && profile[i + 2] == signature[2] && profile[i + 3] == signature[3]) return i;
        throw new AssertFailedException(signature);
    }

    [TestMethod]
    public void TheSameProfile_CanBeUsedFromSeveralThreads()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        byte[] samples = Enumerable.Range(0, 400).Select(i => (byte)(i * 7)).ToArray();
        byte[] expected = profile.ConvertSamplesToSrgb(samples, RenderingIntent.Perceptual);

        var fresh = ColorProfile.FromBytes(IccProfileBuilder.CmykLut());
        Parallel.For(0, 32, i =>
        {
            RenderingIntent intent = i % 2 == 0 ? RenderingIntent.Perceptual : RenderingIntent.AbsoluteColorimetric;
            byte[] result = fresh.ConvertSamplesToSrgb(samples, intent);
            if (intent == RenderingIntent.Perceptual) CollectionAssert.AreEqual(expected, result);
        });
    }
}
