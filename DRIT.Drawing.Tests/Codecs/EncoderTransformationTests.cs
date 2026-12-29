using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary><c>Encoder.Transformation</c> turns the pixels of the picture that is written.</summary>
[TestClass]
public class EncoderTransformationTests
{
    private static Bitmap Corners()
    {
        var bitmap = new Bitmap(6, 4);
        bitmap.SetPixel(0, 0, Color.Red);
        bitmap.SetPixel(5, 0, Color.Lime);
        bitmap.SetPixel(0, 3, Color.Blue);
        bitmap.SetPixel(5, 3, Color.White);
        return bitmap;
    }

    private static Bitmap Save(Bitmap source, ImageFormat format, EncoderValue transformation)
    {
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Transformation, (long)transformation);
        using var stream = new MemoryStream();
        source.Save(stream, format, parameters);
        return new Bitmap(new MemoryStream(stream.ToArray()));
    }

    [TestMethod]
    public void Rotate90_TurnsAPngClockwise_AndLeavesTheSourceAlone()
    {
        using Bitmap source = Corners();

        using Bitmap saved = Save(source, ImageFormat.Png, EncoderValue.TransformRotate90);

        Assert.AreEqual(4, saved.Width);
        Assert.AreEqual(6, saved.Height);
        Assert.AreEqual(Color.Blue.ToArgb(), saved.GetPixel(0, 0).ToArgb(), "bottom left comes to top left");
        Assert.AreEqual(Color.Red.ToArgb(), saved.GetPixel(3, 0).ToArgb(), "top left comes to top right");
        Assert.AreEqual(6, source.Width, "the bitmap is not changed");
        Assert.AreEqual(Color.Red.ToArgb(), source.GetPixel(0, 0).ToArgb());
    }

    [TestMethod]
    public void TheOtherTurnsAndFlips_MoveTheCornersAsTheirNamesSay()
    {
        using Bitmap source = Corners();

        using (Bitmap r180 = Save(source, ImageFormat.Png, EncoderValue.TransformRotate180))
            Assert.AreEqual(Color.Red.ToArgb(), r180.GetPixel(5, 3).ToArgb());
        using (Bitmap r270 = Save(source, ImageFormat.Png, EncoderValue.TransformRotate270))
            Assert.AreEqual(Color.Lime.ToArgb(), r270.GetPixel(0, 0).ToArgb());
        using (Bitmap flipX = Save(source, ImageFormat.Png, EncoderValue.TransformFlipHorizontal))
            Assert.AreEqual(Color.Lime.ToArgb(), flipX.GetPixel(0, 0).ToArgb());
        using (Bitmap flipY = Save(source, ImageFormat.Png, EncoderValue.TransformFlipVertical))
            Assert.AreEqual(Color.Blue.ToArgb(), flipY.GetPixel(0, 0).ToArgb());
    }

    [TestMethod]
    public void AJpegIsTurnedToo()
    {
        using var source = new Bitmap(64, 32);
        using (var g = Graphics.FromImage(source))
            g.Clear(Color.White);

        using Bitmap saved = Save(source, ImageFormat.Jpeg, EncoderValue.TransformRotate90);

        Assert.AreEqual(32, saved.Width);
        Assert.AreEqual(64, saved.Height);
    }

    [TestMethod]
    public void ValueThatIsNotATransformation_IsRefused()
    {
        using Bitmap source = Corners();

        Assert.ThrowsException<ArgumentException>(() => Save(source, ImageFormat.Png, EncoderValue.CompressionLZW));
    }
}
