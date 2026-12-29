using DRIT.Drawing.Metafile;
using DRIT.Drawing.Metafile.Wmf.Records;

namespace DRIT.Drawing.Tests
{
    /// <summary>
    /// <c>META_STRETCHDIB</c> against a real file: <c>gdi-clip-and-dib.wmf</c> was written by GDI itself (<c>CreateMetaFile</c>, a clip region of two parts, a polygon and a <c>StretchDIBits</c> of a 2 x 2
    /// image; <c>tools/rendering/ProbeGdi --recordwmf</c> in the XPS repository makes it). The record has a 16-bit colour usage after the raster operation, which the class did not read, so every
    /// field after it was shifted and the bitmap was read from the wrong place.
    /// </summary>
    [TestClass]
    public class WmfStretchDibTests
    {
        private static readonly byte[] ExpectedPixels = { 255, 0, 0, 0, 255, 0, 0, 0, 0, 0, 255, 0, 0, 0, 0, 0 };

        private static MetafileDocument Fixture()
            => new MetafileReader().Read(Path.Combine(AppContext.BaseDirectory, "TestAssets", "Wmf", "gdi-clip-and-dib.wmf"));

        private static META_STRETCHDIB Record(MetafileDocument document)
            => document.WmfRecords.OfType<META_STRETCHDIB>().Single();

        private static void AssertRecord(META_STRETCHDIB record)
        {
            Assert.AreEqual(0x00CC0020u, (uint)record.RasterOperation, "SRCCOPY");
            Assert.AreEqual(0, (int)record.ColorUsage, "DIB_RGB_COLORS");
            Assert.AreEqual(2, record.SrcWidth);
            Assert.AreEqual(2, record.SrcHeight);
            Assert.AreEqual(0, record.XSrc);
            Assert.AreEqual(0, record.YSrc);
            Assert.AreEqual(40, record.DestWidth);
            Assert.AreEqual(40, record.DestHeight);
            Assert.AreEqual(10, record.XDest);
            Assert.AreEqual(10, record.YDest);
            Assert.IsNotNull(record.Target.BitmapInfoHeader);
            Assert.AreEqual(2, record.Target.BitmapInfoHeader!.Value.Width);
            Assert.AreEqual(24, (int)record.Target.BitmapInfoHeader!.Value.BitCount);
            CollectionAssert.AreEqual(ExpectedPixels, record.Target.aData);
        }

        [TestMethod]
        public void TheRecordThatGdiWrote_IsReadField_ByField()
        {
            AssertRecord(Record(Fixture()));
        }

        [TestMethod]
        public void TheRecord_WrittenAgain_HasOneHeader_AndReadsBackTheSame()
        {
            var original = Record(Fixture());

            // a file of this record alone (the other record classes of the library are not the subject here)
            var alone = new MetafileDocument
            {
                Format = MetafileFormat.Wmf,
                PlaceableHeader = Fixture().PlaceableHeader,
                WmfRecords = new List<Record> { original },
            };
            var bytes = new MetafileWriter().WriteToBytes(alone);
            var again = new MetafileReader().Read(bytes);

            Assert.AreEqual(1, again.WmfRecords.Count(r => r is META_STRETCHDIB), "one record, one header");
            var record = Record(again);
            AssertRecord(record);
            Assert.AreEqual(original.Header.RecordSize, record.Header.RecordSize, "the size in words is the one GDI wrote");
        }
    }
}
