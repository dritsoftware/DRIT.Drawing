using System;
using System.IO;
using DRIT.Drawing.Colors;
using DRIT.Drawing.ImageTools;
using DRIT.Drawing.Imaging;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>ImageOps.Resize hands the property items of a bitmap (Exif, XMP, IPTC, the ICC profile) to the resized one, as Clone and Crop do.</summary>
[TestClass]
public class ResizeKeepsPropertiesTests
{
    private static Bitmap Tagged()
    {
        var bitmap = new Bitmap(40, 30);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=270}", "A caption");
        bitmap.Metadata = metadata;
        byte[] profile = Imaging.IccProfileBuilder.Srgb();
        bitmap.SetPropertyItem(new PropertyItem { Id = 0x8773, Type = 7, Value = profile, Len = profile.Length });
        return bitmap;
    }

    [TestMethod]
    public void AResizedBitmap_HasTheItemsAndTheQueriesOfTheSource()
    {
        using Bitmap source = Tagged();

        using Bitmap small = ImageOps.Resize(source, 20, 15);

        Assert.AreEqual(source.PropertyItems.Length, small.PropertyItems.Length);
        Assert.IsNotNull(small.GetPropertyItem(0x8773), "the ICC profile");
        Assert.AreEqual("A caption", small.Metadata!.GetQuery("/app1/ifd/{ushort=270}"));
    }

    [TestMethod]
    public void TheItemsOfAResizedBitmap_AreACopy()
    {
        using Bitmap source = Tagged();
        using Bitmap small = ImageOps.Resize(source, 20, 15);

        small.Metadata!.SetQuery("/app1/ifd/{ushort=270}", "Changed");

        Assert.AreEqual("A caption", source.Metadata!.GetQuery("/app1/ifd/{ushort=270}"));
    }

    [TestMethod]
    public void AResizedJpeg_StillHasItsCaptionAfterASave()
    {
        using Bitmap source = Tagged();
        using Bitmap small = ImageOps.ResizeToWidth(source, 20);

        using var stream = new MemoryStream();
        small.Save(stream, ImageFormat.Jpeg);
        using var loaded = new Bitmap(new MemoryStream(stream.ToArray()));

        Assert.AreEqual("A caption", loaded.Metadata!.GetQuery("/app1/ifd/{ushort=270}"));
        Assert.IsNotNull(loaded.GetPropertyItem(0x8773));
    }
}
