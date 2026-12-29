using System;
using System.IO;
using DRIT.Drawing.Imaging;
using static DRIT.Drawing.Tests.Codecs.CodecTestBuilders;

namespace DRIT.Drawing.Tests.Codecs;

/// <summary>
/// Loading something that is not a decodable image is reported as <see cref="ArgumentException"/> (as System.Drawing
/// does) so that existing handlers keep working; the ImageDecodeLimits overloads keep the codec exceptions.
/// </summary>
[TestClass]
public sealed class UndecodableInputExceptionTests
{
    [TestMethod]
    public void Bitmap_FromGarbageStream_ThrowsArgumentExceptionWithTheCodecExceptionInside()
    {
        using var stream = new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(stream));
        Assert.IsInstanceOfType(ex.InnerException, typeof(NotSupportedException));
    }

    [TestMethod]
    public void Bitmap_FromEmptyStream_ThrowsArgumentException()
    {
        using var stream = new MemoryStream();
        var ex = Assert.ThrowsException<ArgumentException>(() => new Bitmap(stream));
        Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException));
    }

    [TestMethod]
    public void Image_FromStream_PngThatEndsInItsHeader_ThrowsArgumentException()
    {
        using Bitmap source = Pattern(16, 16);
        byte[] png = Encode(source, ImageFormat.Png);
        using var stream = new MemoryStream(png, 0, 20);
        var ex = Assert.ThrowsException<ArgumentException>(() => Image.FromStream(stream));
        Assert.IsInstanceOfType(ex.InnerException, typeof(InvalidDataException));
    }

    [TestMethod]
    public void Image_FromFile_GarbageFile_ThrowsArgumentException()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 });
            Assert.ThrowsException<ArgumentException>(() => Image.FromFile(path));
            Assert.ThrowsException<ArgumentException>(() => new Bitmap(path));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Bitmap_FromStream_NullStillThrowsArgumentNull()
        => Assert.ThrowsException<ArgumentNullException>(() => new Bitmap((Stream)null!));

    [TestMethod]
    public void Bitmap_FromMissingFile_StillThrowsFileNotFound()
        => Assert.ThrowsException<FileNotFoundException>(() => new Bitmap(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png")));

    [TestMethod]
    public void Bitmap_WithExplicitLimits_KeepsTheCodecExceptions()
    {
        using var garbage = new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });
        Assert.ThrowsException<NotSupportedException>(() => new Bitmap(garbage, ImageDecodeLimits.Default));
        using var empty = new MemoryStream();
        Assert.ThrowsException<InvalidDataException>(() => new Bitmap(empty, ImageDecodeLimits.Default));
    }
}
