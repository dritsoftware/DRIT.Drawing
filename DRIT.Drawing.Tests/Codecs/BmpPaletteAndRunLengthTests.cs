using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// BMP files with a palette (1, 2, 4 and 8 bits), 16-bit pixels, the OS/2 core header and run-length coding (RLE8, RLE4). The files are
/// written byte by byte here, with the pixels written out by hand; the expected colours were also checked against GDI+.
/// </summary>
[TestClass]
public sealed class BmpPaletteAndRunLengthTests
{
    private static readonly (byte R, byte G, byte B)[] Four =
    {
        (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255),
    };

    /// <summary>Palette entries as the Windows header has them: blue, green, red, a reserved byte (set to 200 to show it is ignored).</summary>
    private static byte[] WindowsPalette(params (byte R, byte G, byte B)[] colors)
    {
        var bytes = new byte[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            bytes[i * 4] = colors[i].B; bytes[i * 4 + 1] = colors[i].G; bytes[i * 4 + 2] = colors[i].R; bytes[i * 4 + 3] = 200;
        }
        return bytes;
    }

    /// <summary>Palette entries as the OS/2 core header has them: three bytes each.</summary>
    private static byte[] CorePalette(params (byte R, byte G, byte B)[] colors)
    {
        var bytes = new byte[colors.Length * 3];
        for (int i = 0; i < colors.Length; i++)
        {
            bytes[i * 3] = colors[i].B; bytes[i * 3 + 1] = colors[i].G; bytes[i * 3 + 2] = colors[i].R;
        }
        return bytes;
    }

    /// <summary>A BMP file: the file header, the DIB header (12 or 40 bytes), the masks (compression 3 and 6), the palette, the pixel data.</summary>
    private static byte[] Dib(int headerSize, int width, int height, int bitCount, int compression, byte[] palette, byte[] pixels,
        int colorsUsed = 0, uint[]? masks = null)
    {
        int maskBytes = masks == null ? 0 : masks.Length * 4;
        int pixelOffset = 14 + headerSize + maskBytes + palette.Length;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((byte)'B'); w.Write((byte)'M');
        w.Write(pixelOffset + pixels.Length);
        w.Write(0); w.Write(pixelOffset);
        w.Write(headerSize);
        if (headerSize == 12)
        {
            w.Write((ushort)width); w.Write((ushort)height); w.Write((ushort)1); w.Write((ushort)bitCount);
        }
        else
        {
            w.Write(width); w.Write(height); w.Write((ushort)1); w.Write((ushort)bitCount); w.Write(compression);
            w.Write(pixels.Length); w.Write(2835); w.Write(2835); w.Write(colorsUsed); w.Write(0);
        }
        if (masks != null)
            foreach (uint mask in masks) w.Write(mask);
        w.Write(palette);
        w.Write(pixels);
        return ms.ToArray();
    }

    private static void AssertPixel(Bitmap bitmap, int x, int y, int r, int g, int b, int a = 255)
    {
        Color c = bitmap.GetPixel(x, y);
        Assert.AreEqual((a, r, g, b), (c.A, c.R, c.G, c.B), $"pixel ({x},{y})");
    }

    private static void AssertRejected(byte[] file, Type expected)
    {
        try
        {
            using Bitmap bitmap = Decode(file);
        }
        catch (Exception e)
        {
            Exception inner = e is ArgumentException && e.InnerException != null ? e.InnerException : e;
            Assert.IsInstanceOfType(inner, expected, e.ToString());
            return;
        }
        Assert.Fail("The file was accepted.");
    }

    // ── palettes ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void Bmp_EightBitPalette_IsReadBottomRowFirst()
    {
        // stored: the bottom row first; each row is padded to four bytes
        byte[] file = Dib(40, 3, 2, 8, 0, WindowsPalette(Four), new byte[] { 0, 1, 2, 0, 3, 2, 1, 0 });
        using Bitmap bitmap = Decode(file);
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
        AssertPixel(bitmap, 0, 1, 255, 0, 0); AssertPixel(bitmap, 1, 1, 0, 255, 0); AssertPixel(bitmap, 2, 1, 0, 0, 255);
        AssertPixel(bitmap, 0, 0, 255, 255, 255); AssertPixel(bitmap, 1, 0, 0, 0, 255); AssertPixel(bitmap, 2, 0, 0, 255, 0);
    }

    [TestMethod]
    public void Bmp_EightBitPalette_WithANegativeHeight_IsReadTopRowFirst()
    {
        byte[] file = Dib(40, 3, -2, 8, 0, WindowsPalette(Four), new byte[] { 0, 1, 2, 0, 3, 2, 1, 0 });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 255, 0, 0); AssertPixel(bitmap, 2, 0, 0, 0, 255);
        AssertPixel(bitmap, 0, 1, 255, 255, 255); AssertPixel(bitmap, 2, 1, 0, 255, 0);
    }

    [TestMethod]
    public void Bmp_FourBitPalette_HasTheFirstPixelInTheHighNibble()
    {
        byte[] file = Dib(40, 3, 2, 4, 0, WindowsPalette(Four), new byte[] { 0x01, 0x20, 0, 0, 0x32, 0x10, 0, 0 });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 1, 255, 0, 0); AssertPixel(bitmap, 1, 1, 0, 255, 0); AssertPixel(bitmap, 2, 1, 0, 0, 255);
        AssertPixel(bitmap, 0, 0, 255, 255, 255); AssertPixel(bitmap, 1, 0, 0, 0, 255); AssertPixel(bitmap, 2, 0, 0, 255, 0);
    }

    [TestMethod]
    public void Bmp_OneBitPalette_HasTheFirstPixelInTheHighBit()
    {
        byte[] palette = WindowsPalette((10, 20, 30), (200, 210, 220));
        byte[] file = Dib(40, 10, 1, 1, 0, palette, new byte[] { 0xAA, 0x80, 0, 0 }); // 1010101010
        using Bitmap bitmap = Decode(file);
        for (int x = 0; x < 10; x++)
        {
            if (x % 2 == 0) AssertPixel(bitmap, x, 0, 200, 210, 220);
            else AssertPixel(bitmap, x, 0, 10, 20, 30);
        }
    }

    [TestMethod]
    public void Bmp_TwoBitPalette_IsRead()
    {
        byte[] file = Dib(40, 5, 1, 2, 0, WindowsPalette(Four), new byte[] { 0x1B, 0x00, 0, 0 }); // 0 1 2 3 | 0
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 255, 0, 0); AssertPixel(bitmap, 1, 0, 0, 255, 0); AssertPixel(bitmap, 2, 0, 0, 0, 255);
        AssertPixel(bitmap, 3, 0, 255, 255, 255); AssertPixel(bitmap, 4, 0, 255, 0, 0);
    }

    [TestMethod]
    public void Bmp_PaletteReservedByte_IsNotAnAlphaValue()
    {
        byte[] file = Dib(40, 1, 1, 8, 0, WindowsPalette((1, 2, 3)), new byte[] { 0, 0, 0, 0 }, colorsUsed: 1);
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 1, 2, 3);
    }

    [TestMethod]
    public void Bmp_IndexBeyondTheColoursUsed_IsOpaqueBlack()
    {
        byte[] file = Dib(40, 3, 1, 8, 0, WindowsPalette(Four[0], Four[1]), new byte[] { 0, 1, 5, 0 }, colorsUsed: 2);
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 255, 0, 0); AssertPixel(bitmap, 1, 0, 0, 255, 0); AssertPixel(bitmap, 2, 0, 0, 0, 0);
    }

    // ── OS/2 core header ──────────────────────────────────────────────────────

    [TestMethod]
    public void Bmp_Os2CoreHeader_WithThreeBytePaletteEntries_IsRead()
    {
        byte[] file = Dib(12, 2, 1, 8, 0, CorePalette(Four), new byte[] { 2, 3, 0, 0 });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 0, 0, 255); AssertPixel(bitmap, 1, 0, 255, 255, 255);
    }

    [TestMethod]
    public void Bmp_Os2CoreHeader_With24BitPixels_IsRead()
    {
        byte[] file = Dib(12, 2, 1, 24, 0, Array.Empty<byte>(), new byte[] { 3, 2, 1, 6, 5, 4, 0, 0 }); // blue, green, red
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 1, 2, 3); AssertPixel(bitmap, 1, 0, 4, 5, 6);
    }

    // ── 16 bits ───────────────────────────────────────────────────────────────

    [TestMethod]
    public void Bmp_SixteenBitPixels_WithoutMasks_AreFiveFiveFive()
    {
        // red 31, green 31, blue 16 (the last one widens to 132: the bits repeat)
        byte[] file = Dib(40, 3, 1, 16, 0, Array.Empty<byte>(), new byte[] { 0x00, 0x7C, 0xE0, 0x03, 0x10, 0x00, 0, 0 });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 255, 0, 0); AssertPixel(bitmap, 1, 0, 0, 255, 0); AssertPixel(bitmap, 2, 0, 0, 0, 132);
    }

    [TestMethod]
    public void Bmp_SixteenBitPixels_WithFiveSixFiveMasks_AreRead()
    {
        byte[] file = Dib(40, 3, 1, 16, 3, Array.Empty<byte>(), new byte[] { 0xFF, 0xFF, 0xE0, 0x07, 0x20, 0x00, 0, 0 },
            masks: new uint[] { 0xF800, 0x07E0, 0x001F });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 255, 255, 255); AssertPixel(bitmap, 1, 0, 0, 255, 0); AssertPixel(bitmap, 2, 0, 0, 4, 0);
    }

    [TestMethod]
    public void Bmp_SixteenBitPixels_WithAnAlphaMask_KeepTheAlpha()
    {
        // 4 bits each, alpha in the top nibble: 0xF804 = alpha 15, red 8, green 0, blue 4
        byte[] file = Dib(40, 1, 1, 16, 6, Array.Empty<byte>(), new byte[] { 0x04, 0xF8, 0, 0 },
            masks: new uint[] { 0x0F00, 0x00F0, 0x000F, 0xF000 });
        using Bitmap bitmap = Decode(file);
        AssertPixel(bitmap, 0, 0, 136, 0, 68);
    }

    // ── run-length coding ─────────────────────────────────────────────────────

    [TestMethod]
    public void Bmp_Rle8_RunsAndAbsoluteMode_AreDecoded()
    {
        byte[] data =
        {
            0x04, 0x00,  0x02, 0x01,  0x00, 0x00,                          // bottom row: 4 x index 0, 2 x index 1, end of line
            0x00, 0x03, 0x02, 0x03, 0x01, 0x00,  0x03, 0x03,  0x00, 0x01,  // top row: absolute 2 3 1 (+ pad byte), 3 x index 3, end of bitmap
        };
        using Bitmap bitmap = Decode(Dib(40, 6, 2, 8, 1, WindowsPalette(Four), data));
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
        for (int x = 0; x < 4; x++) AssertPixel(bitmap, x, 1, 255, 0, 0);
        AssertPixel(bitmap, 4, 1, 0, 255, 0); AssertPixel(bitmap, 5, 1, 0, 255, 0);
        AssertPixel(bitmap, 0, 0, 0, 0, 255); AssertPixel(bitmap, 1, 0, 255, 255, 255); AssertPixel(bitmap, 2, 0, 0, 255, 0);
        for (int x = 3; x < 6; x++) AssertPixel(bitmap, x, 0, 255, 255, 255);
    }

    [TestMethod]
    public void Bmp_Rle8_Delta_LeavesThePixelsItSkipsTransparent()
    {
        // one red pixel at the bottom left, then a move by 2 right and 1 up (to column 3 of the next row), then one green pixel
        byte[] data = { 0x01, 0x00,  0x00, 0x02, 0x02, 0x01,  0x01, 0x01,  0x00, 0x01 };
        using Bitmap bitmap = Decode(Dib(40, 4, 2, 8, 1, WindowsPalette(Four), data));
        AssertPixel(bitmap, 0, 1, 255, 0, 0);
        AssertPixel(bitmap, 1, 1, 0, 0, 0, 0); AssertPixel(bitmap, 3, 1, 0, 0, 0, 0);
        AssertPixel(bitmap, 3, 0, 0, 255, 0);
        AssertPixel(bitmap, 0, 0, 0, 0, 0, 0); AssertPixel(bitmap, 2, 0, 0, 0, 0, 0);
    }

    [TestMethod]
    public void Bmp_Rle4_Run_AlternatesTheTwoNibbles()
    {
        byte[] data = { 0x05, 0x12,  0x00, 0x01 }; // 1 2 1 2 1
        using Bitmap bitmap = Decode(Dib(40, 5, 1, 4, 2, WindowsPalette(Four), data));
        AssertPixel(bitmap, 0, 0, 0, 255, 0); AssertPixel(bitmap, 1, 0, 0, 0, 255); AssertPixel(bitmap, 2, 0, 0, 255, 0);
        AssertPixel(bitmap, 3, 0, 0, 0, 255); AssertPixel(bitmap, 4, 0, 0, 255, 0);
    }

    [TestMethod]
    public void Bmp_Rle4_AbsoluteMode_IsPaddedToAnEvenNumberOfBytes()
    {
        // five pixels take three bytes, so one pad byte follows
        byte[] data = { 0x00, 0x05, 0x12, 0x30, 0x10, 0x00,  0x00, 0x01 }; // 1 2 3 0 1
        using Bitmap bitmap = Decode(Dib(40, 5, 1, 4, 2, WindowsPalette(Four), data));
        AssertPixel(bitmap, 0, 0, 0, 255, 0); AssertPixel(bitmap, 1, 0, 0, 0, 255); AssertPixel(bitmap, 2, 0, 255, 255, 255);
        AssertPixel(bitmap, 3, 0, 255, 0, 0); AssertPixel(bitmap, 4, 0, 0, 255, 0);
    }

    [TestMethod]
    public void Bmp_RunLengthData_ThatEndsEarly_KeepsWhatWasPainted_AndStrictRefusesIt()
    {
        byte[] data = { 0x04, 0x00 }; // the bottom row, then nothing
        byte[] file = Dib(40, 4, 2, 8, 1, WindowsPalette(Four), data);
        using (Bitmap bitmap = Decode(file))
        {
            Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
            AssertPixel(bitmap, 3, 1, 255, 0, 0);
            AssertPixel(bitmap, 0, 0, 0, 0, 0, 0);
        }
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    [TestMethod]
    public void Bmp_RunLengthData_ThatPaintsOutsideThePicture_IsClipped_AndStrictRefusesIt()
    {
        byte[] data = { 0x09, 0x01,  0x00, 0x01 }; // 9 pixels in a row of 4
        byte[] file = Dib(40, 4, 1, 8, 1, WindowsPalette(Four), data);
        using (Bitmap bitmap = Decode(file))
        {
            for (int x = 0; x < 4; x++) AssertPixel(bitmap, x, 0, 0, 255, 0);
        }
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    [TestMethod]
    public void Bmp_Rle4_PairOfNibblesThatEndsOneBeyondAnOddRow_IsNotAnErrorInStrictMode()
    {
        // a row of three pixels written as a run of four: the fourth nibble only fills the last byte
        byte[] data = { 0x04, 0x12,  0x00, 0x01 };
        using Bitmap bitmap = Decode(Dib(40, 3, 1, 4, 2, WindowsPalette(Four), data), strict: true);
        AssertPixel(bitmap, 0, 0, 0, 255, 0); AssertPixel(bitmap, 1, 0, 0, 0, 255); AssertPixel(bitmap, 2, 0, 0, 255, 0);
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);

        // two pixels beyond the row are still an error
        Assert.ThrowsException<InvalidDataException>(() => Decode(Dib(40, 3, 1, 4, 2, WindowsPalette(Four), new byte[] { 0x05, 0x12, 0x00, 0x01 }), strict: true));
    }

    // ── strict conformance: what a lenient reader lets through ────────────────

    [TestMethod]
    public void Bmp_IndexBeyondThePalette_IsBlackInALenientLoadAndAnErrorInAStrictOne()
    {
        byte[] file = Dib(40, 3, 1, 8, 0, WindowsPalette(Four[0], Four[1]), new byte[] { 0, 1, 5, 0 }, colorsUsed: 2);
        using (Bitmap bitmap = Decode(file))
            AssertPixel(bitmap, 2, 0, 0, 0, 0);
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    [TestMethod]
    public void Bmp_ColoursUsedBeyondWhatTheDepthHolds_IsReadInALenientLoadAndAnErrorInAStrictOne()
    {
        byte[] file = Dib(40, 2, 1, 1, 0, WindowsPalette(Four[0], Four[1]), new byte[] { 0x40, 0, 0, 0 }, colorsUsed: 300);
        using (Bitmap bitmap = Decode(file))
            AssertPixel(bitmap, 0, 0, 255, 0, 0);
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    [TestMethod]
    public void Bmp_HeaderSizeThatTheFormatDoesNotDefine_IsReadInALenientLoadAndAnErrorInAStrictOne()
    {
        // a 44-byte header: the 40 bytes of the Windows header and four more
        byte[] plain = Dib(40, 2, 1, 24, 0, new byte[0], new byte[] { 1, 2, 3, 4, 5, 6, 0, 0 });
        byte[] file = new byte[plain.Length + 4];
        Array.Copy(plain, 0, file, 0, 54);
        Array.Copy(plain, 54, file, 58, plain.Length - 54);
        BitConverter.GetBytes(44).CopyTo(file, 14);
        BitConverter.GetBytes(58).CopyTo(file, 10);
        using (Bitmap bitmap = Decode(file))
            AssertPixel(bitmap, 0, 0, 3, 2, 1);
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    // ── a cut file, and files that are refused ────────────────────────────────

    [TestMethod]
    public void Bmp_PaletteFile_ThatIsCut_KeepsTheRowsThatArrived()
    {
        byte[] file = Dib(40, 3, 3, 8, 0, WindowsPalette(Four), new byte[] { 0, 1, 2, 0, 3, 2, 1, 0 }); // two of three rows
        using Bitmap bitmap = Decode(file);
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        AssertPixel(bitmap, 0, 2, 255, 0, 0); AssertPixel(bitmap, 0, 1, 255, 255, 255);
        AssertPixel(bitmap, 0, 0, 0, 0, 0, 0);
        Assert.ThrowsException<InvalidDataException>(() => Decode(file, strict: true));
    }

    [TestMethod]
    public void Bmp_RunLengthCodingForTheWrongDepth_OrTopDown_IsInvalid()
    {
        AssertRejected(Dib(40, 4, 1, 4, 1, WindowsPalette(Four), new byte[] { 0, 1 }), typeof(InvalidDataException)); // RLE8 with 4-bit pixels
        AssertRejected(Dib(40, 4, 1, 8, 2, WindowsPalette(Four), new byte[] { 0, 1 }), typeof(InvalidDataException)); // RLE4 with 8-bit pixels
        AssertRejected(Dib(40, 4, -1, 8, 1, WindowsPalette(Four), new byte[] { 4, 0, 0, 1 }), typeof(InvalidDataException)); // top-down RLE
    }

    [TestMethod]
    public void Bmp_PngOrJpegInsideTheFile_AndOddDepths_AreNotSupported()
    {
        AssertRejected(Dib(40, 1, 1, 24, 4, Array.Empty<byte>(), new byte[] { 0, 0, 0, 0 }), typeof(NotSupportedException));
        AssertRejected(Dib(40, 1, 1, 24, 5, Array.Empty<byte>(), new byte[] { 0, 0, 0, 0 }), typeof(NotSupportedException));
        AssertRejected(Dib(40, 1, 1, 3, 0, Array.Empty<byte>(), new byte[] { 0, 0, 0, 0 }), typeof(NotSupportedException));
    }
}
