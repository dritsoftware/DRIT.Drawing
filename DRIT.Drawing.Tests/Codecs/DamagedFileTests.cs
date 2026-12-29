using System;
using System.Collections.Generic;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// A file that is cut short or damaged is decoded as far as it goes, as libjpeg, libpng and the browsers do: the part that could not
/// be read is grey (JPEG), black (TIFF) or transparent (PNG, GIF, BMP) and <see cref="Bitmap.DecodeWarnings"/> says so. A strict load
/// (<see cref="ImageLoadOptions.Strict"/>) refuses such a file. The JPEG files here are written byte by byte, with known pixels.
/// </summary>
[TestClass]
public sealed class DamagedFileTests
{
    // ── A baseline JPEG of N blocks side by side, one MCU each, with a restart marker after every MCU ──

    private const int BlockLevelStep = 8; // a DC coefficient of 8 raises the block by one level

    /// <summary>
    /// Greyscale, 8 rows, 8 * blocks columns, restart interval 1. The block i has the level 128 + levels[i] (levels are 1 to 7: the DC table has the categories 0 to 6).
    /// The DC table has seven codes of three bits (the category), the AC table has only the end of block (two bits, 00).
    /// </summary>
    private static byte[] RestartJpeg(int[] levels, int[]? markerNumbers = null, bool omitMarkerAfterBlock1 = false)
    {
        using var ms = new MemoryStream();
        void Write(params byte[] bytes) => ms.Write(bytes, 0, bytes.Length);
        Write(0xFF, 0xD8);
        var dqt = new byte[65];
        for (int i = 1; i < 65; i++) dqt[i] = 1;
        Write(JpegSegment(0xDB, dqt));
        int width = 8 * levels.Length;
        Write(JpegSegment(0xC0, new byte[] { 8, 0, 8, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0 }));
        var dcTable = new List<byte> { 0x00, 0, 0, 7 };
        for (int i = 0; i < 13; i++) dcTable.Add(0);
        for (int i = 0; i < 7; i++) dcTable.Add((byte)i);
        Write(JpegSegment(0xC4, dcTable.ToArray()));
        var acTable = new List<byte> { 0x10, 0, 2 };
        for (int i = 0; i < 14; i++) acTable.Add(0);
        acTable.Add(0x00); acTable.Add(0x01);
        Write(JpegSegment(0xC4, acTable.ToArray()));
        Write(JpegSegment(0xDD, new byte[] { 0, 1 }));
        Write(JpegSegment(0xDA, new byte[] { 1, 1, 0x00, 0, 63, 0 }));
        for (int block = 0; block < levels.Length; block++)
        {
            int dc = levels[block] * BlockLevelStep;
            int size = 0;
            while ((1 << size) <= dc) size++;
            // the category as three bits, its value bits, then the end of block (00); padded to a byte with ones
            var bits = new List<int>();
            for (int b = 2; b >= 0; b--) bits.Add((size >> b) & 1);
            for (int b = size - 1; b >= 0; b--) bits.Add((dc >> b) & 1);
            bits.Add(0); bits.Add(0);
            while (bits.Count % 8 != 0) bits.Add(1);
            for (int i = 0; i < bits.Count; i += 8)
            {
                int value = 0;
                for (int b = 0; b < 8; b++) value = (value << 1) | bits[i + b];
                ms.WriteByte((byte)value);
                if (value == 0xFF) ms.WriteByte(0);
            }

            if (block < levels.Length - 1 && !(omitMarkerAfterBlock1 && block == 1))
            {
                int number = markerNumbers != null ? markerNumbers[block] : block & 7;
                Write(0xFF, (byte)(0xD0 + number));
            }
        }

        Write(0xFF, 0xD9);
        return ms.ToArray();
    }

    private static int[] BlockLevels(Bitmap bitmap)
    {
        var result = new int[bitmap.Width / 8];
        for (int i = 0; i < result.Length; i++)
            result[i] = bitmap.GetPixel(i * 8 + 4, 4).R;
        return result;
    }

    /// <summary>The offset of the 0xFF of the restart marker RST<paramref name="number"/> in the entropy data.</summary>
    private static int RestartMarkerAt(byte[] jpeg, int number)
    {
        for (int i = FindMarker(jpeg, 0xDA); i + 1 < jpeg.Length; i++)
            if (jpeg[i] == 0xFF && jpeg[i + 1] == 0xD0 + number)
                return i;
        throw new AssertFailedException("restart marker not found");
    }

    private static Bitmap DecodeStrict(byte[] bytes) => Decode(bytes, strict: true);

    [TestMethod]
    public void ARestartJpegThatIsWhole_ReadsEveryBlock()
    {
        using Bitmap bitmap = Decode(RestartJpeg(new[] { 1, 2, 3, 5, 7 }));
        CollectionAssert.AreEqual(new[] { 129, 130, 131, 133, 135 }, BlockLevels(bitmap));
        Assert.AreEqual(0, bitmap.DecodeWarnings.Count);
    }

    [TestMethod]
    public void AJpegCutInsideAnInterval_KeepsTheBlocksBeforeItAndShowsTheRestGrey()
    {
        byte[] whole = RestartJpeg(new[] { 1, 2, 3, 5, 7 });
        // the end of the file: EOI and the last interval, cut in the middle of the third one
        int third = RestartMarkerAt(whole, 1) + 3;
        byte[] cut = new byte[third];
        Buffer.BlockCopy(whole, 0, cut, 0, third);

        using Bitmap bitmap = Decode(cut);
        int[] levels = BlockLevels(bitmap);
        Assert.AreEqual(129, levels[0]);
        Assert.AreEqual(130, levels[1]);
        CollectionAssert.AreEqual(new[] { 128, 128, 128 }, new[] { levels[2], levels[3], levels[4] });
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        StringAssert.Contains(bitmap.DecodeWarnings[0], "cut short or damaged");
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(cut));
    }

    [TestMethod]
    public void ARestartMarkerWithTheWrongNumber_IsTakenAsTheOneThatWasExpected()
    {
        byte[] wrong = RestartJpeg(new[] { 1, 2, 3, 5, 7 }, markerNumbers: new[] { 0, 1, 5, 3 });
        using Bitmap bitmap = Decode(wrong);
        CollectionAssert.AreEqual(new[] { 129, 130, 131, 133, 135 }, BlockLevels(bitmap));
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(wrong));
    }

    [TestMethod]
    public void ALostRestartMarker_LosesTheIntervalAndResynchronisesAtTheNext()
    {
        byte[] lost = RestartJpeg(new[] { 1, 2, 3, 5, 7 }, omitMarkerAfterBlock1: true);
        using Bitmap bitmap = Decode(lost);
        int[] levels = BlockLevels(bitmap);
        Assert.AreEqual(129, levels[0]);
        Assert.AreEqual(130, levels[1]);
        Assert.AreEqual(128, levels[2], "the interval that ran into the next one is grey");
        Assert.AreEqual(133, levels[3]);
        Assert.AreEqual(135, levels[4]);
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(lost));
    }

    [TestMethod]
    public void AJpegWithDamagedEntropyData_KeepsTheBlocksBeforeTheDamageAndTheNextIntervals()
    {
        byte[] whole = RestartJpeg(new[] { 1, 2, 3, 5, 7 });
        // the data of block 2 (between RST1 and RST2) becomes all ones: a code that is not in the table
        int rst1 = RestartMarkerAt(whole, 1);
        byte[] damaged = (byte[])whole.Clone();
        damaged[rst1 + 2] = 0xFE;
        damaged[rst1 + 3] = 0xFE;
        using Bitmap bitmap = Decode(damaged);
        int[] levels = BlockLevels(bitmap);
        Assert.AreEqual(129, levels[0]);
        Assert.AreEqual(130, levels[1]);
        Assert.AreEqual(133, levels[3], "the restart marker lets the decoder pick up again");
        Assert.AreEqual(135, levels[4]);
    }

    [TestMethod]
    public void AJpegThatHasOnlyItsHeaders_IsAGreyPicture()
    {
        byte[] whole = RestartJpeg(new[] { 1, 2 });
        int sos = FindMarker(whole, 0xDA);
        int start = sos + 2 + ((whole[sos + 2] << 8) | whole[sos + 3]);
        byte[] headersOnly = new byte[start];
        Buffer.BlockCopy(whole, 0, headersOnly, 0, start);
        using Bitmap bitmap = Decode(headersOnly);
        Assert.AreEqual(16, bitmap.Width);
        Assert.AreEqual(128, bitmap.GetPixel(3, 3).R);
        Assert.IsTrue(bitmap.DecodeWarnings.Count > 0);
    }

    [TestMethod]
    public void AnEncodedJpegThatIsCut_KeepsItsFirstRowsExactly()
    {
        using Bitmap source = Pattern(64, 64);
        byte[] jpeg = Encode(source, ImageFormat.Jpeg);
        using Bitmap whole = Decode(jpeg);
        byte[] cut = new byte[jpeg.Length * 6 / 10];
        Buffer.BlockCopy(jpeg, 0, cut, 0, cut.Length);

        using Bitmap bitmap = Decode(cut);
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        for (int x = 0; x < 64; x++)
            Assert.AreEqual(whole.GetPixel(x, 0).ToArgb(), bitmap.GetPixel(x, 0).ToArgb(), $"x = {x}");
        Assert.AreEqual(128, bitmap.GetPixel(10, 63).R, "the last rows were never read");
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(cut));
    }

    // ── PNG, GIF, BMP: the rows that arrived ──────────────────────────────────

    [TestMethod]
    public void APngThatIsCut_KeepsTheRowsThatArrivedAndLeavesTheRestTransparent()
    {
        using Bitmap source = Pattern(48, 48);
        byte[] png = Encode(source, ImageFormat.Png);
        byte[] cut = new byte[png.Length * 6 / 10];
        Buffer.BlockCopy(png, 0, cut, 0, cut.Length);

        using Bitmap bitmap = Decode(cut);
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        for (int x = 0; x < 48; x++)
            Assert.AreEqual(source.GetPixel(x, 0).ToArgb(), bitmap.GetPixel(x, 0).ToArgb());
        Assert.AreEqual(0, bitmap.GetPixel(5, 47).A);
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(cut));
    }

    [TestMethod]
    public void APngWithoutItsEndChunk_IsAWholePicture()
    {
        using Bitmap source = Pattern(16, 16);
        byte[] png = Encode(source, ImageFormat.Png);
        byte[] noEnd = new byte[png.Length - 12];
        Buffer.BlockCopy(png, 0, noEnd, 0, noEnd.Length);

        using Bitmap bitmap = Decode(noEnd);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                Assert.AreEqual(source.GetPixel(x, y).ToArgb(), bitmap.GetPixel(x, y).ToArgb());
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(noEnd));
    }

    [TestMethod]
    public void AGifThatIsCut_KeepsTheRowsThatArrivedAndLeavesTheRestTransparent()
    {
        using Bitmap source = new Bitmap(48, 48, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
                source.SetPixel(x, y, Color.FromArgb(255, (x * 5) & 0xFF, (y * 5) & 0xFF, ((x ^ y) * 9) & 0xFF));
        byte[] gif = Encode(source, ImageFormat.Gif);
        using Bitmap whole = Decode(gif);
        byte[] cut = new byte[gif.Length * 7 / 10];
        Buffer.BlockCopy(gif, 0, cut, 0, cut.Length);

        using Bitmap bitmap = Decode(cut);
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        for (int x = 0; x < 48; x++)
            Assert.AreEqual(whole.GetPixel(x, 0).ToArgb(), bitmap.GetPixel(x, 0).ToArgb());
        Assert.AreEqual(0, bitmap.GetPixel(5, 47).A);
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(cut));
    }

    [TestMethod]
    public void ABmpThatIsCut_KeepsTheRowsThatArrivedAndLeavesTheRestTransparent()
    {
        using Bitmap source = Pattern(20, 20);
        byte[] bmp = Encode(source, ImageFormat.Bmp);
        byte[] cut = new byte[bmp.Length / 2];
        Buffer.BlockCopy(bmp, 0, cut, 0, cut.Length);

        using Bitmap bitmap = Decode(cut);
        Assert.AreEqual(1, bitmap.DecodeWarnings.Count);
        // a BMP stores the bottom row first, so the bottom of the picture is what arrived
        for (int x = 0; x < 20; x++)
            Assert.AreEqual(source.GetPixel(x, 19).ToArgb(), bitmap.GetPixel(x, 19).ToArgb());
        Assert.AreEqual(0, bitmap.GetPixel(5, 0).A);
        Assert.ThrowsException<InvalidDataException>(() => DecodeStrict(cut));
    }
}
