using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Imaging;

/// <summary>A GIF of one frame can be decoded at a reduced size; an animation of several frames cannot, and the message says how many there are.</summary>
[TestClass]
public class ReducedDecodeOfOneFrameTests
{
    [TestMethod]
    public void AGifOfOneFrame_DecodesAtAReducedSize()
    {
        using var source = new Bitmap(32, 32);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Gif);
        stream.Position = 0;

        using Image reduced = Image.FromStream(stream, new ImageLoadOptions { DecodePixelWidth = 16 });

        Assert.AreEqual(16, reduced.Width);
        Assert.AreEqual(16, reduced.Height);
    }

    [TestMethod]
    public void AnAnimationOfSeveralFrames_IsRefused_WithTheNumberOfFrames()
    {
        var animation = new AnimationBuilder(16, 16);
        for (int i = 0; i < 3; i++)
        {
            using var frame = new Bitmap(16, 16);
            frame.SetPixel(i, i, Color.Red);
            animation.AddFrame(frame, 100);
        }

        using var stream = new MemoryStream();
        animation.Save(stream, ImageFormat.Gif);
        stream.Position = 0;

        var ex = Assert.ThrowsException<NotSupportedException>(() => Image.FromStream(stream, new ImageLoadOptions { DecodePixelWidth = 8 }));
        StringAssert.Contains(ex.Message, "3 frames");
    }
}
