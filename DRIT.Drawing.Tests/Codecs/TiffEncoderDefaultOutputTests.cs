using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// The default TIFF output (no encoder parameters) is a byte-for-byte contract: files written before the encoder
/// learnt compression, grey and multi-page output must still come out identical. The golden bytes were written by
/// the original encoder.
/// </summary>
[TestClass]
public class TiffEncoderDefaultOutputTests
{
    private static Bitmap Rgb()
    {
        var bitmap = new Bitmap(13, 7, PixelFormat.Format24bppRgb);
        for (int y = 0; y < 7; y++)
        for (int x = 0; x < 13; x++)
            bitmap.SetPixel(x, y, Color.FromArgb(255, x * 19, y * 36, (x * 7 + y * 13) & 255));
        return bitmap;
    }

    private static Bitmap Rgba()
    {
        var bitmap = new Bitmap(13, 7, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 7; y++)
        for (int x = 0; x < 13; x++)
            bitmap.SetPixel(x, y, Color.FromArgb((x * 20 + y) & 255, x * 19, y * 36, (x * 7 + y * 13) & 255));
        return bitmap;
    }

    private static void CheckGolden(string name, string golden, Bitmap bitmap)
    {
        byte[] actual = CodecTestBuilders.Encode(bitmap, ImageFormat.Tiff);
        CollectionAssert.AreEqual(Convert.FromBase64String(golden), actual, name);
    }

    // The bytes the original encoder wrote for Rgb() and Rgba(), kept as text so that no image file is stored.
    private const string RgbGolden =
        "SUkqAAgAAAAMAAABBAABAAAADQAAAAEBBAABAAAABwAAAAIBAwADAAAAngAAAAMBAwABAAAAAQAAAAYBAwABAAAAAgAAABEBBAAB" +
        "AAAAtAAAABUBAwABAAAAAwAAABYBBAABAAAABwAAABcBBAABAAAAEQEAABoBBQABAAAApAAAABsBBQABAAAArAAAACgBAwABAAAA" +
        "AgAAAAAAAAAIAAgACABgAAAAAQAAAGAAAAABAAAAAAAAEwAHJgAOOQAVTAAcXwAjcgAqhQAxmAA4qwA/vgBG0QBN5ABUACQNEyQU" +
        "JiQbOSQiTCQpXyQwciQ3hSQ+mCRFqyRMviRT0SRa5CRhAEgaE0ghJkgoOUgvTEg2X0g9ckhEhUhLmEhSq0hZvkhg0Uhn5EhuAGwn" +
        "E2wuJmw1OWw8TGxDX2xKcmxRhWxYmGxfq2xmvmxt0Wx05Gx7AJA0E5A7JpBCOZBJTJBQX5BXcpBehZBlmJBsq5BzvpB60ZCB5JCI" +
        "ALRBE7RIJrRPObRWTLRdX7RkcrRrhbRymLR5q7SAvrSH0bSO5LSVANhOE9hVJthcOdhjTNhqX9hxcth4hdh/mNiGq9iNvtiU0dib" +
        "5Nii";

    private const string RgbaGolden =
        "SUkqAAgAAAANAAABBAABAAAADQAAAAEBBAABAAAABwAAAAIBAwAEAAAAqgAAAAMBAwABAAAAAQAAAAYBAwABAAAAAgAAABEBBAAB" +
        "AAAAwgAAABUBAwABAAAABAAAABYBBAABAAAABwAAABcBBAABAAAAbAEAABoBBQABAAAAsgAAABsBBQABAAAAugAAACgBAwABAAAA" +
        "AgAAAFIBAwABAAAAAgAAAAAAAAAIAAgACAAIAGAAAAABAAAAYAAAAAEAAAAAAAAAEwAHFCYADig5ABU8TAAcUF8AI2RyACp4hQAx" +
        "jJgAOKCrAD+0vgBGyNEATdzkAFTwACQNARMkFBUmJBspOSQiPUwkKVFfJDBlciQ3eYUkPo2YJEWhqyRMtb4kU8nRJFrd5CRh8QBI" +
        "GgITSCEWJkgoKjlILz5MSDZSX0g9ZnJIRHqFSEuOmEhSoqtIWba+SGDK0Uhn3uRIbvIAbCcDE2wuFyZsNSs5bDw/TGxDU19sSmdy" +
        "bFF7hWxYj5hsX6OrbGa3vmxty9FsdN/kbHvzAJA0BBOQOxgmkEIsOZBJQEyQUFRfkFdocpBefIWQZZCYkGykq5BzuL6QeszRkIHg" +
        "5JCI9AC0QQUTtEgZJrRPLTm0VkFMtF1VX7RkaXK0a32FtHKRmLR5pau0gLm+tIfN0bSO4eS0lfUA2E4GE9hVGibYXC452GNCTNhq" +
        "Vl/YcWpy2Hh+hdh/kpjYhqar2I26vtiUztHYm+Lk2KL2";

    [TestMethod]
    public void DefaultRgbOutputIsByteIdenticalToTheOriginalEncoder() => CheckGolden("RGB", RgbGolden, Rgb());

    [TestMethod]
    public void DefaultRgbaOutputIsByteIdenticalToTheOriginalEncoder() => CheckGolden("RGBA", RgbaGolden, Rgba());
}
