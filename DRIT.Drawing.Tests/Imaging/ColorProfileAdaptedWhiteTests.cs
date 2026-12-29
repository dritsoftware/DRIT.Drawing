using System;
using DRIT.Drawing.Enums;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>The white of the medium, which the absolute colorimetric intent keeps.</summary>
[TestClass]
public class ColorProfileAdaptedWhiteTests
{
    [TestMethod]
    public void AVersion4DisplayProfileWhoseWhitePointIsTheD50OfTheConnectionSpace_KeepsItsWhiteInAbsoluteColorimetric()
    {
        // In a v4 profile the white point tag is already relative to the PCS; the chad tag only says how the colours were adapted to it.
        // Adapting the tag by chad a second time turned white into a yellow (255,252,221).
        var profile = ColorProfile.FromBytes(IccProfileBuilder.SrgbV4WithAdaptation());

        byte[] rgb = profile.ConvertSamplesToSrgb(new byte[] { 255, 255, 255, 0, 0, 255, 128, 128, 128 }, RenderingIntent.AbsoluteColorimetric);
        byte[] relative = profile.ConvertSamplesToSrgb(new byte[] { 255, 255, 255, 0, 0, 255, 128, 128, 128 }, RenderingIntent.RelativeColorimetric);

        CollectionAssert.AreEqual(relative, rgb);
        CollectionAssert.AreEqual(new byte[] { 255, 255, 255 }, new[] { rgb[0], rgb[1], rgb[2] });
    }

    [TestMethod]
    public void AVersion2ProfileWhoseMediumWhiteIsTinted_StillShowsTheTintInAbsoluteColorimetric()
    {
        var profile = ColorProfile.FromBytes(IccProfileBuilder.ScannerMatrixTinted());

        byte[] absolute = profile.ConvertSamplesToSrgb(new byte[] { 255, 255, 255 }, RenderingIntent.AbsoluteColorimetric);
        byte[] relative = profile.ConvertSamplesToSrgb(new byte[] { 255, 255, 255 }, RenderingIntent.RelativeColorimetric);

        Assert.IsTrue(absolute[0] < relative[0] - 3);
    }
}
