using System;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

[TestClass]
public class XmpSizeMessageTests
{
    [TestMethod]
    public void APacketJustUnderTheLimitIsWrittenAndRead_AndOneJustOverIsRefused()
    {
        // the packet the readers accept is 16 MiB; text that fits as characters but not as a packet is refused when it is set, not lost when it is saved
        var metadata = new BitmapMetadata("png");
        metadata.SetQuery("/xmp/dc:description", new string('x', 16_700_000));
        using var bitmap = new Bitmap(4, 4);
        bitmap.Metadata = metadata;
        using var stream = new System.IO.MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        stream.Position = 0;
        using var loaded = new Bitmap(stream);
        Assert.IsNotNull(loaded.GetPropertyItem(0x02BC), "the packet is in the file and loads");

        var ex = Assert.ThrowsException<ArgumentException>(() => new BitmapMetadata("png").SetQuery("/xmp/dc:description", new string('x', 16_776_911)));
        StringAssert.Contains(ex.Message, "bytes");
    }

    [TestMethod]
    public void AnXmpPacketThatIsTooLong_IsRefusedWithAMessageAboutItsSize()
    {
        var metadata = new BitmapMetadata("jpg");

        var ex = Assert.ThrowsException<ArgumentException>(() => metadata.SetQuery("/xmp/dc:title", new string('a', 17_000_000)));

        StringAssert.Contains(ex.Message, "16");
        Assert.IsFalse(ex.Message.Contains("well-formed"), ex.Message);
    }
}
